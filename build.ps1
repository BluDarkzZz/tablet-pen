[CmdletBinding()]
param([switch]$ReleaseReview)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $privateDotnet = Join-Path $PSScriptRoot '.build\dotnet\dotnet.exe'
    if (Test-Path -LiteralPath $privateDotnet) {
        $dotnet = $privateDotnet
        $env:DOTNET_CLI_HOME = (New-Item -ItemType Directory -Force '.build\dotnet-home').FullName
    } else {
        $dotnet = (Get-Command dotnet.exe -ErrorAction Stop).Source
    }
    $privateJava = Join-Path $PSScriptRoot '.build\jdk\jdk-17.0.17+10'
    if (Test-Path -LiteralPath $privateJava) { $env:JAVA_HOME = $privateJava }
    $privateSdk = Join-Path $PSScriptRoot '.build\android-sdk'
    if (Test-Path -LiteralPath $privateSdk) {
        $env:ANDROID_HOME = $privateSdk
        $env:ANDROID_USER_HOME = (New-Item -ItemType Directory -Force '.build\android-user').FullName
        $env:GRADLE_USER_HOME = (New-Item -ItemType Directory -Force '.build\gradle-user').FullName
    } elseif (!$env:ANDROID_HOME) {
        $env:ANDROID_HOME = Join-Path $env:LOCALAPPDATA 'Android\Sdk'
    }
    $buildTools = Join-Path $env:ANDROID_HOME 'build-tools\35.0.0'
    if (!(Test-Path -LiteralPath (Join-Path $buildTools 'apksigner.bat'))) {
        throw "Install Android SDK Build-Tools 35.0.0 in $env:ANDROID_HOME using the SDK Manager."
    }

    & $dotnet run --project tests\PenChecks -c Release
    if ($LASTEXITCODE) { throw 'Windows pen regression checks failed.' }
    $variant = 'debug'
    $windowsFolder = Join-Path $PSScriptRoot 'dist\windows'
    $androidTasks = @(':app:testDebugUnitTest', ':app:assembleDebug')
    if ($ReleaseReview) {
        $runId = [Guid]::NewGuid().ToString('N')
        $variant = 'release'
        $windowsFolder = Join-Path $PSScriptRoot ".build\review-$runId\windows"
        $androidTasks = @(':app:testDebugUnitTest', ':app:testReleaseUnitTest', ':app:assembleRelease', '-PtabletPenReviewSigning=true')
    } else {
        & .\Setup-VideoTools.ps1
    }
    & $dotnet publish windows\TabletPen -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o $windowsFolder
    if ($LASTEXITCODE) { throw 'Windows publish failed.' }
    & .\android\gradlew.bat -p android @androidTasks
    if ($LASTEXITCODE) { throw 'Android build failed.' }
    $apk = (Resolve-Path "android\app\build\outputs\apk\$variant\app-$variant.apk").Path
    & (Join-Path $buildTools 'apksigner.bat') verify $apk
    if ($LASTEXITCODE) { throw 'The generated APK failed signature verification.' }
    $metadata = Join-Path (Split-Path $apk) 'output-metadata.json'
    $androidBundle = New-Item -ItemType Directory -Force (Join-Path $windowsFolder 'android')
    Copy-Item -LiteralPath $apk,$metadata -Destination $androidBundle.FullName -Force
    $windowsNotices = New-Item -ItemType Directory -Force (Join-Path $windowsFolder 'notices')
    foreach ($file in @('dotnet-runtime-LICENSE.txt', 'dotnet-runtime-third-party.txt', 'windows-desktop-LICENSE.txt')) {
        Copy-Item -LiteralPath (Join-Path 'notices' $file) -Destination $windowsNotices.FullName -Force
    }
    if ($ReleaseReview) {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $apkArchive = [IO.Compression.ZipFile]::OpenRead($apk)
        try {
            foreach ($notice in 'LICENSE','COPYRIGHT') {
                $asset = $apkArchive.GetEntry("assets/$notice")
                if (!$asset) { throw "Missing $notice in the signed APK." }
                $reader = [IO.StreamReader]::new($asset.Open())
                try {
                    if ($reader.ReadToEnd() -cne [IO.File]::ReadAllText((Join-Path $PSScriptRoot $notice))) {
                        throw "Packaged $notice differs from the source."
                    }
                } finally { $reader.Dispose() }
            }
        } finally { $apkArchive.Dispose() }
        $badging = & (Join-Path $buildTools 'aapt.exe') dump badging $apk
        if ($LASTEXITCODE -or !($badging -match "^package: name='dev.tabletusb.pen'") -or $badging -match '^application-debuggable') {
            throw 'Expected a non-debuggable Tablet Pen release APK.'
        }
        $entry = (Get-Content $metadata -Raw | ConvertFrom-Json).elements[0]
        $version = $entry.versionName
        $pcVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $windowsFolder 'TabletPen.exe')).ProductVersion.Split('+')[0]
        if ($version -ne $pcVersion -or $entry.outputFile -ne 'app-release.apk') { throw 'Release metadata does not match the Windows build.' }
        Copy-Item -LiteralPath 'LICENSE','COPYRIGHT','README.md','SECURITY.md','PROTOCOL.md','CHANGELOG.md','DEPENDENCIES.md','THIRD_PARTY_NOTICES.md','Setup-VideoTools.ps1' -Destination $windowsFolder
        $guides = New-Item -ItemType Directory -Force (Join-Path $windowsFolder 'docs')
        Copy-Item -LiteralPath 'docs\DRAWING-GUIDE.md' -Destination $guides.FullName
        $images = New-Item -ItemType Directory -Force (Join-Path $guides.FullName 'images')
        Copy-Item -LiteralPath 'docs\images\tablet-tools.png','docs\images\windows-pen.png' -Destination $images.FullName
        Copy-Item -LiteralPath 'notices\android-build-components.md','notices\gradle-LICENSE.txt','notices\gradle-NOTICE.txt' -Destination $windowsNotices.FullName
        $review = New-Item -ItemType Directory -Path (Join-Path $PSScriptRoot "dist\review\$version-$runId") -Force
        $standalone = Join-Path $review.FullName "TabletPen-$version-review.apk"
        $zip = Join-Path $review.FullName "TabletPen-$version-windows-x64-review.zip"
        Copy-Item -LiteralPath $apk -Destination $standalone
        [IO.Compression.ZipFile]::CreateFromDirectory($windowsFolder, $zip)
        $hashes = foreach ($file in $standalone,$zip) {
            '{0}  {1}' -f (Get-FileHash -Algorithm SHA256 -LiteralPath $file).Hash.ToLowerInvariant(),[IO.Path]::GetFileName($file)
        }
        $hashes | Set-Content -Encoding Ascii -LiteralPath (Join-Path $review.FullName 'SHA256SUMS.txt')
        Write-Output "Local review files: $($review.FullName)"
    } else {
        Copy-Item -LiteralPath $apk -Destination 'dist\TabletPen-debug.apk' -Force
        Write-Output 'Ready: dist\windows\TabletPen.exe and dist\TabletPen-debug.apk'
    }
} finally {
    Pop-Location
}
