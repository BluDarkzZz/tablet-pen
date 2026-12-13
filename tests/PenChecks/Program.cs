using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using TabletPen;

if (args is ["--inspect-live"]) { InspectorCheck.Live(); return; }
if (args is ["--mirror-live", var ffmpeg]) { MirrorCheck.Run(Path.GetFullPath(ffmpeg)); return; }
if (args is ["--touch-live"]) { TouchCheck.Run(); return; }
if (args is ["--setup-download", var folder]) {
    using var http = new HttpClient { Timeout=TimeSpan.FromMinutes(5) };
    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8));
    foreach (var package in new[]{SupportPackage.Usb,SupportPackage.Video}) {
        string exe = await package.Install(folder,http,timeout.Token);
        Require(await package.Install(folder,http,timeout.Token) == exe, "Reuse managed download");
        string version = package == SupportPackage.Usb ? "version" : "-version";
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe,version) { UseShellExecute=false });
        await process!.WaitForExitAsync(timeout.Token);
        Require(process.ExitCode == 0,$"Downloaded {package.Name} version check");
    }
    return;
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

// Kotlin DataOutput/ByteBuffer fixture, including Android uptime above 2^32 ms.
var bytes = Convert.FromHexString("0219000000000001000000023F0000003F8000003E8000003F490FDBBFC90FDB");
var down = Sample.Parse(bytes);
Require(Sample.Hello.SequenceEqual(Convert.FromHexString("5450454E00010020")), "Protocol hello");
Require(down.TimeMs == 4294967298L && down.Kind == Kind.Down && down.X == .5f && down.Y == 1 &&
    down.Pressure == .25f && down.Fields == (Fields.Eraser | Fields.Pressure | Fields.Tilt), "Wire sample");
foreach (var (index, value) in new (int, byte)[] { (0, 7), (1, 128), (2, 1), (4, 255), (12, 127), (16, 64), (20, 64), (24, 192), (28, 193) })
{
    var malformed = (byte[])bytes.Clone();
    malformed[index] = value;
    try { Sample.Parse(malformed); throw new Exception($"Accepted invalid field at {index}"); }
    catch (InvalidDataException) { }
}
var map = new Mapping(new(-2560, -480, 2560, 1440), new(-2560, -480));
Require(map.Injection(down with { X = 0, Y = 0 }) == Point.Empty, "Negative origin");
Require(map.Injection(down with { X = 1 }) == new Point(2559, 1439), "Last monitor pixel");
Require(map.Desktop(down with { X = 1 }) == new Point(-1, 959), "Signed screen position");
var primary = new Mapping(new(0, 0, 1920, 1080), map.VirtualOrigin);
Require(primary.Injection(down with { X = 0, Y = 0 }) == new Point(2560, 480), "Primary monitor offset");
var captured = new List<PenInfo>();
var session = new PenSession(map, captured.Add);
session.Accept(down with { Kind = Kind.Move });
Require(captured.Count == 0, "Orphan move started an injection");
session.Accept(down);
Require(captured.Count == 2 && captured[0].Pressure == 0 && captured[0].Pointer.Flags == (PointerFlags.Update | PointerFlags.InRange), "Enter range");
var contact = captured[^1];
Require(contact.Pressure == 256 && contact.Mask == 13 && contact.Flags == 6, "Eraser pressure");
Require(contact.TiltX == 45 && contact.TiltY == 0, "Barrel leaning right");
Require(contact.Pointer.Flags.HasFlag(PointerFlags.Down | PointerFlags.FirstButton | PointerFlags.InContact), "Tip press");
var move = down with { Kind = Kind.Move, Orientation = 0, Fields = down.Fields | Fields.Barrel };
session.Accept(move);
Require(captured[^1].TiltY == 45 && captured[^1].Flags == 7 &&
    captured[^1].Pointer.Flags.HasFlag(PointerFlags.SecondButton), "Barrel and downward tilt");
