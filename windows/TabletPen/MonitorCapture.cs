using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TabletPen;

internal sealed record MonitorCapture(int Adapter, int Output, uint Vendor, int Rotation, Size Desktop)
{
    public nint MonitorHandle { get; init; }
    internal string Ffmpeg { get; init; } = Path.Combine(AppContext.BaseDirectory, "ffmpeg-8.1.2-essentials_build", "bin", "ffmpeg.exe");
    public int RefreshHz { get; init; } = 60;
    public int LegacyHeight { get; init; } = 1080;
    [StructLayout(LayoutKind.Explicit, Size = 220)]
    private struct DisplayMode {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(184)] public int Frequency;
    }
    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string name, int index, ref DisplayMode mode);
    public Size VideoSize
    {
        get
        {
            double scale = Math.Min(1, Math.Min((LegacyHeight * 16.0 / 9) / Math.Max(Desktop.Width, Desktop.Height),
                (double)LegacyHeight / Math.Min(Desktop.Width, Desktop.Height)));
            int Even(int n) => Math.Max(2, (int)Math.Round(n * scale / 2) * 2);
            return new(Even(Desktop.Width), Even(Desktop.Height));
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OutputDesc
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public int Left, Top, Right, Bottom, Attached, Rotation;
        public nint Monitor;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct AdapterDesc
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name;
        public uint Vendor, Device, SubSys, Revision;
        public nuint VideoMemory, SystemMemory, SharedMemory;
        public long Luid;
    }

    [DllImport("dxgi")] private static extern int CreateDXGIFactory1(in Guid iid, out nint factory);
    private delegate int Enumerate(nint instance, uint index, out nint item);
    private delegate int GetOutputDesc(nint instance, out OutputDesc desc);
    private delegate int GetAdapterDesc(nint instance, out AdapterDesc desc);
    private static T Slot<T>(nint instance, int index) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), index * IntPtr.Size));

    public static MonitorCapture Find(string deviceName)
    {
        // Screen.AllScreens order and DXGI output order can differ. Join on the actual GDI device name.
        Guid iid = new("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
        Marshal.ThrowExceptionForHR(CreateDXGIFactory1(iid, out var factory));
        const int end = unchecked((int)0x887A0002);
        try
        {
            for (uint a = 0; ; a++)
            {
                int hr = Slot<Enumerate>(factory, 12)(factory, a, out var adapter); // EnumAdapters1
                if (hr == end) break;
                Marshal.ThrowExceptionForHR(hr);
                try
                {
                    Marshal.ThrowExceptionForHR(Slot<GetAdapterDesc>(adapter, 8)(adapter, out var gpu));
                    for (uint o = 0; ; o++)
                    {
                        hr = Slot<Enumerate>(adapter, 7)(adapter, o, out var output); // EnumOutputs
                        if (hr == end) break;
                        Marshal.ThrowExceptionForHR(hr);
                        try
                        {
                            Marshal.ThrowExceptionForHR(Slot<GetOutputDesc>(output, 7)(output, out var d));
                            if (d.Attached != 0 && string.Equals(d.Name, deviceName, StringComparison.OrdinalIgnoreCase))
                            {
                                var mode = new DisplayMode { Size = 220 };
                                int hz = EnumDisplaySettings(d.Name, -1, ref mode) && mode.Frequency > 1 ? mode.Frequency : 60;
                                return new((int)a, (int)o, gpu.Vendor, d.Rotation, new(d.Right - d.Left, d.Bottom - d.Top))
                                    { MonitorHandle = d.Monitor, RefreshHz = hz };
                            }
                        }
                        finally { Marshal.Release(output); }
                    }
                }
                finally { Marshal.Release(adapter); }
            }
        }
        finally { Marshal.Release(factory); }
        throw new IOException($"DXGI cannot find the attached monitor {deviceName}.");
    }

    internal readonly record struct Encoder(string Name, bool GpuScale)
    {
        public override string ToString() => Name + (GpuScale ? " (GPU scale)" : "");
    }

    public IEnumerable<Encoder> Encoders(Encoder? lastWorking, int codec = MirrorGeometry.Avc)
    {
        string family = codec == MirrorGeometry.Hevc ? "hevc_" : "h264_";
        string preferred = Vendor switch { 0x10de => "nvenc", 0x1002 => "amf", 0x8086 => "qsv", _ => "" };
        var names = new[] { preferred, "nvenc", "amf", "qsv" }.Where(s => s.Length > 0).Distinct().Select(s => family + s);
        if (codec == MirrorGeometry.Avc) names = names.Append("libx264");
        if (lastWorking is {} cached && names.Contains(cached.Name)) yield return cached;
        foreach (string name in names)
        {
            var gpu = new Encoder(name, true);
            if (Rotation <= 1 && !name.EndsWith("qsv") && name != "libx264" && gpu != lastWorking) yield return gpu;
            var systemMemory = new Encoder(name, false);
            if (systemMemory != lastWorking) yield return systemMemory;
        }
    }

    public ProcessStartInfo Command(Encoder path, long epochMs, MirrorGeometry? config = null, bool probe = false)
    {
        string encoder = path.Name;
        var info = new ProcessStartInfo(Ffmpeg) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        void Add(params string[] args) { foreach (var arg in args) info.ArgumentList.Add(arg); }
        var size = config?.StreamSize ?? VideoSize;
        int fps = config?.Fps ?? 60;
        string grab = $"ddagrab=output_idx={Output}:framerate=60:draw_mouse=1:output_fmt=8bit";
        // Timestamp the captured frame before color conversion, scaling and encoding.
        string graph = $"{grab},settb=1/1000,setpts='time(0)*1000-{epochMs}'";
        if (config != null) {
            var crop = config.Crop;
            // Windows Graphics Capture returns upright monitor coordinates. Its D3D shader crops and resizes
            // before hwdownload, including on rotated outputs and on encoders that require system memory.
            grab = $"gfxcapture=hmonitor={(nuint)MonitorHandle}:max_framerate={fps}:capture_cursor=1:width={size.Width}:height={size.Height}" +
                $":crop_left={crop.Left}:crop_top={crop.Top}:crop_right={Desktop.Width-crop.Right}:crop_bottom={Desktop.Height-crop.Bottom}:resize_mode=scale:scale_mode=bicubic";
            graph = $"{grab},settb=1/1000,setpts='time(0)*1000-{epochMs}'";
            if (!path.GpuScale) graph += $",hwdownload,format=bgra,scale=iw:ih:out_color_matrix=bt709:out_range=tv,format={(encoder == "libx264" ? "yuv420p" : "nv12")}";
            else if (config.TimedFrames) graph += ",scale_d3d11=format=nv12";
        } else if (path.GpuScale)
            graph += $",scale_d3d11=width={size.Width}:height={size.Height}:format=nv12";
        else
        {
            // Duplication supplies the unrotated DXGI surface. Rotate the image back into desktop coordinates.
            string rotate = Rotation switch { 2 => ",transpose=clock", 3 => ",hflip,vflip", 4 => ",transpose=cclock", _ => "" };
            graph += $",hwdownload,format=bgra{rotate},scale={size.Width}:{size.Height}:flags=fast_bilinear,format={(encoder == "libx264" ? "yuv420p" : "nv12")}";
        }
        Add("-nostdin", "-hide_banner", "-loglevel", "error", "-copyts", "-init_hw_device", $"d3d11va=cap:{Adapter}",
            "-filter_hw_device", "cap", "-filter_complex", graph + ",setsar=1[out]", "-map", "[out]", "-an",
            "-c:v", encoder, "-b:v", (config?.Bitrate ?? 12000000).ToString(), "-maxrate", (config?.Bitrate ?? 16000000).ToString(),
            "-bufsize", (config?.Bitrate/10 ?? 1000000).ToString(), "-g", (fps/2).ToString(), "-bf", "0",
            "-force_key_frames", $"expr:gte(n,n_forced*{fps/2})");
        if (config?.TimedFrames == true)
            Add("-colorspace","bt709","-color_primaries","bt709","-color_trc","bt709","-color_range","tv");
        switch (encoder)
        {
            case "hevc_nvenc": case "h264_nvenc": Add("-preset", "p1", "-tune", "ull", "-rc", "cbr", "-rc-lookahead", "0", "-zerolatency", "1", "-delay", "0", "-forced-idr", "1"); break;
            case "hevc_amf": case "h264_amf": Add("-usage", "ultralowlatency", "-quality", "speed", "-rc", "cbr", "-async_depth", "1", "-preanalysis", "0", "-forced_idr", "1"); break;
            case "hevc_qsv": Add("-preset", "veryfast", "-async_depth", "1", "-forced_idr", "1", "-extbrc", "0"); break;
            case "h264_qsv": Add("-preset", "veryfast", "-look_ahead", "0", "-async_depth", "1", "-forced_idr", "1"); break;
            default: Add("-preset", "ultrafast", "-tune", "zerolatency", "-x264-params", "scenecut=0"); break;
        }
        if (probe) Add("-frames:v", "1");
        Add("-enc_time_base", "1:1000", "-fps_mode", "passthrough", "-avoid_negative_ts", "disabled",
            "-flush_packets", "1", "-flvflags", "no_duration_filesize", "-f", "flv", "pipe:1");
        return info;
    }
}
