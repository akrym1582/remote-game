#requires -Version 7.3
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
Push-Location "$PSScriptRoot/.."
try {
 dotnet restore src/IisProxy --locked-mode
 dotnet publish src/IisProxy --no-restore -c Release -o artifacts/iis
} finally { Pop-Location }
