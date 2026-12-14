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
    private Bitmap? pad;
    public void ClearStroke() { points.Clear(); firstFull = null; activeId = 0; Invalidate(); }

    protected override void OnHandleCreated(EventArgs e)
    {
        DoubleBuffered = ResizeRedraw = true;
        SetStyle(ControlStyles.Opaque, true);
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
    // Cache the etched grid separately from the live stroke. No gradients, layout or
    // backdrop filtering on the hot WM_POINTER path.
    private void DrawPad(Graphics g)
    {
        float scale = DeviceDpi / 96f;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var glass = new GlassLayer();
        glass.Paint(this, g);
        var bounds = Rectangle.Inflate(ClientRectangle, -(int)(5 * scale), -(int)(5 * scale));
        if (bounds.Width < 16 || bounds.Height < 16) return;
        using var rim = new GraphicsPath();
        int diameter = Math.Min((int)(39 * scale), Math.Min(bounds.Width, bounds.Height));
        rim.AddRoundedRectangle(bounds, new Size(diameter, diameter));
        using var baseCoat = new LinearGradientBrush(ClientRectangle, Color.FromArgb(9, 31, 58), Color.FromArgb(12, 15, 43), 20f);
        g.FillPath(baseCoat, rim);
        g.SetClip(rim);
        using var dots = new SolidBrush(Color.FromArgb(45, 149, 206, 255));
        float step = 19 * scale;
        for (float x = Width / 2f % step; x < Width; x += step)
            for (float y = Height / 2f % step; y < Height; y += step)
                g.FillEllipse(dots, x - scale, y - scale, 1.75f * scale, 1.75f * scale);
        using var ticks = new Pen(Color.FromArgb(130, 149, 210, 255), scale);
        foreach (int x in new[] { -1, 1 }) foreach (int y in new[] { -1, 1 }) {
            int inset = (int)(14 * scale), size = (int)(9 * scale);
            int left = x < 0 ? Width - inset : inset, top = y < 0 ? Height - inset : inset;
            g.DrawLines(ticks, new Point[] { new(left + x * size, top), new(left, top), new(left, top + y * size) });
        }
    }
    protected override void Dispose(bool disposing) {
        if (disposing) pad?.Dispose();
        base.Dispose(disposing);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        if (Width <= 0 || Height <= 0) return;
        if (SystemInformation.HighContrast) g.Clear(SystemColors.Window);
        else {
            if (pad?.Size != ClientSize) {
                pad?.Dispose();
                pad = new Bitmap(Width, Height);
                using var surface = Graphics.FromImage(pad);
                DrawPad(surface);
            }
            g.DrawImageUnscaled(pad, 0, 0);
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (points.Count == 0) {
            int dy = Font.Height;
            const TextFormatFlags center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;
            using var emphasis = new Font(Font, FontStyle.Bold);
            TextRenderer.DrawText(g, "Draw here with your pen", emphasis, new Rectangle(0, Height/2 - dy - 2, Width, dy),
                SystemInformation.HighContrast ? SystemColors.WindowText : Color.White, center);
            TextRenderer.DrawText(g, "Start light, then press harder in one stroke.", Font, new Rectangle(0, Height/2 + 2, Width, dy),
                SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(191, 213, 243), center);
            return;
        }
        var ink = SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(128, 232, 255);
        using var pen = new Pen(ink) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var brush = new SolidBrush(ink);
        for (int i = 0; i < points.Count; i++) {
            var (at, pressure) = points[i];
            float width = 1 + 11f * pressure / 1024;
            if (i == 0 || points[i - 1].At == at) g.FillEllipse(brush, at.X-width/2, at.Y-width/2, width, width);
            else { pen.Width = width; g.DrawLine(pen, points[i - 1].At, at); }
        }
        if (firstFull is Point peak) {
            using var marker = new Pen(SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(255, 185, 94), 3);
            g.DrawEllipse(marker, peak.X - 11, peak.Y - 11, 22, 22);
        }
    }
}

internal sealed class PenInspector : Form
{
    private readonly System.Windows.Forms.Timer refresh = new() { Interval = 80 };
    private readonly Label[,] cells = new Label[4, 5];
    internal readonly PenCanvas Canvas;
    internal PenInspector(InspectorData data, Mapping mapping, bool light = false) {
        Text = "Pen Inspector";
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.5f);
        BackColor = SystemInformation.HighContrast ? SystemColors.Window : Color.FromArgb(11, 24, 52);
        ForeColor = SystemInformation.HighContrast ? SystemColors.WindowText : light ? Color.FromArgb(12, 29, 63) : Color.White;
        Color muted = SystemInformation.HighContrast ? SystemColors.WindowText : light ? Color.FromArgb(47, 66, 102) : Color.FromArgb(208, 222, 247);
        Color amber = SystemInformation.HighContrast ? SystemColors.WindowText : light ? Color.FromArgb(137, 61, 3) : Color.FromArgb(255, 193, 116);
        Label Caption(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left,
            ForeColor = muted, BackColor = Color.Transparent, Margin = new(3, 3, 3, 4) };
        var status = Caption("");
        var android = Caption("");
        var windows = Caption("");
        var link = Caption("");
        MinimumSize = new(660, 520); ClientSize = new(820, 620);
        StartPosition = FormStartPosition.Manual;
        var work = Screen.FromRectangle(mapping.Monitor).WorkingArea;
        Size = new(Math.Min(Width, work.Width), Math.Min(Height, work.Height));
        Location = new(work.Left + (work.Width - Width)/2, work.Top + (work.Height - Height)/2);
        var layout = new StudioBackdrop { Dock = DockStyle.Fill, Light = light, RowCount = 3, Padding = new(17, 5, 17, 12) };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        // Keep the pad stationary as the live labels change width and wrap.
        layout.RowStyles.Add(new(SizeType.Absolute, 303));
        var header = Row();
        header.ColumnCount = 4;
        header.ColumnStyles.Add(new(SizeType.AutoSize));
        header.ColumnStyles.Add(new(SizeType.Percent, 100));
        var heading = Caption("Pen Inspector");
        heading.Font = new Font("Segoe UI", 16f, FontStyle.Bold);
        heading.ForeColor = ForeColor;
        heading.Margin = new(0, 0, 10, 0);
        var clear = new StudioButton { Text = "Clear", FlatStyle = FlatStyle.Flat, Size = new(74, 35), Margin = new(6, 0, 0, 0) };
        var export = new StudioButton { Text = "Export diagnostics…", FlatStyle = FlatStyle.Flat, Size = new(162, 35), Margin = new(6, 0, 0, 0), Primary = true };
        header.Controls.AddRange([heading, link, clear, export]);
        layout.Controls.Add(header, 0, 0);
        Canvas = new PenCanvas(data) { Dock = DockStyle.Fill, Margin = new(0, 5, 0, 0),
            AccessibleName = "Pen pressure test canvas", AccessibleDescription = "Start lightly and increase pressure in one stroke." };
        layout.Controls.Add(Canvas, 0, 1);
        var stroke = Row();
        stroke.ColumnStyles.Add(new(SizeType.Percent, 100));
        var legend = Caption("◯  First 1024 on canvas");
        legend.ForeColor = amber;
        status.Margin = new(4, 5, 0, 5);
        stroke.Controls.AddRange([status, legend]);
        var table = new Readout { ColumnCount = 5, RowCount = 8, Padding = new(16, 8, 16, 10), Margin = new(0, 6, 0, 0) };
        foreach (int width in new[]{29, 18, 22, 14, 17}) table.ColumnStyles.Add(new(SizeType.Percent, width));
        table.RowStyles.Add(new(SizeType.Absolute, 34));
        for (int i = 0; i < 6; i++) table.RowStyles.Add(new(SizeType.Absolute, 29));
        table.RowStyles.Add(new(SizeType.Percent, 100));
        table.SetColumnSpan(stroke, 5);
        table.Controls.Add(stroke, 0, 0);
        string[] headers = ["Pressure stage", "Last contact", "Peak", "Full scale", "First full"];
        for (int c = 0; c < 5; c++) table.Controls.Add(Caption(headers[c]), c, 1);
        for (int r = 0; r < 4; r++) for (int c = 0; c < 5; c++) {
            var cell = c == 2 ? new PeakLabel() : Caption("—");
            cell.ForeColor = ForeColor;
            cell.Margin = new(3, 3, 3, 3);
            table.Controls.Add(cell, c, r+2);
            cells[r,c] = cell;
        }
        var clocks = Caption("First full shows the time from pen-down to maximum pressure on each stage’s own clock.");
        clocks.Margin = new(3, 5, 3, 3);
        table.SetColumnSpan(clocks, 5);
        table.Controls.Add(clocks, 0, 6);
        var details = Row();
        details.ColumnStyles.Add(new(SizeType.AutoSize));
        details.ColumnStyles.Add(new(SizeType.Percent, 100));
        details.Controls.AddRange([Caption("Android"), android, Caption("Windows"), windows]);
        foreach (Control label in details.Controls) label.Margin = new(3, 2, 3, 2);
        table.SetColumnSpan(details, 5);
        table.Controls.Add(details, 0, 7);
        layout.Controls.Add(table, 0, 2);
        clear.Click += (_, _) => { lock (data.Gate) data.Clear(); Canvas.ClearStroke(); RefreshRows(); };
        export.Click += (_, _) => {
            using var dialog = new SaveFileDialog { Filter = "Diagnostics ZIP (*.zip)|*.zip", FileName = $"pen-inspector-{DateTime.Now:yyyyMMdd-HHmmss}.zip" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try { data.Export(dialog.FileName, mapping); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MessageBox.Show(this, ex.Message, Text); }
        };
        Controls.Add(layout);
        void BoundsChanged() {
            if (Canvas.IsHandleCreated) lock (data.Gate) {
                data.CanvasWindow = Canvas.Handle;
                data.ScreenArea = WindowState == FormWindowState.Minimized ? Rectangle.Empty : Canvas.RectangleToScreen(Canvas.ClientRectangle);
            }
        }
        void RefreshRows() {
            lock (data.Gate) {
                string duration = data.CanvasDuration is uint ms ? $"   ·   Duration {ms} ms" : "";
                link.Text = data.Link;
                status.Text = $"Tablet strokes {data.SourceStrokes}   ·   Canvas strokes {data.CanvasStrokes}{duration}";
                var rows = data.Rows();
                PressureStage[] stages = [data.Raw, data.Curve, data.Injected, data.Received];
                for (int r = 0; r < 4; r++) for (int c = 0; c < 5; c++) cells[r,c].Text = rows[r][c];
                for (int r = 0; r < 4; r++) {
                    ((PeakLabel)cells[r,2]).ShowPeak(stages[r]);
                    cells[r,4].ForeColor = stages[r].FirstFullMs.HasValue ? amber : ForeColor;
                }
                android.Text = data.Android; windows.Text = data.Windows;
            }
        }
        Canvas.SizeChanged += (_, _) => BoundsChanged(); LocationChanged += (_, _) => BoundsChanged();
        Shown += (_, _) => { BoundsChanged(); RefreshRows(); refresh.Start(); };
        refresh.Tick += (_, _) => RefreshRows();
        FormClosed += (_, _) => refresh.Dispose();
    }
    private static TableLayoutPanel Row() => new() { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2,
        Margin = Padding.Empty, BackColor = Color.Transparent };
    private sealed class Readout : TableLayoutPanel
    {
        private readonly GlassLayer layer = new();
        internal Readout() { Dock = DockStyle.Fill; Margin = Padding.Empty; DoubleBuffered = ResizeRedraw = true; }
        protected override void Dispose(bool disposing) {
            if (disposing) layer.Dispose();
            base.Dispose(disposing);
        }
        protected override void OnPaintBackground(PaintEventArgs e) {
            layer.Paint(this, e.Graphics);
            if (SystemInformation.HighContrast) return;
            using var rule = new Pen(Color.FromArgb(35, ForeColor));
            int y = Padding.Top;
            foreach (int row in GetRowHeights().Take(6)) {
                y += row;
                e.Graphics.DrawLine(rule, Padding.Left, y, Width - Padding.Right, y);
            }
        }
    }

    private sealed class PeakLabel : Label
    {
        private float fraction;
        internal PeakLabel() { Dock = DockStyle.Fill; Text = "—"; TextAlign = ContentAlignment.MiddleLeft; BackColor = Color.Transparent; }
        internal void ShowPeak(PressureStage stage) {
            float next = stage.Ceiling > 0 && stage.Peak.HasValue ? (float)Math.Clamp(stage.Peak.Value / stage.Ceiling, 0, 1) : 0;
            if (next != fraction) { fraction = next; Invalidate(); }
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            if (SystemInformation.HighContrast) return;
            int left = Math.Max(Width/2, 76 * DeviceDpi / 96);
            if (left < TextRenderer.MeasureText(Text, Font).Width + 2) return;
            int right = Width - DeviceDpi * 16 / 96;
            if (right - left < 20) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var meter = new Pen(Color.FromArgb(46, ForeColor), 4 * DeviceDpi / 96f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(meter, left, Height/2, right, Height/2);
            meter.Color = ForeColor.GetBrightness() < .5f ? Color.RoyalBlue : Color.FromArgb(110, 226, 255);
            if (fraction > 0) g.DrawLine(meter, left, Height/2, left + (right-left)*fraction, Height/2);
        }
    }
}