session.Accept(move with { Kind = Kind.Up, X = .7f });
Require(captured[^2].Pointer.Flags.HasFlag(PointerFlags.InContact | PointerFlags.Update) &&
    captured[^2].Pointer.Pixel == captured[^1].Pointer.Pixel, "Final position on lift");
Require(captured[^1].Pointer.Flags == (PointerFlags.Up | PointerFlags.InRange) && captured[^1].Pressure == 0, "Lift");
session.Accept(move with { Kind = Kind.Leave });
Require(captured[^1].Pointer.Flags == PointerFlags.Update, "Leave range");
session.Accept(down with { Fields = 0 });
Require(captured[^1].Mask == 0 && captured[^1].Pressure == 0 && captured[^1].TiltX == 0, "Absent axes");
session.Release();
Require(captured[^2].Pointer.Flags.HasFlag(PointerFlags.Up) && captured[^1].Pointer.Flags == PointerFlags.Update, "Disconnect while down");
int count = captured.Count;
session.Release();
session.Accept(move);
Require(captured.Count == count, "Idempotent cleanup and fresh-down requirement");
Require(Marshal.SizeOf<PointerInfo>() == 96 && Marshal.SizeOf<PenInfo>() == 120 && Marshal.SizeOf<PointerTypeInfo>() == 152 &&
    Marshal.OffsetOf<PointerInfo>(nameof(PointerInfo.PerformanceCount)).ToInt32() == 80, "x64 ABI");
Console.WriteLine("Passed wire, malformed input, multi-monitor mapping, tilt, buttons, lifecycle, cleanup and x64 ABI checks.");
foreach (var desktop in new[]{new Size(1920,1080),new Size(2560,1440),new Size(3840,2160),new Size(3440,1440),new Size(1080,1920)})
foreach (var view in new[]{new Size(2800,1700),new Size(1600,1000),new Size(1024,768),new Size(900,600),new Size(800,1280)})
foreach (int mode in new[]{0,1,2})
{
    int[] viewRequest = [1,view.Width,view.Height,320,120000,0,0,0,0,0,view.Width,view.Height,mode,91,73,800,600,1280,720,60,2,2,8192,8192,1,1];
    var geometry = MirrorGeometry.Read(viewRequest,desktop,120);
    var crop = geometry.Crop;
    Require(mode != 0 || crop == new Rectangle(Point.Empty,desktop), "Fit captures full monitor");
    Require(mode != 2 || crop == new Rectangle(91,73,800,600), "Region in physical pixels");
    if (mode == 1) {
        Require(Math.Abs((double)crop.Width/crop.Height - (double)view.Width/view.Height) <= 2.0/crop.Height &&
            (Math.Abs(desktop.Width-2*crop.X-crop.Width) <= 1 && Math.Abs(desktop.Height-2*crop.Y-crop.Height) <= 1), "Centered fill crop");
    }
    foreach (var left in new[]{0,-3840})
    {
        var mapping = new VideoViewport(7,crop).At(new Mapping(new(left,-600,desktop.Width,desktop.Height),new(-3840,-600)));
        foreach (var (x,y) in new[]{(0f,0f),(1f,0f),(0f,1f),(1f,1f),(.5f,.5f)}) {
            var p = mapping.Desktop(down with { X=x, Y=y });
            Require(Math.Abs(p.X-(left+crop.X+x*(crop.Width-1))) <= .5 && Math.Abs(p.Y-(-600+crop.Y+y*(crop.Height-1))) <= .5,
                "Physical corner/center in per-monitor-aware coordinates");
        }
    }
}
Console.WriteLine("Passed Fit, Fill and offset Region geometry on landscape, portrait and negative-origin displays.");
InspectorCheck.Protocol(down, map);
var devices = UsbAdb.Devices("List of devices attached\r\nTABLET\tdevice model:Tab transport_id:17\nPHONE unauthorized transport_id:19\nemulator-5554 offline transport_id:8\n");
Require(devices.Count == 3 && devices[0] == new AdbDevice("TABLET", "device", "17") &&
    devices[1].State == "unauthorized" && devices[2].State == "offline", "ADB transport parsing");
