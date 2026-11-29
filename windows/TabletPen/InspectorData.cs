using System.IO.Compression;
using System.Runtime.InteropServices;

namespace TabletPen;

internal sealed class PressureStage
{
    public double? Last, Peak;
    public double Ceiling;
    public long? FirstFullMs;

    public void Clear() { Last = Peak = null; FirstFullMs = null; }
    public void Add(double value, double ceiling, long elapsed)
    {
        if (!double.IsFinite(value) || !double.IsFinite(ceiling)) return;
        Last = value;
        Peak = Peak.HasValue ? Math.Max(Peak.Value, value) : value;
        Ceiling = ceiling;
        if (value >= ceiling) FirstFullMs ??= elapsed;
    }
    public string[] Cells(string format) => [
        Last?.ToString(format) ?? "—", Peak?.ToString(format) ?? "—",
        Peak.HasValue ? Ceiling.ToString(format) : "—",
        FirstFullMs is long ms ? $"{ms} ms" : Peak.HasValue ? "Below max" : "—"];
}

// The worker pipe and the canvas have independent clocks and can report a down in either order.
// Keep the four rows and their stroke ordinals independent of UI repaint timing.
internal sealed class InspectorData
{
    public readonly object Gate = new();
    public readonly PressureStage Raw = new(), Curve = new(), Injected = new(), Received = new();
    public Rectangle ScreenArea;
    public nint CanvasWindow;
    [DllImport("user32")] private static extern nint WindowFromPoint(Point at);
    public string Link = "Waiting for pen connection", Android = "Waiting for a tablet stroke",
        Windows = "Waiting for WM_POINTER on the canvas";
    public int SourceStrokes, CanvasStrokes;
    public long? SourceDuration;
    public uint? CanvasDuration;
    private const int Capacity = 24000;
    private readonly Queue<string> log = new();
    private int discarded;
    private Sample sample;
    private long startMs;
    private uint startWindows, canvasId;
    private bool selectedStroke;
    private Rectangle? videoArea;

