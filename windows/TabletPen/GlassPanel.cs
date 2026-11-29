using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace TabletPen;

// Static chrome, painted only when a control is exposed or resized.
internal sealed class GlassPanel : Panel
{
    internal bool Light;
    internal bool Hero;
    public GlassPanel() { DoubleBuffered=true; ResizeRedraw=true; }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (Width < 5 || Height < 5) return;
        e.Graphics.Clear(BackColor);
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        var bounds=new Rectangle(1,1,Width-3,Height-3);
        using var outline=new GraphicsPath();
        int r=Math.Min(Math.Min(bounds.Width,bounds.Height),Math.Max(8,DeviceDpi*28/96));
        outline.AddArc(bounds.Left,bounds.Top,r,r,180,90);outline.AddArc(bounds.Right-r,bounds.Top,r,r,270,90);
        outline.AddArc(bounds.Right-r,bounds.Bottom-r,r,r,0,90);outline.AddArc(bounds.Left,bounds.Bottom-r,r,r,90,90);outline.CloseFigure();
        Color[] colors = Light
            ? [Color.FromArgb(244,252,252),Color.FromArgb(217,234,240),Color.FromArgb(222,218,242)]
            : [Color.FromArgb(31,60,75),Color.FromArgb(24,39,57),Color.FromArgb(55,49,85)];
        if (SystemInformation.HighContrast) colors=[SystemColors.Window,SystemColors.Window,SystemColors.Window];
        using var wash=new LinearGradientBrush(bounds,colors[0],colors[2],18f) {
            InterpolationColors=new ColorBlend(3){Colors=colors,Positions=[0,.62f,1]} };
        e.Graphics.FillPath(wash,outline);
        var save=e.Graphics.Save();
        e.Graphics.SetClip(outline);
        if (Hero && !SystemInformation.HighContrast) {
            // A static refraction contour on the far edge of the header.
            for(int i=0;i<3;i++) {
                using var edge=new Pen(Color.FromArgb(Light?48:62,Light?Color.Teal:Color.PaleTurquoise),1f);
                var arc=new RectangleF(Width*.75f+i*11,-Height*.98f+i*7,Width*.38f,Height*2.38f);
                e.Graphics.DrawArc(edge,arc,65,199);
            }
        }
        e.Graphics.Restore(save);
        using var rim=new Pen(SystemInformation.HighContrast?SystemColors.WindowText:Light?Color.FromArgb(172,198,209):Color.FromArgb(96,129,151));
        e.Graphics.DrawPath(rim,outline);
    }
}
