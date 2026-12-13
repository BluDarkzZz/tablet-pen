using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace TabletPen;

internal sealed class VideoServer(string monitorName, MirrorState? mirror = null, int initialHeight = 0)
{
    private const int Port = 39872;
    private static readonly byte[] Hello = "TVID\0\x01\0\0"u8.ToArray();
    private static readonly byte[] HelloV2 = "TVID\0\x02\0\0"u8.ToArray();
    private static readonly byte[] HelloV3 = "TVID\0\x03\0\0"u8.ToArray();
    private static readonly byte[] HelloV4 = "TVID\0\x04\0\0"u8.ToArray();
    private volatile Stream? studio;
    private volatile bool paused;

    public void StudioCommand(string json)
    {
        var target = studio;
        if (target == null || json.Length > 4096) return;
        try { Send(target,new byte[13],7,0,System.Text.Encoding.UTF8.GetBytes(json)); }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
    }

    public void Pause(bool value)
    {
        paused = value;
        StudioCommand(value ? """{"op":"pause","value":true}""" : """{"op":"pause","value":false}""");
    }
    private readonly MirrorState state = mirror ?? new();
    private MonitorCapture.Encoder? lastEncoder;

    public Task Run(DrawingChannel channel, CancellationToken stop) =>
        channel.Run(Port, (client, stream) => Serve(client, stream, stop), stop);

    private async Task Serve(TcpClient client, Stream stream, CancellationToken stop)
    {
        client.NoDelay = true;
        client.SendBufferSize = 64 * 1024;
        client.SendTimeout = stream is System.Net.Security.SslStream ? 1500 : 1000;
        var hello = new byte[8];
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
        deadline.CancelAfter(3000);
        await stream.ReadExactlyAsync(hello, deadline.Token);
        bool controls = hello.SequenceEqual(HelloV4);
        bool codecs = controls || hello.SequenceEqual(HelloV3);
        bool negotiated = codecs || hello.SequenceEqual(HelloV2);
        if (!negotiated && !hello.SequenceEqual(Hello)) throw new InvalidDataException("Unknown video protocol.");
        stream.Write(hello);
        // Three short round trips let Android map host epoch milliseconds to its monotonic clock.
        var probe = new byte[1];
        for (int i = 0; i < 3; i++)
        {
            await stream.ReadExactlyAsync(probe, deadline.Token);
            if (probe[0] != 'T') throw new InvalidDataException("Expected clock probe.");
            BinaryPrimitives.WriteInt64BigEndian(hello, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            stream.Write(hello);
        }
        var capture = MonitorCapture.Find(monitorName) with { LegacyHeight = initialHeight == 720 ? 720 : 1080 };
        if (negotiated) { await ServeNegotiated(stream, capture, stop, codecs,controls); return; }
        var dimensions = new byte[16];
        int[] sizes = [capture.Desktop.Width, capture.Desktop.Height, capture.VideoSize.Width, capture.VideoSize.Height];
        for (int i = 0; i < sizes.Length; i++) BinaryPrimitives.WriteInt32BigEndian(dimensions.AsSpan(i * 4), sizes[i]);
        stream.Write(dimensions);
        using var session = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var control = WatchClient(stream, session);
        try
        {
            foreach (var encoder in capture.Encoders(lastEncoder))
            {
                session.Token.ThrowIfCancellationRequested();
                var fit = initialHeight == 720 ? new MirrorGeometry(new(Point.Empty,capture.Desktop),capture.VideoSize,60,0) : null;
                try { await Encode(capture, encoder, stream, session.Token, fit); }
                catch (Exception e) when (!session.IsCancellationRequested && e is not SocketException &&
                    e.InnerException is not SocketException)
                {
                    if (e is Win32Exception { NativeErrorCode: 2 }) throw new IOException("FFmpeg is missing. Run Setup-VideoTools.ps1.", e);
                    Console.WriteLine($"Video {encoder}: {e.Message}");
                    if (lastEncoder == encoder) lastEncoder = null;
                    continue;
                }
                break;
            }
        }
        finally
        {
            await session.CancelAsync();
            await control;
        }
    }

    internal async Task ServeNegotiated(Stream stream, MonitorCapture capture, CancellationToken stop, bool codecs = false, bool controls = false)
    {
        stream.Write(MirrorGeometry.Pack(capture.Desktop.Width, capture.Desktop.Height, capture.RefreshHz, initialHeight));
        var verified = new Dictionary<MirrorGeometry, MonitorCapture.Encoder>();
        var payload = new byte[(codecs ? 30 : 26) * 4];
        var command = new byte[1];
        CancellationTokenSource? encoding = null;
        Task active = Task.CompletedTask;
        async Task StopEncoder() {
            if (encoding == null) return;
            await encoding.CancelAsync();
            try { await active; } finally { encoding.Dispose(); encoding = null; state.Current = null; }
        }
        try {
            if (controls) { studio = stream; Pause(paused); }
            while (true) {
                await stream.ReadExactlyAsync(command, stop);
                if (controls && command[0] == 'S') {
                    byte[] length = new byte[4];
                    await stream.ReadExactlyAsync(length,stop);
                    int n = BinaryPrimitives.ReadInt32BigEndian(length);
                    if (n is < 2 or > 4096) throw new InvalidDataException("Invalid settings record.");
                    byte[] bytes = new byte[n];
                    await stream.ReadExactlyAsync(bytes,stop);
                    using var json = System.Text.Json.JsonDocument.Parse(bytes);
                    if (json.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) throw new InvalidDataException("Invalid settings.");
                    Console.WriteLine("STUDIO "+System.Text.Json.JsonSerializer.Serialize(json.RootElement));
                    continue;
                }
                if (command[0] is not ((byte)'R' or (byte)'P')) throw new InvalidDataException("Unknown mirror request.");
                await stream.ReadExactlyAsync(payload, stop);
                var a = new int[payload.Length/4];
                for (int i = 0; i < a.Length; i++) a[i] = BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(i*4));
                bool probe = command[0] == 'P';
                try {
                    var config = MirrorGeometry.Read(a, capture.Desktop, capture.RefreshHz);
                    var key = config;
                    if (!verified.TryGetValue(key, out var encoder)) {
                        encoder = await Probe(capture, config, stop);
                        if (verified.Count >= 128) verified.Clear();
                        verified[key] = encoder;
                    }
                    if (probe) { Send(stream, new byte[13], 4, a[0], [1]); continue; }
                    await StopEncoder();
                    encoding = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    var token = encoding.Token;
                    active = Task.Run(async () => {
                        try {
                            await Encode(capture, encoder, stream, token, config, () => {
                                var v = state.Publish(config.Crop);
                                Console.WriteLine($"VIEWPORT {v.Crop.X} {v.Crop.Y} {v.Crop.Width} {v.Crop.Height}");
                                Send(stream, new byte[13], 3, a[0], MirrorGeometry.Pack(v.Id,
                                    capture.Desktop.Width, capture.Desktop.Height, v.Crop.X, v.Crop.Y, v.Crop.Width, v.Crop.Height,
                                    config.StreamSize.Width, config.StreamSize.Height, config.Fps, config.Bitrate, config.Mode, config.Codec));
                                Console.WriteLine($"Mirror view {v.Id}: source {capture.Desktop.Width}x{capture.Desktop.Height}, crop {v.Crop}, stream {config.StreamSize.Width}x{config.StreamSize.Height} at {config.Fps} FPS.");
                            });
                        } catch (Exception) when (token.IsCancellationRequested) { }
                        catch (Exception e) {
                            state.Current = null;
                            Send(stream, new byte[13], 5, a[0], System.Text.Encoding.UTF8.GetBytes(e.Message));
                        }
                    });
                } catch (Exception e) when (e is InvalidDataException or InvalidOperationException) {
                    Send(stream, new byte[13], probe ? (byte)6 : (byte)5, a[0], System.Text.Encoding.UTF8.GetBytes(e.Message));
                }
            }
        } finally { studio = null; if (controls) Console.WriteLine("STUDIO OFF"); await StopEncoder(); state.Current = null; }
    }

