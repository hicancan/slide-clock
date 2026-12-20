# Build and release

[简体中文首页](../README.md) · [English home](../README.en.md)

## Build

1. Use Windows x64, PowerShell 7, and the .NET 10 SDK.
2. Install or enable the PowerPoint primary interop assembly (PIA). This build expects the PowerPoint 15.0 PIA registered at `%windir%\assembly\GAC_MSIL\Microsoft.Office.Interop.PowerPoint\15.0.0.0__71e9bce111e9429c\Microsoft.Office.Interop.PowerPoint.dll`. Check it before starting:

   ```powershell
   Test-Path (Join-Path $env:windir 'assembly/GAC_MSIL/Microsoft.Office.Interop.PowerPoint/15.0.0.0__71e9bce111e9429c/Microsoft.Office.Interop.PowerPoint.dll')
   ```

   If the check returns `False`, see [Microsoft's Office PIA installation guidance](https://learn.microsoft.com/visualstudio/vsto/how-to-install-office-primary-interop-assemblies). An Office configuration without the PIA at that build path cannot build this version unchanged. The downloadable EXE does not depend on a separate PIA installation; its manual timer can run without Office.
3. Run `pwsh -File ./Build-Single.ps1`. The script restores the public Microsoft packages, builds a self-contained Windows x64 EXE and prints its SHA-256. To use a specified SDK location pass `-Dotnet`; to select another output directory pass `-Destination`. The default artifact path is `artifacts/single/SlideClock.exe`. The first launch can take a few seconds while the bundled runtime extracts.

### Dependency sources

- SlideClock source and its locally generated alert chimes are in this repository; see [LICENSE](../LICENSE). The chimes are PCM synthesized in [ReminderTone.cs](../app/ReminderTone.cs), not sampled audio. There are no embedded voice clips or custom font files. The UI uses Windows fonts.
- The pinned `vendor/Linen.UI.0.3.6-local.5.nupkg` includes the WinUI C#, XAML and shared design tokens that the project compiles directly. No Linen DLL or private feed is needed. The package declares `AGPL-3.0-or-later` and records the [upstream package commit](https://github.com/hicancan/linen-ui/commit/6db2e1449e535a2f7307dba59a7a609b654ed568). Upstream access is not needed to build this repository's pinned package.
- The .NET and Windows App SDK components come from their Microsoft distributions and retain their respective upstream terms and notices. The application does not redistribute Microsoft Office or install its COM server. The embedded Office interop reference is compiler type information only.

## Test and distribute

```powershell
dotnet run --project ./tests/timeline -c Release
dotnet run --project ./tests/placement -c Release -- --native
pwsh -STA -File ./tests/DurationSmoke.ps1 -Executable ./artifacts/single/SlideClock.exe -AllowTestWindows
```

The optional `-RunPowerPoint` test requires desktop PowerPoint and its PIA on a free interactive Windows desktop. It uses its own generated slide decks and local settings, refuses to start on top of a running PowerPoint or SlideClock, and does not play sound through speakers. See [verification coverage and limits](../tests/VERIFICATION.md).

Ship only the verified `SlideClock.exe` and a SHA-256 checksum, with the corresponding source tag and project license linked from the Release. Do not publish settings files, an installation directory, presentation files, presentation logs or any local audio library. Keep any accompanying notices from the redistributed runtime components.
