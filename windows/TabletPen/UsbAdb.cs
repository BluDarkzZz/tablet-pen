using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TabletPen;

internal sealed record AdbDevice(string Serial, string State, string Transport);

internal sealed class UsbAdb(string executable)
{
    internal const string Package = "dev.tabletusb.pen";
    private static readonly string[] Ports = ["tcp:39871", "tcp:39872"];
    private static readonly char[] WhiteSpace = [' ', '\t'];

    public static string Find(string selected)
    {
        if (selected.Length != 0 && File.Exists(selected)) return selected;
        string sdk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk");
        var roots = new[] { Environment.GetEnvironmentVariable("ANDROID_HOME"), Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"), sdk };
        var paths = roots.OfType<string>().Where(Path.IsPathFullyQualified).Select(r => Path.Combine(r, "platform-tools", "adb.exe"))
            .Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
                .Select(p => p.Trim('"')).Where(Path.IsPathFullyQualified).Select(p => Path.Combine(p, "adb.exe")));
        return SupportPackage.Usb.Installed(SupportPackage.Root) ?? paths.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("USB support is missing. Open Set up USB support in the companion.");
    }

    public static List<AdbDevice> Devices(string output)
    {
        var result = new List<AdbDevice>();
        foreach (string line in output.Split('\n', StringSplitOptions.TrimEntries))
        {
            var fields = line.Split(WhiteSpace, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2 || line.StartsWith("List of devices") || fields[0] == "*") continue;
            var id = fields.FirstOrDefault(f => f.StartsWith("transport_id:", StringComparison.Ordinal))?[13..];
            result.Add(new(fields[0], fields[1], long.TryParse(id, out long n) && n > 0 ? id! : ""));
        }
        return result;
    }

    public static bool HasTunnel(string list, string port) => list.Split('\n', StringSplitOptions.TrimEntries)
        .Select(s => s.Split(WhiteSpace, StringSplitOptions.RemoveEmptyEntries))
        .Any(fields => fields.Length == 3 && fields[1] == port && fields[2] == port);

    public Task<string> List(CancellationToken ct) => Run(ct, 12, "devices", "-l");
    public Task<string> StopEmptyServer(CancellationToken ct) => Run(ct, 6, "kill-server");

    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_List_SizeW(out uint chars, string filter, uint flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint chars, uint flags);

