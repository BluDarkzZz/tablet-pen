using Microsoft.Win32;
using System.Globalization;
using System.IO.Compression;
using System.Resources;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TabletPen;

internal sealed partial class MainWindow
{
    private static readonly ResourceManager Words=new("TabletPen.StudioText",typeof(MainWindow).Assembly);
    private static string T(string key)=>Words.GetString(key) ?? key;
    private static readonly string[] Sections=["Device","Display","Video","Pen","Express keys","Advanced"];
    private readonly Dictionary<string,FlowLayoutPanel> pages=new();
    private readonly Dictionary<string,Button> tabs=new();
    private readonly Panel pageHost=new(){Dock=DockStyle.Fill};
    private readonly Label connection=LabelFor("",17,true), metric=LabelFor("",9.5f), device=LabelFor(""), pageTitle=LabelFor("Device",24,true);
    private readonly Label linkStatus=LabelFor("",10,true), touchState=LabelFor(""), connectionDetail=LabelFor("");
    private readonly Button[] touchModes=[ButtonFor("Touch"),ButtonFor("Gestures"),ButtonFor("Pen only")];
    private readonly PressureMeter pressure=new(){Size=new(164,7),AccessibleName="Windows pen pressure"};
    private readonly Button setupGuide=ButtonFor("Setup guide");
    private readonly Button forgetPair=ButtonFor("Forget Wi-Fi pairing");
    private readonly Label pressureValue=LabelFor("Pressure  0 / 1024",9);
    private readonly Button enrollButton=ButtonFor("Use connected USB tablet"), wifiButton=ButtonFor("Pair Wi-Fi over USB"),
        adbButton=ButtonFor("Choose ADB…"), pauseButton=ButtonFor("Pause pen"), fix=ButtonFor("Connect");
    private readonly Label profileResult=LabelFor(""), displayResult=LabelFor(""), curveResult=LabelFor(""), railResult=LabelFor("");
    private readonly ComboBox resolution=Choice("Resolution",["Auto","Native","720p","1080p","1440p","4K","Custom"]),
        fps=Choice("Frame rate",["30","60","90","120"]), codec=Choice("Codec preference",["Auto · prefer HEVC","H.265 (HEVC)","H.264 (AVC)"]),
        quality=Choice("Quality",["Economy","Standard","High"]), area=Choice("Picture area",["Fit","Fill","Region"]),
        curve=Choice("Pressure curve",["Soft","Linear","Firm","Custom"]),
        side=Choice("Toolbar side",["Left","Right"]), modifier=Choice("Modifier behavior",["Hold","Latch"]);
    private static readonly string[] Presets=["Auto","Native","HD","FullHD","QHD","UHD","Custom"];
    private static readonly string[] Codecs=["Auto","HEVC","AVC"];
    private readonly NumericUpDown[] box=new[]{"Left","Top","Width","Height","Max width","Max height"}.Select(x=>Number(x,65536)).ToArray();
    private readonly NumericUpDown[] levels=new[]{"25% input","50% input","75% input"}.Select(x=>Number(x,100)).ToArray();
    private readonly Button videoApply=ButtonFor("Apply changes"), displayApply=ButtonFor("Apply changes"),curveApply=ButtonFor("Save curve"),railApply=ButtonFor("Save toolbar");
    private readonly FlowLayoutPanel regionRow=Row(), customRow=Row();
    private readonly PictureBox preview=new(){Size=new(340,192),AccessibleName="Monitor crop preview",Margin=Padding.Empty};
    private readonly TransportStrip transports=new();
    private readonly Label activeLabel=LabelFor("",12,true);
    private readonly System.Windows.Forms.Timer debounce=new(){Interval=320};
    private readonly System.Windows.Forms.Timer replyTimeout=new(){Interval=12000};
    private string section="Device", baseChoice="", baseCurve="", baseRail="", checkedChoice="";
    private int commandId, waitingId;
    private string waitingFor="";
    private bool loading,penPaused,penOnline,light;
    private StudioState? live;
    private Icon? currentIcon;
    private string lastTray="";
    private readonly StudioBackdrop shell=new();
    private sealed record StudioState(string Model,int View,bool Ready,string Choice,string Curve,bool Right,bool Latch,string Codec,
        int Width,int Height,int Bitrate,string Metric,string Pen,string? Touch=null);
    private static readonly JsonSerializerOptions JsonOptions=new(){PropertyNameCaseInsensitive=true};
    private Color Ink=>SystemInformation.HighContrast?SystemColors.WindowText:light?Color.FromArgb(12,29,63):Color.White;
    private Color Base=>SystemInformation.HighContrast?SystemColors.Window:light?Color.FromArgb(224,236,255):Color.FromArgb(15,30,66);
    private Color PanelColor=>SystemInformation.HighContrast?SystemColors.Window:light?Color.FromArgb(246,250,255):Color.FromArgb(29,47,86);
    private static Label LabelFor(string text,float size=10.5f,bool bold=false)=>new(){Text=text,AutoSize=true,
        BackColor=Color.Transparent,Font=new Font(bold?"Segoe UI Semibold":"Segoe UI",size),Margin=new(0,3,6,5)};
    private static Button ButtonFor(string text)=>new StudioButton(){Text=text,AutoSize=true,MinimumSize=new(88,37),FlatStyle=FlatStyle.Flat,
        Padding=new(12,1,12,1),Margin=new(0,3,8,3),Font=new Font("Segoe UI Semibold",10f)};
    private static ComboBox Choice(string name,string[] items){
        var v=new StudioChoice{AccessibleName=name,Width=198};
        v.Items.AddRange(items);v.SelectedIndex=0;return v;
    }
    private static NumericUpDown Number(string name,int max)=>new(){AccessibleName=name,Maximum=max,Width=78};
    private static FlowLayoutPanel Row()=>new(){AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=new(0,2,0,2)};
    private static FlowLayoutPanel Stack()=>new(){AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=Padding.Empty};
    private static Control Field(string label,Control editor){
        var col=Stack();col.Margin=new(0,2,12,5);col.Controls.Add(LabelFor(label,10,true));
        col.Controls.Add(editor is NumericUpDown n?new StudioStepper(n):editor);return col;
    }
    private static FlowLayoutPanel Line(params Control[] items){var row=Row();row.Controls.AddRange(items);return row;}
    private static Button ActionButton(string text,Action action){var b=ButtonFor(text);b.Click+=(_,_)=>action();return b;}
    private readonly List<Label> secondary=new();
    private Label GroupTitle(string name) {
        var text=LabelFor(name,13,true);
        text.Margin=new(0,3,0,8);
        return text;
    }

