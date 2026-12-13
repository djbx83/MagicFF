# MagicFF

Cross-platform desktop front-end for ffmpeg (C# / .NET 10 / Avalonia 12).
The UI has no hand-written option lists: it reads the schema (components and options)
from whichever ffmpeg binary the user picks, by running it and parsing its output.

## Milestone 1 — build explorer

- choose the ffmpeg binary (configured path → PATH → application folder), show version and buildconf;
- tree of every component of the build, grouped by kind, with a text filter;
- for the selected component: capabilities and an options table
  (section, name, type, flags, range, default, description, constants).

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
