using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Runtime.InteropServices;
using TabletPen;

internal static class InspectorCheck
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    internal static void Protocol(Sample down, Mapping map)
    {
        // Same fixture as the Kotlin sender test. Its raw range is intentionally 0..4.
        var wire = Convert.FromHexString("0219000000000001000000023F0000003F8000003E8000003F490FDBBFC90FDB" +
            "3F800000000000004080000000000020040119324B0300003F490FDBBFC90FDB");
        var s = Sample.Parse(wire);
        Check(Sample.Version(Convert.FromHexString("5450454E00030040")) == 3 &&
            s.Source is {Raw:1, Min:0, Max:4, Buttons:32, Tool:4, Historical:true, Low:25, Mid:50, High:75} &&
            s.Source.Value.RawTilt == s.Tilt && s.Source.Value.RawOrientation == s.Orientation, "v3 Android fields");
        var data = new InspectorData { ScreenArea = map.Monitor };
        data.Worker("FRAME " + Convert.ToHexString(wire), map);
        void Move(long elapsed, float raw, float mapped) {
            wire[0] = 3;
            BinaryPrimitives.WriteInt64BigEndian(wire.AsSpan(4), down.TimeMs + elapsed);
            BinaryPrimitives.WriteSingleBigEndian(wire.AsSpan(20), mapped);
            BinaryPrimitives.WriteSingleBigEndian(wire.AsSpan(32), raw);
            data.Worker("FRAME " + Convert.ToHexString(wire), map);
        }
        Move(15, 3, 1); Move(29, 4.125f, 1);
        data.Worker("INJECT 0 21 3 1 4 0 1 1024 0 0 0 5 5", map);
        Check(data.Injected.Peak == null, "Failed injection counted as delivered");
        data.Worker("INJECT 1 0 3 1 4 0 1 1024 0 0 0 5 5", map);
        wire[0] = 4;
        data.Worker("FRAME " + Convert.ToHexString(wire), map);
        Check(data.Raw.Peak == 4.125 && data.Raw.FirstFullMs == 29 && data.Curve.FirstFullMs == 15 &&
            data.Injected.FirstFullMs == 29 && data.Received.Peak == null, "Independent saturation and retained peak");
        foreach (var (tilt, direction, x, y) in new (float,float,int,int)[]{
            (0, 2, 0, 0), (MathF.PI/4, MathF.PI/2, -45, 0), (MathF.PI/4, MathF.PI, 0, -45),
            (MathF.PI/2, -MathF.PI/2, 90, 0), (MathF.PI/4, MathF.PI/4, -35, 35) }) {
            PenInfo pen = default;
            new PenSession(map, p => pen = p).Accept(down with { Tilt = tilt, Orientation = direction });
            Check(pen.TiltX == x && pen.TiltY == y && (pen.Mask & 2) == 0, "Tilt projection / unsupported twist");
        }
        Console.WriteLine("Passed v3 sender fixture, independent pressure peaks, historical metadata and tilt projections.");
    }
    [DllImport("user32")] private static extern nint WindowFromPoint(Point at);
    private sealed class WorkerOutput(InspectorData data, Mapping map) : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;
        public override void WriteLine(string? line) {
            if (line?.StartsWith("TRACE ") == true) data.Worker(line[6..], map);
        }
    }
    internal static void Live()
    {
        Exception? failure = null;
        var ui = new Thread(() => {
            try { RunCanvas(); } catch (Exception ex) { failure = ex; }
        });
        ui.SetApartmentState(ApartmentState.STA); ui.Start(); ui.Join();
        if (failure != null) throw new InvalidOperationException("Live pen check failed.", failure);
    }
    private static void RunCanvas()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        var map = new Mapping(Screen.PrimaryScreen!.Bounds, SystemInformation.VirtualScreen.Location);
        var data = new InspectorData();
        using var form = new PenInspector(data, map) { TopMost = true };
        form.Show(); form.Activate(); Application.DoEvents();
        var canvas = form.Canvas;
        var center = canvas.PointToScreen(new Point(canvas.Width / 2, canvas.Height / 2));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient();
        client.Connect((IPEndPoint)listener.LocalEndpoint);
        client.NoDelay = true; client.ReceiveTimeout = 3000;
        using var peer = listener.AcceptTcpClient();
        listener.Stop();
        var original = Console.Out;
        Console.SetOut(new WorkerOutput(data, map));
        var worker = Task.Run(() => {
            try { PenServer.Serve(peer, peer.GetStream(), map, () => true, false); }
            catch (EndOfStreamException) { }
        });
        var stream = client.GetStream();
        var observed = new List<uint>();
        var wire = Convert.FromHexString("0218000000000001000000023F0000003F8000003E8000003F490FDB00000000" +
            "3E800000000000003F80000000000000020019324B0300003F490FDB00000000");
        var header = new byte[Sample.ExtendedSize]; header[0] = 8;
        void Send(Kind kind, Point at, int pressure) {
            Check(WindowFromPoint(at) == canvas.Handle, "Test canvas obscured. No contact sent.");
            wire[0] = (byte)kind;
            BinaryPrimitives.WriteInt64BigEndian(wire.AsSpan(4), Environment.TickCount64);
            BinaryPrimitives.WriteSingleBigEndian(wire.AsSpan(12), (float)(at.X-map.Monitor.X)/(map.Monitor.Width-1));
            BinaryPrimitives.WriteSingleBigEndian(wire.AsSpan(16), (float)(at.Y-map.Monitor.Y)/(map.Monitor.Height-1));
            BinaryPrimitives.WriteSingleBigEndian(wire.AsSpan(20), pressure/1024f);
            BinaryPrimitives.WriteSingleBigEndian(wire.AsSpan(32), pressure/1024f);
            stream.Write(wire); stream.Write(header); stream.Write(Encoding.ASCII.GetBytes(Convert.ToHexString(wire)));
        }
        void Pump() { for (int i = 0; i < 12; i++) { Application.DoEvents(); Thread.Sleep(5); } }
        List<string> rampRows;
        try {
            stream.Write(Sample.HelloV3);
            byte[] reply = new byte[8]; stream.ReadExactly(reply);
            Check(reply.AsSpan().SequenceEqual(Sample.HelloV3) && stream.ReadByte() == 0, "v3 handshake");
            stream.Write(new byte[64]); Check(stream.ReadByte() == 2, "Android trace enable");
            foreach (int step in new[] { 0, 1, 128, 256, 512, 768, 1023, 1024 }) {
                var at = new Point(center.X + observed.Count * 4, center.Y);
                Send(observed.Count == 0 ? Kind.Down : Kind.Move, at, step);
                Pump();
                lock (data.Gate) observed.Add((uint)(data.Received.Last ?? uint.MaxValue));
            }
            Send(Kind.Up, new(center.X + (observed.Count - 1)*4, center.Y), 0); Pump();
            lock (data.Gate) {
                rampRows = data.Rows().Select(r => string.Join(" | ", r)).ToList();
                Check(data.SourceStrokes == 1 && data.CanvasStrokes == 1 && data.Raw.Peak == 1 &&
                    data.Curve.Peak == 1 && data.Injected.Peak == 1024 && data.Received.Peak == 1024 &&
                    data.Received.FirstFullMs > 0, $"Four stages: tablet={data.SourceStrokes} canvas={data.CanvasStrokes} area={data.ScreenArea} point={center}; " + string.Join("; ", rampRows));
            }
            wire[1] |= 1; wire[48] = 4;
            Send(Kind.Down, center, 384); Pump(); Send(Kind.Up, center, 0); Pump();
            Send(Kind.Leave, center, 0); Pump();
            wire[1] = 26; wire[48] = 2;
            Send(Kind.Down, center, 512); Pump(); Send(Kind.Up, center, 0); Pump();
        } finally {
            client.Close();
            try { worker.GetAwaiter().GetResult(); }
            finally { Console.SetOut(original); Pump(); }
        }
        Console.WriteLine("WM_POINTER pressure received: " + string.Join(", ", observed));
        foreach (string row in rampRows) Console.WriteLine(row);
        Check(observed.SequenceEqual(new uint[]{0,1,128,256,512,768,1023,1024}), "Actual canvas pressure ramp");
        string file = Path.Combine(Path.GetTempPath(), $"pen-test-{Guid.NewGuid():N}.zip");
        try {
            data.Export(file, map);
            using var zip = ZipFile.OpenRead(file);
            using var reader = new StreamReader(zip.GetEntry("pen-trace.txt")!.Open());
            string trace = reader.ReadToEnd();
            Check(zip.GetEntry("summary.txt") != null && trace.Contains("tilt=0,45") && trace.Contains("pressure=1024") &&
                trace.Split(" HEX match ").Length-1 == 14 && !trace.Contains("HEX mismatch"), "Exported traces and sender hex matches");
            var contacts = trace.Split('\n').Where(l => l.Contains("WM_POINTER")).ToArray();
            Check(contacts.Any(l => l.Contains("penFlags=0x1 ") && l.Contains("pressure=512")), "Received barrel");
            Check(contacts.Any(l => l.Contains("penFlags=0x6 ") && l.Contains("pressure=384")), "Windows eraser evidence: " +
                string.Join("\n", contacts.Where(l => l.Contains("pressure=384"))));
        } finally { File.Delete(file); }
        Console.WriteLine("Live v3 pen session, native canvas, eraser, barrel and ZIP passed.");
    }
}
