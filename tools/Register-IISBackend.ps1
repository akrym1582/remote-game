# Register only for the currently signed-in operator.
[CmdletBinding(SupportsShouldProcess)]
param([Parameter(Mandatory)][uri]$Origin,
      [Parameter(Mandatory)][string]$Directory,
      [string]$FFmpeg=$env:FFMPEG)
$ErrorActionPreference='Stop'
if ($Origin.Scheme -ne 'https' -or $Origin.UserInfo -or $Origin.PathAndQuery -ne '/' -or $Origin.Fragment -or $Origin.Port -eq 7444) { throw 'HTTPS origin required' }
$hostDir=(Resolve-Path $Directory).Path
if (!(Test-Path "$hostDir/Host.exe")) { throw 'Check host path' }
$bundled = Test-Path "$hostDir/avfilter-11.dll"
if (!$bundled -and (!$FFmpeg -or !(Test-Path "$FFmpeg/bin/avfilter-11.dll"))) {
    throw 'Use a bundled host or set FFMPEG to the FFmpeg 8 shared directory'
}
$taskName="RemoteGame-IIS-$env:USERNAME"
$user=[System.Security.Principal.WindowsIdentity]::GetCurrent().Name
if (!$PSCmdlet.ShouldProcess($user,"Start $hostDir at interactive logon")) { return }
$script=Join-Path $PSScriptRoot 'Run-IISBackend.ps1'
$arguments='-NoProfile -File "{0}" -Origin "{1}" -Directory "{2}"' -f $script,$Origin.GetLeftPart('Authority'),$hostDir
if (!$bundled) { $arguments += ' -FFmpeg "{0}"' -f (Resolve-Path $FFmpeg).Path }
$action=New-ScheduledTaskAction -WorkingDirectory $hostDir -Execute "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -Argument $arguments
$trigger=New-ScheduledTaskTrigger -AtLogOn -User $user
$principal=New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal
