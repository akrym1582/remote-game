$ErrorActionPreference='Stop'
msbuild "$PSScriptRoot/../src/VirtualHid/RemoteGame.vcxproj" /p:Configuration=Release /p:Platform=x64 /p:SignMode=Off
if ($LASTEXITCODE) { throw 'WDK build failed' }
Write-Warning 'Unsigned engineering package only. Do not install on production Windows.'
