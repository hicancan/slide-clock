param(
    [string]$Dotnet = 'dotnet',
    [string]$Destination = (Join-Path $PSScriptRoot 'artifacts/single')
)
$ErrorActionPreference = 'Stop'
# Microsoft Learn: Distribute an unpackaged WinUI 3 app, section Single-file EXE.
# The binary is self-extracting on first use; no installed .NET / WinAppSDK is needed.
$project = Join-Path $PSScriptRoot 'app/SlideClock.csproj'
$stage = Join-Path $PSScriptRoot ('artifacts/single-stage/' + [Guid]::NewGuid().ToString('N'))
$publishArgs = @(
    'publish', $project, '-c', 'Release', '-r', 'win-x64', '-p:Platform=x64', '--self-contained', 'true',
    '-p:PublishSingleFile=true', '-p:IncludeAllContentForSelfExtract=true',
    '-p:WindowsAppSDKSelfContained=true', '-p:EnableMsixTooling=true',
    '-p:DebugType=None', '-p:DebugSymbols=false', '-o', $stage
)
& $Dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw 'Single-file publish failed' }
$exe = Join-Path $stage 'SlideClock.exe'
$expected = @(Get-ChildItem -LiteralPath $stage -Force)
if ($expected.Count -ne 1 -or $expected[0].Name -ne 'SlideClock.exe') {
    throw ('Unexpected sidecars beside EXE: ' + ($expected.Name -join ', '))
}
New-Item -ItemType Directory -Force -Path $Destination | Out-Null
Copy-Item -LiteralPath $exe -Destination $Destination -Force
$result = Get-Item -LiteralPath (Join-Path $Destination 'SlideClock.exe')
# Clean only the per-build GUID staging directory that this call just created.
Remove-Item -LiteralPath $exe
Remove-Item -LiteralPath $stage
[pscustomobject]@{
    Path = $result.FullName
    Bytes = $result.Length
    SHA256 = (Get-FileHash -LiteralPath $result.FullName).Hash.ToLowerInvariant()
}
