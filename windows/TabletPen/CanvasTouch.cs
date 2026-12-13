using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace TabletPen;

internal readonly record struct TouchFrame(byte Action, ushort View, PointF A, PointF B, byte Mask = 3, bool Direct = false)
{
    internal const byte Kind = 9, DirectKind = 10;

    internal static TouchFrame Parse(ReadOnlySpan<byte> data, bool allowDirect = false)
    {
        if (data.Length != Sample.ExtendedSize || data[1] > 3 ||
            (data[0] != Kind && !(allowDirect && data[0] == DirectKind)))
            throw new InvalidDataException("Invalid canvas touch record.");
        bool direct = data[0] == DirectKind;
        byte mask = direct ? data[20] : (byte)3;
        if (data[(direct ? 21 : 20)..].ContainsAnyExcept((byte)0) ||
            direct && (data[1] switch { 0 => mask != 1, 1 => mask is < 1 or > 3, _ => mask != 0 }))
            throw new InvalidDataException("Invalid contact mask or padding.");
        static PointF PointAt(ReadOnlySpan<byte> pair) {
            float x = BinaryPrimitives.ReadSingleBigEndian(pair), y = BinaryPrimitives.ReadSingleBigEndian(pair[4..]);
            if (!(x is >= 0 and <= 1 && y is >= 0 and <= 1)) throw new InvalidDataException("Invalid touch coordinates.");
            return new(x, y);
        }
        return new(data[1], BinaryPrimitives.ReadUInt16BigEndian(data[2..]), PointAt(data[4..]), PointAt(data[12..]), mask, direct);
    }
}

internal sealed class CanvasTouch : IDisposable
{
    private nint device;
    private int active;
    internal bool Direct { get; private set; }
    private readonly PointerTypeInfo[] contacts = new PointerTypeInfo[2];
    private readonly Point[] last = new Point[2];
    [DllImport("user32", SetLastError = true)] private static extern nint CreateSyntheticPointerDevice(uint type, uint count, uint feedback);
    [DllImport("user32", SetLastError = true)] private static extern bool InjectSyntheticPointerInput(nint device, [In] PointerTypeInfo[] contacts, uint count);
    [DllImport("user32")] private static extern void DestroySyntheticPointerDevice(nint device);

    internal void Accept(TouchFrame frame, Mapping mapping)
    {
        if (frame.Action >= 2) { End(frame.Action == 3); return; }
        if (frame.Action == 0) {
            End(true);
            Direct = frame.Direct;
        } else if (active == 0 || frame.Direct != Direct || (active & frame.Mask) == 0) {
            End(true);
            return;
        }
        for (int i = 0; i < 2; i++) {
            if ((frame.Mask & (1 << i)) == 0) continue;
            var p = i == 0 ? frame.A : frame.B;
            var sample = default(Sample) with { X = p.X, Y = p.Y };
            if (!Direct && frame.Action == 0 && !KritaKeyboard.OverForeground(mapping.Desktop(sample))) return;
            last[i] = mapping.Injection(sample);
        }
        if (device == 0) device = CreateSyntheticPointerDevice(2, 2, 3);
        if (device == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        Inject(frame.Mask, false);
    }

    internal void End(bool cancel) {
        if (active == 0) return;
        try { Inject(0, cancel); }
        catch (Win32Exception) when (cancel) { Dispose(); }
    }

    private void Inject(int next, bool cancel) {
        uint count = 0;
        for (int i = 0; i < 2; i++) {
            int bit = 1 << i;
            if (((active | next) & bit) == 0) continue;
            // Lift at the most recently injected pixel. Submit the surviving finger
            // as an update in the same frame, keeping its original Windows ID.
            var flags = (next & bit) == 0 ? PointerFlags.Up | (cancel ? (PointerFlags)0x8000 : 0) :
                ((active & bit) == 0 ? PointerFlags.Down : PointerFlags.Update) | PointerFlags.InRange | PointerFlags.InContact;
            contacts[count++] = new() { Type = 2, TouchPointer = new() {
                Type = 2, Id = (uint)i+1, Pixel = last[i], Flags = flags
            }};
        }
        for (int attempt = 0; ; attempt++) {
            if (InjectSyntheticPointerInput(device, contacts, count)) { active = next; return; }
            int error = Marshal.GetLastWin32Error();
            if (error != 21 || attempt == 2) throw new Win32Exception(error);
            Thread.Sleep(1);
        }
    }

    public void Dispose() {
        if (device != 0) DestroySyntheticPointerDevice(device);
        device = 0; active = 0;
    }
}
