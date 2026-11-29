using Microsoft.Win32;

namespace TabletPen;

internal sealed partial class MainWindow
{
    private readonly UsbSettings settings = new();
    private readonly System.Windows.Forms.Timer usbTimer = new() { Interval = 1500 };
    private readonly NotifyIcon tray = new() { Icon = SystemIcons.Application, Text = "Tablet Pen · USB" };
    private readonly Label usbStatus = new() { AutoSize = true, MaximumSize = new(780, 0), Margin = new(3, 8, 3, 8) };
    private readonly CheckBox atLogin = new() { Text = "Start at Windows sign-in", AutoSize = true };

    private CancellationTokenSource? cycle;
    private Task poll = Task.CompletedTask;
    private UsbAdb? adb;
    private AdbDevice? attached;
    private (UsbAdb Tool, AdbDevice Device)? cleanup;
    private bool ready, filling, exitRequested, shutdownComplete, pairRequested;
    private string? expectedSerial;
    private long retryAt, nextTunnelCheck;
    private long missingSince, nextPresenceCheck;
    private bool rescanned;

    private void AddUsbControls()
    {

        var pair = enrollButton;
        pair.Click += (_, _) => { ResetConnection(); expectedSerial = null; pairRequested = true; SchedulePoll(); };
        var browse = adbButton;
        var wireless = wifiButton;
        wireless.Click += async (_, _) =>
        {
            wireless.Enabled = false;
            try
            {
                if (!ready || wirelessWorker) throw new IOException("Wait for the enrolled USB tablet to connect.");
                await WifiPair.Enroll(settings, CancellationToken.None);
                ShowStatus("Wi-Fi paired. Unplug USB to draw wirelessly.");
            }
            catch (Exception ex) { if (!closing) ShowStatus(ex.Message); }
            finally { if (!closing) wireless.Enabled = true; }
        };
        browse.Click += (_, _) =>
        {
            using var picker = new OpenFileDialog { Filter = "Android Debug Bridge (adb.exe)|adb.exe", CheckFileExists = true };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            ResetConnection();
            settings.Adb = picker.FileName;
            SchedulePoll();
        };
        atLogin.Checked = settings.StartAtLogin || settings.Serial.Length == 0;
        atLogin.CheckedChanged += (_, _) =>
        {
            if (settings.Serial.Length != 0) settings.StartAtLogin = atLogin.Checked;
        };
        var menu=new ContextMenuStrip();
        menu.Items.Add("Connect",null,(_,_)=>ConnectStudio());
        var pauseItem=menu.Items.Add("Pause pen",null,(_,_)=>TogglePen());
        menu.Items.Add("Settings",null,(_,_)=>ShowWindow());
        menu.Items.Add("Pen Inspector",null,(_,_)=>OpenInspector());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit",null,(_,_)=>{exitRequested=true; Close();});
        menu.Opening+=(_,_)=>pauseItem.Text=penPaused?"Resume pen":"Pause pen";
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => ShowWindow();
        tray.Visible = true;
        usbTimer.Tick += (_, _) => SchedulePoll();
        FormClosed += (_, _) =>
        {
            tray.Visible = false; tray.Dispose(); menu.Dispose(); usbTimer.Dispose(); settings.Dispose();
            cycle?.Dispose();
        };
        UpdateToggle();
    }

