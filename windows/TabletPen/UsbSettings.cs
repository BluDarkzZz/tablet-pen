using Microsoft.Win32;

namespace TabletPen;

internal sealed class UsbSettings : IDisposable
{
    private readonly RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\TabletUSB\TabletPen");
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "TabletUSB Pen Display";
    private string Read(string name) => key.GetValue(name) as string ?? "";
    public string Serial { get => Read("UsbSerial"); set => key.SetValue("UsbSerial", value); }
    public string Monitor { get => Read("Monitor"); set => key.SetValue("Monitor", value); }
    public string Adb { get => Read("Adb"); set => key.SetValue("Adb", value); }
    public string Wifi { get => Read("WifiPairV1"); set => key.SetValue("WifiPairV1", value); }
    public bool WifiOnly { get => Read("WifiOnly") == "1"; set => key.SetValue("WifiOnly", value ? "1" : "0"); }
    public int InitialMirrorHeight { get => Read("InitialMirror") == "720p" ? 720 : 0;
        set => key.SetValue("InitialMirror", value == 720 ? "720p" : "auto"); }
    public bool Paused { get => Read("Paused") == "1"; set => key.SetValue("Paused", value ? "1" : "0"); }
    public bool StartAtLogin
    {
        get { using var run = Registry.CurrentUser.OpenSubKey(RunKey); return run?.GetValue(RunName) is string; }
        set
        {
            using var run = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) run.SetValue(RunName, $"\"{Application.ExecutablePath}\" --tray");
            else run.DeleteValue(RunName, false);
        }
    }
    public void Dispose() => key.Dispose();
}
