param([string]$Dotnet='dotnet',[string]$Destination=(Join-Path $PSScriptRoot 'artifacts'))
$ErrorActionPreference='Stop'
$root=Join-Path $Destination 'SlideClock'
$program=Join-Path $root '程序'
New-Item -ItemType Directory -Force $program|Out-Null
& $Dotnet publish (Join-Path $PSScriptRoot 'app/SlideClock.csproj') -c Release -r win-x64 -p:Platform=x64 -p:NuGetAudit=false --self-contained true -o $program
if($LASTEXITCODE -ne 0){throw '发布未通过'}
Copy-Item (Join-Path $PSScriptRoot '现场使用.txt') -Destination $root -Force
Copy-Item (Join-Path $PSScriptRoot 'LICENSE') -Destination $root -Force
# The complete folder, not just the managed entry executable, is the portable unit.
$zip=Join-Path $Destination 'SlideClock-win-x64.zip'
Compress-Archive -Path $root -DestinationPath $zip -Force
(Get-FileHash -Algorithm SHA256 $zip)|Format-List
