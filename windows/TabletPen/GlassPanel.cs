using System.Drawing.Drawing2D;

namespace TabletPen;

// Static chrome. The mirror and pen sampling never render through these controls.
internal sealed class GlassPanel : Panel
{
    internal bool Light;
    public GlassPanel() { DoubleBuffered = true; ResizeRedraw = true; }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (Width < 8 || Height < 8) return;
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = new Rectangle(1, 1, Width - 3, Height - 3);
        using var outline = new GraphicsPath();
        int radius = Math.Min(bounds.Height, DeviceDpi * 40 / 96);
        outline.AddRoundedRectangle(bounds, new Size(radius, radius));
        Color[] colors = Light
            ? [Color.FromArgb(222,239,255), Color.FromArgb(242,245,255), Color.FromArgb(224,219,251)]
            : [Color.FromArgb(36,58,93), Color.FromArgb(32,40,63), Color.FromArgb(59,49,94)];
        if (SystemInformation.HighContrast) colors = [SystemColors.Window,SystemColors.Window,SystemColors.Window];
        using var wash = new LinearGradientBrush(bounds, colors[0], colors[2], 8f) {
            InterpolationColors = new ColorBlend(3){ Colors=colors, Positions=[0,.50f,1] } };
        g.FillPath(wash,outline);
        var save = g.Save();
        g.SetClip(outline);
        if (!SystemInformation.HighContrast) {
            for (int i=0;i<3;i++) {
                using var fill = new SolidBrush(Color.FromArgb(Light ? 29 : 24, i==1 ? Color.MediumPurple : Color.LightSkyBlue));
                using var edge = new Pen(Color.FromArgb(Light ? 70 : 48, Color.White), 1.2f);
                var wave = new RectangleF(Width*.54f+i*54, Height*.54f+i*11, Width*.65f, Height*2.9f);
                g.FillEllipse(fill,wave);
                g.DrawEllipse(edge,wave);
            }
        }
        g.Restore(save);
        using var rim = new Pen(SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(65,Color.White));
        g.DrawPath(rim,outline);
    }
}

internal sealed class StudioButton : Button
{
    internal string? Glyph;
    internal Color GlyphColor;
    internal bool Primary;
    private bool pressed;
    protected override void OnMouseDown(MouseEventArgs e) { pressed=true; base.OnMouseDown(e); Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed=false; base.OnMouseUp(e); Invalidate(); }
    protected override void OnMouseCaptureChanged(EventArgs e) { pressed=false; base.OnMouseCaptureChanged(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (SystemInformation.HighContrast || Width < 8 || Height < 8) { base.OnPaint(e); return; }
        var g=e.Graphics;
        g.Clear(Parent?.BackColor ?? SystemColors.Control);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        var box=new Rectangle(1,1,Width-3,Height-3);
        float scale=DeviceDpi/96f;
        using var shape=new GraphicsPath();
        int radius=Math.Min(box.Height,(int)(22*scale));
        shape.AddRoundedRectangle(box,new Size(radius,radius));
        bool hover=Enabled && ClientRectangle.Contains(PointToClient(MousePosition));
        bool primary=Primary && Enabled;
        Color surface=primary ? Color.FromArgb(32,104,224) : BackColor;
        using var fill=new SolidBrush(pressed ? ControlPaint.Dark(surface,.06f) : hover ? ControlPaint.Light(surface,.10f) : surface);
        g.FillPath(fill,shape);
        bool focus=Focused && ShowFocusCues;
        if (focus || (Glyph==null && !primary)) {
            using var stroke=new Pen(focus ? ForeColor : FlatAppearance.BorderColor,focus ? 2 : 1);
            g.DrawPath(stroke,shape);
        }
        var text=Rectangle.Inflate(box,-5,0);
        if (Glyph!=null) {
            int side=(int)(25*scale);
            var tile=new Rectangle((int)(10*scale),(Height-side)/2,side,side);
            using var iconBackground=new SolidBrush(GlyphColor);
            using var tileShape=new GraphicsPath();
            tileShape.AddRoundedRectangle(tile,new Size(side/2,side/2));
            g.FillPath(iconBackground,tileShape);
            using var font=new Font("Segoe Fluent Icons",10.5f);
            TextRenderer.DrawText(g,Glyph,font,tile,Color.White,TextFormatFlags.NoPadding|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            text.X=tile.Right+(int)(10*scale);
            text.Width=box.Right-text.X-3;
        }
        Color ink=primary ? Color.White : Enabled ? ForeColor : SystemColors.GrayText;
        TextRenderer.DrawText(g,Text,Font,text,ink,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|
            (Glyph!=null ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter));
    }
}

internal sealed class StudioSwitch : CheckBox
{
    public StudioSwitch() { AutoSize=true; Cursor=Cursors.Hand; Margin=new(0,6,0,6); }
    public override Size GetPreferredSize(Size proposedSize) {
        var size=base.GetPreferredSize(proposedSize);
        return new(size.Width+DeviceDpi*32/96,Math.Max(size.Height,DeviceDpi*24/96));
    }
    protected override void OnPaint(PaintEventArgs e) {
        if(SystemInformation.HighContrast){base.OnPaint(e);return;}
        int h=DeviceDpi*20/96;
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        var track=new Rectangle(1,(Height-h)/2,h*18/10,h);
        using var path=new GraphicsPath();
        path.AddRoundedRectangle(track,new Size(h,h));
        using var fill=new SolidBrush(Checked ? Color.FromArgb(44,167,102) : Color.FromArgb(125,137,156));
        g.FillPath(fill,path);
        g.FillEllipse(Brushes.White,Checked ? track.Right-h+2 : track.Left+2,track.Top+2,h-4,h-4);
        var bounds=new Rectangle(track.Right+8,0,Width-track.Right-8,Height);
        TextRenderer.DrawText(g,Text,Font,bounds,Enabled?ForeColor:SystemColors.GrayText,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
        if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,bounds,ForeColor,BackColor);
    }
}
