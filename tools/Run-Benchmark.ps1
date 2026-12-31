[CmdletBinding(SupportsShouldProcess,ConfirmImpact='High')]
param()
$ErrorActionPreference='Stop'
$env:Path="$env:FFMPEG/bin;$env:Path"
$dir="$PSScriptRoot/../artifacts/probe-$(Get-Date -Format yyyyMMdd-HHmmss)"
if (!$PSCmdlet.ShouldProcess($dir,'Record active desktop for 3 seconds per codec')) { return }
New-Item -ItemType Directory $dir | Out-Null
Push-Location $dir
try {
 $results=foreach ($codec in 'AV1','H265','H264') {
  $watch=[Diagnostics.Stopwatch]::StartNew()
  $gpu = & ../host/Host.exe probe $codec
  $ok=($LASTEXITCODE -eq 0)
  $watch.Stop()
  if ($ok) {
   $format=@{AV1='obu';H265='hevc';H264='h264'}[$codec]
   ffprobe -v error -f $format -show_streams -of json "$codec.bin" > "$codec.json"
   $ok=$LASTEXITCODE -eq 0
   ffmpeg -v error -xerror -f $format -i "$codec.bin" -f null -
   $ok=$ok -and $LASTEXITCODE -eq 0
  }
  [pscustomobject]@{Codec=$codec;GPU=$gpu;Decode=$ok;ElapsedMs=$watch.ElapsedMilliseconds}
 }
 $results | Export-Csv summary.csv -NoTypeInformation
 $results
} finally { Pop-Location }
