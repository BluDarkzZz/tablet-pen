using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace TabletPen;

internal readonly record struct TouchFrame(byte Action, ushort View, PointF A, PointF B)
{
    internal const byte Kind = 9;
    internal static TouchFrame Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length != Sample.ExtendedSize || data[0] != Kind || data[1] > 3 || data[20..].ContainsAnyExcept((byte)0))
            throw new InvalidDataException("Invalid canvas touch record.");
        static PointF PointAt(ReadOnlySpan<byte> pair) {
            float x = BinaryPrimitives.ReadSingleBigEndian(pair), y = BinaryPrimitives.ReadSingleBigEndian(pair[4..]);
            if (!(x is >= 0 and <= 1 && y is >= 0 and <= 1)) throw new InvalidDataException("Invalid touch coordinates.");
            return new(x, y);
        }
        return new(data[1], BinaryPrimitives.ReadUInt16BigEndian(data[2..]), PointAt(data[4..]), PointAt(data[12..]));
    }
}

internal sealed class CanvasTouch : IDisposable
{
    private nint device;
    private bool active;
    private readonly PointerTypeInfo[] contacts = new PointerTypeInfo[2];
    [DllImport("user32", SetLastError = true)] private static extern nint CreateSyntheticPointerDevice(uint type, uint count, uint feedback);
    [DllImport("user32", SetLastError = true)] private static extern bool InjectSyntheticPointerInput(nint device, [In] PointerTypeInfo[] contacts, uint count);
    [DllImport("user32")] private static extern void DestroySyntheticPointerDevice(nint device);

    internal void Accept(TouchFrame frame, Mapping mapping)
    {
        if (frame.Action >= 2) { End(frame.Action == 3); return; }
        bool start = frame.Action == 0;
        if (start) End(true);
        else if (!active) return;
        for (int i = 0; i < contacts.Length; i++) {
            var p = i == 0 ? frame.A : frame.B;
            var s = default(Sample) with { X = p.X, Y = p.Y };
            if (start && !KritaKeyboard.OverForeground(mapping.Desktop(s))) return;
            contacts[i] = new() { Type = 2, TouchPointer = new() { Type = 2, Id = (uint)i + 1, Pixel = mapping.Injection(s) } };
        }
        if (device == 0) device = CreateSyntheticPointerDevice(2, 2, 3);
        if (device == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        Inject((start ? PointerFlags.Down : PointerFlags.Update) | PointerFlags.InRange | PointerFlags.InContact);
        active = true;
    }

    internal void End(bool cancel) {
        if (!active) return;
        active = false;
        try { Inject(PointerFlags.Up | (cancel ? (PointerFlags)0x8000 : 0)); }
        catch (Win32Exception) when (cancel) {
            // The desktop can already have cancelled both contacts during a display change.
            Dispose();
        }
    }

    private void Inject(PointerFlags flags) {
        for (int i = 0; i < contacts.Length; i++) contacts[i].TouchPointer.Flags = flags;
        for (int attempt = 0; ; attempt++) {
            if (InjectSyntheticPointerInput(device, contacts, 2)) return;
            int error = Marshal.GetLastWin32Error();
            if (error != 21 || attempt == 2) throw new Win32Exception(error);
            Thread.Sleep(1);
        }
    }

    public void Dispose() {
        if (device != 0) DestroySyntheticPointerDevice(device);
        device = 0; active = false;
    }
}
