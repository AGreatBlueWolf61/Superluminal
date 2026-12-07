# Reference visualizer catalog

The pinned reference repository is Ryan Circelli's [wmp-legacy-visualizers](https://github.com/ryancircelli/wmp-legacy-visualizers).
Its own code is MIT except its LGPL-2.1 Goom port. Its README expressly distinguishes the code license from the original visualizer and plug-in designs. This catalog tracks selectable modes separately from reference-only source; upstream exactness figures are not Superluminal validation results.

## Selectable upstream content

- Goom: 320 × 240, 480 × 360, 600 × 480, 800 × 600 (LGPL-2.1).
- Alchemy Studio: upstream MIT-licensed Alchemy scheduler with an original Superluminal-only effect pool and original slot configuration; no original Alchemy preset is rendered.

Alchemy Studio uses a 480 × 300 software surface and an independent Node worker. The worker compiles the pinned upstream TypeScript with TypeScript 5.9.3. It builds a stereo spectrum from the live waveform (not the WMP analyzer).

### Setup

```powershell
git submodule update --init --recursive
npm ci --prefix Visualizations/Modules
dotnet run
```

Node 24+ must be installed, and the npm command is required for Alchemy Studio. Goom and the native modes do not require the npm dependency. The compiler package is Apache-2.0; its notices are included in its installed package. The reference source and MIT/LGPL notices remain in the pinned submodule.

## Original legacy gallery

Eleven new native C# renderers use the shared MIT-adapted GPU presentation layer, independent FFT analysis, and original geometry, artwork and palettes. They are not ports of the original visual effects. No new external dependencies are required. TwistedPixel remains removed.

## Coverage of the requested fidelity table

| Reference family | Superluminal status |
| --- | --- |
| Alchemy, WMP 9–12 | Alchemy Studio uses the actual upstream scheduler with original Superluminal effects; exact Microsoft presets reference-only. Transmutation also available. |
| 3D Alchemy | 3D Alchemy Studio — Torus Sculpture (original); exact presets reference-only |
| Bars and Waves, WMP 7–12 | Bars and Waves Studio — Stereo Matrix (original), plus existing stereo waveform and frequency spectrum; exact presets reference-only |
| Battery, WMP 8–12 | Battery Studio — Ion Weave (original); exact presets reference-only |
| Ambience | Ambience Studio — Liquid Light (original); exact presets reference-only |
| Plenoptic | Plenoptic Studio — Optical Field (original); exact presets reference-only |
| Spikes | Spikes Studio — Solar Crown (original); exact presets reference-only |
| Particle | Particle Studio — Stardust (original), plus Nebula; exact presets reference-only |
| Musical Colors | Musical Colors Studio — Chromatic Mosaic (original); exact presets reference-only |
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
| TwistedPixel | Reference-only; removed from the selectable collection |
| 3D Spectrum Analyzer | Reference-only |
| Bubbles | Bubbles Studio — Rising Glass (original); exact presets reference-only |
| Ribbons | Ribbons Studio — Helix Silk (original); exact presets reference-only |
| Gigertron 3D | Gigertron Studio — Neon City (original); exact presets reference-only |
| Shacojin | Reference-only |
| WMP 7–12 spectrum analyzer | Reference-only; Superluminal uses its own audio analysis |

Reference-only: the repository is present for study, but the exact visual design is not exposed as a selectable effect. Additional licensed original content or independently designed alternatives can be considered family by family. No original Microsoft DLLs or proprietary preset assets are shipped by Superluminal.
