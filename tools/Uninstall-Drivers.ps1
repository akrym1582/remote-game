#requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess,ConfirmImpact='High')]
param([Parameter(Mandatory)][ValidatePattern('^oem[0-9]+\.inf$')][string]$Inf)
$ErrorActionPreference='Stop'
$driver=Get-WindowsDriver -Online -Driver $Inf
if ((Split-Path $driver.OriginalFileName -Leaf) -ne 'RemoteGame.inf' -or $driver.ProviderName -ne 'Remote Game') { throw 'Unexpected driver' }
if ($PSCmdlet.ShouldProcess($Inf,'Remove Remote Game device and driver')) {
 devcon remove 'Root\RemoteGame'
 if ($LASTEXITCODE) { throw "DevCon exit $LASTEXITCODE" }
 pnputil /delete-driver $Inf /uninstall
 if ($LASTEXITCODE) { throw "PnPUtil exit $LASTEXITCODE" }
}
