# MagicFF

Cross-platform desktop front-end for ffmpeg (C# / .NET 10 / Avalonia 12).
The UI has no hand-written option lists: it reads the schema (components and options)
from whichever ffmpeg binary the user picks, by running it and parsing its output.

## Milestone 1 — build explorer

- choose the ffmpeg binary (configured path → PATH → application folder), show version and buildconf;
- tree of every component of the build, grouped by kind, with a text filter;
- for the selected component: capabilities and an options table
  (section, name, type, flags, range, default, description, constants).

## Job — take something, send it somewhere

The **Job** tab is the main screen, four steps top to bottom:

1. **Source**: a file or any URL ffmpeg can read (HLS, SRT, RTMP, UDP…). It is analysed with ffprobe and its streams are listed.
2. **Destination**: file, network stream or live output device (NDI, DeckLink…). The formats offered are the muxers of the loaded build; for URLs the format is suggested from the scheme (rtmp → flv, srt/udp → mpegts…).
3. **Video** / 4. **Audio**: automatic, copy, re-encode (encoders and their options come from the build) or remove.

The exact command is shown live and can be copied; **Start** runs it with progress and log, **Stop** ends it cleanly.

Example, HLS to NDI: paste the `.m3u8` URL, choose *Live output device*, keep `libndi_newtek`, type the NDI source name, Start.
The pixel format `uyvy422` that NDI needs is pre-selected.

## Layout

| Path | Content |
|---|---|
| `src/MagicFF.Core` | UI-free library: `Model/` and `Introspection/` (locator, process runner, prober, parsers, cache) |
| `src/MagicFF.App` | Avalonia MVVM app (CommunityToolkit.Mvvm) |
| `tests/MagicFF.Core.Tests` | xUnit tests on real ffmpeg output in `Fixtures/` |
| `tools/capture-fixtures.ps1` | regenerates the fixtures from an ffmpeg binary |

Cache: `LocalApplicationData/MagicFF/cache/v1/<key>/` where key = SHA-256(binary) + version line.
Settings: `LocalApplicationData/MagicFF/settings.json`.

## Commands (PowerShell)

```powershell
dotnet build MagicFF.slnx
dotnet test MagicFF.slnx
dotnet run --project src/MagicFF.App

# Regenerate fixtures from a given ffmpeg
./tools/capture-fixtures.ps1 -Ffmpeg "C:\path\to\ffmpeg.exe"

# Also parse every component help of a real build (about 30 s)
$env:MAGICFF_FFMPEG = "C:\path\to\ffmpeg.exe"; dotnet test MagicFF.slnx; Remove-Item Env:MAGICFF_FFMPEG
```

## License

Copyright (C) 2026 Fabrizio Borelli.

MagicFF is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version. See [LICENSE](LICENSE).
