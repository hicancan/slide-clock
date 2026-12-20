# Verification

These checks use isolated profiles, synthetic slide decks, and generated silence or an audio dry run. No actual presentations, participant data, or machine-specific identifiers are included.

| Coverage | Verification |
| :--- | :--- |
| Reminder model | 24 passing assertions cover default cues, profile migration, time ordering, pause, cancellation, visual durations, and zero behaviour. |
| Display targeting | Native enumeration and independent output tests cover one shared clock, mirrored outputs, custom selections, primary/secondary layouts, and disappearing displays. |
| Duration input and settings | A built Windows x64 executable was exercised with independent minute/second fields, keyboard navigation, Enter, an invalid value, Escape, exact presets, a narrow layout, and persistence after restart. Restoring defaults did not change an imported WAV. |
| Real desktop PowerPoint | A slideshow already open on launch was not adopted. A fresh show replaced an expired manual timer. Direction keys still reached PowerPoint. Escape cleared the countdown and cancelled pending cues. Zero exited only the verified show and kept both synthetic PowerPoint files open. “Continue” left the show running. |
| Consecutive shows | Reopening the same deck and quickly switching to a different deck each started a new countdown. The previous deadline did not close the new show. |
| Local sound | A synthetic WAV was routed once at zero, including automatic show exit. A normal exit did not replay the zero cue. No speaker audio was used for these checks. |

```powershell
dotnet run --project ./tests/timeline -c Release
dotnet run --project ./tests/placement -c Release -- --native
pwsh -File ./tests/TimelineSmoke.ps1 -Executable ./artifacts/single/SlideClock.exe
pwsh -STA -File ./tests/EditorSmoke.ps1 -Executable ./artifacts/single/SlideClock.exe -AllowTestWindow
pwsh -STA -File ./tests/DurationSmoke.ps1 -Executable ./artifacts/single/SlideClock.exe -AllowTestWindows
pwsh -STA -File ./tests/DurationSmoke.ps1 -Executable ./artifacts/single/SlideClock.exe -AllowTestWindows -RunPowerPoint
```

The final command needs an unused interactive desktop with PowerPoint and the build PIA. It refuses to take over a live PowerPoint or SlideClock process. Do not run interactive tests on a presentation machine while it is in use.

The optional native file-picker automation is not counted as a passing test if the Windows picker cannot be proven to belong to the isolated test window. Optical conditions on a projector, screen-reader quality, and audible output levels are hardware- and environment-dependent; this matrix does not assert them.
