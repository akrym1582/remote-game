param([Parameter(Mandatory)][uri]$Origin,[string]$Directory="$PSScriptRoot/../artifacts/host")
$ErrorActionPreference='Stop'
if ($Origin.Scheme -ne 'https' -or $Origin.UserInfo -or $Origin.PathAndQuery -ne '/' -or $Origin.Fragment) { throw 'HTTPS origin required' }
if (!$env:ASPNETCORE_Kestrel__Certificates__Default__Path) { throw 'Configure a TLS certificate' }
if (!(Test-Path "$env:FFMPEG/bin/avcodec-62.dll")) { throw 'FFmpeg 8 shared runtime required' }
$env:Path="$env:FFMPEG/bin;$env:Path"
$env:Origin=$Origin.GetLeftPart('Authority')
$env:ASPNETCORE_URLS="https://0.0.0.0:$($Origin.Port)"
Push-Location $Directory
try { & .\Host.exe } finally { Pop-Location }
