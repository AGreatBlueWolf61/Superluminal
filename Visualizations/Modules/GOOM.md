# Goom (optional renderer)

Superluminal can now run the Goom family from the pinned wmp-legacy-visualizers
submodule. The four choices in Preferences are internal software-rendering
resolutions of a single audio-reactive engine:

- Goom — 320 × 240
- Goom — 480 × 360
- Goom — 600 × 480 (upstream's preset label is 640 × 480)
- Goom — 800 × 600

## Setup (source checkout)

Install Node.js 24 or later from https://nodejs.org/ and ensure `node --version`
works in your terminal. From the Superluminal checkout, run:

```sh
git submodule update --init --recursive
dotnet run
```

No npm install is necessary. The worker supports Node 24 and newer without the
removed experimental-transform-types flag; its loader lowers the pinned port's
five parameter-property constructors in memory before stripping TypeScript types. The other visualizations do not require Node.js.
When you select Goom, the app streams the newest 512 stereo waveform samples
per channel to a separate worker and presents completed pixel frames using the
shared GPU presenter. Switching away or exiting stops the worker. If startup
fails, the app switches to the frequency spectrum and reports the reason.
A source checkout is required at this stage; standalone publish packaging
and Linux system audio capture are separate future work.

## Attribution and source

Goom was originally released under LGPL by its authors at iOS Software.
The independently implemented TypeScript Goom port by Ryan Circelli in
`references/wmp-legacy-visualizers/visualizers/src/goom/` is licensed under
LGPL version 2.1; its complete license is in that directory's `LICENSE`.
Other shared upstream code is MIT-licensed; see the submodule root
`LICENSE`. The submodule pins the exact source used and the worker loads
it without changing the submodule files, so the renderer is replaceable independently of
Superluminal. See https://github.com/ryancircelli/wmp-legacy-visualizers
for the source and attribution.

This integration does not load Microsoft DLLs, extracted assets, or any
other proprietary visualization presets; title/credits rendering is disabled.
