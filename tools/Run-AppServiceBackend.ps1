param(
 [Parameter(Mandatory)][ipaddress]$PrivateIp,
 [Parameter(Mandatory)][uri]$Origin,
 [string]$Directory=$PSScriptRoot,
 [string]$FFmpeg=$env:FFMPEG,
 [switch]$CreateCertificate
)
$ErrorActionPreference='Stop'
if ($Origin.Scheme -ne 'https' -or $Origin.UserInfo -or $Origin.PathAndQuery -ne '/' -or $Origin.Fragment -or !$Origin.IsDefaultPort -or $Origin.HostNameType -ne 'Dns') { throw 'Expected HTTPS DNS origin on port 443' }
if ($PrivateIp.ToString() -notmatch '^(10\.|172\.(1[6-9]|2[0-9]|3[01])\.|192\.168\.)') {throw 'Private IPv4 required'}
if (!(Get-NetIPAddress -AddressFamily IPv4 -IPAddress $PrivateIp.ToString())) {throw 'IP not on this VM'}
$subject="RemoteGame-$PrivateIp"
$certs=@(Get-ChildItem Cert:\CurrentUser\My | Where-Object {$_.Subject -eq "CN=$subject" -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date)})
if ($CreateCertificate) {
 if ($certs.Count) {throw 'Certificate already exists. Run without -CreateCertificate.'}
 $cert=New-SelfSignedCertificate -Subject "CN=$subject" -CertStoreLocation Cert:\CurrentUser\My -KeyExportPolicy NonExportable -Type SSLServerAuthentication -TextExtension @("2.5.29.17={text}DNS=$($Origin.Host)&IPAddress=$PrivateIp") -NotAfter (Get-Date).AddYears(1)
 Write-Output 'BackendCertificate (public DER in Base64):'
 [Convert]::ToBase64String($cert.RawData)
 return
}
if ($certs.Count -ne 1) {throw 'Create one certificate with -CreateCertificate first.'}
$bundled = Test-Path (Join-Path $Directory 'avfilter-11.dll')
if (!$bundled -and (!$FFmpeg -or !(Test-Path "$FFmpeg/bin/avfilter-11.dll"))) {
    throw 'Use a bundled host or set FFMPEG to the FFmpeg 8 shared directory'
}
Push-Location $Directory
$old=$env:Path
try {
 if (!$bundled) { $env:Path="$FFmpeg/bin;$old" }
 & .\Host.exe "--urls=https://${PrivateIp}:7444" "--Origin=$($Origin.GetLeftPart('Authority'))" "--Kestrel:Certificates:Default:Subject=$subject" --Kestrel:Certificates:Default:Store=My --Kestrel:Certificates:Default:Location=CurrentUser --Kestrel:Certificates:Default:AllowInvalid=true
} finally { $env:Path=$old; Pop-Location }
