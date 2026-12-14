using System.Drawing.Drawing2D;

namespace TabletPen;

internal static class StudioPaint
{
    internal static Color Mix(Color a,Color b,float t)=>Color.FromArgb(
        (int)(a.R+(b.R-a.R)*t),(int)(a.G+(b.G-a.G)*t),(int)(a.B+(b.B-a.B)*t));
    internal static void Capsule(Graphics g,Rectangle rect,Color top,Color bottom,Color edge) {
        if(rect.Width<rect.Height || rect.Height<2)return;
        using var outline=new GraphicsPath();
        outline.AddRoundedRectangle(rect,new Size(rect.Height,rect.Height));
        using var fill=new LinearGradientBrush(rect,top,bottom,90f);
        g.FillPath(fill,outline);
        using var rim=new LinearGradientBrush(rect,edge,Color.FromArgb(edge.A/4,edge),78f);
        using var line=new Pen(rim,1.2f);
        g.DrawPath(line,outline);
    }
    internal static void Glyph(Graphics g,string glyph,Rectangle rect,Color ink,float size) {
        using var symbol=new Font("Segoe Fluent Icons",size);
        TextRenderer.DrawText(g,glyph,symbol,rect,ink,TextFormatFlags.NoPadding|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
    }
}

internal sealed class PressureMeter : Control
{
    private int value;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int Value {
        set { if (this.value!=value) { this.value=value; Invalidate(); } }
    }
    public PressureMeter() {
        SetStyle(ControlStyles.SupportsTransparentBackColor,true);
        BackColor=Color.Transparent;DoubleBuffered=true; ResizeRedraw=true;
    }
    protected override void OnPaint(PaintEventArgs e) {
        if (Height<2 || Width<Height) return;
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using var bar=new GraphicsPath();
        bar.AddRoundedRectangle(new(0,0,Width-1,Height-1),new Size(Height-1,Height-1));
        using var track=new SolidBrush(Color.FromArgb(40,ForeColor));
        g.FillPath(track,bar);
        g.SetClip(bar);
        using var fill=new LinearGradientBrush(ClientRectangle,ForeColor.GetBrightness()<.5?Color.RoyalBlue:Color.Aqua,Color.FromArgb(164,87,255),0f);
        g.FillRectangle(fill,0,0,Width*value/1024,Height);
    }
}

internal sealed class SegmentedTrack : FlowLayoutPanel
{
    internal SegmentedTrack(Button[] choices) {
        DoubleBuffered=true; BackColor=Color.Transparent; AutoSize=true; AutoSizeMode=AutoSizeMode.GrowAndShrink;
        WrapContents=false; Padding=new Padding(3); Margin=new(0,3,0,6);
        foreach(StudioButton button in choices) {
            button.AutoSize=false;button.Segment=true;button.Size=new(116,34);button.Margin=Padding.Empty;
            Controls.Add(button);
        }
    }
    protected override void OnPaintBackground(PaintEventArgs e) {
        base.OnPaintBackground(e);
        if(SystemInformation.HighContrast)return;
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        int shade=ForeColor.GetBrightness()<.5f?26:74;
        StudioPaint.Capsule(e.Graphics,new Rectangle(1,1,Width-3,Height-3),
            Color.FromArgb(shade,1,12,46),Color.FromArgb(shade-10,1,14,48),Color.FromArgb(47,Color.White));
    }
}

internal sealed class StudioButton : Button
{
    internal string? Glyph=null;
    internal bool Primary, Selected=false, Segment=false;
    private bool down,hover;
    private float press,heat;
    private System.Windows.Forms.Timer? transition;
    public StudioButton() {
        SetStyle(ControlStyles.SupportsTransparentBackColor,true);
        DoubleBuffered=true; BackColor=Color.Transparent; UseVisualStyleBackColor=false;
        Cursor=Cursors.Hand;
    }
    private void Animate() {
        if(SystemInformation.HighContrast || !SystemInformation.IsMenuAnimationEnabled) {
            press=down?1:0;heat=hover?1:0;Invalidate();return;
        }
        if(transition==null) {
            transition=new System.Windows.Forms.Timer{Interval=15};
            transition.Tick+=(_,_)=>{
                float p=down?1:0,h=hover?1:0;
                press+=(p-press)*.54f; heat+=(h-heat)*.38f;
                if(Math.Abs(press-p)+Math.Abs(heat-h)<.04f) {
                    transition.Stop();press=p;heat=h;
                }
                Invalidate();
            };
        }
        transition.Start();
    }
    protected override void Dispose(bool disposing) { if(disposing)transition?.Dispose(); base.Dispose(disposing); }
    protected override void OnMouseEnter(EventArgs e) { hover=true;Animate();base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover=false;Animate();base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down=true;Animate();base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down=false;Animate();base.OnMouseUp(e); }
    protected override void OnMouseCaptureChanged(EventArgs e) { down=false;Animate();base.OnMouseCaptureChanged(e); }

