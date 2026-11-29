# PowerShell 7. Exercises the installed app through its toolbar and Android stylus events.
# Settings return to 720p Fit. The Windows calibration window remains open for a physical pen check.
$ErrorActionPreference = 'Stop'
$settings = 'HKCU:\Software\TabletUSB\TabletPen'
$adb = (Get-ItemProperty $settings -Name Adb).Adb
$serial = (Get-ItemProperty $settings -Name UsbSerial).UsbSerial
if ((& $adb -d get-serialno 2>$null) -ne $serial) { throw 'Connect the enrolled tablet by USB for the on-device test.' }
$uiPath = "/data/local/tmp/tabletusb-alignment-$PID.xml"
$exe = (Resolve-Path (Join-Path $PSScriptRoot '../dist/windows/TabletPen.exe')).Path
$log = Join-Path $env:LOCALAPPDATA 'TabletUSB/connection.log'
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class CalibrationWindow {
    [StructLayout(LayoutKind.Sequential)] public struct Pixel { public int x,y; }
    [DllImport("user32")] static extern IntPtr WindowFromPoint(Pixel p);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder buf, int size);
    [DllImport("user32")] static extern bool ClientToScreen(IntPtr h, ref Pixel p);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string name,string title);
    [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    public static Pixel Target(int x,int y) {
        var old=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try {
            var hwnd=FindWindow(null,"Mirror alignment and latency test");
            var p=new Pixel{x=x,y=y};
            if(hwnd==IntPtr.Zero || !ClientToScreen(hwnd,ref p) || WindowFromPoint(p)!=hwnd)
                throw new InvalidOperationException("A calibration target is obscured. No tap sent.");
            return p;
        } finally { SetThreadDpiAwarenessContext(old); }
    }
}
'@
function Get-Panel {
    for($attempt=0;$attempt -lt 3;$attempt++) {
        $dump = & $adb -s $serial shell uiautomator dump --compressed $uiPath 2>&1
        if ($LASTEXITCODE -eq 0 -and "$dump" -match 'dumped to:') {
            return [xml]((& $adb -s $serial shell cat $uiPath) -join ' ')
        }
    }
    throw "Android could not read the current controls: $dump"
}
function Find-Control($panel,[string]$key,[string]$attribute='text') {
    @($panel.SelectNodes('//node') | Where-Object {
        $_.package -eq 'dev.tabletusb.pen' -and $_.GetAttribute($attribute) -ieq $key -and $_.enabled -eq 'true'
    }) | Select-Object -Last 1
}
function Tap-Control($node) {
    if (!$node -or $node.bounds -notmatch '^\[(\d+),(\d+)\]\[(\d+),(\d+)\]$') { throw 'Requested tablet control is unavailable.' }
    $x=[int](([int]$Matches[1]+[int]$Matches[3])/2); $y=[int](([int]$Matches[2]+[int]$Matches[4])/2)
    & $adb -s $serial shell input tap $x $y
}
function Select-Value([string]$name,[string]$value) {
    $panel=Get-Panel
    $selector=Find-Control $panel $name 'content-desc'
    if (!$selector) { throw "Missing $name selector." }
    if ($selector.SelectSingleNode(".//node[@text='$value']")) {return}
    Tap-Control $selector
    Tap-Control (Find-Control (Get-Panel) $value)
}
function Open-MirrorSettings {
    $deadline=[DateTime]::UtcNow.AddSeconds(28)
    do {
        $panel=Get-Panel
        if(Find-Control $panel 'Picture area' 'content-desc'){return}
        $next=Find-Control $panel 'Mirror'
        if(!$next){$next=Find-Control $panel 'More'}
        if(!$next){$next=Find-Control $panel 'Tools' 'content-desc'}
        if($next){Tap-Control $next}
    }while([DateTime]::UtcNow -lt $deadline)
    throw 'The tablet did not open Mirror settings.'
}
function Set-Field([string]$name,[int]$value) {
    $field=Find-Control (Get-Panel) $name 'content-desc'
    if ($field.text -eq "$value") {return}
    Tap-Control $field
    & $adb -s $serial shell input keycombination KEYCODE_CTRL_LEFT KEYCODE_A
    & $adb -s $serial shell input text "$value"
    & $adb -s $serial shell input keyevent KEYCODE_BACK
}
function Get-View {
    $line=(& $adb -s $serial logcat -d -t 5000 -s 'TabletVideo:I') | Select-String 'Aligned view (\d+) (Fit|Fill|Region) tablet (\d+),(\d+),(\d+),(\d+) source (\d+),(\d+),(\d+),(\d+) encoded (\d+)x(\d+)' | Select-Object -Last 1
    if (!$line) {return}
    $g=$line.Matches[0].Groups
    [pscustomobject]@{Id=[int]$g[1].Value;Mode=$g[2].Value;X=[int]$g[3].Value;Y=[int]$g[4].Value;W=[int]$g[5].Value;H=[int]$g[6].Value;
        Left=[int]$g[7].Value;Top=[int]$g[8].Value;SW=[int]$g[9].Value;SH=[int]$g[10].Value;EW=[int]$g[11].Value;EH=[int]$g[12].Value}
}
function Set-Mirror([string]$mode,$region) {
    $previous=Get-View
    Open-MirrorSettings
    Select-Value 'Mirror resolution' '720p'
    $label=@{Fit='Fit · whole monitor';Fill='Fill · centered crop';Region='Region · monitor pixels'}[$mode]
    Select-Value 'Picture area' $label
    if ($mode -eq 'Region') { foreach($field in @('Left','Top','Width','Height')) {Set-Field $field $region[$field]} }
    $deadline=[DateTime]::UtcNow.AddSeconds(20)
    do { $ok=Find-Control (Get-Panel) 'Apply' } until ($ok -or [DateTime]::UtcNow -gt $deadline)
    Tap-Control $ok
    $deadline=[DateTime]::UtcNow.AddSeconds(35)
    do {
        Start-Sleep -Milliseconds 300
        $v=Get-View
        if($v -and $v.Id -ne $previous.Id -and $v.Mode -eq $mode -and $v.EW -le 1280 -and $v.EH -le 720) { return $v }
    } while([DateTime]::UtcNow -lt $deadline)
    throw "Tablet did not render and enable input for 720p $mode."
}
function Get-Screen {
    $info=[Diagnostics.ProcessStartInfo]::new($adb)
    $info.UseShellExecute=$false; $info.CreateNoWindow=$true; $info.RedirectStandardOutput=$true
    foreach($arg in @('-s',$serial,'exec-out','screencap','-p')) { $info.ArgumentList.Add($arg) }
    $p=[Diagnostics.Process]::Start($info); $mem=[IO.MemoryStream]::new()
    try {
        $p.StandardOutput.BaseStream.CopyTo($mem);$p.WaitForExit()
        if($p.ExitCode){throw 'Tablet screen capture failed.'}
        $mem.Position=0; $bmp=[Drawing.Bitmap]::new($mem)
        try { return [Drawing.Bitmap]::new($bmp) } finally {$bmp.Dispose()}
    } finally {$mem.Dispose();$p.Dispose()}
}
function Check-Targets($v) {
    $bitmap=Get-Screen
    try {
        $crosses=@(@(32,32),@(($v.SW-33),32),@(32,($v.SH-33)),@(($v.SW-33),($v.SH-33)),@([int]([Math]::Floor($v.SW/2)),[int]([Math]::Floor($v.SH/2))))
        $edges=@(@(0,0),@(($v.SW-1),0),@(0,($v.SH-1)),@(($v.SW-1),($v.SH-1)))
        foreach($xy in ($crosses+$edges)) {
            $sx=$v.Left+$xy[0]; $sy=$v.Top+$xy[1]
            $tx=[int][Math]::Round($v.X+$xy[0]*($v.W-1)/($v.SW-1));$ty=[int][Math]::Round($v.Y+$xy[1]*($v.H-1)/($v.SH-1))
            # Verify the turquoise cross actually appears in the decoded tablet image at the mapped point.
            $horizontal=0;$vertical=0
            if($xy[0] -gt 0 -and $xy[0] -lt $v.SW-1) {
              foreach($a in -14..14) {foreach($b in -2..2) {
                $c=$bitmap.GetPixel($tx+$a,$ty+$b)
                if($c.G -gt 125 -and ($c.G-$c.R) -gt 55 -and ($c.B-$c.R) -gt 35){$horizontal++}
                $c=$bitmap.GetPixel($tx+$b,$ty+$a)
                if($c.G -gt 125 -and ($c.G-$c.R) -gt 55 -and ($c.B-$c.R) -gt 35){$vertical++}
              }}
              if($horizontal -lt 12 -or $vertical -lt 12){throw "Missing visible $($v.Mode) cross at tablet $tx,$ty."}
            }
            $target=[CalibrationWindow]::Target($sx,$sy)
            $before=(Get-Content -LiteralPath $log -Tail 100 | Select-String 'Calibration WM_POINTERDOWN' | Select-Object -Last 1).Line
            & $adb -s $serial shell input stylus tap $tx $ty
            $deadline=[DateTime]::UtcNow.AddSeconds(3)
            do {
                $last=(Get-Content -LiteralPath $log -Tail 100 | Select-String 'Calibration WM_POINTERDOWN' | Select-Object -Last 1).Line
                if($last -and $last -ne $before){break}
                Start-Sleep -Milliseconds 50
            }while([DateTime]::UtcNow -lt $deadline)
            if($last -eq $before -or $last -notmatch 'desktop (-?\d+),(-?\d+)$'){throw "Missing Windows pen-down from tablet $tx,$ty."}
            $dx=[int]$Matches[1]-$target.x;$dy=[int]$Matches[2]-$target.y
            if($dx -ne 0 -or $dy -ne 0){throw "Target $sx,$sy missed by $dx,$dy physical pixels."}
            "$($v.Mode) $($v.EW)x$($v.EH) tablet $tx,$ty -> desktop $($target.x),$($target.y), exact"
        }
    } finally {$bitmap.Dispose()}
}
if ($MyInvocation.InvocationName -eq '.') { return }
Start-Process -FilePath $exe -ArgumentList '--alignment-test' -WindowStyle Hidden -Wait
try {
    $fit=Set-Mirror 'Fit' $null
    Check-Targets $fit
    $fill=Set-Mirror 'Fill' $null
    Check-Targets $fill
    $region=@{Left=[int]($fit.SW/5);Top=[int]($fit.SH/6);Width=[int]($fit.SW/2);Height=[int]($fit.SH*2/3)}
    $selected=Set-Mirror 'Region' $region
    if($selected.Left -ne $region.Left -or $selected.Top -ne $region.Top -or $selected.SW -ne $region.Width -or $selected.SH -ne $region.Height){throw 'Region differs from the requested rectangle.'}
    Check-Targets $selected
} finally {
    & $adb -s $serial shell rm -f $uiPath
}
$final=Set-Mirror 'Fit' $null
& $adb -s $serial shell rm -f $uiPath
$prefs=[xml]((& $adb -s $serial shell run-as dev.tabletusb.pen cat shared_prefs/drawing.xml) -join '')
if($prefs.SelectSingleNode("/map/string[@name='pressure']").InnerText -ne '14,32,58'){throw 'Stored curve differs from Firm.'}
"Restored 720p Fit ($($final.EW)x$($final.EH)); Firm 14/32/58 verified."