    private void ShowWindow() { Show(); WindowState = FormWindowState.Normal; Activate(); }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Program.ShowMessage && !closing) ShowWindow();
        if (m.Msg == Program.InspectMessage && !closing) BeginInvoke((Action)OpenInspector);
        if (m.Msg == Program.AlignmentMessage && !closing) {
            if (m.WParam == 1) BeginInvoke((Action)(() => pattern?.Close()));
            else BeginInvoke((Action)OpenAlignment);
        }
        if (m.Msg == Program.MirrorDefaultMessage && !closing)
            BeginInvoke((Action)(() => { ResetConnection(); SchedulePoll(); }));
        if (m.Msg == Program.ExitMessage && !closing) { exitRequested = true; BeginInvoke((Action)Close); }
        base.WndProc(ref m);
    }

    private void UpdateToggle()
    {
        toggle.Text = settings.Serial.Length == 0 ? worker == null ? "Start listening" : "Stop listening"
            : settings.Paused ? "Resume connection" : settings.Wifi.Length > 0 ? "Pause connection" : "Pause USB";

    }

    private void ToggleConnection()
    {
        if (settings.Serial.Length == 0) { if (worker == null) StartWorker(); else StopWorker(); return; }
        settings.Paused = !settings.Paused;
        pairRequested = false;
        ResetConnection();
        UpdateToggle();
        SchedulePoll();
    }

    private void ShowStatus(string message)
    {
        if (closing || usbStatus.Text == message) return;
        usbStatus.Text = message;
        UpdateStudioStatus();
        Append(message);
        tray.Text = "Tablet Pen · " + message[..Math.Min(message.Length, 48)];
    }

    private void ForgetDevice(bool removeMappings)
    {
        if (removeMappings && adb != null && attached != null) cleanup = (adb, attached);
        attached = null;
        ready = false;
        StopWorker();
    }

    private void ResetConnection()
    {
        cycle?.Cancel();
        ForgetDevice(true);
        retryAt = nextTunnelCheck = 0;
        missingSince = nextPresenceCheck = 0;
        rescanned = false;
    }

    private void AwaitWirelessTablet()
    {
        if (worker != null || settings.Wifi.Length == 0 || settings.Paused || displays.SelectedItem is not Display) return;
        ShowStatus("Waiting for paired tablet on Wi-Fi. Open Tablet Pen on the same network.");
        StartWorker(true);
    }

    private async Task Cleanup(CancellationToken ct)
    {
        if (cleanup is not {} pending) return;
        try { await pending.Tool.RemoveTunnels(pending.Device, ct); }
        catch (Exception) when (!ct.IsCancellationRequested) { /* Cable or ADB may already be gone. */ }
        ct.ThrowIfCancellationRequested();
        cleanup = null;
    }

    private void SchedulePoll()
    {
        if (closing || retiringWorker || !poll.IsCompleted || Environment.TickCount64 < retryAt) return;
        cycle?.Dispose();
        cycle = new CancellationTokenSource();
        poll = Poll(cycle.Token);
    }

    private async Task Poll(CancellationToken ct)
    {
        try
        {
            await Cleanup(ct);
            if (!pairRequested && settings.Serial.Length == 0)
            {
                ShowStatus("Enable USB debugging, connect and unlock the tablet, approve this PC, then click Use connected USB tablet.");
                return;
            }
            if (!pairRequested && settings.Paused) { ShowStatus("Drawing connection paused."); return; }
            string exe = UsbAdb.Find(settings.Adb);
            var tool = new UsbAdb(exe);
            var devices = UsbAdb.Devices(await tool.List(ct));
            ct.ThrowIfCancellationRequested();
            if (pairRequested)
            {
                string serial;
                try { serial = await tool.UsbSerial(ct); }
                catch (IOException e)
                {
                    string help = devices.Any(d => d.State == "unauthorized") ? "Unlock the tablet and approve the USB debugging prompt."
                        : "Connect one USB tablet for first-time selection. Enable USB debugging and use a data cable.";
                    ShowStatus(help + " " + e.Message); return;
                }
                ct.ThrowIfCancellationRequested();
                if (expectedSerial != null && serial != expectedSerial)
                { ShowStatus("Waiting for the selected USB tablet."); return; }
                var candidate = devices.FirstOrDefault(d => d.Serial == serial && d.State == "device" && d.Transport.Length > 0);
                if (candidate == null) { ShowStatus("Waiting for USB authorization. Unlock the tablet and approve this PC."); return; }
                if (settings.Serial != candidate.Serial) settings.Wifi = "";
                settings.Serial = candidate.Serial;
                settings.Adb = exe;
                settings.Paused = false;
                settings.StartAtLogin = atLogin.Checked;
                if (displays.SelectedItem is Display chosen) settings.Monitor = chosen.Name;
                pairRequested = false;
                UpdateToggle();
            }
            var target = devices.FirstOrDefault(d => d.Serial == settings.Serial);
            if (target == null || target.State != "device" || target.Transport.Length == 0)
            {
                if (attached != null || (worker != null && !wirelessWorker)) ForgetDevice(false);
                AwaitWirelessTablet();
                if (target == null && devices.Count == 0)
                {
                    long now = Environment.TickCount64;
                    if (missingSince == 0) missingSince = now;
                    if (now - missingSince >= 8000 && now >= nextPresenceCheck)
                    {
                        nextPresenceCheck = now + 4000;
                        if (!UsbAdb.PhysicallyPresent(settings.Serial)) rescanned = false;
                        else if (!rescanned && UsbAdb.Devices(await tool.List(ct)).Count == 0)
                        {
                            ct.ThrowIfCancellationRequested();
                            rescanned = true;
                            ShowStatus("Windows sees the tablet but ADB lists no devices. Rescanning USB.");
                            // Only once per outage. The next discovery poll starts the local server.
                            await tool.StopEmptyServer(ct);
                            return;
                        }
                    }
                }
                if (!wirelessWorker) ShowStatus(target?.State == "unauthorized" ? "Unlock the remembered tablet and approve USB debugging for this PC."
                    : $"Waiting for USB tablet {settings.Serial}. Connect a data cable and enable USB debugging.");
                return;
            }
            missingSince = nextPresenceCheck = 0;
            rescanned = false;
            if (displays.SelectedItem is not Display)
            { ForgetDevice(true); ShowStatus("The saved monitor is unavailable. Reconnect it or select another monitor."); return; }
            if (target != attached)
            {
                ForgetDevice(false);
                if (retiringWorker) return;
                attached = target;
                adb = tool;
            }
            if (ready && worker != null && Environment.TickCount64 < nextTunnelCheck) return;
            string list = await tool.Tunnels(target.Transport, ct);
            ct.ThrowIfCancellationRequested();
            if (!ready || worker == null || !UsbAdb.Complete(list) || !await tool.AppRunning(target.Transport, ct))
            {
                ShowStatus("Preparing the tablet and USB tunnels.");
                await tool.EnsureApp(target.Transport, ShowStatus, ct);
                await tool.RepairTunnels(target.Transport, list, ct);
                ct.ThrowIfCancellationRequested();
                if (worker == null) StartWorker();
                if (worker == null) throw new IOException("Could not start the Windows listener.");
                await tool.Launch(target.Transport, ct);
                ct.ThrowIfCancellationRequested();
                ready = true;
                ShowStatus($"USB connected · {target.Serial}. Unlock the tablet if its screen is locked.");
            }
            nextTunnelCheck = Environment.TickCount64 + 6000;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (ct.IsCancellationRequested) return;
            ready = false;
            if (!wirelessWorker) {
                ForgetDevice(false);
                ShowStatus(e.Message);
                AwaitWirelessTablet();
            }
            retryAt = Environment.TickCount64 + 4000;
        }
    }

    private async void HandleClosing(object? sender, FormClosingEventArgs e)
    {
        if (shutdownComplete) return;
        if (!exitRequested && e.CloseReason == CloseReason.UserClosing)
        { e.Cancel = true; Hide(); return; }
        // Once Windows is ending the session, release the pen synchronously. The USB
        // transports are reclaimed by ADB as the interactive session goes away.
        bool endingSession = e.CloseReason is CloseReason.WindowsShutDown or CloseReason.TaskManagerClosing;
        e.Cancel = !endingSession;
        if (closing) return;
        closing = true;
        usbTimer.Stop();
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        ResetConnection();
        if (endingSession) return;
        await Task.Yield();
        try
        {
            await poll;
            using var limit = new CancellationTokenSource(2500);
            await Cleanup(limit.Token);
        }
        catch (OperationCanceledException) { }
        finally { shutdownComplete = true; Close(); }
    }
}
