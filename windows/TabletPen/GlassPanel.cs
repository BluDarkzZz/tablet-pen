using System.Drawing.Drawing2D;

namespace TabletPen;

// Rounded inset settings groups leave the page background visible at the corners.
internal sealed class SettingsGroup : FlowLayoutPanel
{
    internal Color Surface;
    internal bool Featured;
    public SettingsGroup() {
        DoubleBuffered = true;
        ResizeRedraw = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FlowDirection = FlowDirection.TopDown;
        WrapContents = false;
        Padding = new(18,12,18,12);
        Margin = new(0,0,0,14);
    }
    protected override void OnPaintBackground(PaintEventArgs e) {
        if (Width < 8 || Height < 8) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? BackColor);
        var box = new Rectangle(1,1,Width-3,Height-3);
        using var path = new GraphicsPath();
        int corner = Math.Min(box.Height,DeviceDpi*32/96);
        path.AddRoundedRectangle(box,new Size(corner,corner));
        using var outline = new Pen(Color.FromArgb(23,ForeColor));
        using var fill = new SolidBrush(Surface);
        g.FillPath(fill,path);
        if (Featured && !SystemInformation.HighContrast) {
            bool light=Surface.GetBrightness()>.5;
            Color[] palette=light ?
                [Color.FromArgb(209,241,255),Color.FromArgb(239,247,255),Color.FromArgb(223,222,255)] :
                [Color.FromArgb(23,69,101),Color.FromArgb(36,48,73),Color.FromArgb(62,55,101)];
            using var wash = new LinearGradientBrush(box,palette[0],palette[2],12f) {
                InterpolationColors=new ColorBlend(3) { Colors=palette,Positions=[0,.46f,1] }
            };
            g.FillPath(wash,path);
            var saved=g.Save();
            g.SetClip(path,CombineMode.Intersect);
            for(int i=0;i<3;i++) {
                using var lens=new GraphicsPath();
                lens.AddBezier(Width*.44f,Height+3, Width*.64f,Height*(.6f+i*.14f),
                    Width*.79f,Height*(1.14f+i*.08f),Width+4,Height*(.02f+i*.21f));
                lens.AddLine(Width+4,Height+4,Width*.44f,Height+4);
                using var reflection=new LinearGradientBrush(box,Color.FromArgb(0,Color.White),
                    Color.FromArgb(light?63:29,i==1?Color.MediumSlateBlue:Color.SkyBlue),25f);
                using var rim=new Pen(Color.FromArgb(light?175:38,Color.White),1.25f);
                g.FillPath(reflection,lens);
                g.DrawPath(rim,lens);
            }
            g.Restore(saved);
            using var lightEdge = new LinearGradientBrush(box,Color.FromArgb(195,Color.White),Color.FromArgb(8,Color.White),62f);
            using var edge=new Pen(lightEdge,2f);
            g.DrawPath(edge,path);
        }
        g.DrawPath(outline,path);
    }
}

// Original tablet illustration shared by the connection card and the sidebar.
internal sealed class TabletArt : Control
{
    public TabletArt() {
        SetStyle(ControlStyles.SupportsTransparentBackColor,true);
        BackColor=Color.Transparent; DoubleBuffered=true; ResizeRedraw=true;
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        float factor=Math.Min(Width/144f,Height/100f);
        g.TranslateTransform((Width-144*factor)/2,(Height-100*factor)/2);
        g.ScaleTransform(factor,factor);
        void Box(Rectangle rect,int corner, Color color) {
            using var shape=new GraphicsPath();
            shape.AddRoundedRectangle(rect,new Size(corner,corner));
            using var b=new SolidBrush(color);
            g.FillPath(b,shape);
        }
        Box(new(7,12,116,81),24,Color.FromArgb(30,20,38,76));
        Box(new(6,6,118,83),24,Color.FromArgb(132,143,160));
        Box(new(8,8,114,79),20,Color.FromArgb(17,21,30));
        var save=g.Save();
        var screen=new Rectangle(12,12,106,71);
        using var border=new GraphicsPath();
        border.AddRoundedRectangle(screen,new Size(14,14));
        g.SetClip(border);
        using var sky=new LinearGradientBrush(screen,Color.FromArgb(130,215,255),Color.FromArgb(233,223,255),38f);
        g.FillRectangle(sky,screen);
        void Fold(int y, int a, int b, int c, int d, int end,Color from,Color to) {
            using var shape=new GraphicsPath();
            shape.AddBezier(10,y,a,b,c,d,120,end);
            shape.AddLine(120,86,10,86); shape.CloseFigure();
            using var wave=new LinearGradientBrush(new Rectangle(10,Math.Min(y,end),110,88-Math.Min(y,end)),from,to,87f);
            g.FillPath(wave,shape);
            using var edge=new Pen(Color.FromArgb(155,Color.White),.65f);
            g.DrawPath(edge,shape);
        }
        Fold(13,42,99,84,65,10,Color.White,Color.FromArgb(5,68,245));
        Fold(23,41,101,98,63,19,Color.FromArgb(99,226,255),Color.FromArgb(22,31,182));
        Fold(36,38,100,103,59,28,Color.White,Color.FromArgb(12,105,251));
        Fold(75,48,45,88,101,42,Color.FromArgb(231,229,255),Color.FromArgb(106,63,251));
        Fold(86,45,51,86,99,59,Color.FromArgb(216,208,255),Color.FromArgb(75,74,235));
        g.Restore(save);
        g.TranslateTransform(103,51);g.RotateTransform(37);g.TranslateTransform(-103,-51);
        Box(new(100,5,10,76),8,Color.FromArgb(56,26,47,89));
        Box(new(99,3,8,76),8,Color.FromArgb(148,165,189));
        Box(new(99,3,7,74),7,Color.White);
        g.FillPolygon(Brushes.White,new Point[]{new(99,75),new(103,87),new(107,75)});
        g.FillEllipse(Brushes.SlateGray,102,85,2,3);
    }
}

