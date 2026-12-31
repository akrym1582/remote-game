#requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess,ConfirmImpact='High')]
param([Parameter(Mandatory)][string]$Package)
$ErrorActionPreference='Stop'
$dir=(Resolve-Path $Package).Path
if (Get-PnpDevice -PresentOnly | Where-Object { $_.HardwareID -contains 'Root\RemoteGame' }) { throw 'Device already installed' }
foreach ($file in 'RemoteGame.sys','RemoteGame.inf') {
 signtool verify /kp /c "$dir/RemoteGame.cat" "$dir/$file"
 if ($LASTEXITCODE) { throw 'Kernel catalog verification failed' }
}
if ($PSCmdlet.ShouldProcess($dir,'Create Root\RemoteGame device')) {
 devcon install "$dir/RemoteGame.inf" 'Root\RemoteGame'
 if ($LASTEXITCODE) { throw "DevCon exit $LASTEXITCODE. Check reboot status." }
}