    private static Panel Divider()=>new(){Height=1,Margin=new(0,4,0,4),Tag="divider"};

    // Each section uses the full available width. Wrap controls before the
    // vertical scrollbar appears so the page never needs horizontal scrolling.
    private void AddGroup(string section,params Control[] items) {
        var page=pages[section];
        var group=new SettingsGroup();
        group.Controls.AddRange(items);
        page.Controls.Add(group);
        void Fit() {
            int width=page.Width-page.Padding.Horizontal-SystemInformation.VerticalScrollBarWidth;
            if (width<200) return;
            group.MinimumSize=Size.Empty;
            group.MaximumSize=new(width,0);
            group.MinimumSize=new(width,0);
            int inner=width-group.Padding.Horizontal;
            foreach (Control c in items) {
                if (c is StudioSwitch or TransportStrip or CurveChart or PictureBox || c.Tag as string=="divider") c.Width=inner;
                else if (c is Label or FlowLayoutPanel) c.MaximumSize=new Size(inner-c.Margin.Horizontal,0);
                if(c is FlowLayoutPanel row && row.FlowDirection==FlowDirection.LeftToRight) {
                    var boxes=row.Controls.OfType<FlowLayoutPanel>().SelectMany(f=>f.Controls.OfType<ComboBox>()).ToArray();
                    if(boxes.Length==2) {
                        int col=Math.Min(340*DeviceDpi/96,inner/2-20*DeviceDpi/96);
                        foreach(var editor in boxes)editor.Width=Math.Max(180*DeviceDpi/96,col);
                    }
                }
            }
        }
        page.Resize+=(_,_)=>Fit();
        Fit();
    }