internal sealed class PressureMeter : Control
{
    private int value;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int Value {
        set { if (this.value!=value) { this.value=value; Invalidate(); } }
    }
    public PressureMeter() { DoubleBuffered=true; ResizeRedraw=true; }
    protected override void OnPaint(PaintEventArgs e) {
        if (Height<2 || Width<Height) return;
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using var bar=new GraphicsPath();
        bar.AddRoundedRectangle(new(0,0,Width-1,Height-1),new Size(Height-1,Height-1));
        using var track=new SolidBrush(Color.FromArgb(30,ForeColor));
        g.FillPath(track,bar);
        g.SetClip(bar);
        using var fill=new LinearGradientBrush(ClientRectangle,Color.DodgerBlue,Color.MediumSlateBlue,0f);
        g.FillRectangle(fill,0,0,Width*value/1024,Height);
    }
}
internal sealed class StudioButton : Button
{
    internal string? Glyph;
    internal Color GlyphColor;
    internal bool Primary;
    internal bool Selected;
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
        int radius=Math.Min(box.Height,(int)((Glyph==null?34:24)*scale));
        shape.AddRoundedRectangle(box,new Size(radius,radius));
        bool hover=Enabled && ClientRectangle.Contains(PointToClient(MousePosition));
        bool primary=Primary && Enabled;
        Color surface=primary || Selected ? Color.FromArgb(0,105,230) : BackColor;
        if (Glyph==null || Selected || hover || pressed) {
            if (pressed) surface=ControlPaint.Dark(surface,.08f);
            else if (hover) surface=ControlPaint.Light(surface,.12f);
            bool blue=primary || Selected;
            var bright=ControlPaint.Light(surface,blue?.20f:.10f);
            using var fill=new LinearGradientBrush(box,bright,surface,90f);
            g.FillPath(fill,shape);
            using var sheen=new LinearGradientBrush(box,Color.FromArgb(blue?100:55,Color.White),
                Color.FromArgb(28,Color.Black),90f);
            using var lip=new Pen(sheen,1f);
            g.DrawPath(lip,shape);
        }
        bool focus=Focused && ShowFocusCues;
        if (focus) {
            using var stroke=new Pen(ForeColor,2);
            g.DrawPath(stroke,shape);
        }
        var text=Rectangle.Inflate(box,-5,0);
        if (Glyph!=null) {
            int side=(int)(25*scale);
            var tile=new Rectangle((int)(10*scale),(Height-side)/2,side,side);
            using var iconBackground=new LinearGradientBrush(tile,
                Selected ? Color.FromArgb(86,Color.White) : ControlPaint.Light(GlyphColor,.25f),
                Selected ? Color.FromArgb(26,Color.White) : GlyphColor,90f);
            using var tileShape=new GraphicsPath();
            tileShape.AddRoundedRectangle(tile,new Size(side/2,side/2));
            g.FillPath(iconBackground,tileShape);
            using var font=new Font("Segoe Fluent Icons",10.5f);
            TextRenderer.DrawText(g,Glyph,font,tile,Color.White,TextFormatFlags.NoPadding|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            text.X=tile.Right+(int)(10*scale);
            text.Width=box.Right-text.X-3;
        }
        Color ink=primary || Selected ? Color.White : Enabled ? ForeColor : SystemColors.GrayText;
        TextRenderer.DrawText(g,Text,Font,text,ink,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|
            (Glyph!=null ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter));
    }
}

internal sealed class StudioSwitch : CheckBox
{
    public StudioSwitch() { AutoSize=false; Cursor=Cursors.Hand; Margin=Padding.Empty; Height=45; }
    public override Size GetPreferredSize(Size proposedSize) {
        var size=base.GetPreferredSize(proposedSize);
        return new(size.Width+DeviceDpi*32/96,Math.Max(size.Height,DeviceDpi*24/96));
    }
    protected override void OnPaint(PaintEventArgs e) {
        if(SystemInformation.HighContrast){base.OnPaint(e);return;}
        int h=DeviceDpi*20/96;
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        var track=new Rectangle(Width-h*18/10-2,(Height-h)/2,h*18/10,h);
        using var path=new GraphicsPath();
        path.AddRoundedRectangle(track,new Size(h,h));
        using var fill=new SolidBrush(Checked ? Color.FromArgb(32,185,100) : Color.FromArgb(120,133,155));
        g.FillPath(fill,path);
        g.FillEllipse(Brushes.White,Checked ? track.Right-h+2 : track.Left+2,track.Top+2,h-4,h-4);
        var bounds=new Rectangle(0,0,track.Left-8,Height);
        TextRenderer.DrawText(g,Text,Font,bounds,Enabled?ForeColor:SystemColors.GrayText,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
        if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,bounds,ForeColor,BackColor);
    }
}
