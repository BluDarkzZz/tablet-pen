using TabletPen;

internal sealed class TouchCheck : Form
{
    private readonly HashSet<int> down = [], up = [];
    private int moved;
    protected override void WndProc(ref Message m) {
        int id = (int)((long)m.WParam & 65535);
        switch (m.Msg) {
            case 0x246: down.Add(id); break;
            case 0x245: if (down.Contains(id)) moved++; break;
            case 0x247: up.Add(id); break;
            default: base.WndProc(ref m); return;
        }
        m.Result = 0;
    }
    internal static void Run() {
        Exception? failure=null;
        var thread=new Thread(() => {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            using var probe=new TouchCheck { Text="Tablet Pen touch test",ClientSize=new(420,310),TopMost=true,StartPosition=FormStartPosition.CenterScreen };
            probe.Shown+=async (_,_)=> {
                try {
                    probe.Activate(); await Task.Delay(250);
                    var mapping=new Mapping(probe.RectangleToScreen(probe.ClientRectangle),SystemInformation.VirtualScreen.Location);
                    using var touch=new CanvasTouch();
                    touch.Accept(new(0,1,new(.3f,.3f),new(.55f,.55f)),mapping); await Task.Delay(80);
                    touch.Accept(new(1,1,new(.22f,.35f),new(.68f,.6f)),mapping); await Task.Delay(80);
                    touch.End(false); await Task.Delay(80);
                    if (probe.down.Count!=2 || probe.moved==0 || !probe.down.SetEquals(probe.up))
                        throw new InvalidDataException($"Windows received {probe.down.Count} downs, {probe.moved} moves and {probe.up.Count} ups");
                    Console.WriteLine("Windows delivered both touch contacts, movement and both releases to the test canvas.");
                } catch(Exception e){failure=e;} finally {probe.Close();}
            };
            Application.Run(probe);
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        if(failure!=null)throw new InvalidOperationException("Canvas touch check failed",failure);
    }
}