    private static async Task<MonitorCapture.Encoder> Probe(MonitorCapture capture, MirrorGeometry config, CancellationToken stop)
    {
        foreach (var encoder in capture.Encoders(null, config.Codec)) {
            stop.ThrowIfCancellationRequested();
            // gfxcapture already resizes on the GPU. Use an explicit RGB-to-limited-709
            // conversion for v3, independent of the driver's implicit BGRA conversion.
            if (config.TimedFrames && encoder.GpuScale) continue;
            var info = capture.Command(encoder, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-1000, config, true);
            using var ff = Process.Start(info) ?? throw new InvalidOperationException("Cannot start the video encoder.");
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(4000);
            using var kill = limit.Token.Register(() => { try { if (!ff.HasExited) ff.Kill(true); } catch (InvalidOperationException) { } });
            using var encoded = new MemoryStream();
            var drain = ff.StandardOutput.BaseStream.CopyToAsync(encoded);
            var error = ff.StandardError.ReadToEndAsync();
            await Task.WhenAll(ff.WaitForExitAsync(), drain, error);
            if (ff.ExitCode == 0 && !limit.IsCancellationRequested) {
                encoded.Position = 0;
                var reader = new VideoFlvReader(encoded,config.Codec);
                try {
                    await reader.Begin(stop);
                    if ((await reader.Next(stop)).Type == 0 && (await reader.Next(stop)).Type == 1) return encoder;
                } catch (IOException) { } catch (InvalidDataException) { }
            }
        }
        string name = config.Codec == MirrorGeometry.Hevc ? "hardware HEVC" : "H.264";
        throw new InvalidOperationException($"The PC could not encode {name} at this size and rate. Choose Auto or a smaller preset.");
    }

