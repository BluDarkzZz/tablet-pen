using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TabletPen;

internal sealed class AlignmentTest : Form
{
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Font digits = new("Consolas", 52, FontStyle.Bold);
    private readonly Action<string> log;
    private Point? lastPoint;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Rectangle View { get; set; }
    [DllImport("user32")] private static extern bool GetPointerPenInfo(uint id, out PenInfo info);
    [DllImport("dwmapi")] private static extern int DwmFlush();
    public AlignmentTest(Rectangle monitor, Action<string> log)
    {
        this.log = log;
        View = new(Point.Empty, monitor.Size);
        Text = "Mirror alignment and latency test";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = monitor;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(21, 28, 33);
        ForeColor = Color.White;
        Cursor = Cursors.Cross;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // Capture emits new desktop images on change. Drive the pattern at desktop
        // composition cadence so a 120 Hz test is not capped by a WinForms timer.
        long start = clock.ElapsedMilliseconds;
        int paints = 0;
        while (!IsDisposed && Visible) {
            int result = await Task.Run(DwmFlush);
            if (IsDisposed || !Visible) break;
            if (result != 0) await Task.Delay(8);
            if (IsDisposed || !Visible) break;
            Refresh();
            paints++;
            long now = clock.ElapsedMilliseconds;
            if (now-start >= 5000) {
                log($"Calibration redraw {paints*1000.0/(now-start):F1} FPS");
                start=now; paints=0;
            }
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg is 0x0245 or 0x0246 or 0x0247 &&
            GetPointerPenInfo((uint)((long)m.WParam & 65535), out var pen)) {
            lastPoint = PointToClient(pen.Pointer.Pixel);
            if (m.Msg == 0x0246) log($"Calibration WM_POINTERDOWN desktop {pen.Pointer.Pixel.X},{pen.Pointer.Pixel.Y}");
            m.Result = 0; return;
        }
        base.WndProc(ref m);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int w = ClientSize.Width, h = ClientSize.Height;
        using var pen = new Pen(Color.Turquoise, 2);
        var v = Rectangle.Intersect(ClientRectangle, View);
        using var grid = new Pen(Color.FromArgb(52,65,70));
        for (int x = 0; x < w; x += 100) e.Graphics.DrawLine(grid,x,0,x,h);
        for (int y = 0; y < h; y += 100) e.Graphics.DrawLine(grid,0,y,w,y);
        int dx = Math.Min(32,v.Width/8), dy = Math.Min(32,v.Height/8);
        foreach (var (x, y) in new[] { (v.Left+dx,v.Top+dy), (v.Right-1-dx,v.Top+dy),
            (v.Left+dx,v.Bottom-1-dy), (v.Right-1-dx,v.Bottom-1-dy), (v.X+v.Width/2,v.Y+v.Height/2) })
        {
            e.Graphics.DrawEllipse(pen, x - 12, y - 12, 24, 24);
            e.Graphics.DrawLine(pen, x - 20, y, x + 20, y);
            e.Graphics.DrawLine(pen, x, y - 20, x, y + 20);
        }
        if (lastPoint is {} dot) e.Graphics.FillEllipse(Brushes.OrangeRed,dot.X-4,dot.Y-4,9,9);
        Color[] chips = [Color.Black,Color.FromArgb(32,32,32),Color.Gray,Color.White,Color.Red,Color.Lime,Color.Blue,Color.Turquoise];
        int cell = Math.Max(1,3*w/32);
        for (int i=0;i<chips.Length;i++) {
            using var brush = new SolidBrush(chips[i]);
            e.Graphics.FillRectangle(brush,w/8+i*cell,7*h/12,cell,h/20);
        }
        // Reference detail at the monitor's native pixels, for comparing codec presets.
        for (int i=0;i<48;i+=2) e.Graphics.DrawLine(Pens.White,w/4+i,h*4/5,w/4+i,h*4/5+24);
        TextRenderer.DrawText(e.Graphics,"Brush 0.5 px   Aa 0123456789",Font,new Point(w/4+64,h*4/5),Color.White);
        var center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(e.Graphics, $"{clock.ElapsedMilliseconds:D7} ms", digits,
            new Rectangle(0, h / 5, w, h / 5), ForeColor, center);
        TextRenderer.DrawText(e.Graphics, "Hover over each target. Press Esc on the PC to close.",
            Font, new Rectangle(0, 2 * h / 3, w, h / 8), ForeColor, center);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) digits.Dispose();
        base.Dispose(disposing);
    }
}
