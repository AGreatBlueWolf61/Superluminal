# Legacy visualization research

Superluminal's native renderer remains independent. This optional Git submodule pins Ryan Circelli's WMP Legacy Visualizers repository at `cc79d5f28640d6c00926e9a90c039f645f59b03f` for technical reference.

From the Superluminal root:

```sh
git submodule update --init -- references/wmp-legacy-visualizers
```

The submodule is not built, bundled, or loaded by Superluminal. No Node.js dependency is required to build the existing application. Study the upstream documentation, the documented audio interface, general rendering techniques and independently licensed reusable components; develop our own effects and presets. The upstream MIT license covers its own code, not Microsoft's original visualization designs; the Goom portion is LGPL 2.1. Preserve upstream notices and review component-specific licensing before incorporating code.

Research milestones:
- Keep Transmutation 6.2 as the native visual baseline.
- Compare audio snapshot granularity, update timing and rendering resolution.
- Develop independent reusable line geometry, temporal feedback and preset scheduling.
- Integrate only appropriately licensed components with original visuals.
