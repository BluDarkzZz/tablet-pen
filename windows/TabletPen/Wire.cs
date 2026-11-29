using System.Buffers.Binary;

namespace TabletPen;

internal enum Kind : byte { Heartbeat, Hover, Down, Move, Up, Leave, Cancel }

[Flags]
internal enum Fields : byte { Eraser = 1, Barrel = 2, Barrel2 = 4, Pressure = 8, Tilt = 16 }

internal readonly record struct SourceAxes(float Raw, float Min, float Max, int Buttons, byte Tool,
    bool Historical, byte Low, byte Mid, byte High, byte Axes, float RawTilt, float RawOrientation);

internal readonly record struct Sample(Kind Kind, Fields Fields, long TimeMs, float X, float Y,
    float Pressure, float Tilt, float Orientation)
{
    public const int Size = 32;
    public const int ExtendedSize = 64;
    public SourceAxes? Source { get; init; }
    public ushort ViewId { get; init; }
    public const int Port = 39871;
    public static ReadOnlySpan<byte> Hello => "TPEN\0\x01\0\x20"u8;
    public static ReadOnlySpan<byte> HelloV2 => "TPEN\0\x02\0\x20"u8;
    public static ReadOnlySpan<byte> HelloV3 => "TPEN\0\x03\0\x40"u8;
    public static ReadOnlySpan<byte> HelloV4 => "TPEN\0\x04\0\x40"u8;

    public static int Version(ReadOnlySpan<byte> hello) =>
        hello.SequenceEqual(HelloV4) ? 4 : hello.SequenceEqual(HelloV3) ? 3 : hello.SequenceEqual(HelloV2) ? 2 : hello.SequenceEqual(Hello) ? 1 :
        throw new InvalidDataException("Unrecognized pen protocol or version.");

    public static Sample Parse(ReadOnlySpan<byte> b)
    {
        if (b.Length is not (Size or ExtendedSize) || b[0] > (byte)Kind.Cancel || (b[1] & ~31) != 0 || b[2] != 0 || b[3] != 0)
            throw new InvalidDataException("Invalid pen record header.");
        var s = new Sample((Kind)b[0], (Fields)b[1], BinaryPrimitives.ReadInt64BigEndian(b[4..]),
            Float(b[12..]), Float(b[16..]), Float(b[20..]), Float(b[24..]), Float(b[28..]));
        if (!In(s.X, 0, 1) || !In(s.Y, 0, 1) || !In(s.Pressure, 0, 1) ||
            !In(s.Tilt, 0, MathF.PI / 2) || !In(s.Orientation, -MathF.PI, MathF.PI) || s.TimeMs < 0)
            throw new InvalidDataException("Invalid pen coordinates or axes.");
        if (b.Length == Size) return s;
        if (b[49] > 1 || b[50] > b[51] || b[51] > b[52] || b[52] > 100 ||
            b[53] > 3)
            throw new InvalidDataException("Invalid Android sample metadata.");
        return s with { ViewId = BinaryPrimitives.ReadUInt16BigEndian(b[54..]), Source = new SourceAxes(Float(b[32..]), Float(b[36..]), Float(b[40..]),
            BinaryPrimitives.ReadInt32BigEndian(b[44..]), b[48], b[49] != 0, b[50], b[51], b[52],
            b[53], Float(b[56..]), Float(b[60..])) };
    }

    private static float Float(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadSingleBigEndian(bytes);
    private static bool In(float x, float min, float max) => x >= min && x <= max;
}

internal readonly record struct Mapping(Rectangle Monitor, Point VirtualOrigin)
{
    public Point Desktop(Sample s) => new(
        Monitor.Left + (int)Math.Round((double)s.X * (Monitor.Width - 1)),
        Monitor.Top + (int)Math.Round((double)s.Y * (Monitor.Height - 1)));

    // Win32 wants an offset from the virtual desktop's top-left, which can be negative in screen coordinates.
    public Point Injection(Sample s)
    {
        var p = Desktop(s);
        return new(p.X - VirtualOrigin.X, p.Y - VirtualOrigin.Y);
    }
}
