param([string]$Destination)
$ErrorActionPreference = 'Stop'
if (!$Destination) {
    $Destination = if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'TabletPen.exe')) {
        $PSScriptRoot
    } else { Join-Path $PSScriptRoot 'dist\windows' }
}
$version = '8.1.2'
$name = "ffmpeg-$version-essentials_build"
$archiveHash = 'db580001caa24ac104c8cb856cd113a87b0a443f7bdf47d8c12b1d740584a2ec'
$cache = New-Item -ItemType Directory -Force (Join-Path $PSScriptRoot '.build\video')
$archive = Join-Path $cache.FullName "$name.zip"
if (!(Test-Path -LiteralPath $archive) -or (Get-FileHash -LiteralPath $archive).Hash -ne $archiveHash) {
    & curl.exe -fLsS --retry 2 --max-time 480 "https://github.com/GyanD/codexffmpeg/releases/download/$version/$name.zip" -o $archive
    if ($LASTEXITCODE -ne 0) { throw "Unable to download FFmpeg $version." }
}
if ((Get-FileHash -LiteralPath $archive).Hash -ne $archiveHash) { throw 'FFmpeg archive checksum mismatch.' }
$targetFolder = New-Item -ItemType Directory -Force $Destination
& tar.exe -xf $archive -C $targetFolder.FullName
if ($LASTEXITCODE -ne 0) { throw 'Could not extract the FFmpeg distribution.' }
if (!(Test-Path -LiteralPath (Join-Path $targetFolder.FullName "$name\bin\ffmpeg.exe"))) { throw 'Missing FFmpeg executable.' }
