#requires -Version 7.3
param([switch]$Drivers,[switch]$BundleFFmpeg)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
Set-Location "$PSScriptRoot/.."
if (!(Test-Path "$env:FFMPEG/lib/avcodec.lib")) { throw 'FFMPEG SDK (shared, x64) required' }
if ((node -v) -ne 'v24.22.3') { throw 'Node 24.22.3 required' }
Push-Location src/Web
try { npm ci; npm run check } finally { Pop-Location }
$target="$PWD/artifacts/host"
dotnet publish src/Host -r win-x64 -c Release --self-contained false -o $target -p:NuGetLockFilePath="$PWD/artifacts/win.lock.json"
New-Item -ItemType Directory -Force "$target/wwwroot" | Out-Null
Copy-Item src/Web/dist/* "$target/wwwroot" -Recurse -Force
Push-Location src/Rtc
try { go build -mod=readonly -trimpath -o "$target/rtc.exe" . } finally { Pop-Location }
cmake -S src/Media -B artifacts/native -A x64 "-DFFMPEG=$env:FFMPEG"
cmake --build artifacts/native --config Release
Copy-Item artifacts/native/Release/RemoteMedia.dll $target -Force
if (!(Test-Path "$target/Nefarius.ViGEm.Client.dll")) { throw "ViGEm client missing" }
Copy-Item docs/Controllers.md,docs/LinuxHost.md,docs/Realtime.md,docs/Latency.md,docs/Benchmark.md,docs/Desktop.md,docs/CodecAndTransport.md $target -Force
New-Item -ItemType Directory -Force "$target/results" | Out-Null
Copy-Item docs/results/*.csv,docs/results/appservice-wss.txt "$target/results" -Force
Copy-Item LICENSE,THIRD_PARTY_NOTICES.md $target -Force
if ($BundleFFmpeg) {
    . "$PSScriptRoot/WindowsFFmpeg.ps1"
    Copy-WindowsFFmpegRuntime $env:FFMPEG $target -Capture
}
$archive = "$PWD/artifacts/HIDMaestro-v2.4.5.zip"
Invoke-WebRequest 'https://github.com/hifihedgehog/HIDMaestro/releases/download/v2.4.5/HIDMaestro-v2.4.5.zip' -OutFile $archive
if ((Get-FileHash $archive).Hash -ne '2841509473687f247d3b85dfd4664975562ac0a6cb7463d01d7ce66ebdb12d12') {
    throw 'Unexpected HIDMaestro archive hash'
}
$maestro = "$PWD/artifacts/HIDMaestro-v2.4.5"
Expand-Archive $archive $maestro -Force
dotnet publish src/MaestroBroker -r win-x64 -c Release --self-contained false -o "$target/Maestro" "-p:MaestroSdk=$maestro/HIDMaestro.Core.dll"
Copy-Item "$maestro/LICENSE","$maestro/THIRD-PARTY-NOTICES.txt" "$target/Maestro" -Force
& "$target/Maestro/MaestroBroker.exe" --self-test
Compress-Archive "$target/*" artifacts/remote-game-win-x64-unsigned.zip -Force
if ($Drivers) { & "$PSScriptRoot/Build-Drivers.ps1" }
