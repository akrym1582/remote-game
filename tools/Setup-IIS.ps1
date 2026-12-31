#requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess)]
param(
 [Parameter(Mandatory)][string]$DnsName,
 [Parameter(Mandatory)][string]$Thumbprint,
 [Parameter(Mandatory)][string]$BackendCertificate,
 [int]$Port=443,
 [string]$Publish="$PSScriptRoot/../artifacts/iis",
 [string]$SiteRoot="C:\inetpub\RemoteGameProxy"
)
$ErrorActionPreference='Stop'
Import-Module WebAdministration
if ([Uri]::CheckHostName($DnsName) -ne 'Dns' -or $Port -lt 1 -or $Port -gt 65535 -or $Port -eq 7444) { throw 'Invalid DNS name or port' }
if ((Test-Path IIS:\Sites\RemoteGameProxy) -or (Test-Path IIS:\AppPools\RemoteGameProxy) -or (Test-Path $SiteRoot)) { throw 'Site, pool or folder already exists' }
if (!(Test-Path "$Publish\IisProxy.dll") -or !(Test-Path "$Publish\web.config")) { throw 'Publish IisProxy first' }
if (!(Get-Item "Cert:\LocalMachine\My\$Thumbprint").HasPrivateKey) { throw 'Server certificate with private key required' }
$public=[System.Security.Cryptography.X509Certificates.X509Certificate2]::new((Resolve-Path $BackendCertificate).Path)
if ($public.HasPrivateKey -or $public.NotAfter -lt (Get-Date)) { throw 'Supply valid public certificate only' }
$origin=([uri]"https://${DnsName}:$Port").GetLeftPart('Authority')
if (!$PSCmdlet.ShouldProcess($origin,"Create RemoteGameProxy site, pool and $SiteRoot")) { return }
New-Item -ItemType Directory $SiteRoot | Out-Null
Copy-Item "$Publish\*" $SiteRoot -Recurse
[IO.File]::WriteAllBytes("$SiteRoot\backend.cer",$public.RawData)
@{PublicOrigin=$origin} | ConvertTo-Json | Set-Content "$SiteRoot\appsettings.json" -Encoding UTF8
New-WebAppPool -Name RemoteGameProxy | Out-Null
icacls.exe $SiteRoot /grant "IIS AppPool\RemoteGameProxy:(OI)(CI)RX" "*S-1-5-17:(OI)(CI)RX" | Out-Null
if ($LASTEXITCODE) { throw "IIS read permission setup failed" }
Set-ItemProperty IIS:\AppPools\RemoteGameProxy -Name managedRuntimeVersion -Value ''
New-Website -Name RemoteGameProxy -PhysicalPath $SiteRoot -ApplicationPool RemoteGameProxy -Port $Port -HostHeader $DnsName -Ssl -SslFlags 1 | Out-Null
$binding=Get-WebBinding -Name RemoteGameProxy -Protocol https
$binding.AddSslCertificate($Thumbprint,'My')
Write-Output "IIS ready: $origin"
