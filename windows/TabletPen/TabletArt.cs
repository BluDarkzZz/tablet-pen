using System.Drawing.Drawing2D;

namespace TabletPen;

internal sealed class TabletArt : Control
{
    internal bool Mark;
    public TabletArt() {
        SetStyle(ControlStyles.SupportsTransparentBackColor,true);
        BackColor=Color.Transparent; DoubleBuffered=true; ResizeRedraw=true;
        AccessibleRole=AccessibleRole.Graphic;
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.PixelOffsetMode=PixelOffsetMode.HighQuality;
        if(Mark) {
            g.ScaleTransform(Width/48f,Height/48f);
            using var tile=new GraphicsPath();
            tile.AddRoundedRectangle(new(1,1,46,46),new Size(25,25));
            using var blue=new LinearGradientBrush(new Rectangle(0,0,48,48),Color.FromArgb(55,215,255),Color.FromArgb(76,46,239),60);
            g.FillPath(blue,tile);
            using var rim=new Pen(Color.FromArgb(160,Color.White),1.2f);
            g.DrawPath(rim,tile);
            using var nib=new GraphicsPath();
            nib.AddPolygon(new PointF[]{new(10,38),new(14,20),new(24,16),new(32,24),new(28,34)});
            nib.AddPolygon(new PointF[]{new(25,14),new(31,8),new(40,17),new(34,23)});
            g.FillPath(Brushes.White,nib);
            using var groove=new Pen(Color.FromArgb(42,111,239),2);
            g.DrawLine(groove,10,38,20,28);g.FillEllipse(groove.Brush,18,25,5,5);
            return;
        }
        float factor=Math.Min(Width/226f,Height/142f);
        g.TranslateTransform((Width-226*factor)/2,(Height-142*factor)/2);g.ScaleTransform(factor,factor);
        DrawTablet(g);
    }

    private static void DrawTablet(Graphics g) {
        void Round(Rectangle rect, int corner, Brush brush) {
            using var path=new GraphicsPath();
            path.AddRoundedRectangle(rect,new Size(corner,corner));g.FillPath(brush,path);
        }
        var original=g.Save();
        g.TranslateTransform(15,18);
        g.RotateTransform(-7);
        using var tilt=new Matrix(1,0,-.14f,1,0,0);
        g.MultiplyTransform(tilt);
        for(int i=0;i<6;i++) {
            using var shadow=new SolidBrush(Color.FromArgb(22,4,14,55));
            Round(new(3-i,7-i,167+2*i,108+2*i),30,shadow);
        }
        using var metal=new LinearGradientBrush(new Rectangle(0,0,172,112),Color.Silver,Color.White,18f) {
            InterpolationColors=new ColorBlend(6) {
                Colors=[Color.White,Color.SlateGray,Color.White,Color.LightSlateGray,Color.White,Color.Gray],
                Positions=[0,.07f,.45f,.83f,.96f,1]
            }
        };
        Round(new(0,1,172,113),27,metal);
        Round(new(0,0,172,112),27,Brushes.White);
        Round(new(1,1,170,110),26,Brushes.Black);
        var screenState=g.Save();
        PaintScreen(g,new(7,7,158,98),17);
        g.Restore(screenState);
        g.FillEllipse(Brushes.DimGray,84,2,3,3);
        // Tapered painted flourish ending at the stylus tip.
        using var ink=new GraphicsPath();
        ink.AddBezier(17,82,69,71,127,14,91,24);
        ink.AddBezier(91,24,53,36,20,109,108,62);
        ink.AddBezier(108,62,124,54,87,85,132,76);
        ink.AddBezier(132,76,100,80,129,46,105,58);
        ink.AddBezier(105,58,36,93,72,35,94,29);
        ink.AddBezier(94,29,108,24,63,70,17,82);
        g.FillPath(Brushes.White,ink);
        g.Restore(original);
        g.TranslateTransform(136,78); g.RotateTransform(42);
        for(int j=2;j<=7;j++){
            using var shadow=new SolidBrush(Color.FromArgb(22,0,0,40));
            Round(new(-3,-95+j,11,90),11,shadow);
        }
        using var satin=new LinearGradientBrush(new Rectangle(-5,-105,10,110),Color.Silver,Color.White,0f) {
            InterpolationColors=new ColorBlend(5) { Colors=[Color.LightSlateGray,Color.White,Color.White,Color.Gainsboro,Color.SlateGray],Positions=[0,.15f,.48f,.81f,1] }
        };
        Round(new(-5,-99,10,91),10,satin);
        g.FillPolygon(satin,new Point[]{new(-5,-12),new(0,1),new(5,-12)});
        g.DrawLine(Pens.Silver,-4,-89,4,-89);
        g.DrawLine(Pens.Silver,-4,-12,4,-12);
        g.FillEllipse(Brushes.White,-1,-2,2,3);
    }
    internal static void PaintScreen(Graphics g, Rectangle screen, int corner) {
        using var edge=new GraphicsPath();
        edge.AddRoundedRectangle(screen,new Size(corner,corner));
        g.SetClip(edge,CombineMode.Intersect);
        g.TranslateTransform(screen.X,screen.Y);
        g.ScaleTransform(screen.Width/160f,screen.Height/100f);
        using var sky=new LinearGradientBrush(new Rectangle(-1,-1,162,102),Color.FromArgb(20,12,92),Color.FromArgb(0,180,255),70f);
        g.FillRectangle(sky,-1,-1,162,102);
        void Wave(int start, int y1, int y2, int end,Color glow,Color bright,Color dark,float a) {
            using var shape=new GraphicsPath();
            shape.AddBezier(-2,start,64,y1,91,y2,162,end);
            shape.AddLine(162,103,-2,103); shape.CloseFigure();
            using var wave=new LinearGradientBrush(new Rectangle(-3,-3,168,106),bright,dark,a){
                InterpolationColors=new ColorBlend(4) { Colors=[glow,bright,dark,glow], Positions=[0,.35f,.7f,1] }
            };
            g.FillPath(wave,shape);
            using var rim=new Pen(Color.FromArgb(160,glow),1.5f);g.DrawPath(rim,shape);
        }
        Wave(18,104,-46,21,Color.Aqua,Color.FromArgb(0,199,254),Color.FromArgb(15,45,206),24f);
        Wave(55,79,-23,3,Color.AliceBlue,Color.FromArgb(8,114,255),Color.FromArgb(12,21,139),65f);
        Wave(53,136,8,7,Color.FromArgb(214,168,255),Color.FromArgb(98,68,252),Color.FromArgb(29,4,103),5f);
        Wave(99,78,99,26,Color.Pink,Color.FromArgb(221,62,244),Color.FromArgb(97,24,201),17f);
        Wave(126,69,133,47,Color.LightPink,Color.FromArgb(102,31,194),Color.FromArgb(52,43,249),24f);
    }
}
