# Software visualization modules

The new host is independent of the native GLSL effect engine.

- Implement `ISoftwareVisualization` with a fixed-size packed RGB surface.
- The host supplies recent stereo audio, sensitivity, band energy, and elapsed seconds.
- Render into the module's own surface; the host handles OpenGL upload, aspect scaling and presentation.
- `PrismWeaveModule` is an original Superluminal effect, driven by twelve stereo trace lines and CPU feedback.
- `SoftwareModuleView` accepts an implementation in its constructor. No browser or Node runtime is required.

The pixel surface representation and generic cubic presentation filter are adapted from the MIT-licensed `visualizers/src/gl.ts` in WMP Legacy Visualizers, pinned at cc79d5f28640d6c00926e9a90c039f645f59b03f. See THIRD_PARTY_LICENSE.txt. No upstream visualization preset or proprietary visual design is bundled. Existing OpenGL modes remain separate.
