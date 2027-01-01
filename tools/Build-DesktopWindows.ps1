#requires -Version 7.3
param([Parameter(Mandatory)] [string] $Output, [Parameter(Mandatory)] [string] $Work)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-Location "$PSScriptRoot/.."
$Output = [IO.Path]::GetFullPath($Output)
$Work = [IO.Path]::GetFullPath($Work)
New-Item -ItemType Directory -Force $Output, $Work | Out-Null

function Get-VerifiedArchive([string] $Url, [string] $Path, [string] $Sha256) {
    curl.exe -fLsS --retry 3 $Url -o $Path
    if ((Get-FileHash $Path -Algorithm SHA256).Hash -ne $Sha256) { throw "Checksum mismatch: $Path" }
}

$ffmpeg = 'ffmpeg-n8.0.1-66-g27b8d1a017-win64-lgpl-shared-8.0'
$binary = "https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/autobuild-2026-02-28-12-59/$ffmpeg.zip"
$source = 'https://codeload.github.com/FFmpeg/FFmpeg/tar.gz/27b8d1a017de62b51c0f3a039327b5cc2d7ea13f'
Get-VerifiedArchive $binary "$Work/ffmpeg.zip" 'e7b1087c310cf8b91f5467b8ada6d7e47ce26f2777efa2317c7cc271087e5100'
Get-VerifiedArchive $source "$Work/ffmpeg-source.tar.gz" '87a695bc61e16f4aa8437c2ab6c0bbe1ca572ceccec4a2e86013e36f49899b1e'
Expand-Archive "$Work/ffmpeg.zip" "$Work/ffmpeg"
$sdk = "$Work/ffmpeg/$ffmpeg"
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
foreach ($dll in 'avcodec-62.dll', 'avutil-60.dll', 'swresample-6.dll') { Copy-Item "$sdk/bin/$dll" $Output }
Copy-Item "$sdk/LICENSE.txt" "$Output/LICENSE-FFmpeg.txt"
$config = & "$sdk/bin/ffmpeg.exe" -version
if (($config -join ' ') -match '--enable-(gpl|nonfree)') { throw 'Expected an LGPL FFmpeg build' }
@("Binary archive: $binary", "FFmpeg source: $source", "SDL source: https://github.com/libsdl-org/SDL/tree/release-2.32.10", '') +
    $config | Set-Content "$Output/BundledLibraries.txt" -Encoding utf8

$env:CGO_ENABLED = '0'
$env:GOOS = 'windows'
$env:GOARCH = 'amd64'
Push-Location src/Rtc
try { go build -mod=readonly -trimpath -o "$Output/receiver.exe" ./cmd/receiver }
finally { Pop-Location }
