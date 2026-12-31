[CmdletBinding(SupportsShouldProcess,ConfirmImpact='High')]
param()
$dest="$env:LOCALAPPDATA/RemoteGame/App"
if ((Test-Path "$dest/Host.exe") -and $PSCmdlet.ShouldProcess($dest,'Remove Remote Game application files only')) {
 Remove-Item -LiteralPath $dest -Recurse
}
