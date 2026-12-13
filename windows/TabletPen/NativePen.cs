using System.ComponentModel;
using System.Runtime.InteropServices;

namespace TabletPen;

[Flags]
internal enum PointerFlags : uint
{
    InRange = 2, InContact = 4, FirstButton = 0x10, SecondButton = 0x20,
    Down = 0x10000, Update = 0x20000, Up = 0x40000
}

[StructLayout(LayoutKind.Sequential)]
internal struct PointerInfo
{
    public uint Type, Id, FrameId;
    public PointerFlags Flags;
    public nint Device, Window;
    public Point Pixel, Himetric, PixelRaw, HimetricRaw;
    public uint Time, HistoryCount;
    public int InputData;
    public uint KeyStates;
    public ulong PerformanceCount;
    public uint ButtonChangeType;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PenInfo
{
    public PointerInfo Pointer;
    public uint Flags, Mask, Pressure, Rotation;
    public int TiltX, TiltY;
}

// x64 winuser.h: the union is 144 bytes (its largest member is POINTER_TOUCH_INFO).
// The outer enum occupies four bytes followed by four bytes of alignment padding.
[StructLayout(LayoutKind.Explicit, Size = 152)]
internal struct PointerTypeInfo
{
    [FieldOffset(0)] public uint Type;
    [FieldOffset(8)] public PenInfo Pen;
    [FieldOffset(8)] public PointerInfo TouchPointer;
}

internal sealed class NativePen : IDisposable
{
    private const uint Pen = 3;
    private nint handle;
    public Action<PenInfo, bool, int>? ObserveAttempt { get; set; }

    [DllImport("user32", SetLastError = true)]
    private static extern nint CreateSyntheticPointerDevice(uint type, uint count, uint feedback);
    [DllImport("user32", SetLastError = true)]
    private static extern bool InjectSyntheticPointerInput(nint device, in PointerTypeInfo input, uint count);
    [DllImport("user32")]
    private static extern void DestroySyntheticPointerDevice(nint device);

    public NativePen()
    {
        if (IntPtr.Size != 8 || Marshal.SizeOf<PointerInfo>() != 96 || Marshal.SizeOf<PenInfo>() != 120)
            throw new PlatformNotSupportedException("The pen helper requires the x64 Windows ABI.");
        Reset();
    }

    internal void Reset()
    {
        Dispose();
        handle = CreateSyntheticPointerDevice(Pen, 1, 3); // POINTER_FEEDBACK_NONE
        if (handle == 0) throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot create a Windows pen device.");
    }

    public void Inject(PenInfo pen)
    {
        pen.Pointer.Type = Pen;
        pen.Pointer.Id = 1;
        var input = new PointerTypeInfo { Type = Pen, Pen = pen };
        for (int attempt = 0; ; attempt++)
        {
            bool ok = InjectSyntheticPointerInput(handle, in input, 1);
            int error = ok ? 0 : Marshal.GetLastWin32Error();
            ObserveAttempt?.Invoke(pen, ok, error);
            if (ok) return;
            if (error != 21 || attempt == 2) throw new Win32Exception(error);
            Thread.Sleep(1); // ERROR_NOT_READY can occur for back-to-back samples.
        }
    }

    public void Dispose()
    {
        if (handle != 0) DestroySyntheticPointerDevice(handle);
        handle = 0;
    }
}