Require(UsbAdb.Devices("TABLET device transport_id:3")[0] != devices[0], "Reconnect creates a new transport");
Require(!UsbAdb.Complete("UsbFfs tcp:39871 tcp:39871\nUsbFfs tcp:39872 tcp:9999"), "Repair wrong target");
Require(UsbAdb.Complete("UsbFfs tcp:39872 tcp:39872\r\nUsbFfs tcp:39871 tcp:39871"), "Complete USB mapping");
Console.WriteLine("Passed USB transport identity and tunnel repair checks.");
var handoff = new UsbHandoff();
Require(UsbHandoff.IsStreaming(true,true,1000,4400),"Healthy pen and decoder override a missing ADB device");
Require(!UsbHandoff.IsStreaming(false,true,1000,1200) && !UsbHandoff.IsStreaming(true,false,1000,1200)
    && !UsbHandoff.IsStreaming(true,true,1000,6000),"Real disconnect or stale state permits repair");
Require(!handoff.Confirm("missing",0),"Keep USB through one missing poll");
handoff.Reset();
Require(!handoff.Confirm("missing",1500) && !handoff.Confirm("missing",3000) && handoff.Confirm("missing",4500),"Sustained loss selects Wi-Fi");
Require(!handoff.Confirm("42",6000) && !handoff.Confirm("43",7500),"USB transport change restarts confirmation");
handoff.Reset();
Require(!handoff.Confirm("43",10000) && handoff.Confirm("43",13000),"Stable cable selects USB");
Console.WriteLine("Passed USB flicker, sustained removal and stable reconnect checks.");

Require(Sample.Version(Sample.Hello) == 1 && Sample.Version(Convert.FromHexString("5450454E00020020")) == 2,
    "Pen versions 1 and 2");
