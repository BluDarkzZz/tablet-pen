# PowerShell 7. Compare the installed codecs on the enrolled USB tablet.
[CmdletBinding()]
param(
    [ValidateSet('720p','1080p','1440p','4K','Native','Auto')][string[]]$Resolution = @('1080p'),
    [ValidateSet(30,60,90,120)][int[]]$Fps = @(60,120),
    [ValidateSet('AVC','HEVC')][string[]]$CodecList = @('AVC','HEVC'),
    [ValidateRange(6,90)][int]$Seconds = 10
)
. (Join-Path $PSScriptRoot 'CheckTabletAlignment.ps1')
function Read-Choice {
    $xml = [xml]((& $adb -s $serial shell run-as dev.tabletusb.pen cat shared_prefs/mirror.xml) -join '')
    $xml.SelectSingleNode("/map/string[@name='choice']").InnerText.Split(',')
}
function Set-Profile($preset,$rate,$codec,$area) {
    Open-MirrorSettings
    Select-Value 'Picture area' $area
    Select-Value 'Mirror resolution' $preset
    Select-Value 'Frame rate' "$rate FPS"
    Select-Value 'Video codec' $codec
    $until=[DateTime]::UtcNow.AddSeconds(25)
    do { $panel=Get-Panel; $apply=Find-Control $panel 'Apply' } until ($apply -or [DateTime]::UtcNow -gt $until)
    if (!$apply) { throw "PC or tablet could not verify $codec $preset at $rate FPS." }
    $old=Get-View
    Tap-Control $apply
    $until=[DateTime]::UtcNow.AddSeconds(30)
    do {
        Start-Sleep -Milliseconds 300
        $new=Get-View
        if ($new -and $new.Id -ne $old.Id) {return $new}
    } while ([DateTime]::UtcNow -lt $until)
    throw "No fresh aligned video for $codec $preset at $rate FPS."
}
function Check-Image($v) {
    $bmp=Get-Screen
    try {
        $expected=@('000000','202020','808080','FFFFFF','FF0000','00FF00','0000FF','40E0D0')
        $maxError=0
        for ($i=0;$i -lt $expected.Count;$i++) {
            $x=$v.X + [int]($v.W*(1/8+($i+0.5)*3/32))
            $y=$v.Y + [int]($v.H*(7/12+1/40))
            $rgb=$bmp.GetPixel($x,$y)
            $ref=[Drawing.ColorTranslator]::FromHtml('#'+$expected[$i])
            foreach ($channel in 'R','G','B') { $maxError=[Math]::Max($maxError,[Math]::Abs($rgb.$channel-$ref.$channel)) }
        }
        # Measure one-pixel line contrast and the light pixels in the small-text box.
        $luma=for($i=2;$i -lt 46;$i++) {
            $bmp.GetPixel($v.X+[int](($v.SW/4+$i)*$v.W/$v.SW),$v.Y+[int](($v.SH*4/5+12)*$v.H/$v.SH)).G
        }
        $range=$luma | Measure-Object -Minimum -Maximum
        $ink=0
        for($y=1;$y -lt 18;$y++){for($x=68;$x -lt 200;$x++){
            if($bmp.GetPixel($v.X+[int](($v.SW/4+$x)*$v.W/$v.SW),$v.Y+[int](($v.SH*4/5+$y)*$v.H/$v.SH)).G -gt 135){$ink++}
        }}
        if($maxError -gt 14 -or $ink -lt 35) {throw "Calibration image mismatch (RGB error $maxError, text pixels $ink)."}
        [pscustomobject]@{RGBError=$maxError; LineContrast=$range.Maximum-$range.Minimum; TextPixels=$ink}
    } finally {$bmp.Dispose()}
}
function Measure-Presentation([int]$seconds) {
    # Actual presentation on the app's video layer measures what made it to the compositor.
    # Some Android versions do not expose per-layer history to adb.
    $layerPattern='([a-fA-F0-9]+ SurfaceView\[dev\.tabletusb\.pen/dev\.tabletusb\.pen\.PenActivity\]\(BLAST\)#[0-9]+)'
    $match=(& $adb -s $serial shell dumpsys SurfaceFlinger --list | Select-String $layerPattern | Select-Object -First 1)
    if (!$match) {Start-Sleep -Seconds $seconds; return}
    $layer=$match.Matches[0].Groups[1].Value
    $periods=[Collections.Generic.HashSet[long]]::new()
    $stamps=[Collections.Generic.SortedDictionary[long,long]]::new()
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $floor=0L
    while ($watch.Elapsed.TotalSeconds -lt $seconds) {
        $stats=@(& $adb -s $serial shell "dumpsys SurfaceFlinger --latency '$layer'")
        if($stats.Count -gt 1 -and $stats[0] -match '^\d+$' -and [long]$stats[0] -gt 0) {
            $null=$periods.Add([long]$stats[0])
            foreach($line in $stats) {
                if($line -notmatch '^(\d+)\s+(\d+)\s+\d+$'){continue}
                $requested=[long]$Matches[1]; $present=[long]$Matches[2]
                if($present -eq [long]::MaxValue -or $requested -le 0 -or $present -lt $requested){continue}
                if($watch.Elapsed.TotalSeconds -lt 2){$floor=[Math]::Max($floor,$present)}
                if($present -gt $floor){$stamps[$present]=$present-$requested}
            }
        }
        Start-Sleep -Milliseconds 550
    }
    if ($stamps.Count -ge 2) {
        $ordered=@($stamps.Keys)
        [pscustomobject]@{VisibleFPS=[Math]::Round(1e9*($ordered.Count-1)/($ordered[-1]-$ordered[0]),1);
            PresentDelayMs=[Math]::Round(($stamps.Values | Measure-Object -Average).Average/1e6,1);
            RefreshHz=(@($periods | ForEach-Object {[Math]::Round(1e9/$_)}) -join '/')}
    }
}
if ($MyInvocation.InvocationName -eq '.') { return }
$saved=@(Read-Choice)
$presets=@{HD='720p';FullHD='1080p';QHD='1440p';UHD='4K';Auto='Auto';Native='Native';Custom='Custom'}
$areas=@{Fit='Fit · whole monitor';Fill='Fill · centered crop';Region='Region · monitor pixels'}
$codecs=@{Auto='Auto · prefer HEVC';AVC='H.264 (AVC)';HEVC='H.265 (HEVC)'}
$preference=if($saved.Length -gt 9){$saved[9]}else{'Auto'}
Start-Process $exe '--alignment-test' -WindowStyle Hidden -Wait
try {
    foreach($preset in $Resolution){foreach($rate in $Fps){foreach($codec in $CodecList){
        $view=Set-Profile $preset $rate $codecs[$codec] $areas.Fit
        $presentation=Measure-Presentation $Seconds
        $pattern="Bench view=$($view.Id) codec=$codec size=(\d+x\d+) target=$rate frames=(\d+) fps=([\d.]+) hostMs=([-\d.]+) linkMs=([-\d.]+) decodeMs=([-\d.]+) surfaceMs=([-\d.]+) dropped=(\d+) rendered=(\d+) windowMs=(\d+)"
        $lines=(& $adb -s $serial shell run-as dev.tabletusb.pen cat cache/mirror.log) | Select-String $pattern
        if ($lines.Count -lt 2) { $lines=(& $adb -s $serial logcat -d -s 'TabletVideo:I') | Select-String $pattern }
        if ($lines.Count -lt 2) { throw "Insufficient stable benchmark samples for $codec, $preset and $rate FPS." }
        $samples=@($lines | Select-Object -Skip 1 | ForEach-Object {$_.Matches[0]})
        function Mean([int]$index) {
            $weight=0; $sum=0.0
            foreach($m in $samples){$n=[int]$m.Groups[2].Value; $sum+=$n*[double]::Parse($m.Groups[$index].Value,[cultureinfo]::InvariantCulture); $weight+=$n}
            [Math]::Round($sum/$weight,1)
        }
        $still=Check-Image $view
        $rendered=($samples | ForEach-Object {[int]$_.Groups[9].Value} | Measure-Object -Sum).Sum
        $elapsed=($samples | ForEach-Object {[int]$_.Groups[10].Value} | Measure-Object -Sum).Sum
        [pscustomobject]@{Codec=$codec;Size=$samples[0].Groups[1].Value;Target=$rate;FPS=[Math]::Round(1000*$rendered/$elapsed,1);
            Rendered=$rendered;Seconds=[Math]::Round($elapsed/1000,2);
            VisibleFPS=$presentation.VisibleFPS;PresentDelayMs=$presentation.PresentDelayMs;RefreshHz=$presentation.RefreshHz;
            HostMs=Mean 4;LinkMs=Mean 5;DecodeMs=Mean 6;SurfaceMs=Mean 7;
            Dropped=($samples | ForEach-Object {[int]$_.Groups[8].Value} | Measure-Object -Sum).Sum;
            RGBError=$still.RGBError;LineContrast=$still.LineContrast;TextPixels=$still.TextPixels}
    }}}
} finally {
    try {
        $cancel=Find-Control (Get-Panel) 'Cancel'
        if($cancel){Tap-Control $cancel}
        $null=Set-Profile $presets[$saved[0]] $saved[2] $codecs[$preference] $areas[$saved[1]]
    } finally {
        Start-Process $exe '--close-alignment-test' -WindowStyle Hidden -Wait
        & $adb -s $serial shell rm -f $uiPath
    }
}
