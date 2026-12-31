#requires -Version 7.3
param([switch]$Capture)
$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot/.."
New-Item -ItemType Directory -Force artifacts | Out-Null
& "$PSScriptRoot/Test-Environment.ps1" *>&1 | Out-File artifacts/environment.txt
$PSNativeCommandUseErrorActionPreference=$true
dotnet test -m:1
ctest --test-dir artifacts/native -C Release --output-on-failure
Push-Location src/Rtc
try { go test ./... } finally { Pop-Location }
Push-Location src/Web
try {
 npm run check
 npx playwright test
} finally { Pop-Location }
$PSNativeCommandUseErrorActionPreference=$false
if ($Capture) { & "$PSScriptRoot/Run-Benchmark.ps1" } else { Write-Warning 'GPU capture SKIP. Run with -Capture in a clean session.' }
Write-Warning 'Manual validation required: real browser session, audio, HID, RDP, loss, long run. See docs/TestMatrix.md.'
