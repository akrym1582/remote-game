#requires -Version 7.3
param([switch]$Capture,[uri]$LiveOrigin,[ValidateSet('RTC','WSS')]$Mode='WSS',[ValidateSet('H264','H265','AV1')]$Codec='H264')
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
if ($LiveOrigin) {
 if ($LiveOrigin.Scheme -ne 'https' -or $LiveOrigin.UserInfo -or $LiveOrigin.PathAndQuery -ne '/' -or $LiveOrigin.Fragment) { throw 'HTTPS origin required' }
 $origin=$LiveOrigin.GetLeftPart('Authority')
 $credential=Read-Host "Password for $origin" -AsSecureString
 try {
  $PSNativeCommandUseErrorActionPreference=$true
  (ConvertFrom-SecureString -SecureString $credential -AsPlainText) | node src/Web/live.mjs $origin $Mode $Codec | Tee-Object -FilePath "artifacts/live-$Mode-$Codec.json"
 } finally { $credential.Dispose() }
}
