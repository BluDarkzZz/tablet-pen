using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;

namespace TabletPen;

// The backdrop is drawn once in normalized coordinates. Panels sample two levels
// of the same image, so the highlights bend at the lip and diffuse in the middle.
// No desktop capture, frame timer or work on the input / streaming threads.
internal sealed class StudioBackdrop : TableLayoutPanel
{
    internal bool Light;
    private GlassField? art;
    private Bitmap? background;
    private bool day;
    internal GlassField Art => art ??= new GlassField();
    public StudioBackdrop() { DoubleBuffered=true; ResizeRedraw=true; }
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Invalidate(true); }
    protected override void OnPaintBackground(PaintEventArgs e) {
        if(SystemInformation.HighContrast) { e.Graphics.Clear(SystemColors.Window); return; }
        if(Width<1 || Height<1)return;
        // Transparent child controls ask their parent to repaint the area
        // behind them. Scale the wallpaper once per window size and theme.
        if(background?.Size!=ClientSize || day!=Light) {
            background?.Dispose();
            background=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb);
            day=Light;
            using var canvas=Graphics.FromImage(background);
            canvas.DrawImage(Art.Image(day),ClientRectangle);
        }
        e.Graphics.DrawImageUnscaled(background,0,0);
    }
    protected override void Dispose(bool disposing) {
        if(disposing) { art?.Dispose(); background?.Dispose(); }
        base.Dispose(disposing);
    }
}

internal sealed class GlassField : IDisposable
{
    private const int W=1280,H=880;
    private readonly int[] clear=new int[W*H], frost=new int[W*H];
    private Bitmap? wallpaper;
    private bool light;

    private static float Glow(float distance) {
        float k = 1 + distance*distance;
        return 1/(k*k);
    }

