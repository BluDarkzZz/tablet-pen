# Integration test for the enrolled tablet. This briefly interrupts its drawing session.
param([switch]$Physical, [switch]$HostDisconnect)
$ErrorActionPreference = 'Stop'
$settings = Get-ItemProperty -LiteralPath 'HKCU:\Software\TabletUSB\TabletPen'
$serial = $settings.UsbSerial
$adb = $settings.Adb
if (!$serial -or $settings.Paused -eq '1') { throw 'Enroll the tablet and resume USB before testing.' }
function Get-Transport {
    $line = & $adb devices -l | Where-Object { $_ -match ('^' + [regex]::Escape($serial) + '\s+device\s') }
    if ($line -match 'transport_id:(\d+)') { return $Matches[1] }
    return ''
}
function Get-Tunnels {
    return (& $adb -s $serial reverse --list 2>$null) -join "`n"
}
$initial = Get-Transport
if (!$initial) { throw 'The remembered tablet must be connected and authorized.' }
$before = Get-Tunnels
if ($before -notmatch 'tcp:39871\s+tcp:39871' -or $before -notmatch 'tcp:39872\s+tcp:39872') {
    throw 'Wait for both live USB tunnels before testing.'
}
$oldApp = (& $adb -s $serial shell pidof dev.tabletusb.pen)
if (!$oldApp) { throw 'Wait for the tablet app to start before testing.' }
# Only the companion can reopen the app and recreate these mappings during the test.
& $adb -s $serial shell am force-stop dev.tabletusb.pen
if ($LASTEXITCODE) { throw 'Could not stop the test app.' }
foreach ($port in 39871,39872) {
    & $adb -s $serial reverse --remove "tcp:$port"
    if ($LASTEXITCODE) { throw "Could not remove test tunnel $port." }
}
if ($Physical) {
    Write-Host 'Unplug the USB cable now. Reconnect after the test confirms the tablet left ADB.'
    $deadline = [datetime]::UtcNow.AddSeconds(90)
    while ((Get-Transport) -and [datetime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 400 }
    if (Get-Transport) { throw 'Did not observe the physical disconnect.' }
    Write-Host 'Tablet disconnected. Plug the USB cable back in.'
} elseif ($HostDisconnect) {
    & $adb -s $serial reconnect
    if ($LASTEXITCODE) { throw 'Host-side ADB disconnect failed.' }
} else {
    & $adb -s $serial reconnect device
    if ($LASTEXITCODE) { throw 'ADB reconnect failed.' }
}
$deadline = [datetime]::UtcNow.AddSeconds(60)
do {
    Start-Sleep -Milliseconds 700
    # Observe Windows passively until both new streams exist. A diagnostic ADB client
    # must not start the server on the companion's behalf during recovery.
    $connections = @(Get-NetTCPConnection -State Established -LocalPort 39871,39872 -ErrorAction SilentlyContinue)
    if (($connections.LocalPort | Sort-Object -Unique).Count -ne 2) { continue }
    $current = Get-Transport
    if (!$current) { continue } # ADB can retain or recycle a transport number.
    $tunnels = Get-Tunnels
    if ($tunnels -notmatch 'tcp:39871\s+tcp:39871' -or $tunnels -notmatch 'tcp:39872\s+tcp:39872') { continue }
    $appProcess = & $adb -s $serial shell pidof dev.tabletusb.pen
    if (!$appProcess -or $appProcess -eq $oldApp) { continue }
    "Passed. USB transport $initial -> $current, Android process $oldApp -> $appProcess. The tray companion restored both tunnels, relaunched the app, and accepted both connections."
    return
} while ([datetime]::UtcNow -lt $deadline)
throw 'USB recovery timed out. Open Tablet Pen or inspect %LOCALAPPDATA%\TabletUSB\connection.log.'
