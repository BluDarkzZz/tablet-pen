using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace TabletPen;

internal sealed class PenCanvas(InspectorData data) : Control
{
    [DllImport("user32", SetLastError = true)]
    private static extern bool GetPointerPenInfo(uint id, out PenInfo info);
    [DllImport("user32", SetLastError = true)]
    private static extern bool GetPointerPenInfoHistory(uint id, ref uint count, [Out] PenInfo[] info);
    private PenInfo[] history = new PenInfo[64];
    private readonly List<(Point At, uint Pressure)> points = new();
    private Point? firstFull;
    private uint activeId;
    private static readonly Color Ink = Color.FromArgb(31, 72, 102);
    public void ClearStroke() { points.Clear(); firstFull = null; activeId = 0; Invalidate(); }

    protected override void OnHandleCreated(EventArgs e)
    {
        DoubleBuffered = true;
        base.OnHandleCreated(e);
    }
    protected override void WndProc(ref Message m)
    {
        // WM_TABLET_QUERYSYSTEMGESTURESTATUS: allow a stationary pressure ramp without press-and-hold gestures.
        if (m.Msg == 0x02CC) { m.Result = 1; return; }
        if (m.Msg is 0x0245 or 0x0246 or 0x0247 or 0x0249 or 0x024A) {
            uint id = (uint)((long)m.WParam & 0xffff);
            if (GetPointerPenInfo(id, out var current) && current.Pointer.Type == 3) {
                lock (data.Gate) {
                    uint count = current.Pointer.HistoryCount;
                    if (count > 1 && m.Msg == 0x0245) {
                        int capacity = (int)Math.Min(count, 4096u);
                        if (history.Length < capacity) history = new PenInfo[capacity];
                        uint available = (uint)capacity;
                        if (GetPointerPenInfoHistory(id, ref available, history)) {
                            if (available > capacity) data.Log($"WM_POINTER history truncated by {available - capacity}");
                            for (int i = (int)Math.Min(available, (uint)capacity) - 1; i >= 0; i--) Observe(history[i]);
                        } else {
                            int error = Marshal.GetLastWin32Error();
                            data.Log($"WM_POINTER history unavailable, error {error}"); Observe(current);
                        }
                    } else Observe(current);
                }
                m.Result = 0;
                return;
            }
        }
        base.WndProc(ref m);
    }
    private void Observe(PenInfo info)
    {
        data.Observe(info);
        var p = info.Pointer;
        if (p.Flags.HasFlag(PointerFlags.Down)) { points.Clear(); firstFull = null; activeId = p.Id; }
        if (activeId == p.Id && p.Flags.HasFlag(PointerFlags.InContact)) {
            var at = PointToClient(p.Pixel);
            uint pressure = (info.Mask & 1) != 0 ? info.Pressure : 0;
            if (points.Count == 4096) points.RemoveRange(0, 1024);
            points.Add((at, pressure));
            if (pressure >= 1024) firstFull ??= at;
            Invalidate();
        }
        if (p.Flags.HasFlag(PointerFlags.Up) && activeId == p.Id) activeId = 0;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.Clear(Color.FromArgb(246, 248, 249));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (points.Count == 0) {
            TextRenderer.DrawText(g, "Draw here with the tablet pen", Font, ClientRectangle, Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        using var pen = new Pen(Ink) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var brush = new SolidBrush(Ink);
        for (int i = 0; i < points.Count; i++) {
            var (at, pressure) = points[i];
            float width = 1 + 11f * pressure / 1024;
            if (i == 0 || points[i - 1].At == at) g.FillEllipse(brush, at.X-width/2, at.Y-width/2, width, width);
            else { pen.Width = width; g.DrawLine(pen, points[i - 1].At, at); }
        }
        if (firstFull is Point peak) {
            using var marker = new Pen(Color.DarkOrange, 3);
            g.DrawEllipse(marker, peak.X - 11, peak.Y - 11, 22, 22);
        }
    }
}

internal sealed class PenInspector : Form
{
    private readonly System.Windows.Forms.Timer refresh = new() { Interval = 80 };
    private readonly Label[,] cells = new Label[4, 5];
    private readonly Label status = Caption(""), android = Caption(""), windows = Caption("");
    internal readonly PenCanvas Canvas;
    internal PenInspector(InspectorData data, Mapping mapping) {
        Text = "Pen Inspector";
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new(660, 520); ClientSize = new(820, 620);
        StartPosition = FormStartPosition.Manual;
        var work = Screen.FromRectangle(mapping.Monitor).WorkingArea;
        Size = new(Math.Min(Width, work.Width), Math.Min(Height, work.Height));
        Location = new(work.Left + (work.Width - Width)/2, work.Top + (work.Height - Height)/2);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, Padding = new(14) };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        for (int i = 0; i < 8; i++) layout.RowStyles.Add(new(i == 1 ? SizeType.Percent : SizeType.AutoSize, i == 1 ? 100 : 0));
        layout.Controls.Add(Caption("Start lightly and increase pressure in one stroke. An orange ring marks the first 1024 received."), 0, 0);
        Canvas = new PenCanvas(data) { Dock = DockStyle.Fill, AccessibleName = "Pen pressure test canvas", BackColor = Color.White };
        layout.Controls.Add(Canvas, 0, 1);
        layout.Controls.Add(status, 0, 2);
        var table = new TableLayoutPanel { ColumnCount = 5, RowCount = 5, Dock = DockStyle.Fill, AutoSize = true };
        foreach (int width in new[]{30, 17, 15, 15, 23}) table.ColumnStyles.Add(new(SizeType.Percent, width));
        string[] headers = ["Pressure stage", "Last contact", "Peak", "Full scale", "First full"];
        for (int c = 0; c < 5; c++) table.Controls.Add(Caption(headers[c]), c, 0);
        for (int r = 0; r < 4; r++) for (int c = 0; c < 5; c++) {
            cells[r,c] = Caption("—"); table.Controls.Add(cells[r,c], c, r+1);
        }
        layout.Controls.Add(table, 0, 3);
        layout.Controls.Add(android, 0, 4); layout.Controls.Add(windows, 0, 5);
        layout.Controls.Add(Caption("First full is elapsed time from pen-down on each stage’s own clock."), 0, 6);
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        var clear = new Button { Text = "Clear", AutoSize = true };
        var export = new Button { Text = "Export diagnostics…", AutoSize = true };
        clear.Click += (_, _) => { lock (data.Gate) data.Clear(); Canvas.ClearStroke(); RefreshRows(); };
        export.Click += (_, _) => {
            using var dialog = new SaveFileDialog { Filter = "Diagnostics ZIP (*.zip)|*.zip", FileName = $"pen-inspector-{DateTime.Now:yyyyMMdd-HHmmss}.zip" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try { data.Export(dialog.FileName, mapping); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MessageBox.Show(this, ex.Message, Text); }
        };
        actions.Controls.AddRange([clear, export]); layout.Controls.Add(actions, 0, 7);
        Controls.Add(layout);
        void BoundsChanged() {
            if (Canvas.IsHandleCreated) lock (data.Gate) {
                data.CanvasWindow = Canvas.Handle;
                data.ScreenArea = WindowState == FormWindowState.Minimized ? Rectangle.Empty : Canvas.RectangleToScreen(Canvas.ClientRectangle);
            }
        }
        void RefreshRows() {
            lock (data.Gate) {
                string duration = data.CanvasDuration is uint ms ? $"   ·   Stroke duration {ms} ms" : "";
                status.Text = $"{data.Link}   ·   Tablet strokes {data.SourceStrokes}   ·   Canvas strokes {data.CanvasStrokes}{duration}";
                var rows = data.Rows();
                for (int r = 0; r < 4; r++) for (int c = 0; c < 5; c++) cells[r,c].Text = rows[r][c];
                android.Text = data.Android; windows.Text = data.Windows;
            }
        }
        Canvas.SizeChanged += (_, _) => BoundsChanged(); LocationChanged += (_, _) => BoundsChanged();
        Shown += (_, _) => { BoundsChanged(); RefreshRows(); refresh.Start(); };
        refresh.Tick += (_, _) => RefreshRows();
        FormClosed += (_, _) => refresh.Dispose();
    }
    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 3, 3, 4) };
}
