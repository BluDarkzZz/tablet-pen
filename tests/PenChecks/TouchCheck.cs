using System.Runtime.InteropServices;
using TabletPen;

internal sealed class TouchCheck : Form
{
    private const uint Touch = 2, Pen = 3;
    private const int WmDown = 0x246, WmUpdate = 0x245, WmUp = 0x247;
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32")] private static extern bool GetPointerInfo(uint id, out PointerInfo info);
    [DllImport("user32")] private static extern bool GetPointerPenInfo(uint id, out PenInfo info);

    private readonly List<(int Message, PointerInfo Pointer, uint Pressure)> received = [];
    private readonly HashSet<Point> targets = [];
    private bool interrupted;
    private bool checking;

    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        const TextFormatFlags centered = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;
        using var title = new Font("Segoe UI Semibold", 17);
        using var sub = new Font("Segoe UI", 11);
        var box = ClientRectangle;
        box.Offset(0, -20);
        TextRenderer.DrawText(e.Graphics, checking ? "Checking pen and touch together" : "Tablet Pen input check",
            title, box, Color.White, centered);
        box.Offset(0, 43);
        TextRenderer.DrawText(e.Graphics, checking ? "This test window will close automatically." :
            "Click here to focus the test window. Close it to cancel.", sub, box, Color.LightBlue, centered);
    }

    protected override void WndProc(ref Message m) {
        if (m.Msg is not (WmDown or WmUpdate or WmUp)) { base.WndProc(ref m); return; }
        uint id = (uint)((long)m.WParam & 65535);
        if (GetPointerInfo(id, out var p) && p.Type is Touch or Pen &&
            (m.Msg != WmUpdate || p.Flags.HasFlag(PointerFlags.InContact))) {
            uint pressure = p.Type == Pen && GetPointerPenInfo(id, out var pen) && (pen.Mask & 1) != 0 ? pen.Pressure : 0;
            received.Add((m.Msg, p, pressure));
        }
        m.Result = 0;
    }

    // The device APIs use desktop-wide coordinates. Check new points and every
    // previous point (ups use the last pixel) immediately before sending a frame.
    private void Guard(Mapping mapping) {
        if (interrupted || !IsHandleCreated) throw new InvalidOperationException("Test canvas interrupted. Input stopped.");
        if (GetForegroundWindow() != Handle) throw new InvalidOperationException("Test canvas is not in the foreground. Input stopped.");
        if (RectangleToScreen(ClientRectangle) != mapping.Monitor || SystemInformation.VirtualScreen.Location != mapping.VirtualOrigin ||
            targets.Any(at => !mapping.Monitor.Contains(at) || WindowFromPoint(at) != Handle))
            throw new InvalidOperationException("Test canvas moved or is obscured. Input stopped.");
    }

    private void RequireTouches(int count) {
        var downs = received.Where(e => e.Message == WmDown).Select(e => e.Pointer.Id).ToHashSet();
        var ups = received.Where(e => e.Message == WmUp).Select(e => e.Pointer.Id).ToHashSet();
        if (received.Any(e => e.Pointer.Type != Touch) || downs.Count != count || !downs.SetEquals(ups) ||
            !received.Any(e => e.Message == WmUpdate && downs.Contains(e.Pointer.Id)))
            throw new InvalidDataException($"Expected movement and releases for {count} fingers, got {downs.Count} downs and {ups.Count} ups.");
        received.Clear();
    }

    private async Task CheckInput() {
        Activate();
        int focused = 0;
        for (int i = 0; i < 100 && !interrupted && focused < 3; i++) {
            await Task.Delay(100);
            focused = GetForegroundWindow() == Handle ? focused + 1 : 0;
        }
        var mapping = new Mapping(RectangleToScreen(ClientRectangle), SystemInformation.VirtualScreen.Location);
        Guard(mapping);
        checking = true;
        Refresh();
        Deactivate += (_,_) => interrupted = true;
        using var touch = new CanvasTouch();
        Point Desktop(PointF p) => mapping.Desktop(default(Sample) with { X = p.X, Y = p.Y });
        async Task SendTouch(TouchFrame frame) {
            if (frame.Action < 2) {
                if ((frame.Mask & 1) != 0) targets.Add(Desktop(frame.A));
                if ((frame.Mask & 2) != 0) targets.Add(Desktop(frame.B));
            }
            Guard(mapping);
            touch.Accept(frame, mapping);
            await Task.Delay(42);
        }
        Task Finger(byte action, byte mask, float x) => SendTouch(new(action,1,new(x,.25f),new(.60f,x),mask,true));
        using var native = new NativePen();
        var session = new PenSession(mapping, input => {
            var at = input.Pointer.Pixel;
            at.Offset(mapping.VirtualOrigin);
            targets.Add(at);
            Guard(mapping);
            native.Inject(input);
        });

        var failures = new List<string>();
        async Task Mixed(uint first, uint second) {
            received.Clear();
            var expected = new List<(uint Type, int Message, Point At, int Pressure)>();
            async Task Step(uint type, int message, int position) {
                // Windows palm rejection can suppress contacts within 12 cm of
                // the pen. Keep the two paths far apart, even during movement.
                var at = type == Pen ? new PointF(.90f - position * .04f, .75f) : new PointF(.10f + position * .04f, .25f);
                int pressure = (position + 1) * 256;
                expected.Add((type, message, Desktop(at), pressure));
                if (type == Pen) {
                    Kind kind = message == WmDown ? Kind.Down : message == WmUpdate ? Kind.Move : Kind.Up;
                    session.Accept(new(kind, Fields.Pressure, Environment.TickCount64, at.X, at.Y, pressure / 1024f, 0, 0));
                    await Task.Delay(42);
                } else {
                    await Finger(message == WmDown ? (byte)0 : message == WmUpdate ? (byte)1 : (byte)2,
                        message == WmUp ? (byte)0 : (byte)1, at.X);
                }
            }
            await Step(first, WmDown, 0); await Step(first, WmUpdate, 1);
            await Step(second, WmDown, 0);
            await Step(first, WmUpdate, 2); await Step(second, WmUpdate, 1);
            await Step(first, WmUp, 2);
            await Step(second, WmUpdate, 2); await Step(second, WmUp, 2);
            session.Release();
            await Task.Delay(500);
            Guard(mapping);

            // Windows may dispatch the initial touch together with its first
            // move. Require the exact order within each device, overlapping
            // lifetimes, and a final move after the other device lifts.
            var active = new Dictionary<uint, uint>();
            var pending = expected.GroupBy(e=>e.Type).ToDictionary(group=>group.Key, group=>new Queue<(uint Type, int Message, Point At, int Pressure)>(group));
            bool overlap=false, continued=false;
            int step = 0;
            foreach (var (message, p, pressure) in received) {
                if (step >= expected.Count || ((uint)p.Flags & 0x8000) != 0) break;
                if(!pending[p.Type].TryPeek(out var want))break;
                if (want.Message != message ||
                    Math.Abs(p.Pixel.X - want.At.X) > 2 || Math.Abs(p.Pixel.Y - want.At.Y) > 2) {
                    if (message == WmUpdate && active.GetValueOrDefault(p.Type) == p.Id) continue;
                    break;
                }
                if (message == WmDown) {
                    if(step==0 && p.Type!=first || active.ContainsValue(p.Id))break;
                    active.Add(p.Type, p.Id);
                    if(active.Count==2) overlap=true;
                }
                if (active.GetValueOrDefault(p.Type) != p.Id ||
                    (p.Type == Pen && message != WmUp && pressure != want.Pressure)) break;
                if(message==WmUpdate && overlap && p.Type==second && !active.ContainsKey(first))continued=true;
                if (message == WmUp) active.Remove(p.Type);
                pending[p.Type].Dequeue();
                step++;
            }
            string order = first == Pen ? "Pen first" : "Finger first";
            if (!overlap || !continued || active.Count!=0 || step != expected.Count || received.Count(e => e.Message is WmDown or WmUp) != 4) {
                var trace = string.Join(", ", received.Select(e => $"type={e.Pointer.Type} id={e.Pointer.Id} msg={e.Message:X} flags={(uint)e.Pointer.Flags:X} px={e.Pointer.Pixel} pressure={e.Pressure}"));
                failures.Add($"{order} matched {step}/{expected.Count} events. Received [{trace}].");
                return;
            }
            Console.WriteLine($"{order} passed. Both moved, the first lifted, the other moved again and lifted independently.");
        }
        await Mixed(Pen, Touch);
        await Mixed(Touch, Pen);
        received.Clear();
        await SendTouch(new(0,1,new(.3f,.3f),new(.55f,.55f)));
        await SendTouch(new(1,1,new(.22f,.35f),new(.68f,.6f)));
        await SendTouch(new(2,1,default,default));
        RequireTouches(2);
        Console.WriteLine("Windows delivered both touch contacts, movement and both releases to the test canvas.");

        await Finger(0,1,.30f); await Finger(1,1,.33f); await Finger(2,0,0);
        RequireTouches(1);
        await Finger(0,1,.30f); await Finger(1,3,.31f); await Finger(1,3,.35f);
        await Finger(1,2,.36f); await Finger(1,2,.40f); await Finger(3,0,0);
        RequireTouches(2);
        Console.WriteLine("Single-finger drag, second finger join, first finger lift and cancel passed.");
        if (failures.Count != 0) throw new InvalidDataException(string.Join(Environment.NewLine, failures));
    }

    internal static void Run() {
        Exception? failure = null;
        var thread = new Thread(() => {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            var work = Screen.PrimaryScreen!.WorkingArea;
            using var probe = new TouchCheck { Text = "Tablet Pen touch test", ClientSize = new(work.Width * 75 / 100, work.Height * 52 / 100),
                BackColor=Color.FromArgb(20,36,70), TopMost = true, StartPosition = FormStartPosition.CenterScreen };
            bool finished = false;
            probe.FormClosing += (_, e) => {
                if (!finished) { probe.interrupted = true; e.Cancel = true; }
            };
            probe.Shown += async (_,_) => {
                try { await probe.CheckInput(); }
                catch (Exception e) { failure = e; }
                finally { finished = true; probe.Close(); }
            };
            Application.Run(probe);
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failure != null) throw new InvalidOperationException("Canvas touch check failed", failure);
    }
}
