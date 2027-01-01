$ErrorActionPreference='Continue'
& "$PSScriptRoot/Setup-Windows.ps1"
Get-CimInstance Win32_OperatingSystem | Select-Object Caption,Version,OSArchitecture
Get-Process -Id $PID | Select-Object SessionId
Get-CimInstance Win32_VideoController | Select-Object Name,DriverVersion,CurrentHorizontalResolution,CurrentVerticalResolution,CurrentRefreshRate
Get-CimInstance Win32_PnPEntity -Filter "PNPClass = 'AudioEndpoint' AND Present = TRUE" | Select-Object Name,Status,DeviceID
Get-CimInstance Win32_PnPSignedDriver | Where-Object DeviceName -like 'Remote Game*' | Select-Object DeviceName,IsSigned,DriverVersion
Get-CimInstance -Namespace root/Microsoft/Windows/DeviceGuard -ClassName Win32_DeviceGuard | Select-Object SecurityServicesRunning
try { Confirm-SecureBootUEFI -ErrorAction Stop } catch { Write-Warning 'Secure Boot N/A' }
foreach ($dll in 'amfrt64.dll','nvEncodeAPI64.dll') { Write-Output "$dll present: $(Test-Path "$env:windir/System32/$dll")" }
foreach ($codec in 'av1','hevc','h264') {
 foreach ($backend in 'amf','nvenc') {
  ffmpeg -hide_banner -h "encoder=${codec}_$backend" 2>&1 | Select-String 'Encoder |Supported pixel formats|profile|level '
 }
}