var command = new byte[32];
command[0] = 7;
command[1] = 9;
command[2] = 1;
Require(DrawingCommand.Parse(command) == new DrawingCommand(DrawingKey.Shift, KeyAction.Down), "Shortcut wire");
foreach (var (at, value) in new (int, byte)[] { (0, 6), (1, 0), (1, 11), (1, 1), (2, 0), (2, 3), (3, 1), (31, 1) })
{
    var bad = (byte[])command.Clone();
    bad[at] = value;
    try { DrawingCommand.Parse(bad); throw new Exception("Accepted an invalid drawing shortcut"); }
    catch (InvalidDataException) { }
}
var sent = new List<(int key, bool down)>();
var physical = new HashSet<int>();
var sizes = new List<bool>();
var keys = new DrawingKeys((vk, d) => sent.Add((vk, d)), physical.Contains, sizes.Add);
void Expect(params (int, bool)[] events) {
    Require(sent.SequenceEqual(events), "Unexpected drawing key sequence: " + string.Join(", ", sent));
    sent.Clear();
}
keys.Accept(new(DrawingKey.Space, KeyAction.Down));
keys.Accept(new(DrawingKey.Space, KeyAction.Down));
keys.Accept(new(DrawingKey.Space, KeyAction.Up));
keys.Accept(new(DrawingKey.Space, KeyAction.Up));
Expect((32, true), (32, false));
keys.Accept(new(DrawingKey.Alt, KeyAction.Down));
keys.Accept(new(DrawingKey.Shift, KeyAction.Down));
keys.Release();
keys.Release();
Expect((18, true), (16, true), (16, false), (18, false));
keys.Accept(new(DrawingKey.Ctrl, KeyAction.Down));
keys.Accept(new(DrawingKey.Redo, KeyAction.Tap));
Expect((17, true), (17, false), (17, true), (16, true), ('Z', true), ('Z', false), (16, false), (17, false));
physical.Add(17);
keys.Accept(new(DrawingKey.Undo, KeyAction.Tap));
Expect(('Z', true), ('Z', false));
physical.Clear();
keys.Accept(new(DrawingKey.Redo, KeyAction.Tap), true);
Expect((17,true),('Y',true),('Y',false),(17,false));
foreach (var (tool,key) in new[] { (DrawingKey.Pen,'P'), (DrawingKey.Eyedropper,'I'), (DrawingKey.Selection,'M') }) {
    command[1]=(byte)tool; command[2]=0;
    var csp = DrawingCommand.Parse(command,true);
    keys.Accept(csp); Expect();
    keys.Accept(csp,true); Expect((key,true),(key,false));
}
var touchBytes = new byte[64];
Convert.FromHexString("090012343E8000003F0000003F4000003F800000").CopyTo(touchBytes,0);
Require(TouchFrame.Parse(touchBytes) == new TouchFrame(0,0x1234,new(.25f,.5f),new(.75f,1)), "Touch wire coordinates");
var directTouch = (byte[])touchBytes.Clone();
directTouch[0] = 10; directTouch[20] = 1;
Require(TouchFrame.Parse(directTouch, true) == new TouchFrame(0,0x1234,new(.25f,.5f),new(.75f,1),1,true), "Direct touch coordinates");
try { TouchFrame.Parse(directTouch); throw new Exception("Unnegotiated touch accepted"); } catch (InvalidDataException) { }
foreach (byte mask in new byte[] {0,2,3,4,255}) {
    directTouch[20] = mask;
    try { TouchFrame.Parse(directTouch, true); throw new Exception("Bad initial mask"); } catch (InvalidDataException) { }
}
foreach(var index in new[]{0,1,4,63}) {
    var bad=(byte[])touchBytes.Clone(); bad[index]=255;
    try { TouchFrame.Parse(bad); throw new Exception("Malformed touch accepted"); } catch(InvalidDataException) { }
}
foreach (var (action, key) in new[] { (DrawingKey.Brush, 'B'), (DrawingKey.Eraser, 'E') }) {
    keys.Accept(new(action, KeyAction.Tap));
    Expect((key, true), (key, false));
}
foreach (var action in new[] { DrawingKey.Smaller, DrawingKey.Larger }) {
    keys.Accept(new(action, KeyAction.Tap));
}
Require(sizes.SequenceEqual([false, true]), "Brush size direction");
var fail = new DrawingKeys((vk, d) => {
    if (vk == 'Z' && d) throw new System.ComponentModel.Win32Exception();
    sent.Add((vk, d));
}, _ => false, _ => { });
try { fail.Accept(new(DrawingKey.Redo, KeyAction.Tap)); throw new Exception("Expected input failure"); }
catch (System.ComponentModel.Win32Exception) { }
Expect((17, true), (16, true), (16, false), (17, false));
Require(Marshal.SizeOf<KritaKeyboard.Input>() == 40 && Marshal.OffsetOf<KritaKeyboard.Input>("Flags") == 12, "Keyboard x64 ABI");
Console.WriteLine("Passed shortcut parsing, chords, brush size, hold/release, physical modifiers, failure cleanup and ABI checks.");

using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
var request = new CertificateRequest("CN=Tablet Pen Test", ec, HashAlgorithmName.SHA256);
using var peerCert = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
using var otherCert = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
var paired = new WifiPair("test", "192.0.2.1", peerCert.GetCertHashString(HashAlgorithmName.SHA256), "");
string AddressOf(X509Certificate2 cert) => "Result: Bundle[{peer=192.0.2.99,"+Convert.ToBase64String(cert.RawData)+"}]";
Require(paired.WithUsbAddress(AddressOf(peerCert)) == (paired with { Address="192.0.2.99" }), "Refresh address while keeping identity");
Require(paired.WithUsbAddress(AddressOf(otherCert)) == paired, "Ignore address from another tablet");
Require(paired.TrustsTablet(peerCert, DateTime.Now), "Paired tablet certificate");
Require(!paired.TrustsTablet(otherCert, DateTime.Now) && !paired.TrustsTablet(null, DateTime.Now) &&
    !paired.TrustsTablet(peerCert, peerCert.NotAfter.AddSeconds(1)) &&
    !paired.TrustsTablet(peerCert, peerCert.NotBefore.AddSeconds(-1)), "Reject unknown or invalid tablet identity");
Console.WriteLine("Passed Wi-Fi tablet pin and certificate validity checks.");
