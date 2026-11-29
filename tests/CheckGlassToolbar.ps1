# PowerShell 7. Uses the enrolled tablet, the active profile and the guarded Windows calibration canvas.
[CmdletBinding()]
param([ValidateRange(10,50)][int]$SampleSeconds=16)
. (Join-Path $PSScriptRoot 'CompareTabletCodecs.ps1')

function Get-Center($node) {
    if (!$node -or $node.bounds -notmatch '^\[(\d+),(\d+)\]\[(\d+),(\d+)\]$') {throw 'Missing tablet control bounds.'}
    [pscustomobject]@{X=[int](([int]$Matches[1]+[int]$Matches[3])/2);
        Y=[int](([int]$Matches[2]+[int]$Matches[4])/2)}
}
function Set-Rail([bool]$expanded) {
    $panel=Get-Panel
    $hidden=Find-Control $panel 'Tools' 'content-desc'
    $shown=Find-Control $panel 'Hide tools' 'content-desc'
    if(!$hidden -and !$shown){throw 'Cannot locate the drawing toolbar.'}
    if($expanded -and $hidden){Tap-Control $hidden; $panel=Get-Panel}
    if(!$expanded -and $shown){Tap-Control $shown; $panel=Get-Panel}
    $label=if($expanded){'Hide tools'}else{'Tools'}
    if(!(Find-Control $panel $label 'content-desc')){throw "Unexpected toolbar state, expected $label."}
    return $panel
}
function Disabled-Undo($panel) {
    $node=$panel.SelectSingleNode("//node[@package='dev.tabletusb.pen' and @text='Undo' and @enabled='false']")
    if(!$node){throw 'Check requires the calibration window with drawing shortcuts inactive.'}
    Get-Center $node
}
function Test-ThroughRail($view,$point) {
    $sx=$view.Left+[int][math]::Floor(($point.X-$view.X)*($view.SW-1)/($view.W-1)+0.5)
    $sy=$view.Top+[int][math]::Floor(($point.Y-$view.Y)*($view.SH-1)/($view.H-1)+0.5)
    $target=[CalibrationWindow]::Target($sx,$sy)
    $before=(Get-Content $log -Tail 100 | Select-String 'Calibration WM_POINTERDOWN' | Select-Object -Last 1).Line
    & $adb -s $serial shell input stylus tap $point.X $point.Y
    $until=[DateTime]::UtcNow.AddSeconds(2)
    do{
        $line=(Get-Content $log -Tail 100 | Select-String 'Calibration WM_POINTERDOWN' | Select-Object -Last 1).Line
        if($line -ne $before -and $line -match "desktop $($target.x),$($target.y)$"){return "Under Undo at tablet $($point.X),$($point.Y) -> desktop $($target.x),$($target.y), exact"}
        Start-Sleep -Milliseconds 25
    }while([DateTime]::UtcNow -lt $until)
    throw "Stylus did not reach the expected pixel behind the open toolbar. Latest pen-down: $line"
}
function Get-Sample([bool]$expanded,$view,$point) {
    $panel=Set-Rail $expanded
    if($expanded){$point=Disabled-Undo $panel}
    $info=[Diagnostics.ProcessStartInfo]::new($adb)
    $info.UseShellExecute=$false; $info.CreateNoWindow=$true; $info.RedirectStandardOutput=$true
    foreach($arg in @('-s',$serial,'logcat','-v','epoch','-T','1','-s','TabletVideo:I')){$info.ArgumentList.Add($arg)}
    $trace=[Diagnostics.Process]::Start($info)
    $output=$trace.StandardOutput.ReadToEndAsync()
    # Keep the auto-hiding rail open via a stationary finger on an inactive shortcut.
    # The folded control run gets the same touch on the pen surface.
    & $adb -s $serial shell input touchscreen motionevent DOWN $point.X $point.Y
    try {
        $start=[long](& $adb -s $serial shell date +%s%3N)
        $shown=Measure-Presentation $SampleSeconds
        $end=[long](& $adb -s $serial shell date +%s%3N)
        $label=if($expanded){'Hide tools'}else{'Tools'}
        if(!(Find-Control (Get-Panel) $label 'content-desc')){throw "Toolbar changed during $label sample."}
    }finally{
        & $adb -s $serial shell input touchscreen motionevent CANCEL $point.X $point.Y
        if(!$trace.HasExited){$trace.Kill()}
        $trace.WaitForExit();$trace.Dispose()
    }
    if(!$shown){throw 'Android did not expose video layer presentation timing.'}
    $samples=($output.GetAwaiter().GetResult() -split '\r?\n') |
      Select-String "^\s*([0-9.]+).*?TabletVideo\s*: Bench view=$($view.Id) codec=HEVC size=1920x1080 target=120 frames=(\d+).* surfaceMs=([\d.]+) dropped=(\d+) rendered=(\d+) windowMs=(\d+)" |
      ForEach-Object {$_.Matches[0]}
    $frames=0L;$rendered=0L;$elapsed=0L;$ms=0.0;$drop=0
    foreach($sample in $samples){
        $g=$sample.Groups
        $at=[long](1000*[double]::Parse($g[1].Value,[cultureinfo]::InvariantCulture));$window=[int]$g[6].Value
        if ($at-$window -lt $start -or $at -gt $end){continue}
        $n=[int]$g[2].Value;$frames+=$n;$elapsed+=$window;$rendered+=[int]$g[5].Value;$drop+=[int]$g[4].Value
        $ms+=$n*[double]::Parse($g[3].Value,[cultureinfo]::InvariantCulture)
    }
    if($elapsed -lt ($SampleSeconds-5)*1000){throw "Too few complete decoder windows ($elapsed ms)."}
    [pscustomobject]@{Rail=if($expanded){'Open'}else{'Collapsed'};DecoderFPS=[math]::Round(1000*$rendered/$elapsed,1);
        DisplayedFPS=$shown.VisibleFPS;SurfaceMs=[math]::Round($ms/$frames,1);PresentMs=$shown.PresentDelayMs;
        DisplayMs=[math]::Round($ms/$frames+$shown.PresentDelayMs,1);RefreshHz=$shown.RefreshHz;Dropped=$drop;SampleMs=$elapsed}
}
$pref=@(Read-Choice)
if($pref[0] -ne 'FullHD' -or $pref[1] -ne 'Fit' -or $pref[2] -ne '120' -or $pref[9] -ne 'Auto' -or $pref[10] -ne 'High'){
    throw 'Select 1080p Fit at 120 FPS, Auto and High before using this comparison.'
}
Start-Process $exe '--alignment-test' -WindowStyle Hidden -Wait
try{
    $view=Get-View
    if(!$view -or $view.Mode -ne 'Fit' -or $view.EW -ne 1920 -or $view.EH -ne 1080){throw 'No recent aligned 1080p Fit view.'}
    $null=Set-Rail $false
    $panel=Set-Rail $true
    $point=Disabled-Undo $panel
    & $adb -s $serial shell input touchscreen tap $point.X $point.Y
    $checks=@(Test-ThroughRail $view $point; Check-Targets $view)
    if(!(Find-Control (Get-Panel) 'Hide tools' 'content-desc')){throw 'Rail folded before the alignment check finished.'}
    $checks | ForEach-Object {Write-Information $_ -InformationAction Continue}
    foreach($expanded in @($false,$true,$true,$false)){Get-Sample $expanded $view $point}
}finally{
    try{$null=Set-Rail $false}finally{
        Start-Process $exe '--close-alignment-test' -WindowStyle Hidden -Wait
        & $adb -s $serial shell rm -f $uiPath
    }
}
