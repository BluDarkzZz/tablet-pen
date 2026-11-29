using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using TabletPen;

internal static class MirrorCheck
{
    [DllImport("user32")] private static extern nint WindowFromPoint(Point p);
    internal static void Run(string ffmpeg)
    {
        Exception? failure = null;
        var thread = new Thread(() => {
            try {
                Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
                var screen = Screen.PrimaryScreen!;
                var points = new List<Point>();
                using var form = new AlignmentTest(screen.Bounds, line => {
                    if (!line.StartsWith("Calibration WM_POINTERDOWN ")) return;
                    var xy = line.Split(' ')[^1].Split(','); points.Add(new(int.Parse(xy[0]),int.Parse(xy[1])));
                }) { TopMost = true };
                form.Shown += async (_,_) => {
                    try { await Check(screen,form,points,ffmpeg); } catch (Exception e) { failure=e; }
                    finally { form.Close(); }
                };
                Application.Run(form);
            } catch (Exception e) { failure=e; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failure != null) throw new InvalidOperationException("Live mirror check failed",failure);
    }
    private static async Task Check(Screen screen, AlignmentTest form, List<Point> points, string ffmpeg)
    {
        var capture = MonitorCapture.Find(screen.DeviceName) with { Ffmpeg=ffmpeg };
        var mapping = new Mapping(screen.Bounds,SystemInformation.VirtualScreen.Location);
        using var listener = new TcpListener(IPAddress.Loopback,0); listener.Start();
        var end = (IPEndPoint)listener.LocalEndpoint;
        using var peer = new TcpClient(); await peer.ConnectAsync(end); using var host = await listener.AcceptTcpClientAsync();
        using var pen = new TcpClient(); await pen.ConnectAsync(end); using var penHost = await listener.AcceptTcpClientAsync();
        listener.Stop(); pen.NoDelay = true;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token = timeout.Token; var state = new MirrorState();
        var videoServer = Task.Run(() => new VideoServer(screen.DeviceName,state).ServeNegotiated(host.GetStream(),capture,token));
        var penServer = Task.Run(() => {
            try { PenServer.Serve(penHost,penHost.GetStream(),mapping,()=>false,false,state); } catch (EndOfStreamException) { }
        });
        var video = peer.GetStream(); var input = pen.GetStream();
        using var heartbeat = new System.Windows.Forms.Timer { Interval = 300 };
        heartbeat.Tick += (_,_) => input.Write(new byte[64]);
        try {
            byte[] prefix = new byte[16]; await video.ReadExactlyAsync(prefix,token);
            await input.WriteAsync(Sample.HelloV4.ToArray(),token);
            byte[] hello = new byte[9]; await input.ReadExactlyAsync(hello,token);
            if (!hello.AsSpan(0,8).SequenceEqual(Sample.HelloV4)) throw new IOException("Pen v4 hello mismatch");
            heartbeat.Start();
            var desk = capture.Desktop;
            for (int mode=0;mode<3;mode++) {
                var region = new Rectangle(desk.Width/5,desk.Height/6,desk.Width/2,desk.Height*2/3);
                int[] a=[mode+1,2800,1840,400,60000,1,0,0,0,0,2800,1700,mode,region.X,region.Y,region.Width,region.Height,
                    1280,720,60,2,2,8192,8192,1,1];
                var g = MirrorGeometry.Read(a,desk,capture.RefreshHz);
                a[17]=Math.Min(1280,(int)Math.Round(720.0*g.Crop.Width/g.Crop.Height/2)*2);
                a[18]=Math.Min(720,(int)Math.Round(1280.0*g.Crop.Height/g.Crop.Width/2)*2);
                form.View=g.Crop; form.Refresh(); await Task.Delay(120,token);
                byte[] request=[(byte)'P',.. MirrorGeometry.Pack(a)]; await video.WriteAsync(request,token);
                async Task<(int type,long stamp,byte[] bytes)> Read() {
                    byte[] h=new byte[13]; await video.ReadExactlyAsync(h,token);
                    int size=BinaryPrimitives.ReadInt32BigEndian(h.AsSpan(9));
                    if (size is <1 or >4194304) throw new IOException("Invalid payload size");
                    byte[] bytes=new byte[size]; await video.ReadExactlyAsync(bytes,token);
                    if (h[0] is 5 or 6) throw new IOException(System.Text.Encoding.UTF8.GetString(bytes));
                    return (h[0],BinaryPrimitives.ReadInt64BigEndian(h.AsSpan(1)),bytes);
                }
                while ((await Read()).type != 4) { }
                request[0]=(byte)'R'; await video.WriteAsync(request,token);
                (int type,long stamp,byte[] bytes) reply;
                do {reply=await Read();} while (reply.type!=3 || reply.stamp!=a[0]);
                var id=BinaryPrimitives.ReadInt32BigEndian(reply.bytes);
                var sps=await Read(); var key=await Read();
                if (sps.type!=0 || key.type!=1 || state.Current?.Crop != g.Crop) throw new IOException("Config/keyframe boundary");
                byte[] pixels=await Decode(ffmpeg,[..sps.bytes[4..],..key.bytes],token);
                if (pixels.Length!=a[17]*a[18]*3) throw new IOException("Decoded dimensions");
                var crop=g.Crop;
                Point[] targets=[new(32,32),new(crop.Width-33,32),new(32,crop.Height-33),new(crop.Width-33,crop.Height-33),new(crop.Width/2,crop.Height/2)];
                Point[] edges=[new(0,0),new(crop.Width-1,0),new(0,crop.Height-1),new(crop.Width-1,crop.Height-1)];
                foreach (var p in targets.Concat(edges)) {
                    var target=new Point(mapping.Monitor.X+crop.X+p.X,mapping.Monitor.Y+crop.Y+p.Y);
                    if (WindowFromPoint(target)!=form.Handle) throw new IOException("Calibration target is obscured.");
                    if (targets.Contains(p)) CheckCross(pixels,a[17],a[18],(p.X+.5)*a[17]/crop.Width-.5,(p.Y+.5)*a[18]/crop.Height-.5);
                    byte[] frame=new byte[64]; frame[1]=8;
                    BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(54),(ushort)id);
                    BinaryPrimitives.WriteSingleBigEndian(frame.AsSpan(12),(float)p.X/(crop.Width-1));
                    BinaryPrimitives.WriteSingleBigEndian(frame.AsSpan(16),(float)p.Y/(crop.Height-1));
                    BinaryPrimitives.WriteSingleBigEndian(frame.AsSpan(20),.5f);
                    int before=points.Count;
                    frame[0]=2; await input.WriteAsync(frame,token); await Task.Delay(15,token);
                    frame[0]=4; await input.WriteAsync(frame,token);
                    for (int i=0;i<100 && points.Count==before;i++) await Task.Delay(5,token);
                    if (points.Count!=before+1 || points[^1]!=target) throw new IOException($"Pen delivery mismatch at {target}.");
                }
                Console.WriteLine($"Live mode {mode}: decoded {a[17]}x{a[18]}, five visible crosshairs and four outermost corners; all nine WM_POINTERDOWN coordinates exact.");
            }
        } finally {
            heartbeat.Stop(); pen.Close(); peer.Close(); timeout.Cancel();
            try {await videoServer;} catch(Exception e) when(e is IOException or OperationCanceledException) { }
            await penServer;
        }
    }
    private static async Task<byte[]> Decode(string ffmpeg,byte[] annexB,CancellationToken token)
    {
        var info=new ProcessStartInfo(ffmpeg,"-v error -f h264 -i pipe:0 -frames:v 1 -f rawvideo -pix_fmt rgb24 pipe:1") {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true };
        using var ff=Process.Start(info)!; using var pixels=new MemoryStream();
        var drain=ff.StandardOutput.BaseStream.CopyToAsync(pixels,token);
        await ff.StandardInput.BaseStream.WriteAsync(annexB,token); ff.StandardInput.Close();
        await Task.WhenAll(drain,ff.WaitForExitAsync(token));
        if(ff.ExitCode!=0)throw new IOException("AVC decode failed.");
        return pixels.ToArray();
    }
    private static void CheckCross(byte[] rgb,int w,int h,double cx,double cy)
    {
        int count=0;
        // A previously delivered pen point can cover the crossing. Look for the turquoise arms too.
        for(int y=Math.Max(0,(int)Math.Round(cy)-8);y<=Math.Min(h-1,(int)Math.Round(cy)+8);y++)
        for(int x=Math.Max(0,(int)Math.Round(cx)-8);x<=Math.Min(w-1,(int)Math.Round(cx)+8);x++) {
            if (Math.Abs(x-cx)>1.5 && Math.Abs(y-cy)>1.5) continue;
            int i=(y*w+x)*3;
            if(rgb[i+1]>125 && rgb[i+1]-rgb[i]>55 && rgb[i+2]-rgb[i]>35)count++;
        }
        if(count<3)throw new IOException($"Missing decoded calibration cross at {cx:F1},{cy:F1}.");
    }
}