    private static async Task WatchClient(Stream stream, CancellationTokenSource session)
    {
        var command = new byte[1];
        try
        {
            int n = await stream.ReadAsync(command, session.Token);
            if (n == 1 && command[0] == 'K') Console.WriteLine("Tablet requested a fresh video keyframe.");
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
        finally { await session.CancelAsync(); }
    }

    private async Task Encode(MonitorCapture capture, MonitorCapture.Encoder encoder, Stream stream, CancellationToken session,
        MirrorGeometry? configGeometry = null, Action? publish = null)
    {
        long epoch = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 1000;
        using var ff = new Process { StartInfo = capture.Command(encoder, epoch, configGeometry) };
        string firstError = "";
        ff.ErrorDataReceived += (_, e) => { if (e.Data is { Length: > 0 } line) Interlocked.CompareExchange(ref firstError, line, ""); };
        ff.Start();
        ff.BeginErrorReadLine();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(session);
        void Kill() { try { if (!ff.HasExited) ff.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } }
        using var abort = timeout.Token.Register(Kill);
        timeout.CancelAfter(6000);
        bool needKey = true, announced = false;
        byte[]? config = null;
        var header = new byte[13];
        try
        {
            int codec = configGeometry?.Codec ?? MirrorGeometry.Avc;
            bool timed = configGeometry?.TimedFrames == true;
            var timing = timed ? new byte[12] : null;
            int sequence = 0;
            var reader = new VideoFlvReader(ff.StandardOutput.BaseStream, codec);
            await reader.Begin(timeout.Token);
            while (true)
            {
                var p = await reader.Next(timeout.Token);
                if (p.Type == 0) { config = p.Data; needKey = true; continue; }
                long captureMs = epoch + p.Timestamp;
                sequence++;
                long age = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - captureMs;
                if (age is < -10 or > 150) { needKey = true; continue; }
                if (needKey)
                {
                    if (p.Type != 1 || config == null) continue;
                    if (!announced) publish?.Invoke();
                    Send(stream, header, 0, 0, config);
                    needKey = false;
                    if (!announced)
                    {
                        lastEncoder = encoder;
                        var size = configGeometry?.StreamSize ?? capture.VideoSize;
                        Console.WriteLine($"Mirroring {monitorName} using {encoder}, {size.Width} × {size.Height}, target {configGeometry?.Fps ?? 60} FPS.");
                        announced = true;
                    }
                }
                byte[]? sets = timed && p.Type == 1 && config != null
                    ? (codec == MirrorGeometry.Hevc ? config : config[4..]) : null;
                if (timing != null) {
                    BinaryPrimitives.WriteInt64BigEndian(timing, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                    BinaryPrimitives.WriteInt32BigEndian(timing.AsSpan(8), sequence);
                }
                Send(stream, header, p.Type, captureMs, p.Data, timing, sets);
                timeout.CancelAfter(4000);
            }
        }
        catch (Exception e) when (!session.IsCancellationRequested && (e is EndOfStreamException or OperationCanceledException))
        {
            Kill();
            ff.WaitForExit();
            string error = Volatile.Read(ref firstError);
            throw new IOException(error.Length != 0 ? error : "Capture produced no fresh video frames.", e);
        }
        finally { Kill(); ff.WaitForExit(); }
    }

    private static void Send(Stream stream, byte[] header, byte type, long timestamp, byte[] data, byte[]? timing = null, byte[]? sets = null)
    {
        header[0] = type;
        BinaryPrimitives.WriteInt64BigEndian(header.AsSpan(1), timestamp);
        int size = data.Length + (timing?.Length ?? 0) + (sets?.Length ?? 0);
        if (size > VideoFlvReader.MaxPayload) throw new InvalidDataException("Video record exceeds 4 MiB.");
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(9), size);
        // Probe replies may interleave with video, but a record must be indivisible.
        lock (stream) {
            // A separate TLS write per header, timestamp and keyframe prefix can
            // produce several tiny TCP packets per frame on a low-latency socket.
            if (stream is System.Net.Security.SslStream && timing != null) {
                int length = header.Length + size;
                byte[] buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(length);
                try {
                    header.CopyTo(buffer, 0);
                    timing.CopyTo(buffer, header.Length);
                    sets?.CopyTo(buffer, header.Length + timing.Length);
                    data.CopyTo(buffer, length - data.Length);
                    stream.Write(buffer, 0, length);
                } finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer); }
                return;
            }
            stream.Write(header);
            if (timing != null) stream.Write(timing);
            if (sets != null) stream.Write(sets);
            stream.Write(data);
        }
    }
}
