using System.Buffers.Binary;

namespace TabletPen;

internal sealed record MirrorGeometry(Rectangle Crop, Size StreamSize, int Fps, int Mode)
{
    internal const int Avc = 0x41564331, Hevc = 0x48564331;
    public int Codec { get; init; } = Avc;
    public int Quality { get; init; } = 1;
    public bool TimedFrames { get; init; }
    public int Bitrate {
        get {
            int bitsPerThousandPixels = (Codec, Quality) switch {
                (Hevc, 0) => 55, (Hevc, 1) => 95, (Hevc, 2) => 150,
                (_, 0) => 75, (_, 2) => 210, _ => TimedFrames ? 140 : 100
            };
            return (int)Math.Clamp((long)StreamSize.Width * StreamSize.Height * Fps * bitsPerThousandPixels / 1000, 2_000_000, 160_000_000);
        }
    }

    // The 26 big-endian fields are documented in PROTOCOL.md. Never use peer dimensions as desktop bounds.
    internal static MirrorGeometry Read(int[] a, Size desktop, int monitorHz)
    {
        bool Dimension(int n) => n is >= 2 and <= 65536;
        if (a.Length is not (26 or 30) || a[0] <= 0 || !Dimension(a[1]) || !Dimension(a[2]) ||
            !Dimension(a[10]) || !Dimension(a[11]) || a[12] is < 0 or > 2 ||
            a[19] is not (30 or 60 or 90 or 120) || a[19] > monitorHz + 1 ||
            a[19] * 1000L > (a.Length == 30 ? a[29] : a[4]) + 1000L)
            throw new InvalidDataException("Display size, view or refresh rate is unavailable.");
        int w = a[17], h = a[18];
        if (w is < 2 or > 8192 || h is < 2 or > 8192 || a[20] is < 1 or > 512 || a[21] is < 1 or > 512 ||
            w % 2 != 0 || h % 2 != 0 || w % a[20] != 0 || h % a[21] != 0 || w > a[22] || h > a[23])
            throw new InvalidDataException("Unsupported stream size or decoder alignment.");
        var crop = new Rectangle(0, 0, desktop.Width, desktop.Height);
        if (a[12] == 1) {
            double factor = Math.Min((double)desktop.Width/a[10], (double)desktop.Height/a[11]);
            int cw = Math.Clamp((int)Math.Round(a[10]*factor, MidpointRounding.AwayFromZero), 2, desktop.Width);
            int ch = Math.Clamp((int)Math.Round(a[11]*factor, MidpointRounding.AwayFromZero), 2, desktop.Height);
            crop = new((desktop.Width-cw)/2, (desktop.Height-ch)/2, cw, ch);
        } else if (a[12] == 2) {
            if (a[13] < 0 || a[14] < 0 || !Dimension(a[15]) || !Dimension(a[16]) ||
                (long)a[13]+a[15] > desktop.Width || (long)a[14]+a[16] > desktop.Height)
                throw new InvalidDataException("Region must fit inside the selected monitor.");
            crop = new(a[13], a[14], a[15], a[16]);
        }
        var config = new MirrorGeometry(crop, new(w,h), a[19], a[12]);
        if (a.Length == 26) return config;
        if (a[26] is not (Avc or Hevc) || a[27] is < 0 or > 2 || a[28] < a[19] ||
            a[24] is not (0 or 1) || a[25] is not (0 or 1) || (a[26] == Hevc && a[24] == 0))
            throw new InvalidDataException("Unsupported codec, quality or decoder capability.");
        return config with { Codec = a[26], Quality = a[27], TimedFrames = true };
    }

    internal static byte[] Pack(params int[] values)
    {
        var data = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(i*4), values[i]);
        return data;
    }
}

internal sealed record VideoViewport(int Id, Rectangle Crop)
{
    public Mapping At(Mapping mapping) => new(new Rectangle(mapping.Monitor.Left + Crop.X,
        mapping.Monitor.Top + Crop.Y, Crop.Width, Crop.Height), mapping.VirtualOrigin);
}

internal sealed class MirrorState
{
    private int sequence = Random.Shared.Next(1, 65535);
    public volatile VideoViewport? Current;
    public VideoViewport Publish(Rectangle crop)
    {
        sequence = sequence % 65535 + 1;
        return Current = new(sequence, crop);
    }
}
