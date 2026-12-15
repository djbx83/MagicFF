<p align="center">
  <img src="src/MagicFF.App/Assets/magicff-256.png" width="112" alt="MagicFF icon">
</p>

<h1 align="center">MagicFF</h1>

<p align="center">
  <b>ffmpeg, made simple.</b><br>
  A desktop control room for ffmpeg: take a source, send it somewhere, keep it running.
</p>

<p align="center">
  <a href="https://github.com/djbx83/MagicFF/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/djbx83/MagicFF?label=release"></a>
  <a href="LICENSE"><img alt="License: GPL-3.0-or-later" src="https://img.shields.io/badge/license-GPL--3.0--or--later-blue"></a>
  <img alt="Windows x64" src="https://img.shields.io/badge/platform-Windows%20x64-lightgrey">
</p>

<p align="center">
  <img src="docs/images/dashboard.png" width="860" alt="MagicFF dashboard with a running worker">
</p>

---

> [!IMPORTANT]
> **MagicFF does not include ffmpeg.** It is a front-end: you supply the ffmpeg binary yourself, either an
> **official build** or **one you compile yourself**. See [Getting ffmpeg](#getting-ffmpeg).

## What it does

MagicFF runs ffmpeg for you as **workers**: each one takes a source, sends it to a destination and stays
under watch while it runs. No command lines to remember, and nothing to give up: the exact command is always
one click away.

- **Sources**: files and any address ffmpeg can read (HLS, SRT, RTMP, UDP, NDI…), a screen or a single
  window, or a test signal (bars, patterns, tone).
- **Destinations**: files, network streams, live output devices (NDI, DeckLink…).
- **Picture and sound**: keep, copy, re-encode or drop, with the encoders of *your* build.
- **Live dashboard**: preview, fps and speed measured second by second, bitrate, dropped and duplicated
  frames. A frozen output shows as 0 fps right away.
- **Watchdog**: a worker that fails or stalls is restarted on its own.
- **Priority**: live outputs run above normal priority, so a busy PC does not make them stutter.
- **Presets**: save a worker's settings and reuse them.

<p align="center">
  <img src="docs/images/new-worker.png" width="420" alt="New worker: choose the source">
  &nbsp;
  <img src="docs/images/worker.png" width="420" alt="A worker's page">
</p>

### It adapts to your ffmpeg

MagicFF has **no hand-written option lists**. When you choose an ffmpeg binary, MagicFF runs it, reads what it
can do (formats, devices, encoders, filters and every option of each) and builds its menus from that.
A different build gives different choices: if your ffmpeg has NDI or a hardware encoder, MagicFF offers it.
If it doesn't, MagicFF won't show it. *Settings → What this ffmpeg can do* lists everything your build
contains.

## Getting ffmpeg

ffmpeg is a separate program, with its own authors and licenses. MagicFF neither bundles it nor links to its
libraries: it only starts the `ffmpeg` and `ffprobe` executables you point it to. Pick one of two ways.

**1. An official build.** Download a ready-made build linked from
[ffmpeg.org/download](https://ffmpeg.org/download.html). For Windows, these are the builds of
[gyan.dev](https://www.gyan.dev/ffmpeg/builds/) and [BtbN](https://github.com/BtbN/FFmpeg-Builds/releases).
Any static or shared build works.

**2. A build of your own.** Compile ffmpeg yourself when you need components that official builds can't
include. Some components, such as NDI or other *non-free* libraries, may not be redistributed at all: a build
that contains them is for your own use only.

Then tell MagicFF where it is. It looks in this order:

1. the path set in **Settings → ffmpeg**;
2. the folders in `PATH`;
3. the MagicFF folder itself.

Keep `ffprobe` next to `ffmpeg`: MagicFF uses it to analyse sources. Without it you can still start workers,
but sources aren't described before they run.

## Install

1. Download `MagicFF-x.y.z-win-x64.zip` from the [latest release](https://github.com/djbx83/MagicFF/releases/latest).
2. Unzip it anywhere and run `MagicFF.exe`. Nothing else is needed: .NET is included.
3. Point it to your ffmpeg (see above).

> [!NOTE]
> The executable is not Authenticode-signed yet, so Windows SmartScreen may warn about an unrecognised app
> (*More info → Run anyway*). Each release carries a GitHub build attestation, which proves it was built from
> this repository by its release workflow:
>
> ```powershell
> gh attestation verify MagicFF.exe -R djbx83/MagicFF
> ```

Settings, presets and the cache of what each ffmpeg build can do are stored in `%LOCALAPPDATA%\MagicFF`.

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet build MagicFF.slnx
dotnet run --project src/MagicFF.App

# Tests: most run on ffmpeg output recorded in tests/MagicFF.Core.Tests/Fixtures.
dotnet test MagicFF.slnx

# Also run the tests that start a real ffmpeg (encoding, watchdog, timing).
$env:MAGICFF_FFMPEG = "C:\path\to\ffmpeg.exe"; dotnet test MagicFF.slnx; Remove-Item Env:MAGICFF_FFMPEG

# Record the fixtures again from a given build.
./tools/capture-fixtures.ps1 -Ffmpeg "C:\path\to\ffmpeg.exe"
```

| Path | Content |
|---|---|
| `src/MagicFF.Core` | Library with no UI: reads a build's capabilities, builds commands, runs and watches ffmpeg |
| `src/MagicFF.App` | Avalonia 12 desktop app (MVVM, CommunityToolkit.Mvvm) |
| `tests/` | xUnit tests: core logic on real ffmpeg output, UI through Avalonia headless |
| `tools/` | Fixture capture, icon generator |

## Versions and releases

MagicFF follows [semantic versioning](https://semver.org). The version is declared once, as `<Version>` in
`Directory.Build.props`; the program shows it in the sidebar and in *Settings → About*.

- A change to the program gets a new version: patch (`0.1.x`) for fixes, minor (`0.x.0`) for new features.
  The commit that makes it also raises `<Version>`, and is tagged `vX.Y.Z`.
- Pushing the tag starts the [release workflow](.github/workflows/release.yml). It checks that the tag matches
  `<Version>`, runs the tests, builds the Windows x64 zip and publishes it as a GitHub release with its
  attestation and notes generated from the commits.
- Changes to the documentation alone get no version.

## License

Copyright © 2026 FBLab.it – Fabrizio Borelli · [www.fblab.it](https://www.fblab.it)

MagicFF is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any
later version. See [LICENSE](LICENSE).

FFmpeg is a trademark of Fabrice Bellard, originator of the FFmpeg project. MagicFF is an independent project,
not affiliated with or endorsed by FFmpeg.