    public static bool PhysicallyPresent(string serial)
    {
        // CM returns a MULTI_SZ of present device instance IDs. Match the whole USB
        // serial component, never a model name or the serial of a different tablet.
        const uint presentUsb = 0x101; // CM_GETIDLIST_FILTER_ENUMERATOR | CM_GETIDLIST_FILTER_PRESENT
        if (CM_Get_Device_ID_List_SizeW(out var size, "USB", presentUsb) != 0 || size is 0 or > 1048576) return false;
        var ids = new char[size];
        if (CM_Get_Device_ID_ListW("USB", ids, size, presentUsb) != 0) return false;
        return new string(ids).Split('\0', StringSplitOptions.RemoveEmptyEntries).Any(id =>
            id.StartsWith(@"USB\VID_", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(id[(id.LastIndexOf('\\') + 1)..], serial, StringComparison.OrdinalIgnoreCase));
    }
    public Task<string> UsbSerial(CancellationToken ct) => Run(ct, 12, "-d", "get-serialno");
    public Task<string> PairWifi(string id, string publicCert, CancellationToken ct) =>
        Run(ct, 15, "-t", id, "shell", "content", "call", "--uri", "content://dev.tabletusb.pen.usbpair",
            "--method", "pair", "--arg", publicCert);
    public Task<string> WifiAddress(string id, CancellationToken ct) =>
        Run(ct, 4, "-t", id, "shell", "content", "call", "--uri", "content://dev.tabletusb.pen.usbpair", "--method", "address");
    public Task<string> Tunnels(string id, CancellationToken ct) => Run(ct, 5, "-t", id, "reverse", "--list");
    public async Task<bool> AppRunning(string id, CancellationToken ct)
    {
        string pids = await Run(ct, 5, "-t", id, "shell", "pidof dev.tabletusb.pen || true");
        return pids.Split(' ').Any(p => int.TryParse(p, out int pid) && pid > 0);
    }
    public static bool Complete(string list) => Ports.All(p => HasTunnel(list, p));

    public async Task RepairTunnels(string id, string list, CancellationToken ct)
    {
        foreach (string port in Ports)
            if (!HasTunnel(list, port)) await Run(ct, 8, "-t", id, "reverse", port, port);
    }

    public async Task RemoveTunnels(AdbDevice device, CancellationToken ct)
    {
        // ADB can recycle transport IDs after restarting. Verify identity again before removal.
        if (await Run(ct, 3, "-t", device.Transport, "get-serialno") != device.Serial) return;
        string list = await Tunnels(device.Transport, ct);
        foreach (string port in Ports)
            if (HasTunnel(list, port)) await Run(ct, 3, "-t", device.Transport, "reverse", "--remove", port);
    }

    public async Task EnsureApp(string id, Action<string> status, CancellationToken ct)
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "android");
        using var metadata = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder, "output-metadata.json"), ct));
        var root = metadata.RootElement;
        if (root.GetProperty("applicationId").GetString() != Package) throw new InvalidDataException("Invalid companion APK metadata.");
        var element = root.GetProperty("elements")[0];
        string? file = element.GetProperty("outputFile").GetString();
        if (file is not ("app-release.apk" or "app-debug.apk"))
            throw new InvalidDataException("Unexpected companion APK filename in metadata.");
        string apk = Path.Combine(folder, file);
        if (!File.Exists(apk)) throw new IOException("The companion APK is missing. Restore the android folder beside TabletPen.exe.");
        int version = element.GetProperty("versionCode").GetInt32();
        string installed = await Run(ct, 12, "-t", id, "shell", "dumpsys", "package", Package);
        var match = Regex.Match(installed, @"(?m)^\s*versionCode=(\d+)\b", RegexOptions.CultureInvariant);
        if (match.Success && long.Parse(match.Groups[1].Value) >= version) return;
        status("Installing the tablet app. Check the tablet for an installation prompt.");
        string result = await Run(ct, 90, "-t", id, "install", "-r", apk);
        if (!result.Contains("Success", StringComparison.OrdinalIgnoreCase)) throw new IOException("APK install failed. " + result);
    }

    public async Task Launch(string id, CancellationToken ct)
    {
        string result = await Run(ct, 18, "-t", id, "shell", "am", "start", "-W", "--ez", "preferUsb", "true", "-n", $"{Package}/.PenActivity");
        if (result.Contains("Error:", StringComparison.OrdinalIgnoreCase) || result.Contains("Exception", StringComparison.Ordinal)
            || result.Contains("Status: timeout", StringComparison.OrdinalIgnoreCase))
            throw new IOException(result);
    }

    private async Task<string> Run(CancellationToken ct, int seconds, params string[] args)
    {
        ct.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var name in new[] { "ADB_SERVER_SOCKET", "ANDROID_ADB_SERVER_ADDRESS", "ANDROID_ADB_SERVER_PORT", "ANDROID_SERIAL" })
            start.Environment.Remove(name);
        foreach (string arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new Win32Exception("Could not start ADB.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(seconds));
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(limit.Token);
            var stderr = process.StandardError.ReadToEndAsync(limit.Token);
            await Task.WhenAll(stdout, stderr, process.WaitForExitAsync(limit.Token)).WaitAsync(limit.Token);
            if (process.ExitCode != 0)
            {
                string message = ((await stderr) + " " + (await stdout)).Trim();
                if (message.Contains("INSTALL_FAILED_UPDATE_INCOMPATIBLE"))
                    throw new IOException("Android rejected the APK signing key. Use a build signed with the original key. The installed app was preserved.");
                throw new IOException(message.Length == 0 ? $"ADB exited with code {process.ExitCode}." : message);
            }
            return (await stdout).Trim();
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { }
            ct.ThrowIfCancellationRequested();
            throw new IOException($"ADB timed out after {seconds} seconds. Check the USB cable and unlock the tablet. Retrying.");
        }
    }
}
