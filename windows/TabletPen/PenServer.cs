using System.Diagnostics;
using System.ComponentModel;
using System.Net;
using System.Net.Sockets;

namespace TabletPen;

internal static class PenServer
{
    public static int Run(string monitorName, bool wifi = false)
    {
        var screen = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == monitorName)
            ?? throw new IOException("Selected monitor is no longer connected.");
        var mapping = new Mapping(screen.Bounds, SystemInformation.VirtualScreen.Location);
        using var stop = new CancellationTokenSource();
        int inspect = 0;
        int pause = 0;
        using var settings = new UsbSettings();
        var mirror = new MirrorState();
        var videoServer = new VideoServer(monitorName,mirror,settings.InitialMirrorHeight);
        // Only the GUI holds the write end. Closing it or losing the GUI process wakes this reader.
        _ = Task.Run(() =>
        {
            try {
                while (Console.In.ReadLine() is string command) {
                    if (command.StartsWith("INSPECT ")) Interlocked.Exchange(ref inspect, command == "INSPECT ON" ? 1 : 0);
                    else if (command.StartsWith("STUDIO ")) videoServer.StudioCommand(command[7..]);
                    else if (command is "PAUSE ON" or "PAUSE OFF") {
                        bool enabled = command == "PAUSE ON";
                        int epoch = Volatile.Read(ref pause);
                        if (((epoch & 1) != 0) != enabled) Interlocked.Increment(ref pause);
                        videoServer.Pause(enabled);
                    }
                }
            }
            finally { stop.Cancel(); }
        });
        var pair = wifi ? WifiPair.Load(settings) : null;
        using var identity = pair?.OpenKey();
        var channel = new DrawingChannel(pair, identity);
        // Keep synchronous pen reads and video encoding on separate threads.
        var video = Task.Run(() => videoServer.Run(channel, stop.Token));
        try
        {
            channel.Run(Sample.Port, (client, stream) => {
                try { Serve(client, stream, mapping, () => Volatile.Read(ref inspect) != 0, wifi, mirror, () => Volatile.Read(ref pause)); }
                finally { Console.WriteLine("PEN OFF"); }
                return Task.CompletedTask;
            }, stop.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally { stop.Cancel(); try { video.GetAwaiter().GetResult(); } catch (OperationCanceledException) { } }
        return 0;
    }

    internal static void Serve(TcpClient client, Stream stream, Mapping mapping, Func<bool> inspecting, bool wifi,
        MirrorState? mirror = null, Func<int>? pauseEpoch = null)
    {
        client.NoDelay = true;
        client.ReceiveTimeout = 2000;
        client.SendTimeout = 2000;
        var hello = new byte[Sample.Hello.Length];
        ReadRecord(stream, hello);
        var version = Sample.Version(hello);
        var frame = new byte[version >= 3 ? Sample.ExtendedSize : Sample.Size];
        var hex = new byte[Sample.ExtendedSize * 2];
        string? receivedHex = null;
        bool tracing = false;
        using var native = new NativePen();
        var session = new PenSession(mapping, native.Inject);
        VideoViewport? viewport = null;
        var activeMapping = mapping;
        var keys = KritaKeyboard.Create();
        using var touch = new CanvasTouch();
        bool extended = false, direct = false;
        string? focus = null;
        long lastFocusCheck = 0;
        void UpdateFocus(bool force)
        {
            if (!force && lastFocusCheck != 0 && Stopwatch.GetElapsedTime(lastFocusCheck).TotalMilliseconds < 100) return;
            lastFocusCheck = Stopwatch.GetTimestamp();
            var current = KritaKeyboard.ForegroundDrawingApp();
            if (focus == current) return;
            if (!string.IsNullOrEmpty(focus))
            {
                if (!touch.Direct) touch.End(true);
                keys.Release();
                stream.WriteByte(0);
            }
            if (current.Length != 0) stream.WriteByte(!extended ? (byte)1 :
                current.Equals("CLIPStudioPaint", StringComparison.OrdinalIgnoreCase) ? (byte)4 : (byte)5);
            else if (focus == null) stream.WriteByte(0);
            focus = current;
        }
        try
        {
            stream.Write(hello);
            if (version >= 2) UpdateFocus(true);
            Console.WriteLine("Tablet connected. Windows pen ready.");
            long count = 0, previousReport = 0;
            int previousPause = 0;
            double peakMs = 0;
            while (true)
            {
                ReadRecord(stream, frame);
                int pause = pauseEpoch?.Invoke() ?? 0;
                if (pause != previousPause) { touch.End(true); session.Release(); keys.Release(); previousPause = pause; }
                var next = mirror?.Current;
                bool changed = version == 4 && viewport != next;
                if (changed) {
                    touch.End(true); session.Release(); viewport = next;
                    activeMapping = viewport?.At(mapping) ?? mapping;
                    session = new PenSession(activeMapping, native.Inject);
                }
                bool requested = inspecting();
                if (requested && (changed || !tracing) && viewport != null) {
                    var r = activeMapping.Monitor;
                    Console.WriteLine($"TRACE VIEW {r.X} {r.Y} {r.Width} {r.Height}");
                }
                if (requested != tracing) {
                    tracing = requested;
                    if (version >= 3) stream.WriteByte(tracing ? (byte)2 : (byte)3);
                    if (tracing) Console.WriteLine($"TRACE LINK {(wifi ? "Wi-Fi TLS" : "USB")} TPEN v{version}");
                    native.ObserveAttempt = tracing ? TraceAttempt : null;
                }
                if (version >= 3 && frame[0] == 8) {
                    if (frame.AsSpan(1).ContainsAnyExcept((byte)0)) throw new InvalidDataException("Invalid hex trace header.");
                    ReadRecord(stream, hex);
                    if (tracing) {
                        string androidHex = System.Text.Encoding.ASCII.GetString(hex);
                        if (androidHex.Any(c => !char.IsAsciiHexDigit(c))) throw new InvalidDataException("Invalid Android hex trace.");
                        Console.WriteLine($"TRACE HEX {(androidHex == receivedHex ? "match" : "mismatch")} {androidHex}");
                    }
                    continue;
                }
                if (version >= 2)
                {
                    // A v4 heartbeat with this uptime marker is a no-op for older companions.
                    if (!extended && version == 4 && frame.AsSpan(0,8).IndexOfAnyExcept((byte)0)<0 &&
                        frame.AsSpan(8,4).SequenceEqual("TPK1"u8) && !frame.AsSpan(12).ContainsAnyExcept((byte)0)) {
                        extended = true; focus = null; UpdateFocus(true); continue;
                    }
                    if (extended && !direct && frame.AsSpan(0,8).IndexOfAnyExcept((byte)0)<0 &&
                        frame.AsSpan(8,4).SequenceEqual("TPT1"u8) && !frame.AsSpan(12).ContainsAnyExcept((byte)0)) {
                        direct = true; stream.WriteByte(6); continue;
                    }
                    bool shortcut = frame[0] == DrawingCommand.Kind;
                    bool gesture = extended && frame[0] is TouchFrame.Kind or TouchFrame.DirectKind;
                    // Direct touch can change the foreground itself. Do not query a
                    // process name synchronously on the first contact or every move.
                    if (frame[0] != TouchFrame.DirectKind) UpdateFocus(shortcut || (gesture && frame[1] == 0));
                    if (gesture) {
                        var fingers = TouchFrame.Parse(frame, direct);
                        // Touch and stylus use separate Windows pointer devices. Each
                        // ends on its own release, or together on session teardown.
                        if ((pause & 1) == 0 && (fingers.Direct || !string.IsNullOrEmpty(focus)) &&
                            viewport != null && fingers.View == viewport.Id) {
                            try { touch.Accept(fingers, activeMapping); }
                            catch (Win32Exception e) { touch.Dispose(); Console.WriteLine($"Touch reset ({e.NativeErrorCode}): {e.Message}"); }
                        }
                        continue;
                    }
                    if (shortcut)
                    {
                        if (frame.AsSpan(Sample.Size).ContainsAnyExcept((byte)0)) throw new InvalidDataException("Invalid shortcut padding.");
                        var command = DrawingCommand.Parse(frame.AsSpan(0, Sample.Size), extended);
                        if ((pause & 1) == 0 && !string.IsNullOrEmpty(focus)) keys.Accept(command, focus.Equals("CLIPStudioPaint",StringComparison.OrdinalIgnoreCase));
                        continue;
                    }
                }
                long arrival = Stopwatch.GetTimestamp();
                var s = Sample.Parse(frame);
                if (version == 3 && s.ViewId != 0) throw new InvalidDataException("Invalid v3 reserved bytes.");
                if (s.Kind == Kind.Heartbeat || (pause & 1) != 0) continue;
                if (version == 4 && s.Kind != Kind.Cancel && (viewport == null || s.ViewId != viewport.Id)) continue;
                if (tracing) {
                    receivedHex = Convert.ToHexString(frame);
                    Console.WriteLine("TRACE FRAME " + receivedHex);
                }
                long before = session.InjectionCount;
                try { session.Accept(s); }
                catch (Win32Exception e) when (e.NativeErrorCode is 87 or 21) {
                    // A rejected pointer sequence is local to Windows. Never replay a
                    // failed down or drop the authenticated link to recover the device.
                    native.Reset();
                    session = new PenSession(activeMapping, native.Inject);
                    keys.Release();
                    Console.WriteLine($"Windows pen reset after {s.Kind} ({e.NativeErrorCode}). Waiting for a fresh pen down.");
                    continue;
                }
                if (before == session.InjectionCount) continue;
                double elapsed = Stopwatch.GetElapsedTime(arrival).TotalMilliseconds;
                peakMs = Math.Max(peakMs, elapsed);
                count++;
                if (previousReport == 0 || Stopwatch.GetElapsedTime(previousReport).TotalMilliseconds >= 100 ||
                    s.Kind is Kind.Down or Kind.Up or Kind.Leave or Kind.Cancel)
                {
                    var p = session.LastInput;
                    var xy = activeMapping.Desktop(s);
                    Console.WriteLine(FormattableString.Invariant(
                        $"STAT {s.Kind}   ({xy.X}, {xy.Y})   samples {count}") +
                        FormattableString.Invariant($" | Tablet  p {s.Pressure:F3}  tilt {s.Tilt:F2} rad  dir {s.Orientation:F2} rad  {s.Fields}") +
                        FormattableString.Invariant($" | Windows  p {p.Pressure}/1024  tilt ({p.TiltX}, {p.TiltY})°  flags 0x{p.Flags:X}") +
                        FormattableString.Invariant($" | Read to injection  {elapsed:F2} ms   session max {peakMs:F2} ms"));
                    previousReport = arrival;
                }
            }
        }
        finally { touch.End(true); try { session.Release(); } finally { keys.Release(); if (tracing) Console.WriteLine("TRACE END"); } }
    }

    private static void TraceAttempt(PenInfo p, bool ok, int error) => Console.WriteLine(
        FormattableString.Invariant($"TRACE INJECT {(ok ? 1 : 0)} {error} {p.Pointer.Type} {p.Pointer.Id} {(uint)p.Pointer.Flags} {p.Flags} {p.Mask} {p.Pressure} {p.Rotation} {p.TiltX} {p.TiltY} {p.Pointer.Pixel.X} {p.Pointer.Pixel.Y}"));

    // A silent peer and a peer dripping partial records must both lose their pen lease.
    private static void ReadRecord(Stream stream, Span<byte> remaining)
    {
        long start = Stopwatch.GetTimestamp();
        while (!remaining.IsEmpty)
        {
            int n = stream.Read(remaining);
            if (n == 0) throw new EndOfStreamException("Tablet disconnected.");
            if (Stopwatch.GetElapsedTime(start).TotalSeconds >= 2)
                throw new IOException("Pen heartbeat timed out.");
            remaining = remaining[n..];
        }
    }
}
