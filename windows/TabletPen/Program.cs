using System.Runtime.InteropServices;
using System.Security.Principal;

namespace TabletPen;

internal static class Program
{
    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string name);
    [DllImport("user32")]
    private static extern bool PostMessage(nint window, int message, nuint wParam, nint lParam);
    internal static readonly int ShowMessage = RegisterWindowMessage("TabletUSB.Pen.Show.1");
    internal static readonly int InspectMessage = RegisterWindowMessage("TabletUSB.Pen.Inspect.1");
    internal static readonly int AlignmentMessage = RegisterWindowMessage("TabletUSB.Pen.Alignment.1");
    internal static readonly int MirrorDefaultMessage = RegisterWindowMessage("TabletUSB.Pen.MirrorDefault.1");
    internal static readonly int ExitMessage = RegisterWindowMessage("TabletUSB.Pen.Exit.1");
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
#pragma warning disable WFO5001
        Application.SetColorMode(SystemColorMode.System);
#pragma warning restore WFO5001
        if (args is [("--input-worker" or "--wifi-worker"), var workerMonitor])
        {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            try { return PenServer.Run(workerMonitor, args[0] == "--wifi-worker"); }
            catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
        }
        if (args is ["--pair-wifi"])
        {
            using var settings = new UsbSettings();
            try { WifiPair.Enroll(settings, CancellationToken.None).GetAwaiter().GetResult(); return 0; }
            catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
        }
        if (args is ["--exit"]) { PostMessage(0xffff, ExitMessage, 0, 0); return 0; }
        if (args is ["--close-alignment-test"]) { PostMessage(0xffff, AlignmentMessage, 1, 0); return 0; }
        if (args is ["--initial-mirror", "720p" or "auto"]) {
            using var settings = new UsbSettings();
            settings.InitialMirrorHeight = args[1] == "720p" ? 720 : 0;
            PostMessage(0xffff, MirrorDefaultMessage, 0, 0);
            return 0;
        }
        using var identity = WindowsIdentity.GetCurrent();
        using var single = new Mutex(false, @"Local\TabletUSB.Pen." + identity.User?.Value);
        bool owner;
        try { owner = single.WaitOne(args is ["--elevated"] ? 12000 : 0); }
        catch (AbandonedMutexException) { owner = true; }
        if (!owner)
        {
            if (args is not ["--tray"]) PostMessage(0xffff, args is ["--inspect-pen"] ? InspectMessage :
                args is ["--alignment-test"] ? AlignmentMessage : ShowMessage, 0, 0);
            return 0;
        }
        try
        {
            string? monitor = null, enroll = null;
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] == "--monitor") monitor = args[++i];
                else if (args[i] == "--setup-usb") enroll = args[++i];
            }
            bool inspect = args is ["--inspect-pen"];
            using var window = new MainWindow(monitor, enroll, inspect || args.Contains("--tray"));
            if (inspect) window.Shown += (_, _) => window.BeginInvoke((Action)window.OpenInspector);
            if (args is ["--alignment-test"]) window.Shown += (_, _) => window.BeginInvoke((Action)window.OpenAlignment);
            Application.Run(window);
            return 0;
        }
        finally { single.ReleaseMutex(); }
    }
}
