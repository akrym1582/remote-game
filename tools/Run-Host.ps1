param([Parameter(Mandatory)][uri]$Origin,[string]$Directory="$PSScriptRoot/../artifacts/host")
$ErrorActionPreference='Stop'
if ($Origin.Scheme -ne 'https' -or $Origin.UserInfo -or $Origin.PathAndQuery -ne '/' -or $Origin.Fragment) { throw 'HTTPS origin required' }
if (!$env:ASPNETCORE_Kestrel__Certificates__Default__Path) { throw 'Configure a TLS certificate' }
$bundled = Test-Path (Join-Path $Directory 'avfilter-11.dll')
if (!$bundled -and (!$env:FFMPEG -or !(Test-Path "$env:FFMPEG/bin/avfilter-11.dll"))) {
    throw 'Use a bundled host or set FFMPEG to the FFmpeg 8 shared directory'
}
$env:Origin=$Origin.GetLeftPart('Authority')
$env:ASPNETCORE_URLS="https://0.0.0.0:$($Origin.Port)"
Push-Location $Directory
$oldPath = $env:Path
try {
    if (!$bundled) { $env:Path="$env:FFMPEG/bin;$oldPath" }
    & .\Host.exe
} finally { $env:Path = $oldPath; Pop-Location }
