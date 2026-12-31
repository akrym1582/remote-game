# Run in VS Developer PowerShell (x64).
$ErrorActionPreference = 'Stop'
foreach ($tool in 'git','dotnet','node','npm','go','cmake','cl','msbuild','ffmpeg','ffprobe','signtool','devcon') {
    $found = Get-Command $tool -ErrorAction SilentlyContinue
    if ($found) { Write-Output "$tool $($found.Source)" }
    else { Write-Warning "$tool missing. See docs/EnvironmentSetup.md" }
}
Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\Include" -Directory |
    Select-Object Name,@{n='VHF';e={Test-Path "$($_.FullName)\km\vhf.h"}}
if (!(Test-Path "$env:FFMPEG\include\libavcodec\avcodec.h")) { Write-Warning 'Set FFMPEG to an FFmpeg 8 shared SDK root.' }
