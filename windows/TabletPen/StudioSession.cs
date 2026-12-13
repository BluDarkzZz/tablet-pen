using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TabletPen;

internal sealed partial class MainWindow
{
    private bool WorkerCommand(string command) {
        try { if(worker is not {HasExited:false} p)return false;p.StandardInput.WriteLine(command);return true; }
        catch(Exception e) when(e is IOException or InvalidOperationException){return false;}
    }
    private void ConnectStudio(){
        if(settings.Paused){ToggleConnection();return;}
        if(settings.Serial.Length==0){ShowWindow();ShowSetup();return;}
        if(live?.Ready==true){ShowWindow();Navigate("Device");return;}
        retryAt=0;SchedulePoll();
    }
    private void TogglePen(){
        penPaused=!penPaused;WorkerCommand(penPaused?"PAUSE ON":"PAUSE OFF");
        pauseButton.Text=penPaused?"Resume pen":"Pause pen";
        if(penPaused)SetPressure(0);
        UpdateStudioStatus();
    }
    private void FixConnection(){
        string text=fix.Text;
        if(text=="Resume pen"){TogglePen();return;}
        if(text=="Set up USB support"){ShowSetup();return;}
        if(text=="Choose monitor"){Navigate("Display");displays.Focus();return;}
        if(text=="Pair again over USB"){if(ready && !wirelessWorker)wifiButton.PerformClick();else ShowSetup();return;}
        if(text=="Retry mirror"){if(!WorkerCommand("STUDIO {\"op\":\"retry\"}"))ConnectStudio();return;}
        if(text=="Setup guide"){ShowSetup();return;}
        ConnectStudio();
    }
    private void SetPressure(int value){value=Math.Clamp(value,0,1024);pressure.Value=value;pressureValue.Text=$"Pressure   {value} / 1024";}
    private void UpdateStudioStatus(){
        string diagnostic=usbStatus.Text;
        bool drawing=live?.Ready==true && penOnline && live.Pen.EndsWith("pen ready");
        string transport=wirelessWorker?"encrypted Wi-Fi":"USB";
        var (description,action)=true switch{
            _ when drawing && penPaused=>(T("Paused"),"Resume pen"),
            _ when drawing=>($"Connected via {transport}",""),
            _ when settings.Paused=>("Drawing connection paused.","Resume connection"),
            _ when diagnostic.Contains("USB support is missing",StringComparison.OrdinalIgnoreCase)=>("USB support is ready to set up.","Set up USB support"),
            _ when diagnostic.Contains("monitor is unavailable")=>(T("MissingMonitor"),"Choose monitor"),
            _ when diagnostic.Contains("approve",StringComparison.OrdinalIgnoreCase) && settings.Serial.Length!=0=>(T("Authorize"),"Setup guide"),
            _ when diagnostic.Contains("verify",StringComparison.OrdinalIgnoreCase) || diagnostic.Contains("certificate",StringComparison.OrdinalIgnoreCase)=>(T("WifiError"),"Pair again over USB"),
            _ when penOnline && live?.Ready!=true=>(T("MirrorOnlyError"),"Retry mirror"),
            _ when ready || live!=null=>(T("Connecting"),""),
            _ when wirelessWorker=>("Waiting for Wi-Fi","Setup guide"),
            _ =>(T("Waiting"),"Setup guide")
        };
        if(connection.Text!=description)connection.Text=description;
        linkStatus.Text=drawing && !penPaused ? "●  "+(wirelessWorker?"Wi-Fi connected":"USB connected")
            : penPaused || settings.Paused ? "●  Paused" : "○  Waiting";
        touchState.Text=live?.Touch switch {
            "Touch"=>"Tap, drag and scroll anywhere on the mirrored desktop.",
            "Gestures"=>"Use two fingers in Clip Studio Paint or Krita. Single touches are ignored.",
            "Pen only"=>"Fingers only operate the tablet controls. The pen still draws.",
            _=>"Connect an updated tablet to change touch controls."
        };
        fix.Visible=action.Length!=0;fix.Text=action;
        setupGuide.Visible=action!="Setup guide";
        forgetPair.Visible=settings.Wifi.Length>0;
        device.Text=live==null?(wirelessWorker?"Open Tablet Pen on the paired tablet.":settings.Paused?"Resume to reconnect your tablet.":"Connect and unlock your tablet to begin."):$"{live.Model}   ·   {live.Width} × {live.Height}   ·   {live.Codec}   ·   {live.Bitrate/1e6:F1} Mb/s target";
        var fields=live?.Choice.Split(',');
        metric.Text=fields?.Length==11?$"{fields[1]}   ·   {fields[2]} FPS target   ·   {(live!.Metric.Length>0?live.Metric:"Measuring decoder")}":"";
        metric.Visible=metric.Text.Length>0;
        var path=wirelessWorker?"Wi-Fi":"USB";
        transportLabel.Text=$"Pen   {(penPaused?"Paused":penOnline?path:"Waiting")}       Mirror   {(live?.Ready==true?path:"Waiting")}       Wi-Fi   {(settings.Wifi.Length>0?"Paired":"Unpaired")}";
        connectionDetail.Text=diagnostic.Length>0 && !drawing && (diagnostic.Contains("failed",StringComparison.OrdinalIgnoreCase)
            || diagnostic.Contains("error",StringComparison.OrdinalIgnoreCase) || diagnostic.Contains("approve",StringComparison.OrdinalIgnoreCase)) ? diagnostic :
            mode==ConnectionMode.Usb ? "Stay on the cable. If USB drops, wait for it to reconnect." :
            mode==ConnectionMode.Wifi ? "Stay on encrypted Wi-Fi, even while charging." :
            drawing ? (wirelessWorker?"Pen and video are encrypted over Wi-Fi.":
            settings.Wifi.Length>0?"Unplug the cable to keep drawing over Wi-Fi.":"Pair once over USB to draw wirelessly.") :
            diagnostic.StartsWith("Waiting for USB tablet") || diagnostic.StartsWith("Waiting for paired tablet") || diagnostic.Length==0 ?
            "Use a USB data cable and approve this PC on the tablet." : diagnostic;
        string indicator=drawing&&!penPaused?"online":penPaused||settings.Paused?"paused":ready?"starting":"waiting";
        if(lastTray!=indicator){
            lastTray=indicator;
            Color c=indicator switch{"online"=>Color.FromArgb(114,230,194),"starting"=>Color.Gold,"paused"=>Color.LightSalmon,_=>Color.Silver};
            using var bitmap=new Bitmap(32,32);using(var g=Graphics.FromImage(bitmap)){
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using var fill=new SolidBrush(Color.FromArgb(24,45,60));g.FillEllipse(fill,1,1,30,30);
                using var stroke=new Pen(c,3);g.DrawLine(stroke,9,22,22,9);g.DrawEllipse(stroke,6,6,20,20);
            }
            nint handle=bitmap.GetHicon();
            try{var old=currentIcon;currentIcon=(Icon)Icon.FromHandle(handle).Clone();tray.Icon=currentIcon;old?.Dispose();}
            finally{DestroyIcon(handle);}
        }
        tray.Text="Tablet Pen · "+description[..Math.Min(46,description.Length)];
    }
    [System.Runtime.InteropServices.DllImport("user32")] private static extern bool DestroyIcon(nint handle);
    private void ResetStudio(){
        live=null;penOnline=false;lastTabletState=0;ClearProfile();SetPressure(0);UpdateStudioStatus();
    }
    private void ClearProfile(){
        debounce.Stop();replyTimeout.Stop();waitingFor="";checkedChoice="";baseChoice="";baseCurve="";baseRail="";
        activeLabel.Text="Connect the tablet to edit video settings.";profileResult.Text=displayResult.Text=curveResult.Text=railResult.Text="";
        EditorButtons();
    }
    private bool StudioOutput(string line){
        if(line=="PEN OFF"){penOnline=false;SetPressure(0);UpdateStudioStatus();return true;}
        if(line.StartsWith("Tablet connected.")){penOnline=true;UpdateStudioStatus();return false;}
        if(line.StartsWith("Drawing channel ") && (line.Contains("certificate",StringComparison.OrdinalIgnoreCase)||line.Contains("authenticate",StringComparison.OrdinalIgnoreCase)))ShowStatus(T("WifiError"));
        if(line.StartsWith("STAT ")){
            var match=Regex.Match(line,@"Windows  p (\d+)/1024");
            if(match.Success && int.TryParse(match.Groups[1].Value,out int v))SetPressure(v);
            return false;
        }
        if(!line.StartsWith("STUDIO "))return false;
        if(line=="STUDIO OFF"){live=null;ClearProfile();UpdateStudioStatus();return true;}
        try{
            using var json=JsonDocument.Parse(line[7..]);var root=json.RootElement;
            if(root.GetProperty("kind").GetString()=="reply"){
                if(root.GetProperty("id").GetInt32()!=waitingId)return true;
                var op=waitingFor;waitingFor="";replyTimeout.Stop();
                bool ok=root.GetProperty("ok").GetBoolean();
                if(op=="probe")checkedChoice=ok?Draft():"";
                SetResult(op,root.GetProperty("message").GetString()??"");EditorButtons();return true;
            }
            var state=root.Deserialize<StudioState>(JsonOptions);
            if(state==null || state.Choice?.Split(',').Length!=11 || state.Curve?.Split(',').Length!=3 || state.Pen==null || state.Metric==null)return true;
            bool viewChanged=live?.View!=state.View;
            live=state;lastTabletState=Environment.TickCount64;
            if(baseChoice!=state.Choice || viewChanged){LoadChoice(state.Choice);checkedChoice="";profileResult.Text=displayResult.Text="";}
            if(baseCurve!=state.Curve){SetLevels(state.Curve);baseCurve=state.Curve;}
            string rail=RailKey(state.Right,state.Latch);
            if(baseRail!=rail){loading=true;side.SelectedIndex=state.Right?1:0;modifier.SelectedIndex=state.Latch?1:0;loading=false;baseRail=rail;}
            activeLabel.Text=$"Active codec    {state.Codec}     ·     {state.Width} × {state.Height}     ·     {state.Bitrate/1e6:F1} Mb/s target";
            UpdateStudioStatus();EditorButtons();
        }catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException){ /* Ignore incomplete telemetry. */ }
        return true;
    }
    private static string RailKey(bool right,bool latch)=>$"{right},{latch}".ToLowerInvariant();
    private static int CurveIndex(string text)=>text switch{"42,68,86"=>0,"25,50,75"=>1,"14,32,58"=>2,_=>3};
    private string CurveText()=>string.Join(",",levels.Select(n=>(int)n.Value));
    private void SetLevels(string text){
        var a=text.Split(',');
        if(a.Length!=3 || !a.All(s=>int.TryParse(s,out int n)&&n is >=0 and <=100))return;
        loading=true;for(int i=0;i<3;i++)levels[i].Value=int.Parse(a[i]);curve.SelectedIndex=CurveIndex(text);loading=false;
    }
    private void LoadChoice(string text){
        var p=text.Split(',');
        if(p.Length!=11)return;
        loading=true;
        try{
            resolution.SelectedIndex=Array.IndexOf(Presets,p[0]);area.SelectedItem=p[1];fps.SelectedItem=p[2];codec.SelectedIndex=Array.IndexOf(Codecs,p[9]);quality.SelectedItem=p[10];
            int[] indices=[5,6,7,8,3,4];
            for(int i=0;i<indices.Length;i++)if(decimal.TryParse(p[indices[i]],out var n))box[i].Value=Math.Clamp(n,box[i].Minimum,box[i].Maximum);
            baseChoice=text;
        }finally{loading=false;}
        DraftVisibility();
    }
    private string Draft()=>string.Join(",",Presets[Math.Max(0,resolution.SelectedIndex)],area.SelectedItem,fps.SelectedItem,
        (int)box[4].Value,(int)box[5].Value,(int)box[0].Value,(int)box[1].Value,(int)box[2].Value,(int)box[3].Value,
        Codecs[Math.Max(0,codec.SelectedIndex)],quality.SelectedItem);
    private void DraftVisibility(){
        regionRow.Visible=area.SelectedIndex==2;customRow.Visible=resolution.SelectedIndex==6;preview.Invalidate();
    }
    private void DraftChanged(){
        if(loading)return;
        if(area.SelectedIndex==2 && box[2].Value==0 && box[3].Value==0 && displays.SelectedItem is Display d &&
            Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==d.Name) is {} monitor){
            loading=true;box[2].Value=monitor.Bounds.Width;box[3].Value=monitor.Bounds.Height;loading=false;
        }
        DraftVisibility();checkedChoice="";debounce.Stop();
        if(waitingFor=="probe"){waitingId=0;waitingFor="";replyTimeout.Stop();}
        if(live?.Ready==true && Draft()!=baseChoice){SetResult("probe","Checking tablet and PC…");debounce.Start();}
        else SetResult("probe","");
        EditorButtons();
    }
    private void EditorButtons(){
        bool online=live?.Ready==true;
        foreach(StudioButton mode in touchModes) {
            mode.Enabled=online && live?.Touch!=null && waitingFor=="";
            mode.Selected=mode.Text==live?.Touch;
            mode.Invalidate();
        }
        foreach(var c in new Control[]{area,codec,fps,resolution,quality,curve,side,modifier}.Concat(box).Concat(levels))c.Enabled=online;
        displayApply.Enabled=videoApply.Enabled=online && waitingFor=="" && checkedChoice!="" && checkedChoice==Draft() && checkedChoice!=baseChoice;
        curveApply.Enabled=online && waitingFor=="" && CurveText()!=baseCurve && levels[0].Value<=levels[1].Value && levels[1].Value<=levels[2].Value;
        railApply.Enabled=online && waitingFor=="" && RailKey(side.SelectedIndex==1,modifier.SelectedIndex==1)!=baseRail;
    }
    private void SetResult(string op,string text){
        if(op=="curve")curveResult.Text=text;else if(op is "rail" or "touch")railResult.Text=text;else profileResult.Text=displayResult.Text=text;
    }
    private void SendAction(string op,object payload){
        if(live==null)return;
        var obj=JsonSerializer.SerializeToNode(payload)!.AsObject();obj["id"]=waitingId=++commandId;obj["view"]=live.View;
        waitingFor=op;replyTimeout.Stop();replyTimeout.Start();
        if(!WorkerCommand("STUDIO "+obj.ToJsonString())){waitingFor="";SetResult(op,"The tablet disconnected.");}
        EditorButtons();
    }
    private void ApplyVideo(){if(checkedChoice==Draft())SendAction("apply",new{op="apply",choice=Draft(),@base=baseChoice});}
}
