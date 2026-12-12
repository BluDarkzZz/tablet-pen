using System.IO.Compression;
using System.Security.Cryptography;

namespace TabletPen;

internal sealed record SupportPackage(string Name, string Url, string Digest, int Bytes, string Folder, string Executable)
{
    internal const string Terms = "https://developer.android.com/tools/releases/platform-tools#downloads";
    internal static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TabletUSB", "tools");
    internal static readonly SupportPackage Usb = new("USB support",
        "https://dl.google.com/android/repository/platform-tools_r37.0.3-win.zip",
        "89D108360A3BF2924D3BEA837239EDACCC22FD6FF5BEFD3787C4348A9FE4F09D", 8188601,
        "platform-tools", "adb.exe");
    internal static readonly SupportPackage Video = new("FFmpeg",
        "https://github.com/GyanD/codexffmpeg/releases/download/8.1.2/ffmpeg-8.1.2-essentials_build.zip",
        "DB580001CAA24AC104C8CB856CD113A87B0A443F7BDF47D8C12B1D740584A2EC", 109728040,
        "ffmpeg-8.1.2-essentials_build", Path.Combine("bin","ffmpeg.exe"));

    private string Destination(string root) => Path.Combine(root, Folder + "-" + Digest[..12]);
    internal string? Installed(string root)
    {
        string folder = Destination(root);
        if (this == Usb && (!File.Exists(Path.Combine(folder,"AdbWinApi.dll")) ||
            !File.Exists(Path.Combine(folder,"AdbWinUsbApi.dll")))) return null;
        string program = Path.Combine(folder,Executable);
        return File.Exists(program) ? program : null;
    }

    internal static string VideoPath {
        get {
            string local = Path.Combine(AppContext.BaseDirectory, Video.Folder, Video.Executable);
            return File.Exists(local) ? local : Video.Installed(Root) ?? local;
        }
    }

    internal async Task<string> Install(string root, HttpClient client, CancellationToken token, IProgress<int>? progress=null)
    {
        if (Installed(root) is string existing) return existing;
        string staging = Directory.CreateDirectory(Path.Combine(root, $"setup-{Guid.NewGuid():N}")).FullName;
        try {
            using var response = await client.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            string archive = Path.Combine(staging,"download.zip");
            using (var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            await using (var file = File.Create(archive))
            await using (var body = await response.Content.ReadAsStreamAsync(token)) {
                byte[] buffer = new byte[131072];
                long downloaded = 0;
                int lastPercent = -1;
                while (true) {
                    int count = await body.ReadAsync(buffer, token);
                    if (count == 0) break;
                    downloaded += count;
                    if (downloaded > Bytes) throw new InvalidDataException($"{Name} download exceeds its expected size.");
                    digest.AppendData(buffer,0,count);
                    await file.WriteAsync(buffer.AsMemory(0,count), token);
                    int percent = (int)(downloaded*100/Bytes);
                    if (percent != lastPercent) progress?.Report(percent);
                    lastPercent = percent;
                }
                if (downloaded != Bytes || Convert.ToHexString(digest.GetHashAndReset()) != Digest)
                    throw new InvalidDataException($"{Name} download failed its integrity check.");
            }
            // Publish only the complete verified distribution. Never run a partial download.
            await Task.Run(() => ZipFile.ExtractToDirectory(archive,staging),token);
            token.ThrowIfCancellationRequested();
            string extracted = Path.Combine(staging,Folder);
            if (!File.Exists(Path.Combine(extracted,Executable))) throw new InvalidDataException($"Missing {Name} program.");
            string target = Destination(root);
            if (Directory.Exists(target) && Installed(root) == null)
                Directory.Move(target, Path.Combine(root, $"incomplete-{Guid.NewGuid():N}"));
            try { Directory.Move(extracted,target); }
            catch (IOException) when (Installed(root) != null) { /* Another setup completed first. */ }
            return Installed(root) ?? throw new IOException($"{Name} setup was interrupted.");
        } finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
    }
}
