# Upstream visualizer catalog

Superluminal includes its existing 28 modes and all 398 selectable entries (47 families)
from the pinned upstream [wmp-legacy-visualizers](https://github.com/ryancircelli/wmp-legacy-visualizers)
commit `cc79d5f28640d6c00926e9a90c039f645f59b03f`.

Select a **Legacy — Family / Preset** entry in Preferences. The names and ordering
come directly from the upstream `PRESETS` array, including the older-version presets.
TwistedPixel has one catalog entry, which runs its upstream authored script pool.

## Setup

From the Superluminal checkout:

```powershell
git submodule update --init --recursive
npm.cmd ci --prefix Visualizations/Modules
dotnet run
```

On Linux use `npm` instead of `npm.cmd`. Node.js 24+ must be on PATH (or set
`SUPERLUMINAL_NODE` to the full path of the Node executable).
To check the renderer dependencies and imports from a VS Code terminal:

```bash
node --version
git submodule update --init --recursive
npm ci --prefix Visualizations/Modules
node Visualizations/Modules/legacy-catalog-worker.mjs "$PWD" --catalog >/dev/null
dotnet run
```

If the worker fails, Preferences shows the renderer error as well as the
main window. See [Linux setup](LINUX_SETUP.md) for the desktop audio dependencies
and first-run checks.
The renderer uses the platform-independent upstream TypeScript rather than
Windows visualization DLLs.

## How it works

* The upstream code is consumed unmodified via the existing Git submodule.
* A single Node worker calls the upstream `createEngine` and `WmpAnalyzer`.
  It receives the newest 2048 stereo PCM samples, sample rate, and playback state.
  It does not claim to reproduce the original uninterrupted WMP audio stream.
* Rendering stays at the engine's upstream native resolution; the adapter scales
  its packed RGB surface to a 640 × 480 transport texture. The Avalonia presenter
  scales that texture to the window. This is not a claim of bit-identical display.
* Picture Viz uses original generated placeholder imagery in lieu of album art or
  a photo folder. It may wait for a transition before showing an image.
* Some renderers use CPU reference rasterization and may take longer to start
  or run at a lower frame rate. The single worker swaps on preset changes;
  an unavailable worker falls back to the frequency spectrum with an error message.

## Catalog

| Family | Entries |
| --- | ---: |
| 3D Alchemy | 6 |
| Animator | 1 |
| Alchemy | 4 |
| Ambience | 24 |
| Analyzed | 8 |
| Bars and Waves | 12 |
| Battery | 98 |
| Blazing Colors | 3 |
| Bubbles | 4 |
| Celestial | 10 |
| Clarify | 4 |
| Color Cubes | 3 |
| Phthalo's Corona | 2 |
| Particle | 4 |
| Dungeon Siege | 2 |
| Eclectic Colors | 3 |
| Fire Dancer | 1 |
| Flashes | 1 |
| Googly Moogly! | 3 |
| Grind(2003) | 1 |
| Kid Drawing | 2 |
| Windows Media Player 10 | 1 |
| Windows Media 9 Series | 1 |
| Picture Viz | 7 |
| Picture Viz II | 62 |
| Picture Viz 3D | 30 |
| PixelTrip | 1 |
| Plenoptic | 16 |
| Plus! 3-D Visualizations | 3 |
| Pulsing Colors | 3 |
| Ribbons | 6 |
| Ripple | 8 |
| Shacojin | 4 |
| SnowTime | 1 |
| Spikes | 2 |
| StarTime | 3 |
| T3 | 1 |
| Gigertron 3D | 3 |
| Trilogy I | 4 |
| Trilogy II | 4 |
| Trilogy III | 4 |
| TwistedPixel | 1 |
| Better Bars | 3 |
| 3D Spectrum Analyzer | 8 |
| Goom | 4 |
| Musical Colors | 21 |
| Yule Log | 1 |

## Licensing

Upstream's own code is MIT-licensed (Ryan Circelli, 2026), except its Goom directory,
which is LGPL 2.1. The existing submodule provides its LICENSE and Goom license.
The upstream README distinguishes its code license from the original third-party
visualizer designs. No original Microsoft or third-party DLLs are loaded or copied
into Superluminal. The app retains its own user interface.

## Smoke testing

```shell
node Visualizations/Modules/legacy-catalog-worker.mjs . --catalog
node Visualizations/Modules/legacy-catalog-worker.mjs . --smoke
```

The smoke command checks engine creation and renders three synthetic-audio frames
per preset. Optional arguments after `--smoke` select a zero-based start index,
exclusive end index, and frame count. A black early frame is not necessarily a
failure (some effects wait for audio/timing or a photo transition).
