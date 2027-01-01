# Shared FFmpeg SDK and runtime for Windows host and desktop packages.
function Get-VerifiedArchive([string] $Url, [string] $Path, [string] $Sha256) {
    curl.exe -fLsS --retry 3 $Url -o $Path
    if ($LASTEXITCODE -ne 0) { throw "Download failed: $Url" }
    if ((Get-FileHash $Path -Algorithm SHA256).Hash -ne $Sha256) { throw "Checksum mismatch: $Path" }
}

function Get-WindowsFFmpeg([string] $Work) {
    $Work = [IO.Path]::GetFullPath($Work)
    New-Item -ItemType Directory -Force $Work | Out-Null
    $name = 'ffmpeg-n8.0.1-66-g27b8d1a017-win64-lgpl-shared-8.0'
    $binary = "https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/autobuild-2026-02-28-12-59/$name.zip"
    $source = 'https://codeload.github.com/FFmpeg/FFmpeg/tar.gz/27b8d1a017de62b51c0f3a039327b5cc2d7ea13f'
    Get-VerifiedArchive $binary "$Work/ffmpeg.zip" 'e7b1087c310cf8b91f5467b8ada6d7e47ce26f2777efa2317c7cc271087e5100'
    Get-VerifiedArchive $source "$Work/ffmpeg-source.tar.gz" '87a695bc61e16f4aa8437c2ab6c0bbe1ca572ceccec4a2e86013e36f49899b1e'
    Expand-Archive "$Work/ffmpeg.zip" "$Work/ffmpeg" -Force
    "$Work/ffmpeg/$name"
}

function Copy-WindowsFFmpegRuntime([string] $Sdk, [string] $Output, [switch] $Capture) {
    $config = & "$Sdk/bin/ffmpeg.exe" -version
    if ($LASTEXITCODE -ne 0 -or ($config -join ' ') -match '--enable-(gpl|nonfree)') {
        throw 'Expected an LGPL FFmpeg build'
    }
    $libraries = @('avcodec-62.dll', 'avutil-60.dll', 'swresample-6.dll')
    if ($Capture) {
        # avfilter links to avformat and swscale in this shared build.
        $libraries += @('avfilter-11.dll', 'avformat-62.dll', 'swscale-9.dll')
    }
    foreach ($dll in $libraries) { Copy-Item "$Sdk/bin/$dll" $Output -Force }
    Copy-Item "$Sdk/LICENSE.txt" "$Output/LICENSE-FFmpeg.txt"
    @("FFmpeg build: $(Split-Path $Sdk -Leaf)",
        'Binary distributor: https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/tag/autobuild-2026-02-28-12-59',
        'FFmpeg source: https://github.com/FFmpeg/FFmpeg/tree/27b8d1a017de62b51c0f3a039327b5cc2d7ea13f', '') +
        $config | Set-Content "$Output/BundledLibraries.txt" -Encoding utf8
}