    protected override void OnPaint(PaintEventArgs e) {
        if (SystemInformation.HighContrast || Width < 8 || Height < 8) { base.OnPaint(e); return; }
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        float scale=DeviceDpi/96f;
        int inset=(int)Math.Round(press*2*scale);
        var box=new Rectangle(1+inset,1+inset,Width-3-inset*2,Height-3-inset*2);
        bool light=ForeColor.GetBrightness()<.5;
        bool primary=Primary && Enabled;
        Color ink=ForeColor;
        var edge=Color.FromArgb(light?190:72,Color.White);
        int warmth=(int)(heat*24);
        if(primary) {
            StudioPaint.Capsule(g,box,Color.FromArgb(24+warmth,137+warmth,255),Color.FromArgb(4,92,238),Color.FromArgb(187,199,246,255));
            ink=Color.White;
        } else if(Selected) {
            if(light || Segment) {
                StudioPaint.Capsule(g,box,Color.White,Color.FromArgb(233,241,255),Color.White);
                ink=Color.FromArgb(9,42,92);
            } else StudioPaint.Capsule(g,box,Color.FromArgb(82+warmth,Color.White),Color.FromArgb(39,185,211,255),Color.FromArgb(146,Color.White));
        } else if(Glyph==null && !Segment) {
            int alpha=Enabled?(light?178:44)+warmth:(light?97:18);
            StudioPaint.Capsule(g,box,Color.FromArgb(alpha,Color.White),Color.FromArgb(alpha*2/3,Color.White),edge);
        } else if(heat>0) {
            int alpha=(int)(heat*(light?97:30));
            StudioPaint.Capsule(g,box,Color.FromArgb(alpha,Color.White),Color.FromArgb(alpha,Color.White),Color.Transparent);
        }
        if(Focused && ShowFocusCues) {
            using var focus=new Pen(light?Color.RoyalBlue:Color.Aqua,1.5f*scale);
            g.DrawRoundedRectangle(focus,box,new Size(box.Height,box.Height));
        }
        if(!Enabled)ink=light?Color.FromArgb(95,108,135):Color.FromArgb(166,181,210);
        Rectangle text=box;
        if(Glyph!=null) {
            int side=(int)(26*scale);
            var tile=new Rectangle(box.Left+(int)(13*scale),box.Top+(box.Height-side)/2,side,side);
            StudioPaint.Glyph(g,Glyph,tile,Selected&&light?Color.RoyalBlue:ink,14f);
            text.X=tile.Right+(int)(9*scale);text.Width=box.Right-text.X-2;
        }
        TextRenderer.DrawText(g,Text,Font,text,ink,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|
            TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|(Glyph!=null?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter));
    }
}

internal sealed class StudioSwitch : CheckBox
{
    public StudioSwitch() { AutoSize=false; Cursor=Cursors.Hand; Margin=Padding.Empty; Height=44; DoubleBuffered=true; BackColor=Color.Transparent; }
    protected override void OnPaint(PaintEventArgs e) {
        if(SystemInformation.HighContrast){base.OnPaint(e);return;}
        int h=DeviceDpi*25/96;
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        var track=new Rectangle(Width-h*18/10-2,(Height-h)/2,h*18/10,h);
        var color=Checked ? Color.FromArgb(27,197,108) : Color.FromArgb(120,132,157);
        StudioPaint.Capsule(g,track,ControlPaint.Light(color,.18f),color,Color.FromArgb(116,Color.White));
        int x=Checked?track.Right-h+2:track.Left+2;
        using var shade=new SolidBrush(Color.FromArgb(53,Color.Black));
        g.FillEllipse(shade,x-1,track.Top+3,h-2,h-3);
        g.FillEllipse(Brushes.White,x,track.Top+2,h-4,h-4);
        var bounds=new Rectangle(0,0,track.Left-8,Height);
        TextRenderer.DrawText(g,Text,Font,bounds,Enabled?ForeColor:SystemColors.GrayText,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
        if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,bounds,ForeColor,BackColor);
    }
}
