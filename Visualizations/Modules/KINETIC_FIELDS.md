# Kinetic fields

Three original audio-reactive modes, implemented in native C# with the same packed-RGB software surface and OpenGL presenter as Prism Weave.

| Mode | Geometry | Audio response |
| --- | --- | --- |
| Vector Bloom | Rotating polygon layers with connected diagonal facets | Bass expands the layers; stereo samples displace vertices; treble increases highlights |
| Maelstrom | Nine continuously evolving spiral filaments with persistent advected trails | Bass drives radial pulses, midrange bends the filaments, stereo samples perturb their paths |
| Chromatic Tides | Interwoven colored bands spanning the canvas | Bass changes the broad arches, midrange influences field transport, treble adds waveform detail |

Each mode maintains its own 512 × 320 RGB surface, applies bilinearly sampled frame feedback with time-based decay, and adds new colored geometry. Only the selected view receives audio and renders. No Node.js installation or additional package is required for these modes. Existing Goom choices and preferences are unaffected.
