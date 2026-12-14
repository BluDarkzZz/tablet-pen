using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace TabletPen;

internal sealed partial class MainWindow : Form
{
    private sealed record Display(string Name, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly ComboBox displays = new StudioChoice { AccessibleName="Monitor", Width=300 };
    private readonly Button toggle = ButtonFor("Start listening");
    private readonly Button elevate = ButtonFor("Run elevated");
    private readonly Label stats = new() { AutoSize = true, Text = "Waiting for pen samples." };
    private readonly TextBox log = new() { ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
    private Process? worker;
    private bool wirelessWorker;
    private bool retiringWorker;
    private bool closing;
    private PenInspector? inspector;
    private AlignmentTest? pattern;
    private Rectangle? videoCrop;
    private (string Name, Rectangle Bounds, bool Primary)[] displayLayout = [];
    private static (string,Rectangle,bool)[] ReadLayout() => Screen.AllScreens.OrderBy(s=>s.DeviceName)
        .Select(s=>(s.DeviceName,s.Bounds,s.Primary)).ToArray();
    private volatile InspectorData? inspection;

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (OperatingSystem.IsWindowsVersionAtLeast(10,0,22621) && !SystemInformation.HighContrast) {
            int acrylic = 3; // DWMSBT_TRANSIENTWINDOW. Windows controls transparency and fallback.
            _ = DwmSetWindowAttribute(Handle,38,ref acrylic,sizeof(int));
        }
        ApplyCaptionTheme();
    }

    private void ApplyCaptionTheme()
    {
        if(!IsHandleCreated || !OperatingSystem.IsWindowsVersionAtLeast(10,0,22000))return;
        int dark=light || SystemInformation.HighContrast?0:1;
        _ = DwmSetWindowAttribute(Handle,20,ref dark,sizeof(int));
        int caption=SystemInformation.HighContrast?-1:ColorTranslator.ToWin32(
            light?Color.FromArgb(151,184,242):Color.FromArgb(16,36,99));
        _ = DwmSetWindowAttribute(Handle,35,ref caption,sizeof(int));
    }

    public MainWindow(string? startMonitor, string? enrollSerial, bool startHidden)
    {
        Text = "Tablet Pen";
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new(1000,690); MinimumSize=new(780,590);
        BuildStudio();
        RefreshMonitors(startMonitor ?? settings.Monitor);
        toggle.Click += (_, _) => ToggleConnection();
        displays.SelectedIndexChanged += (_, _) =>
        {
            if (filling || displays.SelectedItem is not Display d) return;
            settings.Monitor = d.Name;
            ResetConnection();
        };
        elevate.Click += (_, _) => Elevate();
        Shown += (_, _) =>
        {
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            if (enrollSerial != null) { pairRequested = true; expectedSerial = enrollSerial; }
            if (startMonitor != null && displays.SelectedItem is Display chosen)
            {
                settings.Monitor = chosen.Name;
                if (enrollSerial == null && settings.Serial.Length == 0) StartWorker();
            }
            if (startHidden && settings.Serial.Length > 0) Hide();
            if(enrollSerial==null && (settings.Serial.Length==0 || (!startHidden && !File.Exists(SupportPackage.VideoPath))))
                BeginInvoke((Action)ShowSetup);
            usbTimer.Start();
            SchedulePoll();
        };
        FormClosing += HandleClosing;
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized && !closing) Hide(); };
    }

    private void RefreshMonitors(string preferred)
    {
        displayLayout = ReadLayout();
        filling = true;
        displays.Items.Clear();
        foreach (var s in Screen.AllScreens.OrderByDescending(s => s.Primary))
        {
            var label = $"{s.DeviceName}   {s.Bounds.Width} × {s.Bounds.Height}" + (s.Primary ? "   (primary)" : "");
            int i = displays.Items.Add(new Display(s.DeviceName, label));
            if ((i == 0 && preferred.Length == 0) || s.DeviceName == preferred) displays.SelectedIndex = i;
        }
        filling = false;
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => Post(() =>
    {
        if (displayLayout.SequenceEqual(ReadLayout())) return;
        ResetConnection();
        RefreshMonitors(settings.Monitor);
        Append("Display layout changed. Rechecking the selected monitor.");
    });

    internal void OpenInspector()
    {
        if (inspector != null) { inspector.WindowState = FormWindowState.Normal; inspector.Activate(); return; }
        if (displays.SelectedItem is not Display display ||
            Screen.AllScreens.FirstOrDefault(s => s.DeviceName == display.Name) is not {} screen) return;
        var data = new InspectorData();
        inspector = new PenInspector(data, new Mapping(screen.Bounds, SystemInformation.VirtualScreen.Location), light);
        inspection = data;
        inspector.FormClosed += (_, _) => { inspection = null; inspector = null; SetInspection(false); };
        inspector.Show();
        SetInspection(true);
    }

    internal void OpenAlignment()
    {
        if (pattern != null) { pattern.Activate(); return; }
        if (displays.SelectedItem is not Display d || Screen.AllScreens.FirstOrDefault(s => s.DeviceName == d.Name) is not {} screen) return;
        pattern = new AlignmentTest(screen.Bounds, Append) { TopMost = true };
        if (videoCrop is {} crop) pattern.View = crop;
        pattern.FormClosed += (_,_) => pattern = null;
        pattern.Show(); pattern.Activate();
    }

    private void SetInspection(bool enabled)
    {
        try { worker?.StandardInput.WriteLine(enabled ? "INSPECT ON" : "INSPECT OFF"); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { }
    }

    private void StartWorker(bool wifi = false)
    {
        if (worker != null) return;
        if (displays.SelectedItem is not Display display) return;
        var screen = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == display.Name);
        if (screen == null) return;
        var mapping = new Mapping(screen.Bounds, SystemInformation.VirtualScreen.Location);
        var start = new ProcessStartInfo(Application.ExecutablePath)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8
        };
        start.ArgumentList.Add(wifi ? "--wifi-worker" : "--input-worker");
        start.ArgumentList.Add(display.Name);
        var p = new Process { StartInfo = start, EnableRaisingEvents = true };
        void Output(object sender, DataReceivedEventArgs e)
        {
            if (e.Data is not string line) return;
            if (line.StartsWith("TRACE ")) {
                if (p == Volatile.Read(ref worker)) inspection?.Worker(line[6..], mapping);
                return;
            }
            Post(() =>
            {
                if (p != worker) return;
                if (line=="STUDIO OFF") Append("Mirror connection ended.");
                if (line=="PEN OFF") Append("Pen connection ended.");
                if(StudioOutput(line))return;
                if (line.StartsWith("VIEWPORT ")) {
                    var n = line[9..].Split(' ').Select(int.Parse).ToArray();
                    videoCrop = new(n[0], n[1], n[2], n[3]);
                    if (pattern != null) pattern.View = videoCrop.Value;
                    return;
                }
                if (line.StartsWith("STAT ")) stats.Text = line[5..].Replace(" | ", Environment.NewLine);
                else {
                    Append(line); stats.Text = line;
                    if (wifi && line.StartsWith("Wi-Fi pen authenticated")) {
                        usbStatus.Text = "Connected over encrypted Wi-Fi";
                        tray.Text = "Tablet Pen · Wi-Fi connected";
                    }
                    if (wifi && line == "Wi-Fi pen disconnected.") {
                        usbStatus.Text = "Wi-Fi disconnected. Waiting for the paired tablet.";
                        tray.Text = "Tablet Pen · Waiting for tablet";
                    }
                }
            });
        }
        p.OutputDataReceived += Output;
        p.ErrorDataReceived += Output;
        p.Exited += (_, _) => Post(() =>
        {
            if (p != worker) return;
            p.WaitForExit(); // drain redirected diagnostics before disposing the process
            BeginInvoke((Action)(() =>
            {
                if (worker != p) return;
                StopWorker();
                ready = false;
                retryAt = Environment.TickCount64 + 3000;
                ShowStatus("Listener stopped. Check the log. USB setup will retry.");
            }));
        });
        worker = p;
        wirelessWorker = wifi;
        try
        {
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            if (inspection != null) SetInspection(true);
            if (penPaused) WorkerCommand("PAUSE ON");
            if (settings.Serial.Length == 0) toggle.Text = "Stop listening";
        }
        catch (Win32Exception e) { Append(e.Message); StopWorker(); }
    }

    private void StopWorker()
    {
        if (worker is not { } p) return;
        retiringWorker = true;
        try
        {
            if (!p.HasExited) {
                p.StandardInput.Close();
                if (!p.WaitForExit(3000)) return; // Exited will finish cleanup before the next worker starts.
            }
        }
        catch (InvalidOperationException) { }
        worker = null;
        ResetStudio();
        videoCrop = null;
        inspection?.Worker("END", default);
        wirelessWorker = false;
        retiringWorker = false;
        p.Dispose();
        UpdateToggle();
        stats.Text = "Stopped.";
    }

    private void Elevate()
    {
        try
        {
            using var launched = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--elevated")
                { UseShellExecute = true, Verb = "runas" });
            if (launched != null) { exitRequested = true; Close(); }
        }
        catch (Win32Exception e) { Append(e.Message); }
    }

    private void Append(string message)
    {
        if (log.TextLength > 24000) log.Clear();
        log.AppendText($"[{DateTime.Now:T}] {message}{Environment.NewLine}");
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TabletUSB"));
            string path = Path.Combine(folder.FullName, "connection.log");
            if (new FileInfo(path) is { Exists: true, Length: > 131072 }) File.Move(path, path + ".previous", true);
            File.AppendAllText(path, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private void Post(Action action)
    {
        if (closing || !IsHandleCreated) return;
        try { BeginInvoke((Action)(() => { if (!closing) action(); })); }
        catch (InvalidOperationException) when (closing || !IsHandleCreated) { }
    }
}
