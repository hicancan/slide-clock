param([Parameter(Mandatory)] [string]$Executable,[switch]$UiOnly,[switch]$PointerSmoke)
# Start the released EXE with no sidecars and no warmed bundle extraction.
$ErrorActionPreference = 'Stop'
$source = Get-Item -LiteralPath $Executable
if ($source.PSIsContainer -or $source.Name -ne 'SlideClock.exe') { throw 'Pass the packaged SlideClock.exe.' }
$run=[IO.Directory]::CreateTempSubdirectory("slideclock-single-").FullName
$sole = New-Item -ItemType Directory (Join-Path $run 'standalone')
$extract = New-Item -ItemType Directory (Join-Path $run 'runtime')
Copy-Item -LiteralPath $source.FullName -Destination $sole.FullName
$exe = Join-Path $sole.FullName $source.Name
$old = $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR
# DirectoryInfo.FullName gives a Windows-native absolute path, including backslashes.
# In the .NET 10 Windows host a slash-mixed custom extraction root can fail before managed startup.
try {
    $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = $extract.FullName
    & pwsh -STA -NoProfile -File (Join-Path $PSScriptRoot 'VenueSmoke.ps1') -Executable $exe -UiOnly:$UiOnly -PointerSmoke:$PointerSmoke
    $code = $LASTEXITCODE
    $files = @(Get-ChildItem -LiteralPath $extract.FullName -File -Recurse).Count
    $siblings = @(Get-ChildItem -LiteralPath $sole.FullName -Force)
    "Extracted $files runtime files; release directory contains $($siblings.Count) file."
    if ($code -or $files -eq 0 -or $siblings.Count -ne 1) { throw 'Single-file smoke did not pass.' }
    "SHA256 $((Get-FileHash -LiteralPath $exe).Hash.ToLowerInvariant())"
} finally { $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = $old }
