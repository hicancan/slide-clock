# SlideClock

**Give the presentation your attention, not the clock.** SlideClock is a native Windows tray timer that starts with desktop PowerPoint and shows a countdown only on the screens you choose. The overlay keeps mouse and keyboard input with the presentation.

[Download the latest Windows x64 executable](https://github.com/hicancan/slide-clock/releases/latest) · [简体中文](README.md) · [Build from source](#build-from-source)

![SlideClock illustration: a synthetic slide with a small countdown, beside the duration and display settings.](README.assets/slideclock-overview.svg)

*Illustration with fictional content, not a screenshot. The shipped interface is currently in Simplified Chinese.*

## Get started

1. Download `SlideClock.exe` from [Releases](https://github.com/hicancan/slide-clock/releases/latest) and run it. No installer is needed. Click the system tray icon to open settings; closing the settings window leaves the timer available.
2. Set minutes and seconds, or choose a **2 / 3 / 5 / 10 minute** preset. Fresh settings use **3 minutes** with a reminder at **30 seconds remaining**.
3. Open desktop PowerPoint. Wait for SlideClock to show that it is listening, then press **F5**. For PDFs, browser-based slides and other presenters, start the timer manually.

| Feature | What it does |
| :--- | :--- |
| **Follows the slideshow** | Editing a deck does not start a timer. Leaving a tracked show early clears the overlay and cancels its future reminders. SlideClock does not adopt a slideshow that was already running when it started. |
| **Choose your displays** | Show a synchronized clock on every display, the slideshow display, or a custom selection. Mirrored monitors share one logical display; an empty selection works with audio only. |
| **Choose what happens at zero** | Exit only the verified PowerPoint slideshow or leave it running. The file and PowerPoint stay open. Manual timers do not control any other application. |
| **Works offline** | Set the cue time, colour, animation and sound independently. No account or presentation upload. |

## Edit the reminder timeline

Use **Edit** on the reminder row to place or drag a marker on the countdown. Colour and motion have separate lengths; sounds play at their original speed. Previewing a sequence stays within the editor, so it does not control PowerPoint or place a clock on an audience display.

![Illustration of a three-minute timeline with colour, motion and sound tracks and an inspector for the 30-second reminder.](README.assets/slideclock-timeline.svg)

*Illustration: the display turns amber and pulses twice at 30 seconds remaining.*

Audio can be muted on each machine. The release includes synthesized chimes, **not prerecorded voices**. You can import a local PCM WAV that you have permission to use (up to five seconds and 2 MiB). SlideClock leaves the original untouched and keeps imported sounds when settings are restored.

## Compatibility and safeguards

- **Windows x64**, targeting Windows 10 version 2004 (build 19041) or newer, including Windows 11. The standalone program does not require a separate .NET or Windows App SDK install. Desktop Microsoft PowerPoint is needed only for automatic slideshow detection.
- If more than one slideshow is detected, PowerPoint is busy, or SlideClock cannot verify ownership, it will not close a slideshow. It does not inject global keystrokes or edit a deck.
- Compare a download with the checksum in the Release notes using `Get-FileHash .\SlideClock.exe -Algorithm SHA256`.

## Build from source

You need Windows x64, [PowerShell 7](https://learn.microsoft.com/powershell/scripting/install/installing-powershell-on-windows), the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), and the [PowerPoint 15.0 primary interop assembly (PIA)](https://learn.microsoft.com/visualstudio/vsto/office-primary-interop-assemblies). The build uses the public NuGet feed for Microsoft packages. The exact Linen UI version and its compiled source files are included in the repository; no private package feed is required.

```powershell
git clone https://github.com/hicancan/slide-clock.git
cd slide-clock
pwsh -File ./Build-Single.ps1
```

The result is `artifacts/single/SlideClock.exe`. The compiler embeds the interop type information it uses, not PowerPoint itself. See [Build and release](docs/BUILDING.md) for the required PIA location and the tests.

License: [GNU AGPL v3](LICENSE).
