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
    private readonly GlassPanel hero=new(){Dock=DockStyle.Fill};
    private readonly Label connection=LabelFor("",16,true), metric=LabelFor(""), device=LabelFor(""), pageTitle=LabelFor("Device",21,true);
    private readonly ProgressBar pressure=new(){Maximum=1024,Size=new(120,7),AccessibleName="Windows pen pressure"};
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
    private readonly PictureBox preview=new(){Size=new(340,102),AccessibleName="Monitor crop preview"};
    private readonly Label transportLabel=LabelFor(""), activeLabel=LabelFor("");
    private readonly System.Windows.Forms.Timer debounce=new(){Interval=320};
    private readonly System.Windows.Forms.Timer replyTimeout=new(){Interval=12000};
    private string section="Device", baseChoice="", baseCurve="", baseRail="", checkedChoice="";
    private int commandId, waitingId;
    private string waitingFor="";
    private bool loading,penPaused,penOnline,light;
    private StudioState? live;
    private Icon? currentIcon;
    private string lastTray="";
    private readonly List<Control> sideControls=new();
    private sealed record StudioState(string Model,int View,bool Ready,string Choice,string Curve,bool Right,bool Latch,string Codec,
        int Width,int Height,int Bitrate,string Metric,string Pen);
    private static readonly JsonSerializerOptions JsonOptions=new(){PropertyNameCaseInsensitive=true};
    private Color Ink=>SystemInformation.HighContrast?SystemColors.WindowText:light?Color.FromArgb(19,39,52):Color.FromArgb(232,242,247);
    private Color Base=>SystemInformation.HighContrast?SystemColors.Window:light?Color.FromArgb(239,241,247):Color.FromArgb(23,25,33);
    private Color PanelColor=>SystemInformation.HighContrast?SystemColors.Window:light?Color.FromArgb(250,251,254):Color.FromArgb(34,38,49);
    private Color Accent=>SystemInformation.HighContrast?SystemColors.Highlight:light?Color.FromArgb(210,226,252):Color.FromArgb(53,74,106);
    private static Label LabelFor(string text,float size=10,bool bold=false)=>new(){Text=text,AutoSize=true,
        BackColor=Color.Transparent,Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular),Margin=new(0,3,6,5)};
    private static Button ButtonFor(string text)=>new StudioButton(){Text=text,AutoSize=true,MinimumSize=new(82,36),FlatStyle=FlatStyle.Flat,
        Padding=new(7,2,7,2),Margin=new(0,3,8,5),Cursor=Cursors.Hand,UseVisualStyleBackColor=false};
    private static ComboBox Choice(string name,string[] items){
        var v=new ComboBox(){AccessibleName=name,DropDownStyle=ComboBoxStyle.DropDownList,Width=194,FlatStyle=FlatStyle.Flat};
        v.Items.AddRange(items);v.SelectedIndex=0;return v;
    }
    private static NumericUpDown Number(string name,int max)=>new(){AccessibleName=name,Maximum=max,Width=78};
    private static FlowLayoutPanel Row()=>new(){AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=new(0,1,0,6)};
    private static FlowLayoutPanel Stack()=>new(){AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=Padding.Empty};
    private static Control Field(string label,Control editor){
        var col=Stack();col.Margin=new(0,2,14,5);col.Controls.Add(LabelFor(label,9));col.Controls.Add(editor);return col;
    }
    private static FlowLayoutPanel Line(params Control[] items){var row=Row();row.Controls.AddRange(items);return row;}
    private static Button ActionButton(string text,Action action){var b=ButtonFor(text);b.Click+=(_,_)=>action();return b;}
    private void BuildStudio(){
        Font=new Font("Segoe UI",10.5f);var shell=new TableLayoutPanel(){Dock=DockStyle.Fill,Padding=new(20),ColumnCount=2,RowCount=2};
        shell.ColumnStyles.Add(new(SizeType.Absolute,199));shell.ColumnStyles.Add(new(SizeType.Percent,100));
        shell.RowStyles.Add(new(SizeType.Absolute,138));shell.RowStyles.Add(new(SizeType.Percent,100));
        Controls.Add(shell);hero.Margin=new(0,0,0,12);shell.Controls.Add(hero,0,0);shell.SetColumnSpan(hero,2);
        var headerLayout=new TableLayoutPanel { Dock=DockStyle.Fill, BackColor=Color.Transparent,
            Padding=new(24,15,24,12), ColumnCount=2, RowCount=1 };
        headerLayout.ColumnStyles.Add(new(SizeType.Percent,100));headerLayout.ColumnStyles.Add(new(SizeType.AutoSize));
        var head=Stack();head.BackColor=Color.Transparent;head.Controls.AddRange([connection,device,metric]);
        var meter=Stack();meter.BackColor=Color.Transparent;meter.Anchor=AnchorStyles.Right;meter.Controls.AddRange([pressureValue,pressure]);
        headerLayout.Resize+=(_,_)=>{
            var limit=new Size(Math.Max(160,headerLayout.ClientSize.Width-meter.Width-headerLayout.Padding.Horizontal-30),0);
            foreach(var label in new[]{connection,device,metric}) label.MaximumSize=limit;
        };
        headerLayout.Controls.Add(head,0,0);headerLayout.Controls.Add(meter,1,0);hero.Controls.Add(headerLayout);
        var nav=new FlowLayoutPanel(){Dock=DockStyle.Fill,Padding=new(0,12,0,0),Margin=new(0,0,12,0),FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true};
        shell.Controls.Add(nav,0,1);
        var brand=LabelFor("Tablet Pen",16,true);brand.Margin=new(8,4,0,15);nav.Controls.Add(brand);
        string[] icons=["\uE70A","\uE7F4","\uE714","\uED63","\uE765","\uE713"];
        Color[] colors=[Color.RoyalBlue,Color.FromArgb(0,146,161),Color.FromArgb(134,87,212),Color.FromArgb(218,111,28),Color.FromArgb(213,68,115),Color.SlateGray];
        foreach(var (name,i) in Sections.Select((n,i)=>(n,i))){
            var b=new StudioButton {Text=T(name),Glyph=icons[i],GlyphColor=colors[i],Size=new(179,45),Margin=new(0,0,0,3),AccessibleName=T(name),Cursor=Cursors.Hand};
            b.Click+=(_,_)=>Navigate(name);tabs[name]=b;nav.Controls.Add(b);
            var p=new FlowLayoutPanel(){Dock=DockStyle.Fill,AutoScroll=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new(16,8,8,8)};
            pages[name]=p;pageHost.Controls.Add(p);
        }
        var body=new TableLayoutPanel(){Dock=DockStyle.Fill,RowCount=2,ColumnCount=1,Padding=new(12),Margin=Padding.Empty};
        body.Resize+=(_,_)=>{
            if(body.Width<40 || body.Height<40)return;
            using var outline=new System.Drawing.Drawing2D.GraphicsPath();
            outline.AddRoundedRectangle(body.ClientRectangle,new Size(36,36));
            var old=body.Region;body.Region=new Region(outline);old?.Dispose();
        };
        body.ColumnStyles.Add(new(SizeType.Percent,100));body.RowStyles.Add(new(SizeType.AutoSize));body.RowStyles.Add(new(SizeType.Percent,100));
        pageTitle.Margin=new(16,8,0,0);body.Controls.Add(pageTitle);body.Controls.Add(pageHost);shell.Controls.Add(body,1,1);sideControls.Add(body);
        AddUsbControls();
        void Add(string name,params Control[] widgets)=>pages[name].Controls.AddRange(widgets);
        setupGuide.Click+=(_,_)=>ShowSetup();
        forgetPair.Click+=(_,_)=>ForgetWireless();
        foreach (StudioButton b in new[]{enrollButton,displayApply,videoApply,railApply,curveApply}) b.Primary=true;
        var preferences=LabelFor("Preferences",12,true);preferences.Margin=new(0,15,0,6);
        Add("Device",transportLabel,usbStatus,Line(enrollButton,wifiButton),preferences,wifiOnly,atLogin,
            Line(fix,setupGuide,toggle),forgetPair);
        pages["Device"].Resize+=(_,_)=>{
            int width=Math.Max(220,pages["Device"].ClientSize.Width-60);
            usbStatus.MaximumSize=transportLabel.MaximumSize=new Size(width,0);
        };
        displays.Width=345;
        Add("Display",Field("Monitor",displays),preview,Field("Picture area",area),regionRow,Line(displayApply,ActionButton("Alignment test",OpenAlignment)),displayResult);
        for(int i=0;i<4;i++)regionRow.Controls.Add(Field(box[i].AccessibleName!,box[i]));
        for(int i=4;i<6;i++)customRow.Controls.Add(Field(box[i].AccessibleName!,box[i]));
        Add("Video",activeLabel,Field("Codec preference",codec),Line(Field("Resolution",resolution),Field("Target FPS",fps)),customRow,
            Field("Quality",quality),videoApply,profileResult);
        Add("Pen",Field("Pressure curve",curve),Line(levels.Select(n=>Field(n.AccessibleName!,n)).ToArray()),Line(curveApply,pauseButton,ActionButton("Pen Inspector",OpenInspector)),curveResult,stats);
        Add("Express keys",LabelFor("Krita  /  Clip Studio Paint",12,true),LabelFor("Undo   ·   Redo   ·   Brush   ·   Eraser   ·   Size −   ·   Size +"),
            LabelFor("Clip Studio Paint adds Pen, Pick color and Select."),
            LabelFor("Use two fingers on the canvas to pan, zoom or rotate."),
            LabelFor("Modifiers     Space   ·   Ctrl   ·   Shift   ·   Alt"),Line(Field("Toolbar side",side),Field("Modifiers",modifier)),railApply,railResult);
        log.Dock=DockStyle.None;log.Size=new(464,200);log.WordWrap=true;log.AccessibleName="Connection log";
        Add("Advanced",Line(adbButton,elevate),ActionButton("Export diagnostics…",SaveDiagnostics),LabelFor("Connection log",12,true),log);
        pages["Advanced"].Resize+=(_,_)=>log.Width=Math.Max(200,pages["Advanced"].ClientSize.Width-42);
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
        ApplyTheme();Navigate("Device");ResetStudio();UpdateStudioStatus();
        FormClosed+=(_,_)=>{SystemEvents.UserPreferenceChanged-=SystemThemeChanged;debounce.Dispose();replyTimeout.Dispose();currentIcon?.Dispose();};
    }
    private void Navigate(string name){
        section=name;pageTitle.Text=T(name);
        foreach(var p in pages)p.Value.Visible=p.Key==name;
        pages[name].BringToFront();
        foreach(var b in tabs)b.Value.BackColor=b.Key==name?Accent:Base;
    }
    private void SystemThemeChanged(object sender,UserPreferenceChangedEventArgs e)=>Post(ApplyTheme);
    private void ApplyTheme(){
        using var theme=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        light=theme?.GetValue("AppsUseLightTheme") is not 0;
        BackColor=Base;ForeColor=Ink;
        void Style(Control parent){
            foreach(Control c in parent.Controls){
                if(c is Button b){b.FlatStyle=FlatStyle.Flat;b.BackColor=light?Color.White:Color.FromArgb(51,55,69);b.FlatAppearance.BorderColor=light?Color.FromArgb(215,220,232):Color.FromArgb(73,79,96);}
                else if(c is ComboBox or NumericUpDown or TextBox)c.BackColor=PanelColor;
                c.ForeColor=Ink;Style(c);
            }
        }
        hero.Light=light;hero.BackColor=Base;hero.Invalidate();
        foreach(var c in sideControls)c.BackColor=PanelColor;
        pageHost.BackColor=PanelColor;Style(this);Navigate(section);
        if(!SystemInformation.HighContrast)device.ForeColor=metric.ForeColor=usbStatus.ForeColor=light?Color.FromArgb(67,80,111):Color.FromArgb(189,201,225);
    }
    private void PaintCrop(object? sender,PaintEventArgs e){
        var screen=displays.SelectedItem is Display d?Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==d.Name):null;
        if(screen==null)return;
        int w=screen.Bounds.Width,h=screen.Bounds.Height;float scale=Math.Min((preview.Width-10f)/w,(preview.Height-10f)/h);
        var full=new RectangleF((preview.Width-w*scale)/2,4,w*scale,h*scale);
        using var bg=new SolidBrush(Color.FromArgb(34,61,75));e.Graphics.FillRectangle(bg,full);
        var crop=area.SelectedIndex==2 && box[2].Value>0 && box[3].Value>0?new Rectangle((int)box[0].Value,(int)box[1].Value,(int)box[2].Value,(int)box[3].Value):
            area.SelectedIndex==1&&live?.Choice.Split(',').ElementAtOrDefault(1)=="Fill"?videoCrop??new(Point.Empty,screen.Bounds.Size):new(Point.Empty,screen.Bounds.Size);
        using var pen=new Pen(light?Color.Teal:Color.Turquoise,2);e.Graphics.DrawRectangle(pen,full.X+crop.X*scale,full.Y+crop.Y*scale,crop.Width*scale,crop.Height*scale);
    }
    private void ForgetWireless(){
        if(settings.Wifi.Length==0)return;
        if(MessageBox.Show(this,"Remove this tablet’s saved Wi-Fi pairing?","Forget Wi-Fi pairing",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
        settings.Wifi="";wifiOnly.Checked=false;wifiOnly.Enabled=false;
        if(wirelessWorker) StopWorker();ShowStatus("Wi-Fi pairing removed.");
    }
    private void ShowSetup(){
        using var wizard=new Form(){Text="Set up Tablet Pen",ClientSize=new(466,285),AutoScroll=true,StartPosition=FormStartPosition.CenterParent,BackColor=Base,ForeColor=Ink,Font=Font,AutoScaleMode=AutoScaleMode.Dpi};
        var stack=Stack();stack.Padding=new(20);wizard.Controls.Add(stack);
        var title=LabelFor("",16,true);var hint=LabelFor("");hint.MaximumSize=new(400,0);
        var terms=new LinkLabel {Text="Read Google’s Android SDK license",AutoSize=true,LinkColor=Ink};
        terms.LinkClicked+=(_,_)=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(SupportPackage.Terms){UseShellExecute=true});
        using var cancel=new CancellationTokenSource();
        wizard.FormClosed+=(_,_)=>cancel.Cancel();
        var next=new StudioButton{Text="Next",Primary=true,AutoSize=true,MinimumSize=new(112,38),Padding=new(12,3,12,3),Margin=new(0,16,0,6)};
        stack.Controls.AddRange([title,hint,terms,next]);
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
            Write("connection.log",log.Text);Write("profile.json",JsonSerializer.Serialize(new{monitor=settings.Monitor,state=live,penPaused,transport=wirelessWorker?"Wi-Fi":"USB"}));
        }catch(IOException ex){MessageBox.Show(this,ex.Message,Text);}
    }
}
