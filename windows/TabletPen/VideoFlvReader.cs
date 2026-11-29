using System.Buffers.Binary;

namespace TabletPen;

// FLV preserves one compressed access unit per tag, including its timestamp. There is
// no wait for the next frame to discover where the current frame ends.
internal sealed class VideoFlvReader(Stream input, int codec)
{
    private readonly byte[] header = new byte[11], previousSize = new byte[4];
    internal const int MaxPayload = 4 * 1024 * 1024;
    private int lengthBytes;
    internal sealed record Packet(byte Type, uint Timestamp, byte[] Data);
    private static int U24(ReadOnlySpan<byte> s) => s[0] << 16 | s[1] << 8 | s[2];

    public async Task Begin(CancellationToken ct)
    {
        await input.ReadExactlyAsync(header.AsMemory(0, 9), ct);
        if (!header.AsSpan(0, 3).SequenceEqual("FLV"u8) || header[3] != 1 || BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(5)) != 9)
            throw new InvalidDataException("Unexpected FFmpeg video container.");
        await input.ReadExactlyAsync(previousSize, ct);
    }

    public async Task<Packet> Next(CancellationToken ct)
    {
        while (true)
        {
            await input.ReadExactlyAsync(header, ct);
            int size = U24(header.AsSpan(1));
            if (size > MaxPayload) throw new InvalidDataException("FFmpeg tag exceeds frame limit.");
            var bytes = new byte[size];
            await input.ReadExactlyAsync(bytes, ct);
            await input.ReadExactlyAsync(previousSize, ct);
            if (BinaryPrimitives.ReadInt32BigEndian(previousSize) != size + 11) throw new InvalidDataException("Invalid FLV tag length.");
            if (header[0] != 9) continue;
            uint stamp = (uint)U24(header.AsSpan(4)) | (uint)header[7] << 24;
            if (codec == MirrorGeometry.Hevc) {
                if (size < 5 || (bytes[0] & 128) == 0 || !bytes.AsSpan(1,4).SequenceEqual("hvc1"u8))
                    throw new InvalidDataException("Expected an enhanced FLV HEVC tag.");
                int kind = bytes[0] & 15;
                if (kind == 0) return new(0, 0, ReadHevcConfig(bytes.AsSpan(5)));
                if (kind is 2 or 4) continue; // SequenceEnd or color metadata
                if (lengthBytes == 0 || (kind != 3 && (kind != 1 || size < 8 || U24(bytes.AsSpan(5)) != 0)))
                    throw new InvalidDataException("Unexpected HEVC framing or reordered frame.");
                return new((byte)((bytes[0] & 0x70) == 0x10 ? 1 : 2), stamp,
                    AnnexB(bytes.AsSpan(kind == 3 ? 5 : 8), lengthBytes));
            }
            if (size < 5 || (bytes[0] & 15) != 7) throw new InvalidDataException("Expected H.264 video.");
            if (bytes[1] == 0) return new(0, 0, ReadConfig(bytes.AsSpan(5)));
            if (bytes[1] == 2) continue;
            if (bytes[1] != 1 || lengthBytes == 0 || U24(bytes.AsSpan(2)) != 0) throw new InvalidDataException("Unexpected AVC framing or reordered frame.");
            return new((byte)((bytes[0] >> 4) == 1 ? 1 : 2), stamp, AnnexB(bytes.AsSpan(5), lengthBytes));
        }
    }

    private byte[] ReadConfig(ReadOnlySpan<byte> avcc)
    {
        if (avcc.Length < 7 || avcc[0] != 1) throw new InvalidDataException("Invalid AVC configuration.");
        lengthBytes = (avcc[4] & 3) + 1;
        int count = avcc[5] & 31;
        avcc = avcc[6..];
        using var csd = new MemoryStream();
        csd.Write(new byte[4]);
        WriteParameterSets(csd, ref avcc, count);
        int spsLength = (int)csd.Length - 4;
        if (avcc.IsEmpty) throw new InvalidDataException("Missing PPS count.");
        count = avcc[0];
        avcc = avcc[1..];
        WriteParameterSets(csd, ref avcc, count);
        var data = csd.ToArray();
        BinaryPrimitives.WriteInt32BigEndian(data, spsLength);
        return data;
    }

    private byte[] ReadHevcConfig(ReadOnlySpan<byte> hvcc)
    {
        if (hvcc.Length < 23 || hvcc[0] != 1) throw new InvalidDataException("Invalid HEVC configuration.");
        lengthBytes = (hvcc[21] & 3) + 1;
        int arrays = hvcc[22];
        var src = hvcc[23..];
        using var csd = new MemoryStream();
        int sets = 0;
        for (int i = 0; i < arrays; i++) {
            if (src.Length < 3) throw new InvalidDataException("Truncated HEVC parameter array.");
            int type = src[0] & 63, count = BinaryPrimitives.ReadUInt16BigEndian(src[1..]);
            src = src[3..];
            bool parameter = type is >= 32 and <= 34;
            for (int n = 0; n < count; n++) {
                if (src.Length < 4 || ((src[2] >> 1) & 63) != type) throw new InvalidDataException("Invalid HEVC NAL type.");
                WriteNal(parameter ? csd : Stream.Null, ref src, 2);
            }
            if (parameter && count > 0) sets |= 1 << (type-32);
        }
        if (sets != 7 || !src.IsEmpty) throw new InvalidDataException("Missing HEVC VPS/SPS/PPS.");
        return csd.ToArray();
    }

    private static void WriteParameterSets(Stream dest, ref ReadOnlySpan<byte> bytes, int count)
    {
        if (count == 0) throw new InvalidDataException("Missing H.264 parameter set.");
        for (int i = 0; i < count; i++) WriteNal(dest, ref bytes, 2);
    }

    private static byte[] AnnexB(ReadOnlySpan<byte> bytes, int prefix)
    {
        using var dest = new MemoryStream(bytes.Length);
        if (bytes.IsEmpty) throw new InvalidDataException("Empty AVC frame.");
        while (!bytes.IsEmpty) WriteNal(dest, ref bytes, prefix);
        return dest.ToArray();
    }

    private static void WriteNal(Stream dest, ref ReadOnlySpan<byte> bytes, int prefix)
    {
        if (bytes.Length < prefix) throw new InvalidDataException("Truncated NAL length.");
        uint n = 0;
        for (int i = 0; i < prefix; i++) n = (n << 8) | bytes[i];
        bytes = bytes[prefix..];
        if (n == 0 || n > bytes.Length || dest.Length + n + 4 > MaxPayload)
            throw new InvalidDataException("Invalid video NAL size.");
        dest.Write([0, 0, 0, 1]);
        dest.Write(bytes[..(int)n]);
        bytes = bytes[(int)n..];
    }
}