    private void BuildStudio(){
        Font=new Font("Segoe UI",10.5f);
        shell.Dock=DockStyle.Fill;
        shell.ColumnCount=2;shell.RowCount=1;shell.Margin=Padding.Empty;
        shell.ColumnStyles.Add(new(SizeType.Absolute,249));shell.ColumnStyles.Add(new(SizeType.Percent,100));
        shell.RowStyles.Add(new(SizeType.Percent,100));
        Controls.Add(shell);
        var sidebar=new GlassSidebar { Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=new(12,12,0,12),Padding=new(17,15,17,21) };
        sidebar.ColumnStyles.Add(new(SizeType.Percent,100));
        sidebar.RowStyles.Add(new(SizeType.Percent,100));sidebar.RowStyles.Add(new(SizeType.AutoSize));
        shell.Controls.Add(sidebar,0,0);
        var nav=new FlowLayoutPanel(){Dock=DockStyle.Fill,Margin=Padding.Empty,FlowDirection=FlowDirection.TopDown,WrapContents=false};
        sidebar.Controls.Add(nav,0,0);
        var brand=LabelFor("Tablet Pen",15.5f,true);brand.Margin=new(7,9,0,12);
        var logo=new TabletArt { Mark=true,Size=new(42,42), Margin=new(8,2,0,0), AccessibleName="Tablet Pen" };
        nav.Controls.Add(Line(logo,brand));
        string[] icons=["\uE70A","\uE7F4","\uE714","\uED63","\uE765","\uE713"];
        foreach(var (name,i) in Sections.Select((n,i)=>(n,i))){
            if(i is 0 or 3 or 5) {
                var heading=LabelFor(i==0?"Connection":i==3?"Drawing":"Application",9.5f,true);
                heading.Margin=new(15,15,0,4);nav.Controls.Add(heading);secondary.Add(heading);
            }
            var b=new StudioButton {Text=T(name),Glyph=icons[i],Size=new(200,42),Margin=new(0,0,0,2),
                AccessibleName=T(name),Font=new Font("Segoe UI Semibold",11)};
            b.Click+=(_,_)=>Navigate(name);tabs[name]=b;nav.Controls.Add(b);
            var p=new FlowLayoutPanel(){Dock=DockStyle.Fill,AutoScroll=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new(0,0,0,8),Margin=Padding.Empty};
            pages[name]=p;pageHost.Controls.Add(p);
        }
        nav.Resize+=(_,_)=>{
            bool compact=nav.Height<460*DeviceDpi/96;
            foreach(var h in nav.Controls.OfType<Label>())
                h.Margin=new Padding(15*DeviceDpi/96,(compact?3:16)*DeviceDpi/96,0,3*DeviceDpi/96);
            foreach(var b in tabs.Values)b.Size=new(nav.Width,(compact?35:44)*DeviceDpi/96);
        };
        var meter=Stack();meter.Margin=new(15,6,0,0);
        meter.Controls.AddRange([linkStatus,pressureValue,pressure]);sidebar.Controls.Add(meter,0,1);
        var body=new TableLayoutPanel(){Dock=DockStyle.Fill,RowCount=2,ColumnCount=1,Padding=new(20,22,10,10),Margin=Padding.Empty};
        body.ColumnStyles.Add(new(SizeType.Percent,100));body.RowStyles.Add(new(SizeType.AutoSize));body.RowStyles.Add(new(SizeType.Percent,100));
        pageTitle.Margin=new(6,0,0,13);pageHost.Margin=Padding.Empty;
        body.Controls.Add(pageTitle);body.Controls.Add(pageHost);shell.Controls.Add(body,1,0);
        AddUsbControls();
        setupGuide.Click+=(_,_)=>ShowSetup();
        forgetPair.Click+=(_,_)=>ForgetWireless();
        foreach (StudioButton b in new[]{enrollButton,displayApply,videoApply,railApply,curveApply}) b.Primary=true;
        var illustration=new TabletArt{Size=new(208,132),Margin=new(0,0,16,0),AccessibleName="Drawing tablet and pen",Anchor=AnchorStyles.Left};
        var info=Stack();info.Anchor=AnchorStyles.Left;
        info.Controls.AddRange([connection,device,metric]);
        var overview=Line(illustration,info);overview.WrapContents=false;
        void SizeOverview(){
            int available=overview.MaximumSize.Width;
            if(available<200)return;
            int artWidth=Math.Clamp(available/3,140*DeviceDpi/96,220*DeviceDpi/96);
            illustration.Size=new(artWidth,artWidth*62/100);
            int width=Math.Max(175,available-artWidth-illustration.Margin.Horizontal-12);
            foreach(var label in new[]{connection,device,metric})label.MaximumSize=new(width,0);
        }
        // Keep the verbose USB state in diagnostics. Only show actionable hints here.
        AddGroup("Device",overview,Divider(),transports);
        ((SettingsGroup)overview.Parent!).Featured=true;
        pages["Device"].Resize+=(_,_)=>SizeOverview();
        SizeOverview();
        var pathTitle=GroupTitle("Connection");pathTitle.Anchor=AnchorStyles.Left;pathTitle.Margin=new(0,0,20,0);
        AddGroup("Device",Line(pathTitle,new SegmentedTrack(paths)),connectionDetail,Divider(),Line(enrollButton,wifiButton));
        AddGroup("Device",atLogin,Divider(),Line(fix,setupGuide,toggle,forgetPair));
        secondary.AddRange([device,metric,pressureValue,connectionDetail,stats]);
        displays.Width=320;displays.DropDownWidth=350;
        AddGroup("Display",preview,Divider(),Line(Field("Monitor",displays),Field("Picture area",area)),regionRow,
            Line(displayApply,ActionButton("Alignment test",OpenAlignment)),displayResult);
        for(int i=0;i<4;i++)regionRow.Controls.Add(Field(box[i].AccessibleName!,box[i]));
        for(int i=4;i<6;i++)customRow.Controls.Add(Field(box[i].AccessibleName!,box[i]));
        AddGroup("Video",activeLabel);
        AddGroup("Video",GroupTitle("Stream settings"),Line(Field("Resolution",resolution),Field("Target FPS",fps)),customRow,Divider(),
            Line(Field("Codec preference",codec),Field("Quality",quality)),videoApply,profileResult);
        AddGroup("Pen",Field("Pressure curve",curve),new CurveChart(levels),Line(levels.Select(n=>Field(n.AccessibleName!,n)).ToArray()),
            Divider(),Line(curveApply,pauseButton,ActionButton("Pen Inspector",OpenInspector)),curveResult);
        AddGroup("Pen",GroupTitle("Live pen data"),stats);
        AddGroup("Express keys",LabelFor("Touch controls",12,true),new SegmentedTrack(touchModes),touchState,Divider(),
            LabelFor("You can also switch modes with the hand button on your tablet."));
        foreach(var mode in touchModes) mode.Click+=(_,_)=>{
            if(live?.Touch!=null && live.Touch!=mode.Text)
                SendAction("touch",new{op="touch",mode=mode.Text,@base=live.Touch});
        };
        AddGroup("Express keys",GroupTitle("Drawing toolbar"),LabelFor("Undo   ·   Redo   ·   Brush   ·   Eraser   ·   Size −   ·   Size +"),
            LabelFor("Clip Studio Paint adds Pen, Pick color and Select."),Divider(),
            Line(Field("Toolbar side",side),Field("Modifiers",modifier)),railApply,railResult);
        log.Dock=DockStyle.None;log.Size=new(420,196);log.WordWrap=true;log.AccessibleName="Connection log";log.BorderStyle=BorderStyle.None;
        log.Font=new Font("Consolas",10);
        AddGroup("Advanced",Line(adbButton,elevate,ActionButton("Export diagnostics…",SaveDiagnostics)));
        AddGroup("Advanced",GroupTitle("Connection log"),usbStatus,log);
        pages["Advanced"].Resize+=(_,_)=>log.Width=Math.Max(200,pages["Advanced"].Width-80*DeviceDpi/96);
        foreach(var message in new[]{displayResult,profileResult,curveResult,railResult}) {
            message.Visible=false;
            message.TextChanged+=(_,_)=>message.Visible=message.Text.Length>0;
        }
        foreach(var c in new[]{connectionDetail,usbStatus,activeLabel,stats,touchState})c.Margin=new(0,4,0,6);
        preview.Paint+=PaintCrop;
        foreach(var c in new[]{codec,quality,resolution,fps,area}) c.SelectedIndexChanged+=(_,_)=>DraftChanged();
        foreach(var n in box)n.ValueChanged+=(_,_)=>DraftChanged();
        foreach(var n in levels)n.ValueChanged+=(_,_)=>{if(!loading){loading=true;curve.SelectedIndex=CurveIndex(CurveText());loading=false;EditorButtons();}};
        curve.SelectedIndexChanged+=(_,_)=>{
            if(loading || curve.SelectedIndex==3)return;
            SetLevels(new[]{"42,68,86","25,50,75","14,32,58"}[curve.SelectedIndex]);EditorButtons();
        };
        side.SelectedIndexChanged+=(_,_)=>EditorButtons();modifier.SelectedIndexChanged+=(_,_)=>EditorButtons();
        pauseButton.Click+=(_,_)=>TogglePen();fix.Click+=(_,_)=>FixConnection();
        videoApply.Click+=(_,_)=>ApplyVideo();displayApply.Click+=(_,_)=>ApplyVideo();
        curveApply.Click+=(_,_)=>SendAction("curve",new{op="curve",curve=CurveText(),@base=baseCurve});
        railApply.Click+=(_,_)=>SendAction("rail",new{op="rail",right=side.SelectedIndex==1,latch=modifier.SelectedIndex==1,@base=baseRail});
        debounce.Tick+=(_,_)=>{debounce.Stop();if(live?.Ready==true && Draft()!=baseChoice)SendAction("probe",new{op="probe",choice=Draft(),@base=baseChoice});};
        replyTimeout.Tick+=(_,_)=>{replyTimeout.Stop();if(waitingFor!=""){SetResult(waitingFor,"The tablet did not confirm. Review the connection and try again.");waitingFor="";EditorButtons();}};
        SystemEvents.UserPreferenceChanged+=SystemThemeChanged;
        ApplyTheme();Navigate("Device");ResetStudio();DraftVisibility();UpdateStudioStatus();
        FormClosed+=(_,_)=>{SystemEvents.UserPreferenceChanged-=SystemThemeChanged;debounce.Dispose();replyTimeout.Dispose();currentIcon?.Dispose();};
    }
    private void Navigate(string name){
        section=name;pageTitle.Text=T(name);
        pageHost.SuspendLayout();
        try {
            pages[name].BringToFront();
            pages[name].Visible=true;
            foreach(var p in pages)if(p.Key!=name)p.Value.Visible=false;
        } finally { pageHost.ResumeLayout(); }
        foreach(var (key,button) in tabs){
            ((StudioButton)button).Selected=key==name;
            button.Invalidate();
        }
    }
    private void SystemThemeChanged(object sender,UserPreferenceChangedEventArgs e)=>Post(ApplyTheme);
    private void ApplyTheme(){
        using var theme=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        SetAppearance(theme?.GetValue("AppsUseLightTheme") is not 0);
    }
    private void SetAppearance(bool useLight){
        light=useLight;
        shell.Light=light;
        ApplyCaptionTheme();
        BackColor=Base;ForeColor=Ink;
        void Style(Control parent){
            foreach(Control c in parent.Controls){
                if(c is Button b){
                    b.FlatStyle=FlatStyle.Flat;
                    b.BackColor=SystemInformation.HighContrast?SystemColors.Control:Color.Transparent;
                } else if(c.Tag as string=="divider")c.BackColor=Color.FromArgb(46,Ink);
                else if(c is StudioChoice)c.BackColor=Color.Transparent;
                else if(c is NumericUpDown or TextBox)c.BackColor=PanelColor;
                else if(c is Panel or Label or PictureBox)c.BackColor=Color.Transparent;
                c.ForeColor=Ink;
                if(c is not NumericUpDown)Style(c);
            }
        }
        Style(this);Navigate(section);
        if(!SystemInformation.HighContrast) {
            foreach (var label in secondary) label.ForeColor=light?Color.FromArgb(47,66,102):Color.FromArgb(208,222,247);
            forgetPair.ForeColor=light?Color.FromArgb(180,33,56):Color.FromArgb(255,186,195);
        }
        shell.Invalidate(true);
    }
    private void PaintCrop(object? sender,PaintEventArgs e){
        var screen=displays.SelectedItem is Display d?Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==d.Name):null;
        if(screen==null)return;
        int w=screen.Bounds.Width,h=screen.Bounds.Height;
        float s=DeviceDpi/96f;
        float scale=Math.Min((preview.Width-26*s)/w,(preview.Height-32*s)/h);
        var full=new RectangleF((preview.Width-w*scale)/2,11*s,w*scale,h*scale);
        var g=e.Graphics;g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var monitor=Rectangle.Round(RectangleF.Inflate(full,6*s,6*s));
        using var rim=new Pen(Color.FromArgb(203,234,255),s);
        var corner=new Size((int)(19*s),(int)(19*s));
        g.FillRoundedRectangle(Brushes.Black,monitor,corner);
        g.DrawRoundedRectangle(rim,monitor,corner);
        var state=g.Save();
        TabletArt.PaintScreen(g,Rectangle.Round(full),(int)(10*s));g.Restore(state);
        var crop=area.SelectedIndex==2 && box[2].Value>0 && box[3].Value>0?new Rectangle((int)box[0].Value,(int)box[1].Value,(int)box[2].Value,(int)box[3].Value):
            area.SelectedIndex==1&&live?.Choice.Split(',').ElementAtOrDefault(1)=="Fill"?videoCrop??new(Point.Empty,screen.Bounds.Size):new(Point.Empty,screen.Bounds.Size);
        if(crop!=new Rectangle(Point.Empty,screen.Bounds.Size)){
            RectangleF target=new(full.X+crop.X*scale,full.Y+crop.Y*scale,crop.Width*scale,crop.Height*scale);
            using var shade=new SolidBrush(Color.FromArgb(170,1,9,33));
            using var mask=new Region(full);
            mask.Exclude(target);g.FillRegion(shade,mask);
            using var pen=new Pen(Color.White,2*s);
            g.DrawRectangle(pen,target.X,target.Y,target.Width,target.Height);
        }
    }
    private void ForgetWireless(){
        if(settings.Wifi.Length==0)return;
        if(MessageBox.Show(this,"Remove this tablet’s saved Wi-Fi pairing?","Forget Wi-Fi pairing",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
        settings.Wifi="";
        if(wirelessWorker) StopWorker();
        if(mode==ConnectionMode.Wifi) SelectMode(ConnectionMode.Auto);
        RefreshMode();ShowStatus("Wi-Fi pairing removed.");
    }
    private void ShowSetup(){
        using var wizard=new Form(){Text="Set up Tablet Pen",ClientSize=new(500,370),StartPosition=FormStartPosition.CenterParent,
            FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,BackColor=Base,ForeColor=Ink,Font=Font,AutoScaleMode=AutoScaleMode.Dpi};
        var backdrop=new StudioBackdrop{Light=light,Dock=DockStyle.Fill,AutoScroll=true};
        wizard.Controls.Add(backdrop);
        var stack=new SettingsGroup {Margin=new Padding(13),Padding=new(24,18,24,22),MinimumSize=new(452,0),Anchor=AnchorStyles.None};
        backdrop.Controls.Add(stack);
        var title=LabelFor("",17,true);var hint=LabelFor("");hint.MaximumSize=new(396,0);
        var terms=new LinkLabel {Text="Read Google’s Android SDK license",AutoSize=true,LinkColor=Ink,BackColor=Color.Transparent};
        terms.LinkClicked+=(_,_)=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(SupportPackage.Terms){UseShellExecute=true});
        using var cancel=new CancellationTokenSource();
        wizard.FormClosed+=(_,_)=>cancel.Cancel();
        var next=new StudioButton{Text="Next",Primary=true,AutoSize=true,MinimumSize=new(112,38),Padding=new(12,3,12,3),Margin=new(0,16,0,6)};
        stack.Controls.AddRange([new TabletArt{Mark=true,Size=new(48,48),Margin=new(0,0,0,7)},title,hint,terms,next]);
        var packages=new List<SupportPackage>();
        try { UsbAdb.Find(settings.Adb); } catch (FileNotFoundException) { packages.Add(SupportPackage.Usb); }
        if(!File.Exists(SupportPackage.VideoPath)) packages.Add(SupportPackage.Video);
        bool needsUsb=packages.Contains(SupportPackage.Usb);
        int step=packages.Count>0 ? -1 : 0;
        string[] headings=["Connect your tablet","Authorize this PC","Test pen pressure"];
        string[] tips=[T("SetupUsb"),T("SetupAllow"),T("SetupPen")];
        void Page(){
            terms.Visible=step<0 && needsUsb;
            if(step<0){
                title.Text="Set up drawing";
                hint.Text=(needsUsb?"Download Google’s USB tools (8 MB) after reviewing the license. ":"")+
                    (packages.Contains(SupportPackage.Video)?"Download FFmpeg (110 MB) for screen mirroring. ":"")+
                    "Tablet Pen verifies the files and saves them for this Windows account.";
                next.Text=needsUsb?"Accept and download":"Download video support";
            }else{
                title.Text=headings[step];hint.Text=tips[step];next.Text=step==2?"Open Pen Inspector":"Next";
            }
        }
        next.Click+=async (_,_)=>{
            if(step<0){
                next.Enabled=false;
                try {
                    using var client=new HttpClient {Timeout=TimeSpan.FromMinutes(2)};
                    using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
                    timeout.CancelAfter(TimeSpan.FromMinutes(10));
                    foreach(var package in packages){
                        hint.Text=$"Downloading {package.Name}…";
                        var progress=new Progress<int>(n=>{
                            if(!cancel.IsCancellationRequested && !next.Enabled)
                                hint.Text=n==100?$"Checking and unpacking {package.Name}…":$"Downloading {package.Name}   {n}%";
                        });
                        await package.Install(SupportPackage.Root,client,timeout.Token,progress);
                    }
                    if(cancel.IsCancellationRequested)return;
                    if(settings.Serial.Length!=0 && !needsUsb){
                        ResetConnection(); SchedulePoll(); wizard.Close(); return;
                    }
                } catch(Exception ex){
                    if(!cancel.IsCancellationRequested){hint.Text=ex.Message;next.Enabled=true;next.Text="Retry download";}
                    return;
                }
                next.Enabled=true;
            }
            if(step==0)BeginUsbEnrollment();
            if(step<2){step++;Page();}else{wizard.Close();OpenInspector();}
        };
        Page();wizard.AcceptButton=next;wizard.ShowDialog(this);
    }
    private void SaveDiagnostics(){
        using var picker=new SaveFileDialog(){Filter="Diagnostics ZIP (*.zip)|*.zip",FileName=$"tablet-pen-{DateTime.Now:yyyyMMdd-HHmmss}.zip"};
        if(picker.ShowDialog(this)!=DialogResult.OK)return;
        try{
            using var file=new FileStream(picker.FileName,FileMode.Create);using var zip=new ZipArchive(file,ZipArchiveMode.Create);
            void Write(string name,string value){using var w=new StreamWriter(zip.CreateEntry(name).Open());w.Write(value);}
            Write("connection.log",log.Text);Write("profile.json",JsonSerializer.Serialize(new{monitor=settings.Monitor,state=live,penPaused,transport=wirelessWorker?"Wi-Fi":"USB",preference=mode.ToString(),version=Application.ProductVersion}));
        }catch(IOException ex){MessageBox.Show(this,ex.Message,Text);}
    }
}
