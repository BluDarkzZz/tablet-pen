# Requires a paired tablet on Wi-Fi, attached by USB for test observations.
# Stop the USB session, exercise the production Wi-Fi worker on the LAN, then restore the tray.
param([switch]$Physical, [switch]$HostReconnect)
$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path (Join-Path $PSScriptRoot '..\dist\windows\TabletPen.exe')).Path
$settings = Get-ItemProperty -LiteralPath 'HKCU:\Software\TabletUSB\TabletPen'
if (!$settings.WifiPairV1 -or $settings.Paused -eq '1') { throw 'Pair Wi-Fi and resume the companion before testing.' }
$paired = $settings.WifiPairV1 | ConvertFrom-Json
$adb = $settings.Adb
$serial = $settings.UsbSerial
if ((& $adb -d get-serialno) -ne $serial -or !(& $adb -s $serial shell pidof dev.tabletusb.pen)) {
    throw 'The enrolled USB tablet and drawing app must be ready.'
}
if ($Physical -or $HostReconnect) {
    if ($HostReconnect) {
        # Some Windows ADB backends leave the device absent until the tray's USB rescan.
        # Keep the drawing app alive so it can use the LAN during this outage.
        & $adb -s $serial reconnect
        if ($LASTEXITCODE) { throw 'Could not interrupt this tablet transport.' }
    } else { Write-Output 'Unplug the cable, draw on Wi-Fi, then reconnect when both wireless streams appear.' }
    $sawWifi = $false
    $deadline = [datetime]::UtcNow.AddMinutes(2)
    do {
        $lan = @(Get-NetTCPConnection -RemoteAddress $paired.Address -RemotePort 39971,39972 -State Established -ErrorAction SilentlyContinue)
        if (!$sawWifi -and 39971 -in $lan.RemotePort -and 39972 -in $lan.RemotePort) {
            $sawWifi = $true
            Write-Output 'Both Wi-Fi connections are up.'
            $deadline = [datetime]::UtcNow.AddMinutes(2)
        }
        if ($sawWifi -and $lan.Count -eq 0) {
            $usb = @(Get-NetTCPConnection -LocalAddress 127.0.0.1 -LocalPort 39871,39872 -State Established -ErrorAction SilentlyContinue)
            if (39871 -in $usb.LocalPort -and 39872 -in $usb.LocalPort) {
                Write-Output 'Passed automatic USB to Wi-Fi to USB handoff.'
                return
            }
        }
        Start-Sleep -Milliseconds 500
    } while ([datetime]::UtcNow -lt $deadline)
    throw 'The full physical cable cycle was not observed in the test window.'
}
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
public static class UnpairedDrawingClient {
    public static void Check(string address, int port, string pin, bool differentIdentity) {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Unpaired Drawing Test", key, HashAlgorithmName.SHA256);
        using var generated = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
        using var other = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.UserKeySet);
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline) {
            using (var tcp = new TcpClient()) {
                try { tcp.ConnectAsync(address, port).WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult(); }
                catch (Exception ex) when (ex is SocketException || ex is TimeoutException) {
                    System.Threading.Thread.Sleep(180); continue;
                }
                tcp.ReceiveTimeout = tcp.SendTimeout = 3500;
                bool knownTablet = false;
                string detail = "TLS closed";
                using (var tls = new SslStream(tcp.GetStream(), false, (_, cert, chain, errors) => {
                    knownTablet = cert != null && cert.GetCertHashString(HashAlgorithmName.SHA256) == pin;
                    return knownTablet;
                })) {
                    try {
                        var options = new SslClientAuthenticationOptions {
                            TargetHost = "TabletPen", AllowTlsResume = false,
                            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
                        };
                        if (differentIdentity) {
                            options.ClientCertificates = new X509CertificateCollection { other };
                            options.LocalCertificateSelectionCallback = (_, host, local, remote, issuers) => other;
                        }
                        tls.AuthenticateAsClient(options);
                        tls.Write(new byte[] {84,87,70,73,0,1,0,(byte)(port == 39971 ? 1 : 2)});
                        if (tls.ReadByte() >= 0) throw new InvalidOperationException("Unpaired client received application data.");
                    } catch (Exception ex) when (ex is AuthenticationException || ex is IOException) {
                        // TLS 1.3 can deliver the fatal client-certificate alert on first read.
                        detail = ex.ToString();
                        if (ex.GetBaseException() is SocketException sock && sock.SocketErrorCode == SocketError.TimedOut)
                            throw new IOException("Peer did not reject the client before timeout.", ex);
                    }
                    if (!knownTablet) throw new InvalidOperationException("Could not verify the paired tablet certificate: " + detail);
                    return;
                }
            }
        }
        throw new TimeoutException("The paired tablet did not accept a Wi-Fi connection on " + port);
    }
}
'@
$worker = $null
try {
    Start-Process -FilePath $exe -ArgumentList '--exit' -WindowStyle Hidden -Wait
    $limit = [datetime]::UtcNow.AddSeconds(15)
    while ((Get-Process -Name TabletPen -ErrorAction SilentlyContinue | Where-Object Path -eq $exe) -and [datetime]::UtcNow -lt $limit) {
        Start-Sleep -Milliseconds 200
    }
    if (Get-Process -Name TabletPen -ErrorAction SilentlyContinue | Where-Object Path -eq $exe) { throw 'Companion still running.' }
    if ((& $adb -s $serial reverse --list) -match 'tcp:3987[12]') { throw 'USB drawing tunnels are still installed.' }
    $since = [long](& $adb -s $serial shell date +%s) * 1000
    $start = [Diagnostics.ProcessStartInfo]::new($exe)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $start.RedirectStandardOutput = $start.RedirectStandardError = $true
    $start.ArgumentList.Add('--wifi-worker')
    $start.ArgumentList.Add($settings.Monitor)
    $worker = [Diagnostics.Process]::Start($start)
    $stdout = $worker.StandardOutput.ReadToEndAsync()
    $stderr = $worker.StandardError.ReadToEndAsync()
    $limit = [datetime]::UtcNow.AddSeconds(35)
    $rendered = $false
    do {
        Start-Sleep -Milliseconds 500
        if ($worker.HasExited) { throw "Wi-Fi worker stopped. $($stderr.Result)" }
        $peers = @(Get-NetTCPConnection -OwningProcess $worker.Id -RemoteAddress $paired.Address -State Established -ErrorAction SilentlyContinue)
        if (39971 -notin $peers.RemotePort -or 39972 -notin $peers.RemotePort) { continue }
        $recent = (& $adb -s $serial shell run-as dev.tabletusb.pen cat cache/mirror.log) |
            Where-Object { $_ -match '^(\d+) ' -and [long]$Matches[1] -ge $since }
        $rendered = ($recent -match 'Wi-Fi mirror authenticated') -and ($recent -match 'First codec output')
    } until ($rendered -or [datetime]::UtcNow -ge $limit)
    $worker.StandardInput.Close()
    if (!$worker.WaitForExit(8000)) { throw 'Wireless worker did not release the session.' }
    $trace = $stdout.Result
    if (!$rendered -or $trace -notmatch 'Wi-Fi pen authenticated' -or $trace -notmatch 'Wi-Fi video authenticated' -or
        $trace -notmatch 'Tablet connected. Windows pen ready.' -or $trace -notmatch 'Mirroring ') {
        throw "Wireless channels or decoder did not become ready. $trace"
    }
    $trace.Split([char]10) | Where-Object { $_ -match 'authenticated|Windows pen ready|Mirroring ' }
    Write-Output 'Passed Wi-Fi pen handshake and on-tablet video decode with both USB tunnels absent.'
    foreach ($port in 39971,39972) {
        [UnpairedDrawingClient]::Check($paired.Address, $port, $paired.TabletPin, $false)
        [UnpairedDrawingClient]::Check($paired.Address, $port, $paired.TabletPin, $true)
        Write-Output "The pinned tablet rejected both missing and unpaired client certificates on $port."
    }
} finally {
    if ($worker) {
        if (!$worker.HasExited) { $worker.StandardInput.Close(); $null = $worker.WaitForExit(8000) }
        $worker.Dispose()
    }
    Start-Process -FilePath $exe -ArgumentList '--tray' -WindowStyle Hidden
}
$limit = [datetime]::UtcNow.AddSeconds(30)
do {
    Start-Sleep -Milliseconds 500
    $usb = @(Get-NetTCPConnection -LocalPort 39871,39872 -State Established -ErrorAction SilentlyContinue)
    if (39871 -in $usb.LocalPort -and 39872 -in $usb.LocalPort) { Write-Output 'The tray restored both live USB streams.'; return }
} while ([datetime]::UtcNow -lt $limit)
throw 'USB streams did not resume.'
