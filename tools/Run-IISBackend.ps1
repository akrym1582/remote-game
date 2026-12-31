param([string]$FFmpeg=$env:FFMPEG,[Parameter(Mandatory)][uri]$Origin,[string]$Directory="$PSScriptRoot/../artifacts/host")
$ErrorActionPreference='Stop'
if ($Origin.Scheme -ne 'https' -or $Origin.UserInfo -or $Origin.PathAndQuery -ne '/' -or $Origin.Fragment -or $Origin.Port -eq 7444) { throw 'HTTPS origin required' }
if (!(Test-Path "$FFmpeg/bin/avcodec-62.dll")) { throw 'Set FFMPEG to the FFmpeg 8 shared runtime directory' }
Push-Location $Directory
$oldPath=$env:Path
try {
 $env:Path="$FFmpeg/bin;$oldPath"
 & .\Host.exe --IisBackend=true "--Origin=$($Origin.GetLeftPart('Authority'))"
} finally { $env:Path=$oldPath; Pop-Location }