    // Long curves of transmitted light, a bright caustic and a dark reverse edge.
    private static Vector3 Fold(Vector3 under,float d,Vector3 hue,Vector3 edge,float thickness) {
        float u=d/thickness;
        var c=Vector3.Lerp(under,hue,Glow(u-.53f)*.88f);
        if (u<0) return c+edge*(.28f*Glow(u*16));
        var shadow = Vector3.Lerp(c, new Vector3(9,12,84), Glow((u-.26f)*2)*.67f);
        return Vector3.Lerp(shadow,c,Math.Min(1,u*1.3f)) + edge*(.86f*Glow(u*4)+.58f*Glow(d*360));
    }
    private static int Pack(Vector3 c) {
        c=Vector3.Clamp(c,Vector3.Zero,new Vector3(255));
        return unchecked((int)0xff000000) | ((int)c.X<<16) | ((int)c.Y<<8) | (int)c.Z;
    }
    private static Vector3 Rgb(int color)=>new((color>>16)&255,(color>>8)&255,color&255);
    private static Vector3 Day(Vector3 c)=>new Vector3(104,143,206) + c*new Vector3(.93f,.44f,.19f) + new Vector3(.22f,.07f,0)*c.Y;
    internal GlassField() {
        // Small fixed texture even on 4K displays. The separable blur is reused
        // across themes, resizes and all six views.
        var tmp=new int[W*H];
        Parallel.For(0,H, y=>{
            float v=(float)y/H;
            for(int x=0;x<W;x++) {
                float u=(float)x/W, a=u-.49f;
                float curve=.62f-1.13f*a-1.94f*a*a+2.65f*a*a*a;
                var c=new Vector3(9,20,58)+new Vector3(18,63,138)*Glow((v+u*.45f-.32f)*2.2f)
                    + new Vector3(68,16,142)*Glow((v+u-1.65f)*1.8f);
                c=Fold(c,v+.14f-1.65f*(u-.52f)*(u-.52f),new(32,83,229),new(66,174,248),.20f);
                c=Fold(c,v-curve+.24f-.35f*u,new(8,60,200),new(0,186,251),.27f);
                c=Fold(c,v-curve,new(19,82,237),new(85,185,255),.21f);
                c=Fold(c,v-curve-.042f-.19f*(1-u),new(42,25,156),new(102,146,226),.21f);
                c=Fold(c,v-.83f+1.08f*(u-.25f)*(u-.25f),new(87,29,212),new(204,112,255),.27f);
                c=Fold(c,v-.93f+.82f*(u-.24f)*(u-.24f),new(34,54,185),new(95,119,255),.2f);
                c+=new Vector3(39,110,165)*Glow(3*(u-.07f))*Glow(3*(v-.93f));
                // Keep the page heading legible in both appearances.
                c*=1-.53f*Glow((u-.42f)*3.5f)*Glow(v*5);
                clear[y*W+x]=Pack(c);
            }
        });
        Blur(clear,tmp,W,H,1,W); Blur(tmp,frost,H,W,W,1);
        Blur(frost,tmp,W,H,1,W); Blur(tmp,frost,H,W,W,1);
    }
    private static void Blur(int[] src,int[] dest,int length,int lines,int dx,int dy) {
        const int radius=27;
        for(int y=0; y<lines;y++) {
            int first=y*dy;
            Vector3 total=Vector3.Zero;
            for(int i=-radius;i<radius;i++) total+=Rgb(src[first+Math.Max(0,i)*dx]);
            for(int x=0;x<length;x++) {
                total+=Rgb(src[first+Math.Min(length-1,x+radius)*dx]);
                dest[first+x*dx]=Pack(total/(radius*2+1));
                total-=Rgb(src[first+Math.Max(0,x-radius)*dx]);
            }
        }
    }
    private static Bitmap BitmapFrom(int[] pixels,int w,int h) {
        var image=new Bitmap(w,h,PixelFormat.Format32bppPArgb);
        var data=image.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,image.PixelFormat);
        try { Marshal.Copy(pixels,0,data.Scan0,w*h); }
        finally { image.UnlockBits(data); }
        return image;
    }
    internal Bitmap Image(bool useLight) {
        if(wallpaper!=null && light==useLight)return wallpaper;
        wallpaper?.Dispose();
        light=useLight;
        wallpaper=BitmapFrom(light?Array.ConvertAll(clear,p=>Pack(Day(Rgb(p)))):clear,W,H);
        return wallpaper;
    }
    internal Bitmap Lens(Rectangle bounds,Size canvas,float scale,bool day,bool hero,bool sidebar) {
        int w=bounds.Width,h=bounds.Height;
        float sx=(W-1f)/canvas.Width, sy=(H-1f)/canvas.Height;
        var pixels=System.Buffers.ArrayPool<int>.Shared.Rent(w*h);
        int Sample(float x,float y)=>Math.Clamp((int)((bounds.Top+y)*sy),0,H-1)*W+Math.Clamp((int)((bounds.Left+x)*sx),0,W-1);
        float r=Math.Min((sidebar?31:hero?29:24)*scale,Math.Min(w,h)*.48f);
        var tint=day ? new Vector3(251,253,255) : new Vector3(8,17,41);
        try {
            for(int y=0;y<h;y++) {
                float ny=y+.5f-h*.5f, dy=Math.Max(Math.Abs(ny)-h*.5f+5*scale+r,0);
                for(int x=0;x<w;x++) {
                    float nx=x+.5f-w*.5f, dx=Math.Max(Math.Abs(nx)-w*.5f+5*scale+r,0);
                    float len=MathF.Sqrt(dx*dx+dy*dy);
                    float d=(r-len)/scale;
                    int index=Sample(x,y);
                    var bg=Rgb(clear[index]);
                    if(day)bg=Day(bg);
                    if(d<0) bg*=1-.25f*Glow(d*.42f)*(.66f+dy/len*.34f);
                    if(d<=-1) { pixels[y*w+x]=Pack(bg);continue; }
                    float l=Math.Max(.01f,len);
                    float ax=MathF.CopySign(dx/l,nx), ay=MathF.CopySign(dy/l,ny);
                    float angle=.5f-.28f*ax-.38f*ay;
                    float bend=scale*(32*Glow((d-1)*.31f)+3);
                    int i=Sample(x-ax*bend,y-ay*bend);
                    var sample=Vector3.Lerp(Rgb(frost[i]),Rgb(clear[i]),.78f*Glow(d*.26f));
                    float amount=day?(hero?.5f:sidebar?.48f:.63f):(hero?.45f:sidebar?.55f:.69f);
                    if(hero) amount+=.18f*(x/(float)w-.5f);
                    if(day)sample=Day(sample);
                    var color=Vector3.Lerp(sample,tint,amount-.34f*Glow((d-1)*.4f));
                    color+=Vector3.One*((day?11:17)*(1-y/(float)h)+
                        (day?23:28)*(1-angle)*Glow((d-3)/5));
                    float shine=(.28f+.64f*angle+.22f*Math.Abs(ax*ay))*Glow((d-.68f)*1.35f);
                    color=Vector3.Lerp(color,new Vector3(255),shine);
                    pixels[y*w+x]=Pack(Vector3.Lerp(bg,color,Math.Clamp(d+.5f,0,1)));
                }
            }
            return BitmapFrom(pixels,w,h);
        } finally { System.Buffers.ArrayPool<int>.Shared.Return(pixels); }
    }
    public void Dispose()=>wallpaper?.Dispose();
}

