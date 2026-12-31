# Disposable GitHub-hosted Windows Server only. Never modify a developer workstation.
$ErrorActionPreference='Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'CI only' }
$ProgressPreference='SilentlyContinue'
Write-Output 'Enable IIS and WebSocket Protocol'
Install-WindowsFeature Web-Server,Web-WebSockets,Web-Scripting-Tools -ErrorAction Stop | Out-Null
$bundle="$env:TEMP\hosting.exe"
Write-Output 'Download Hosting Bundle'
curl.exe --fail --location --silent --show-error --max-time 120 'https://builds.dotnet.microsoft.com/dotnet/aspnetcore/Runtime/10.0.15/dotnet-hosting-10.0.15-win.exe' -o $bundle
if ($LASTEXITCODE) { throw 'Bundle download failed' }
# SHA-512 from Microsoft .NET 10 releases.json for 10.0.15
if ((Get-FileHash $bundle -Algorithm SHA512).Hash -ne "48dd82516cae1296fe8e6e6c0fbeb4a00033951966373bc1e8309ecd1e02f9f344db701dadb2344568d7ae86ef968439a4708fef5df3cf742d207cf585b5bf5e") { throw "Hosting Bundle checksum mismatch" }
Write-Output 'Install Hosting Bundle'
$install=Start-Process $bundle -ArgumentList '/quiet /norestart' -PassThru
if (!$install.WaitForExit(180000)) { throw 'Bundle installation timed out' }
if ($install.ExitCode -notin 0,3010) { throw "Hosting Bundle exit $($install.ExitCode)" }
Restart-Service WAS -Force
Start-Service W3SVC
$cert=New-SelfSignedCertificate -DnsName localhost -CertStoreLocation Cert:\LocalMachine\My
Export-Certificate -Cert $cert -FilePath "$env:TEMP\front.cer" | Out-Null
Import-Certificate -FilePath "$env:TEMP\front.cer" -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
dotnet dev-certs https -ep "$env:TEMP\backend.cer"
if ($LASTEXITCODE) {throw 'Backend certificate export'}
./tools/Setup-IIS.ps1 -DnsName localhost -Thumbprint $cert.Thumbprint -BackendCertificate "$env:TEMP\backend.cer" -Port 7543
$origin='https://localhost:7543'
$password=[guid]::NewGuid().ToString()
$OutputEncoding=[Text.UTF8Encoding]::new($false)
$password | dotnet src/Host/bin/Debug/net10.0/Host.dll password
if ($LASTEXITCODE) {throw 'Password setup'}
$hostProcess=Start-Process dotnet -ArgumentList "src/Host/bin/Debug/net10.0/Host.dll --IisBackend=true --Origin=$origin" -PassThru
try {
 Start-Sleep 4
 $headers=@{Origin=$origin}
 $login=Invoke-WebRequest -TimeoutSec 30 "$origin/api/login" -UseBasicParsing -Headers $headers -Method Post -ContentType application/json -Body (@{password=$password}|ConvertTo-Json) -SessionVariable session
 if ($login.StatusCode -ne 200) { throw 'Login failed' }
 $settings=@{mode='WSS';codec='H264';height=720;fps=30;min=2;target=4;max=6;auto=$true;audio=$false;display=0}
 $stream=Invoke-RestMethod -TimeoutSec 30 "$origin/api/start" -Headers $headers -WebSession $session -Method Post -ContentType application/json -Body ($settings|ConvertTo-Json)
 $ws=New-Object Net.WebSockets.ClientWebSocket
 $ws.Options.Cookies=$session.Cookies
 $ws.Options.SetRequestHeader('Origin',$origin)
 $timeout=[Threading.CancellationTokenSource]::new(10000)
 $ws.ConnectAsync([uri]'wss://localhost:7543/api/ws/video',$timeout.Token).GetAwaiter().GetResult()
 $bytes=[Text.Encoding]::UTF8.GetBytes($stream.tickets.video)
 $ws.SendAsync([ArraySegment[byte]]::new($bytes),[Net.WebSockets.WebSocketMessageType]::Text,$true,$timeout.Token).GetAwaiter().GetResult()
 $ws.Dispose()
 Invoke-WebRequest -TimeoutSec 30 "$origin/api/logout" -UseBasicParsing -Headers $headers -WebSession $session -Method Post | Out-Null
 Write-Output 'IIS HTTPS login, start, WebSocket upgrade and logout passed'
} catch {
 netsh http flush logbuffer | Out-Null
 Get-ChildItem C:\inetpub\logs\LogFiles -Filter *.log -Recurse -ErrorAction SilentlyContinue | ForEach-Object { Get-Content $_.FullName -Tail 3 }
 throw
} finally { Stop-Process -Id $hostProcess.Id -ErrorAction SilentlyContinue }
