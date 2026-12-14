using System.Drawing.Drawing2D;

namespace TabletPen;

internal sealed class TransportStrip : Control
{
    private (string Pen, string Mirror,string Wifi) links=("","","");
    internal TransportStrip() {
        SetStyle(ControlStyles.SupportsTransparentBackColor,true);
        BackColor=Color.Transparent; DoubleBuffered=ResizeRedraw=true;
        Height=39; Margin=new(0,7,0,0);
    }
    internal void UpdateLinks(string pen,string mirror,string wifi) {
        if(links==(pen,mirror,wifi))return;
        links=(pen,mirror,wifi);
        AccessibleName=$"Pen {pen}, mirror {mirror}, Wi-Fi {wifi}";
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using var separator=new Pen(Color.FromArgb(54,ForeColor));
        using var bold=new Font("Segoe UI Semibold",9.5f);
        using var label=new Font("Segoe UI",9.5f);
        bool day=ForeColor.GetBrightness()<.5;
        Color secondary=SystemInformation.HighContrast?ForeColor:day?Color.FromArgb(53,71,106):Color.FromArgb(207,223,255);
        int step=Width/3, s=DeviceDpi*25/96;
        void Item(int index,string glyph,string name,string value) {
            int x=step*index;
            if(index>0) g.DrawLine(separator,x,Height/4,x,3*Height/4);
            bool active=value is "USB" or "Wi-Fi" or "Paired";
            var accent=active&&!SystemInformation.HighContrast?(day?Color.FromArgb(0,104,95):Color.FromArgb(101,255,204)):secondary;
            int left=x+(index>0?s/2:0);
            StudioPaint.Glyph(g,glyph,new(left,0,s,Height),accent,12);
            var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine;
            var rect=new Rectangle(left+s+s/4,0,step-s*2,Height);
            TextRenderer.DrawText(g,name,label,rect,secondary,flags);
            rect.X+=TextRenderer.MeasureText(g,name,label,Size.Empty,flags).Width+s/4;
            TextRenderer.DrawText(g,value,bold,rect,ForeColor,flags);
        }
        Item(0,"\uED63","Pen",links.Pen);Item(1,"\uE7F4","Mirror",links.Mirror);Item(2,"\uE701","Wi-Fi",links.Wifi);
    }
}

internal sealed class CurveChart : Control
{
    private readonly NumericUpDown[] levels;
    internal CurveChart(NumericUpDown[] values) {
        levels=values;
        SetStyle(ControlStyles.SupportsTransparentBackColor,true);
        BackColor=Color.Transparent; DoubleBuffered=ResizeRedraw=true;
        Height=152; Margin=new(0,7,0,8); AccessibleRole=AccessibleRole.Graphic;
        foreach(var level in levels) level.ValueChanged+=(_,_)=>Invalidate();
        levels[0].EnabledChanged+=(_,_)=>Invalidate();
        AccessibleName="Pressure response from 0 to 100 percent";
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        float s=DeviceDpi/96f, x=41*s,y=11*s,w=Width-x-14*s,h=Height-y-14*s;
        if(w<=0 || h<=0)return;
        if(!levels[0].Enabled) {
            TextRenderer.DrawText(g,"Connect your tablet to preview the pressure curve.",Font,ClientRectangle,ForeColor,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.WordBreak);
            return;
        }
        using var grid=new Pen(Color.FromArgb(45,ForeColor));
        using var guide=new Pen(Color.FromArgb(120,ForeColor),s){DashStyle=DashStyle.Dash};
        using var label=new Font("Segoe UI",9f);
        var points=new PointF[5];
        for(int i=0;i<=4;i++) {
            float xx=x+w*i/4f, yy=y+h-h*i/4f;
            g.DrawLine(grid,xx,y,xx,y+h);
            g.DrawLine(grid,x,yy,x+w,yy);
            if(i%2==0)TextRenderer.DrawText(g,$"{25*i}%",label,new Rectangle(0,(int)(yy-12*s),(int)(x-6*s),(int)(24*s)),
                ForeColor,TextFormatFlags.VerticalCenter|TextFormatFlags.Right|TextFormatFlags.NoPadding);
            points[i]=new(xx,i==0||i==4?yy:y+h-h*(float)levels[i-1].Value/100);
        }
        g.DrawLine(guide,points[0],points[4]);
        bool day=ForeColor.GetBrightness()<.5;
        var tint=SystemInformation.HighContrast?ForeColor:day?Color.FromArgb(0,91,234):Color.FromArgb(75,230,255);
        using var area=new LinearGradientBrush(ClientRectangle,Color.FromArgb(100,tint),Color.FromArgb(4,tint),90f);
        g.FillPolygon(area,[..points,new PointF(x+w,y+h)]);
        using var curve=new Pen(tint,3*s){LineJoin=LineJoin.Round};
        g.DrawLines(curve,points);
        foreach(var pt in points) {
            g.FillEllipse(Brushes.White,pt.X-5*s,pt.Y-5*s,10*s,10*s);
            g.DrawEllipse(curve,pt.X-5*s,pt.Y-5*s,10*s,10*s);
        }
    }
}