internal sealed class GlassLayer : IDisposable
{
    private Bitmap? lens;
    private (Rectangle Bounds, Size Canvas, int Dpi, bool Day, bool Hero) key;
    internal void Paint(Control owner, Graphics g,bool hero=false) {
        Control root=owner;
        Point p=Point.Empty;
        while(root is not StudioBackdrop && root.Parent!=null) {
            p.Offset(root.Location);root=root.Parent;
        }
        if(SystemInformation.HighContrast || root is not StudioBackdrop scene ||
            root.Width<1 || root.Height<1 || owner.Width<1 || owner.Height<1) {
            g.Clear(SystemColors.Window);return;
        }
        var rect=new Rectangle(p,owner.Size);
        var next=(rect,scene.Size,owner.DeviceDpi,scene.Light,hero);
        if(lens==null || key!=next) {
            lens?.Dispose();
            lens=scene.Art.Lens(rect,scene.Size,owner.DeviceDpi/96f,scene.Light,hero,owner is GlassSidebar);
            key=next;
        }
        g.DrawImageUnscaled(lens,0,0);
    }
    public void Dispose()=>lens?.Dispose();
}

internal sealed class GlassSidebar : TableLayoutPanel
{
    private readonly GlassLayer layer=new();
    public GlassSidebar() { DoubleBuffered=true; ResizeRedraw=true; }
    protected override void OnPaintBackground(PaintEventArgs e)=>layer.Paint(this,e.Graphics);
    protected override void Dispose(bool disposing) { if(disposing) layer.Dispose(); base.Dispose(disposing); }
}

internal sealed class SettingsGroup : FlowLayoutPanel
{
    private readonly GlassLayer layer=new();
    internal bool Featured=false;
    public SettingsGroup() {
        DoubleBuffered=true; ResizeRedraw=true;
        AutoSize=true; AutoSizeMode=AutoSizeMode.GrowAndShrink;
        FlowDirection=FlowDirection.TopDown; WrapContents=false;
        Padding=new(26,15,26,15); Margin=new(0,0,0,5);
    }
    protected override void OnPaintBackground(PaintEventArgs e)=>layer.Paint(this,e.Graphics,Featured);
    protected override void OnLocationChanged(EventArgs e) { base.OnLocationChanged(e); Invalidate(true); }
    protected override void Dispose(bool disposing) { if(disposing) layer.Dispose(); base.Dispose(disposing); }
}
