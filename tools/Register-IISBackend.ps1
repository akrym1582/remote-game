# Register only for the currently signed-in operator.
[CmdletBinding(SupportsShouldProcess)]
param([Parameter(Mandatory)][uri]$Origin,
      [Parameter(Mandatory)][string]$Directory,
      [Parameter(Mandatory)][string]$FFmpeg)
$ErrorActionPreference='Stop'
if ($Origin.Scheme -ne 'https' -or $Origin.UserInfo -or $Origin.PathAndQuery -ne '/' -or $Origin.Fragment -or $Origin.Port -eq 7444) { throw 'HTTPS origin required' }
$hostDir=(Resolve-Path $Directory).Path
$bin=(Resolve-Path "$FFmpeg/bin").Path
if (!(Test-Path "$hostDir/Host.exe") -or !(Test-Path "$bin/avcodec-62.dll")) { throw 'Check host and FFmpeg paths' }
$taskName="RemoteGame-IIS-$env:USERNAME"
$user=[System.Security.Principal.WindowsIdentity]::GetCurrent().Name
if (!$PSCmdlet.ShouldProcess($user,"Start $hostDir at interactive logon")) { return }
$script=Join-Path $PSScriptRoot 'Run-IISBackend.ps1'
$arguments='-NoProfile -File "{0}" -Origin "{1}" -Directory "{2}" -FFmpeg "{3}"' -f $script,$Origin.GetLeftPart('Authority'),$hostDir,(Split-Path $bin)
$action=New-ScheduledTaskAction -WorkingDirectory $hostDir -Execute "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -Argument $arguments
$trigger=New-ScheduledTaskTrigger -AtLogOn -User $user
$principal=New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal
