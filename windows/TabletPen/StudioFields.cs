using System.Drawing.Drawing2D;

namespace TabletPen;

// Keep the native list, keyboard handling and accessibility object. Only the
// closed face is custom drawn. The selection popup follows the system theme.
internal sealed class StudioChoice : ComboBox
{
    internal StudioChoice() {
        DropDownStyle=ComboBoxStyle.DropDownList; FlatStyle=FlatStyle.Flat;
        DrawMode=DrawMode.OwnerDrawFixed;
        ItemHeight=DeviceDpi*30/96;
        SetStyle(ControlStyles.UserPaint|ControlStyles.SupportsTransparentBackColor,true);
        Cursor=Cursors.Hand;
    }
    protected override void OnDpiChangedAfterParent(EventArgs e) {
        base.OnDpiChangedAfterParent(e); ItemHeight=DeviceDpi*30/96;
    }
    protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnDrawItem(DrawItemEventArgs e) {
        if(e.Index<0)return;
        bool selected=e.State.HasFlag(DrawItemState.Selected);
        bool day=ForeColor.GetBrightness()<.5;
        var back=selected?SystemColors.Highlight:SystemInformation.HighContrast?SystemColors.Window:
            day?Color.White:Color.FromArgb(28,44,78);
        using var background=new SolidBrush(back);
        e.Graphics.FillRectangle(background,e.Bounds);
        TextRenderer.DrawText(e.Graphics,GetItemText(Items[e.Index]),Font,Rectangle.Inflate(e.Bounds,-5,0),
            selected?SystemColors.HighlightText:ForeColor,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
        e.DrawFocusRectangle();
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        bool day=ForeColor.GetBrightness()<.5,high=SystemInformation.HighContrast;
        Color ink=Enabled||high?ForeColor:day?Color.FromArgb(82,97,129):Color.FromArgb(176,191,220);
        int s=DeviceDpi*12/96;
        var box=new Rectangle(1,1,Width-3,Height-3);
        if(box.Height<=0)return;
        var face=high?SystemColors.Window:day?Color.FromArgb(200,Color.White):Color.FromArgb(78,4,12,42);
        var border=high?SystemColors.WindowText:Color.FromArgb(103,Color.White);
        StudioPaint.Capsule(g,box,face,face,border);
        if(Focused) {
            using var focus=new Pen(high?SystemColors.Highlight:day?Color.RoyalBlue:Color.DeepSkyBlue,2);
            g.DrawRoundedRectangle(focus,box,new Size(box.Height,box.Height));
        }
        TextRenderer.DrawText(g,GetItemText(SelectedItem),Font,new Rectangle(s,0,Width-4*s,Height),ink,
            TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
        float x=Width-s*1.65f,y=Height*.5f;
        using var pen=new Pen(ink,Math.Max(1.5f,s*.15f)){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
        foreach(int side in new[]{1,-1})
            g.DrawLines(pen,new PointF[]{new(x-s*.29f,y+side*s*.18f),new(x,y+side*s*.45f),new(x+s*.29f,y+side*s*.18f)});
    }
}

internal sealed class StudioStepper : Panel
{
    private readonly NumericUpDown number;
    private readonly Panel clip;
    private readonly Button up,down;
    internal StudioStepper(NumericUpDown editor) {
        number=editor;
        number.BorderStyle=BorderStyle.None;number.TextAlign=HorizontalAlignment.Center;
        BackColor=Color.Transparent; DoubleBuffered=true;
        clip=new Panel{BackColor=Color.Transparent};
        clip.Controls.Add(number);
        Button Step(string caption,string action) {
            var b=new StudioButton{Text=caption,AccessibleName=action+" "+number.AccessibleName,
                Segment=true,FlatStyle=FlatStyle.Flat,Font=new Font("Segoe UI",12),TabStop=false};
            b.Click+=(_,_)=>{ if(caption=="+")number.UpButton();else number.DownButton(); };
            return b;
        }
        up=Step("+","Increase");down=Step("−","Decrease");
        number.EnabledChanged+=(_,_)=>up.Enabled=down.Enabled=number.Enabled;
        number.GotFocus+=(_,_)=>Invalidate();
        number.LostFocus+=(_,_)=>Invalidate();
        Controls.AddRange([down,clip,up]);
        Size=new(113,38);
    }
    protected override void OnLayout(LayoutEventArgs e) {
        base.OnLayout(e);
        if(up==null)return;
        int d=Height-6;
        down.Bounds=new(3,3,d,d);up.Bounds=new(Width-d-3,3,d,d);
        clip.Bounds=new(d+3,(Height-number.Height)/2,Width-2*d-6,number.Height);
        number.Width=clip.Width+SystemInformation.VerticalScrollBarWidth;
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        var fill=number.BackColor;
        var border=number.ContainsFocus?Color.DeepSkyBlue:Color.FromArgb(110,Color.White);
        StudioPaint.Capsule(g,new Rectangle(1,1,Width-3,Height-3),fill,fill,border);
    }
}