    public void Log(string line)
    {
        if (log.Count == Capacity) { log.Dequeue(); discarded++; }
        log.Enqueue($"{DateTimeOffset.UtcNow:O} {line}");
    }
    public void Clear()
    {
        Raw.Clear(); Curve.Clear(); Injected.Clear(); Received.Clear();
        SourceStrokes = CanvasStrokes = discarded = 0;
        SourceDuration = null; CanvasDuration = null;
        selectedStroke = false; canvasId = 0; log.Clear();
        Android = "Waiting for a tablet stroke"; Windows = "Waiting for WM_POINTER on the canvas";
    }
    public void Worker(string line, Mapping mapping)
    {
        lock (Gate)
        {
            Log(line);
            if (line.StartsWith("VIEW ")) {
                var p = line[5..].Split(' ').Select(int.Parse).ToArray();
                videoArea = new(p[0], p[1], p[2], p[3]); return;
            }
            if (line.StartsWith("LINK ")) {
                Link = line[5..]; selectedStroke = false; return;
            }
            if (line == "END") { Link = "Disconnected"; selectedStroke = false; videoArea = null; return; }
            if (line.StartsWith("FRAME ")) {
                sample = Sample.Parse(Convert.FromHexString(line.AsSpan(6)));
                if (sample.Kind == Kind.Down) {
                    Point at = (videoArea.HasValue && sample.ViewId != 0 ? mapping with { Monitor = videoArea.Value } : mapping).Desktop(sample);
                    selectedStroke = ScreenArea.Contains(at) && (CanvasWindow == 0 || WindowFromPoint(at) == CanvasWindow);
                    if (selectedStroke) {
                        SourceStrokes++; startMs = sample.TimeMs; SourceDuration = null;
                        Raw.Clear(); Curve.Clear(); Injected.Clear();
                    }
                }
                if (selectedStroke && sample.Kind == Kind.Up) SourceDuration = Math.Max(0, sample.TimeMs - startMs);
                if (sample.Source is {} s) {
                    var details = FormattableString.Invariant($"raw={s.Raw:R} range={s.Min:R}..{s.Max:R} mapped={sample.Pressure:R} curve={s.Low},{s.Mid},{s.High} tool={s.Tool} buttons=0x{s.Buttons:X} tilt={s.RawTilt:R} orientation={s.RawOrientation:R} axes={s.Axes} historical={s.Historical}");
                    Log($"ANDROID {sample.TimeMs} {sample.Kind} {details}");
                    if (selectedStroke && sample.Kind is Kind.Down or Kind.Move) {
                        string tool = s.Tool switch { 2 => "Stylus", 4 => "Eraser", _ => $"Tool {s.Tool}" };
                        Android = $"Range {s.Min:G5}–{s.Max:G5}   ·   Curve {s.Low} / {s.Mid} / {s.High}%   ·   {tool}   ·   Buttons 0x{s.Buttons:X}";
                        if (sample.Fields.HasFlag(Fields.Pressure) && s.Max > s.Min)
                            Raw.Add(s.Raw, s.Max, sample.TimeMs - startMs);
                    }
                } else if (selectedStroke) Android = "Legacy tablet protocol · raw pressure unavailable";
                if (selectedStroke && sample.Kind is Kind.Move or Kind.Down && sample.Fields.HasFlag(Fields.Pressure))
                    Curve.Add(sample.Pressure, 1, sample.TimeMs - startMs);
                return;
            }
            if (selectedStroke && line.StartsWith("INJECT ")) {
                var fields = line.Split(' ');
                if (fields[1] == "1" && (uint.Parse(fields[5]) & (uint)PointerFlags.InContact) != 0 &&
                    (uint.Parse(fields[7]) & 1) != 0)
                    Injected.Add(uint.Parse(fields[8]), 1024, Math.Max(0, sample.TimeMs - startMs));
            }
        }
    }
    public void Observe(PenInfo p)
    {
        var q = p.Pointer;
        Log(FormattableString.Invariant($"WM_POINTER {q.Time} frame={q.FrameId} type={q.Type} id={q.Id} pointerFlags=0x{(uint)q.Flags:X} penFlags=0x{p.Flags:X} mask=0x{p.Mask:X} pressure={p.Pressure} rotation={p.Rotation} tilt={p.TiltX},{p.TiltY} px={q.Pixel.X},{q.Pixel.Y}"));
        if (q.Flags.HasFlag(PointerFlags.Down)) {
            CanvasStrokes++; canvasId = q.Id; startWindows = q.Time; CanvasDuration = null; Received.Clear();
        }
        if (canvasId == q.Id && q.Flags.HasFlag(PointerFlags.InContact) && (p.Mask & 1) != 0)
            Received.Add(p.Pressure, 1024, unchecked(q.Time - startWindows));
        if (q.Flags.HasFlag(PointerFlags.Up) && canvasId == q.Id) {
            canvasId = 0; CanvasDuration = unchecked(q.Time - startWindows);
        }
        static string Axis(uint mask, uint bit, long value) => (mask & bit) != 0 ? $"{value}°" : "n/a";
        Windows = $"PT_PEN #{q.Id}   ·   Tilt {Axis(p.Mask, 4, p.TiltX)}, {Axis(p.Mask, 8, p.TiltY)}   ·   Twist {Axis(p.Mask, 2, p.Rotation)}   ·   {((p.Flags & 4) != 0 ? "Eraser" : "Tip")}{((p.Flags & 1) != 0 ? " + barrel" : "")}   ·   Flags 0x{(uint)q.Flags:X} / 0x{p.Flags:X}   ·   Mask 0x{p.Mask:X}";
    }
    public void Export(string path, Mapping mapping)
    {
        string[] events;
        string report;
        lock (Gate) {
            events = log.ToArray();
            report = $"Transport {Link}\nTarget {mapping.Monitor}; virtual origin {mapping.VirtualOrigin}\nOS {Environment.OSVersion}; process {RuntimeInformation.ProcessArchitecture}\n" +
                $"POINTER_INFO {Marshal.SizeOf<PointerInfo>()}; POINTER_PEN_INFO {Marshal.SizeOf<PenInfo>()}; POINTER_TYPE_INFO {Marshal.SizeOf<PointerTypeInfo>()}\n" +
                $"Source strokes {SourceStrokes} (last duration {SourceDuration} ms); canvas strokes {CanvasStrokes} (last duration {CanvasDuration} ms); older log entries discarded {discarded}\n{Android}\n{Windows}\n" +
                "Stage | last contact | peak | full scale | first full since down\n" +
                string.Join("\n", Rows().Select(row => string.Join(" | ", row))) + "\n" +
                "INJECT columns: success, error (0 on success), pointer type, input id, pointer flags, pen flags, pen mask, pressure, rotation, tilt X/Y, injection pixel X/Y. Numeric columns are decimal.\n" +
                "FRAME is received hex. HEX is the Android writer's dump of the preceding sample. WM_POINTER uses the Windows clock.\n";
        }
        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetRandomFileName());
        try {
            using (var archive = ZipFile.Open(temporary, ZipArchiveMode.Create)) {
                using (var writer = new StreamWriter(archive.CreateEntry("summary.txt").Open())) writer.Write(report);
                using (var writer = new StreamWriter(archive.CreateEntry("pen-trace.txt").Open()))
                    foreach (var line in events) writer.WriteLine(line);
            }
            File.Move(temporary, path, true);
        } finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    public string[][] Rows() => [
        ["Android raw", .. Raw.Cells("G6")], ["After tablet curve", .. Curve.Cells("G6")],
        ["Injected into Windows", .. Injected.Cells("0")], ["Received by canvas", .. Received.Cells("0")]];
}
