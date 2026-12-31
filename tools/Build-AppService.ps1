# Run from repository root with PowerShell 7.
param([switch]$UseBuiltWeb)
$ErrorActionPreference='Stop'
if (!$UseBuiltWeb) {
 Push-Location src/Web
 try {
  npm ci
  if ($LASTEXITCODE) {throw 'npm ci failed'}
  npm run check
  if ($LASTEXITCODE) {throw 'Web tests or build failed'}
 } finally { Pop-Location }
}
if (!(Test-Path src/Web/dist/index.html)) {throw 'Missing Web build'}
$out="artifacts/appservice-$([guid]::NewGuid())"
dotnet publish src/AppService -c Release --no-self-contained -p:UseAppHost=false -p:RestoreLockedMode=true -o $out
if ($LASTEXITCODE) {throw 'App Service publish failed'}
Copy-Item src/Web/dist/* "$out/wwwroot" -Recurse -Force
Copy-Item LICENSE,THIRD_PARTY_NOTICES.md $out
$zip="$((Resolve-Path artifacts).Path)/remote-game-appservice.zip"
[IO.Compression.ZipFile]::CreateFromDirectory((Resolve-Path $out).Path, "$((Resolve-Path $out).Path).zip")
Move-Item "$out.zip" $zip -Force
Write-Output $zip
