# Run in PowerShell 7 with the companion stopped. Reads the local monitor into
# a decoder pipe and discards decoded images. Leaves no screenshot or recording.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
$root = Split-Path $PSScriptRoot -Parent
$screen = [System.Windows.Forms.Screen]::PrimaryScreen
$info = [Diagnostics.ProcessStartInfo]::new((Join-Path $root 'dist\windows\TabletPen.exe'))
$info.UseShellExecute = $false
$info.CreateNoWindow = $true
$info.RedirectStandardInput = $true
$info.RedirectStandardOutput = $true
$info.RedirectStandardError = $true
$info.ArgumentList.Add('--input-worker')
$info.ArgumentList.Add($screen.DeviceName)
$worker = [Diagnostics.Process]::Start($info)
function Read-Bytes($stream, [int]$length) {
    $data = [byte[]]::new($length)
    $stream.ReadExactly($data)
    return ,$data
}
function Read-Number($stream, [int]$length) {
    $data = Read-Bytes $stream $length
    if ([BitConverter]::IsLittleEndian) { [Array]::Reverse($data) }
    if ($length -eq 4) { return [BitConverter]::ToInt32($data) }
    return [BitConverter]::ToInt64($data)
}
try {
    $ready = $worker.StandardOutput.ReadLineAsync()
    if (!$ready.Wait(12000) -or $ready.Result -notlike 'Listening on*') { throw 'Input worker failed to start' }
    $logs = $worker.StandardOutput.ReadToEndAsync()
    for ($session = 0; $session -lt 2; $session++) {
        $peer = [Net.Sockets.TcpClient]::new()
        try {
            Start-Sleep -Milliseconds 250
            $peer.Connect([Net.IPAddress]::Loopback, 39872)
            $peer.ReceiveTimeout = 35000
            $net = $peer.GetStream()
            $hello = [byte[]](84,86,73,68,0,1,0,0)
            $net.Write($hello)
            if ([Convert]::ToHexString((Read-Bytes $net 8)) -ne [Convert]::ToHexString($hello)) { throw 'Bad hello' }
            for ($i=0; $i -lt 3; $i++) { $net.WriteByte(84); $null=Read-Number $net 8 }
            $dimensions = @(1..4 | ForEach-Object { Read-Number $net 4 })
            if (($dimensions | Measure-Object -Minimum).Minimum -lt 2) { throw 'Invalid video dimensions' }
            $bitstream = [IO.MemoryStream]::new()
            try {
                for ($i=0; $i -lt 10; $i++) {
                    $type = $net.ReadByte()
                    if ($type -lt 0) { throw 'Video ended early; check worker log' }
                    $stamp = Read-Number $net 8
                    $size = Read-Number $net 4
                    if ($size -lt 1 -or $size -gt 4194304) { throw 'Bad payload size' }
                    $data = Read-Bytes $net $size
                    if ($i -eq 0) {
                        if ($type -ne 0) { throw 'Missing parameter sets' }
                        $bitstream.Write($data,4,$data.Length-4)
                    } else {
                        if ($i -eq 1 -and $type -ne 1) { throw 'Missing initial keyframe' }
                        $age = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - $stamp
                        if ($age -lt -10 -or $age -gt 500) { throw "Invalid capture timestamp ($age ms)" }
                        $bitstream.Write($data)
                    }
                }
                $net.WriteByte(75)
                $ff = [Diagnostics.ProcessStartInfo]::new((Join-Path $root 'dist\windows\ffmpeg-8.1.2-essentials_build\bin\ffmpeg.exe'))
                $ff.Arguments = '-v error -xerror -f h264 -i pipe:0 -frames:v 2 -f null -'
                $ff.UseShellExecute = $false
                $ff.CreateNoWindow = $true
                $ff.RedirectStandardInput = $true
                $decode = [Diagnostics.Process]::Start($ff)
                try {
                    $bitstream.Position=0
                    $bitstream.CopyTo($decode.StandardInput.BaseStream)
                    $decode.StandardInput.Close()
                    if (!$decode.WaitForExit(7000) -or $decode.ExitCode -ne 0) { throw 'H.264 decode failed' }
                } finally { $decode.Dispose() }
                "Session $session decoded monitor $($dimensions[0]) x $($dimensions[1]) at $($dimensions[2]) x $($dimensions[3]); latest packet age $age ms."
            } finally { $bitstream.Dispose() }
        } finally { $peer.Dispose() }
    }
} finally {
    if (!$worker.HasExited) { $worker.StandardInput.Close(); [void]$worker.WaitForExit(8000) }
    if ($logs -and $worker.HasExited) { $logs.GetAwaiter().GetResult() }
    if ($worker.HasExited) { $worker.StandardError.ReadToEnd() }
    $worker.Dispose()
}
