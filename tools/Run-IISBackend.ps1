param([string]$FFmpeg=$env:FFMPEG,[Parameter(Mandatory)][uri]$Origin,[string]$Directory="$PSScriptRoot/../artifacts/host")
$ErrorActionPreference='Stop'
if ($Origin.Scheme -ne 'https' -or $Origin.UserInfo -or $Origin.PathAndQuery -ne '/' -or $Origin.Fragment -or $Origin.Port -eq 7444) { throw 'HTTPS origin required' }
$bundled = Test-Path (Join-Path $Directory 'avfilter-11.dll')
if (!$bundled -and (!$FFmpeg -or !(Test-Path "$FFmpeg/bin/avfilter-11.dll"))) {
    throw 'Use a bundled host or set FFMPEG to the FFmpeg 8 shared directory'
}
Push-Location $Directory
$oldPath=$env:Path
try {
 if (!$bundled) { $env:Path="$FFmpeg/bin;$oldPath" }
 & .\Host.exe --IisBackend=true "--Origin=$($Origin.GetLeftPart('Authority'))"
} finally { $env:Path=$oldPath; Pop-Location }
