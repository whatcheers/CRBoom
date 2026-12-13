# Downtown Cedar Rapids for Unity

Converted from downtown_walk.html. Everything the page draws is here as meshes, and the
facade patterns (brick, siding, ribbing, panels, windows, blinds, storefronts, garage doors)
are baked into textures, with a tiling detail map on top so brick still reads up close.

## Files

- `downtown_cedar_rapids.fbx`: the scene for Unity. Keep `textures/` next to it.
- `downtown_cedar_rapids.blend`: the same scene for Blender (saved in Blender 5.3; older versions may not open it). It has full node materials, a sun and sky that match the page.
- `textures/`: facade atlases, smoothness maps, detail maps, palettes, ground swatches, street signs, tower textures.
- `unity_materials.json`: material settings the setup script reads.
- `Editor/DowntownWalkSetup.cs`: import settings plus a menu item that builds the materials.
- `Shaders/DowntownWalkFacadeURP.shader`: facade shader for URP (only needed on URP).
- `walls.csv`: one row per facade wall (building, skin type, size, atlas, position), for reference.
- `previews/`: Cycles renders from the .blend.

## Import

1. Copy the whole folder into `Assets/` (for example `Assets/DowntownWalk/`). Keep the FBX, `textures/`, `unity_materials.json`, `Editor/` and `Shaders/` together.
2. Let Unity import. The script sets the texture options for you (4096 max size, linear smoothness maps, point-filtered palettes, alpha kept on facade atlases).
3. Run **Tools > Downtown Walk > Set Up Materials**. It detects Built-in, URP or HDRP, writes materials into `Materials/` and remaps the FBX to them.
4. Drag the FBX into a scene at position 0, rotation 0, scale 1.

## Scale and axes

- 1 unit = 1 metre. The import scale stays 1.
- +X is east, +Z is north, Y is up. The origin is the page's own world origin.
- The tower empty, **Alliant Tower**, sits at (-52.8, 0, 16.2) in Unity coordinates.

## Material settings

- **Facade_* and Detailed_Facade** use the baked atlas on UV0 and a tiling detail map (Detail_Brick, Siding, Ribbed, Panels) on **UV1**. The atlas alpha is the detail mask, so glass and storefronts stay clean.
  - Built-in: Standard shader, Detail Albedo x2 = the detail map, Detail Mask = the atlas, UV Set = UV1, Metallic map = the `_MetallicSmoothness` texture (smoothness in alpha).
  - URP: URP Lit only reads detail on UV0, so the script uses `DowntownWalk/Facade URP` for these. Everything else is URP Lit.
  - HDRP: base colour and smoothness only, no detail layer.
- **Do not turn on Generate Lightmap UVs** on the FBX. UV1 holds the detail coordinates and would be overwritten. If you need baked lighting, use a third UV set or realtime GI.
- Palette_* textures must stay Point filtered with no mipmaps, or roof and glass colours bleed.
- Ground_River is opaque. For see-through water, give it your own water shader.
- The FBX has a 4th UV set, WallSpace, with each wall's own coordinates in metres, and a WallIndex set that matches `walls.csv`, if you want to write your own facade shader later.

## Matching the page's look

- Fog: Lighting > Environment > Fog, Linear, colour (0.80, 0.86, 0.91), start 350, end 3800.
- Sun: a Directional Light at intensity about 3.3 (Built-in) with colour (1, 0.95, 0.86), pointed the same way as the sun in the .blend.
- Tone mapping: the page uses AgX. In URP or HDRP, Post-processing Tonemapping set to Neutral or ACES is the closest built-in option.
- Field of view: 72 degrees vertical, eye height about 1.7 m.

## Swapping the tower

The tower is the empty **Alliant Tower** (in the Tower collection) with the page's model as its children. To use your breakable version, delete the children and drop your prefab under the empty at local position 0, rotation 0. The empty already carries the tower's rotation.

## Extras

- Trees: the page stores tree positions but doesn't draw them. They are included as "Trees trunks" and "Trees canopies" so you can delete or replace them.
- Props (street lamps, traffic signals, benches, bollards, sign poles) are simple stand-in meshes placed where the page puts them, ready to replace with your own prefabs.
