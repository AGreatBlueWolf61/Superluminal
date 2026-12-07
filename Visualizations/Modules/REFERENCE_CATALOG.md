# Reference visualizer catalog

The pinned reference repository is Ryan Circelli's [wmp-legacy-visualizers](https://github.com/ryancircelli/wmp-legacy-visualizers).
Its own code is MIT except its LGPL-2.1 Goom port. Its README expressly distinguishes the code license from the original visualizer and plug-in designs. This catalog tracks selectable modes separately from reference-only source; upstream exactness figures are not Superluminal validation results.

## Selectable upstream content

- Goom: 320 × 240, 480 × 360, 600 × 480, 800 × 600 (LGPL-2.1).
- Alchemy Studio: upstream MIT-licensed Alchemy scheduler with an original Superluminal-only effect pool and original slot configuration; no original Alchemy preset is rendered.
- TwistedPixel engine: the upstream author's **own** twelve MIT-licensed scripts, not Visolu's 333 original presets. Names are individually selectable as Scripted modes: Aurora Fold, Copper Loom, Ember Drift, Glass Orchid, Moth Lantern, Night Ferry, Pollen Storm, Prism Tunnel, Quartz Bloom, Signal Garden, Tidal Lattice, Velvet Pulse.

Alchemy Studio uses a 480 × 300 software surface. The scripted modes use a 320 × 240 software surface and an independent Node worker. The worker compiles the pinned upstream TypeScript with TypeScript 5.9.3 and uses only the explicitly listed original script files. It builds a stereo spectrum from the live waveform (not the WMP analyzer), and retains the last completed frame during silence. Its rendering may be slower than the native C# modes.

### Setup

```powershell
git submodule update --init --recursive
npm ci --prefix Visualizations/Modules
dotnet run
```

Node 24+ must be installed, and the npm command is required for the scripted modes and Alchemy Studio. Goom and the native modes do not require the npm dependency. The compiler package is Apache-2.0; its notices are included in its installed package. The reference source and MIT/LGPL notices remain in the pinned submodule.

## Coverage of the requested fidelity table

| Reference family | Superluminal status |
| --- | --- |
| Alchemy, WMP 9–12 | Alchemy Studio uses the actual upstream scheduler with original Superluminal effects; exact Microsoft presets reference-only. Transmutation also available. |
| Bars and Waves, WMP 7–12 | Original stereo waveform and frequency spectrum; version-specific presets reference-only |
| Battery, WMP 8–12 | Reference-only; original feedback modes available |
| Ambience | Reference-only |
| Plenoptic | Reference-only |
| Spikes | Reference-only |
| Particle | Original alternative: Nebula; exact presets reference-only |
| Musical Colors | Reference-only |
| Blazing Colors | Reference-only |
| Color Cubes | Reference-only |
| Pulsing Colors | Reference-only |
| Trilogy I | Reference-only |
| Trilogy II | Reference-only |
| Trilogy III | Reference-only |
| Goom | All four licensed resolutions selectable |
| Googly Moogly! | Reference-only |
| Phthalo's Corona | Reference-only |
| Ripple | Reference-only |
| Clarify | Reference-only |
| Fire Dancer | Reference-only |
| Better Bars | Reference-only |
| PixelTrip | Reference-only |
| Animator | Reference-only |
| Flashes | Reference-only |
| Analyzed | Reference-only |
| Grind | Reference-only |
| T3 | Reference-only |
| Windows Media Player 10 / Energy Bliss | Reference-only |
| TwistedPixel | All 12 upstream-authored original scripts selectable |
| 3D Spectrum Analyzer | Reference-only |
| Bubbles | Reference-only |
| Ribbons | Reference-only |
| Gigertron 3D | Reference-only |
| Shacojin | Reference-only |
| WMP 7–12 spectrum analyzer | Reference-only; Superluminal uses its own audio analysis |

Reference-only: the repository is present for study, but the exact visual design is not exposed as a selectable effect. Additional licensed original content or independently designed alternatives can be considered family by family. No original Microsoft DLLs or proprietary preset assets are shipped by Superluminal.
