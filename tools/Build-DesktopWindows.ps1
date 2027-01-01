#requires -Version 7.3
param([Parameter(Mandatory)] [string] $Output, [Parameter(Mandatory)] [string] $Work)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-Location "$PSScriptRoot/.."
$Output = [IO.Path]::GetFullPath($Output)
$Work = [IO.Path]::GetFullPath($Work)
New-Item -ItemType Directory -Force $Output, $Work | Out-Null

. "$PSScriptRoot/WindowsFFmpeg.ps1"
$sdk = Get-WindowsFFmpeg $Work
$sdl = 'https://github.com/libsdl-org/SDL/releases/download/release-2.32.10/SDL2-2.32.10-win32-x64.zip'
Get-VerifiedArchive $sdl "$Work/sdl.zip" '6cf9706eefd0a4a06dc764007934d428afaf029fabdd408a9e646048c91e18fb'
Expand-Archive "$Work/sdl.zip" "$Work/sdl"

dotnet publish src/Desktop -c Release -r win-x64 --self-contained true -p:PortableDesktop=true -p:NuGetLockFilePath=packages.portable.lock.json -p:RestoreLockedMode=true -o $Output
$dotnetPath = Split-Path (Get-Command dotnet).Source
Copy-Item "$dotnetPath/LICENSE.txt" "$Output/LICENSE-dotnet.txt"
Copy-Item "$dotnetPath/ThirdPartyNotices.txt" "$Output/ThirdPartyNotices-dotnet.txt"
cmake -S src/Media -B "$Work/native" -A x64 "-DFFMPEG=$sdk" -DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded
cmake --build "$Work/native" --config Release --target RemoteVideo-62
Copy-Item "$Work/native/Release/RemoteVideo-62.dll" $Output
Copy-Item "$Work/sdl/SDL2.dll", "$Work/sdl/README-SDL.txt" $Output
Copy-WindowsFFmpegRuntime $sdk $Output
'SDL source: https://github.com/libsdl-org/SDL/tree/release-2.32.10' | Add-Content "$Output/BundledLibraries.txt" -Encoding utf8

$env:CGO_ENABLED = '0'
$env:GOOS = 'windows'
$env:GOARCH = 'amd64'
Push-Location src/Rtc
try { go build -mod=readonly -trimpath -o "$Output/receiver.exe" ./cmd/receiver }
finally { Pop-Location }
