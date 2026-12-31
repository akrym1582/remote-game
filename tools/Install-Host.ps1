[CmdletBinding(SupportsShouldProcess)]
param([string]$Source="$PSScriptRoot/../artifacts/host")
$ErrorActionPreference='Stop'
$dest="$env:LOCALAPPDATA/RemoteGame/App"
if (Test-Path $dest) { throw 'Existing installation. Stop it and archive App before upgrading.' }
if (!(Test-Path "$Source/Host.exe")) { throw 'Build the host first.' }
if ($PSCmdlet.ShouldProcess($dest,'Install unsigned host for current user')) {
 New-Item $dest -ItemType Directory | Out-Null
 Copy-Item "$Source/*" $dest -Recurse
 if (!(Test-Path "$env:LOCALAPPDATA/RemoteGame/password.hash")) { & "$dest/Host.exe" password }
}
