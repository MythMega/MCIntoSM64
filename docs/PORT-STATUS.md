# Port status — POCPython-GPU → MCintoSM64

Date: 2026-12-09. Reference: `App/POCPython-GPU` (Python 3.11, Tk, numpy,
moderngl) and `docs/09-editor-rewrite-spec.md` (`F-01..F-79`).

## 1. Module map

| Python | C# | State |
| --- | --- | --- |
| `structures.py` + nbtlib | `Structures/Nbt.cs`, `Structures/StructureReader.cs` | ported, 4 formats |
| `blocks.py` | `Blocks/BlockCatalog.cs`, `Blocks/BlockTextures.cs` | ported (catalogue, tints, surfaces, ignore rules, asset scan) |
| `geometry.py` | `Mesh/Mesher.cs` | ported (lattice, slab/stair/slope/stairslope/torch, dense pre-cull, merge, alpha rule) |
| `terrain.py` | `Mesh/Terrain.cs` | ported |
| `exporter.py` (mesh part) | `Export/ZoneCompiler.cs` | ported (cells, water volumes, chunks) |
| `export_c.py` | `Export/LevelCExporter.cs` | ported byte-for-byte logic (same text) |
| `exporter.py` (mod part) | `Export/ModExporter.cs`, `Export/LevelObjects.cs`, `Export/LuaWriter.cs` | ported for levels, objects, textures, `main.lua`, `commands.txt` |
| `project.py` | `Models/Project.cs`, `Models/ProjectNames.cs` | ported, v8 JSON (parent level + sections), migrations v1→v8 |
| `folders.py` | `App/Folders.cs` | ported, same INI path |
| `logs.py` | `App/Log.cs` | ported (rotating file + ring buffer) |
| `preview.py` | `Render/SoftwarePreviewRenderer.cs`, `Render/PreviewProjection.cs`, `Render/PreviewClipper.cs` | ported |
| `gpu_preview.py` | `App/Rendering/GpuPreviewControl.cs` | re-implemented with Avalonia `OpenGlControlBase` (atlas + depth pass + sorted alpha) |
| `gpu_preview.py` | `Render/VulkanPreviewRenderer.cs` | **new**: same geometry drawn by an offscreen Vulkan pipeline, copied back as a bitmap |
| — | `Icons/ItemIcons.cs`, `Cli/IconCommand.cs` | **new**: 8x8 base-colour icon for every placeable item |
| `ui/app.py` + `ui/topview.py` | `Views/MainWindow.axaml(.cs)`, `Views/TopViewControl.cs` | first milestone |
| `history.py` | — | **not ported** (see §4) |
| `i18n.py` | — | **not ported**: the first UI is French only |

## 2. Verified

`mcintosm64-cli selftest`, 108 checks, all pass:

* `.schem` (Sponge v3), `.nbt`, `.litematic`, `.schematic`, plus the five
  `sample_test/` builds and the four mini-project structures: size, cell count,
  faces, triangles and texture count **identical to the Python reference**
  (`tests/parity.json`, written by `tools/parity_dump.py`);
* the two `.sm64proj` (v7) mini projects load with the same zone names, scale,
  start zone, object counts and mesh statistics (a v7 zone becomes a level with
  one section named `section_1`);
* project serialize → parse round-trip keeps zones, scale, names and objects;
* mesher invariants: 10×10×10 cube = 600 faces / 1200 triangles without
  merging, 6 faces / 12 triangles with greedy merging;
* the preview follows the camera: two frames of the same scene are identical,
  a rotation changes more than half of the painted pixels, and the changed box
  spans the whole model (software and Vulkan). This catches a preview that
  only repaints its centre while orbiting;
* the frame-rate limit and the frame meter: 60 fps is 16.7 ms per frame, 45
  becomes 30, 0 stays unlimited, a frame waits the rest of its slot, the meter
  reads 60 on 61 frames one slot apart, and the limit survives a reload of
  `folders.ini`;
* a fast drag release leaves no orbit frame on the screen: `tools/verify_orbit_race.ps1`
  repeated 123 fast releases in the running app on GPU, Vulkan and software and
  saw 0 orbit frames between a release and the next press (3 or 4 frames were
  dropped each run). The revision counter now changes when a full frame starts
  and again when it lands, so a cheap frame queued before either event is
  dropped; re-run after the change: 63 releases, 213 orbit frames, 2 dropped, 0
  after a release. The same run on the code before the fix showed 4 frames
  landing after a release;
* placing from the surface view lands on the clicked cell: with a zone offset of
  40, a click at the window centre placed a goomba at 13 / 15 / 37.75 in a 26x73
  zone (`tools/verify_place_ui.ps1`). Before the fix the zone offset was applied
  twice, so the object landed about 40 cells to the side;
* the main window was captured while running (window-only screenshot): the
  three panes are equal width, the left panel keeps its minimum, the block list
  shows texture / name / count / replacement / surface, the object list shows
  editable X, Y, Z cells, and the GPU preview draws the loaded level
  (`GPU · ANGLE (NVIDIA...)`);
* exported textures match the Python exporter texel for texel on both mini
  projects (`tools/texture_parity.py`): same 16x16 RGBA PNGs, same tints, same
  first frame of animated strips. Only the RGB of fully transparent texels
  differs (Skia drops it), and the 64 custom skybox tiles are not written yet.

Also checked by the subagent that wrote the exporter: the generated `.c` files
of `mini_zone_test` and `mini_feature_test` have the same `COL_VERTEX`,
`COL_TRI`, `COL_WATER_BOX`, `OBJECT`, `Vtx`, `Gfx` and `LOAD_MODEL_FROM_GEO`
counts as the Python exporter, and the `ZONES` Lua table is line-identical.
The `PANELS`, `BLUECOINS` and `TORCHES` tables match the Python output line for
line on `mini_feature_test`, `mini_zone_test` and a synthetic torch + multi-page
sign project. A custom skybox exports 64 `sky_XX.rgba16.png` tiles; the skybox
block of `model.inc.c` and `areas/1/geo.inc.c` are byte-identical to the Python
exporter (tile pixels differ by a mean of 0.22 per channel, a rounding
difference in the Lanczos resize). `mcintosm64-cli selftest` also checks the object history: two pushes,
undo -> one object, redo -> two objects, and the state survives a reload of
`clipboard.data` (91 checks in total).

## 3. Not verified

* **The GPU path drew one frame, but orbiting was not tried.** A window capture
  showed the level textured through `GPU · ANGLE`. Rotation, zoom and the
  automatic fallback to software need a manual pass.
* **The window was not clicked through.** Only what is visible at startup was
  checked. The mob/item/decor/goal palettes and the block picker open (their
  windows exist and build their lists) but were not looked at; click-to-place,
  in-place coordinate editing, the 3D toggle, file pickers and drag & drop need
  a manual pass.
* No in-game test (same limit as the Python 0.2 version).

## 4. Gaps to close next

Ordered by user impact:

1. **Move the selected object to the next floor up or down** (Python
   `nearest_floor`) — not ported; the Y cell is edited by hand instead.
2. **FR/EN switch** — one language for now.
3. **Export preflight dialogs** — the C# exporter returns warnings; the UI shows
   them after export instead of asking before red coins/stars checks.
4. Layer-range slider with two handles, and object filters, are simplified
   (two number boxes, no search field).
4. **Torch flames in the previews** — flames are exported as static props, but
   neither preview draws them yet.

## 4c. Rendering, meshes and icons

* The Vulkan path renders offscreen (instance, one graphics queue, one render
  pass, two pipelines, push-constant alpha) and reads the frame back with
  `HOST_CACHED` memory. `mcintosm64-cli vulkan` proves it headless: 400x300, 62 560
  painted pixels, two frames identical; the editor shows `Vulkan · <ms>`.
* Measured with `mcintosm64-cli bench` (96x48x96 zone, 122 285 cells, 5 099 faces):
  software 3.8 ms at 640x460 and 10.8 ms at 1280x960; Vulkan 1.7 ms and 3.2 ms.
  The same readback took 30 ms per frame before the `HOST_CACHED` change, so
  the number is measured, not estimated.
* Mesh cost of that zone: about 85 ms. The mesher no longer uses LINQ inside
  `AsRect`, `MergeRects` or the final sort (they run per polygon); the sorted
  order is unchanged, which the 93 parity checks confirm.
* The software rasteriser steps the three edge functions along each scanline
  instead of recomputing nine products per pixel, and a textured face is no
  longer drawn twice (flat pass then textured pass).
* The Vulkan renderer keeps the last frame while the scene signature (camera,
  size, mesh list, texture set) does not change, so a redraw of an unchanged
  preview costs nothing.
* Icons: `mcintosm64-cli icons` writes one 8x8 PNG per placeable item (65 objects, 108
  blocks) into `assets/sm64icons/` and nothing else: the palette takes the id,
  the letter and the name from `ItemIcons` in memory. Each icon is a two-colour glyph: a base colour and
  a darker copy of it, drawn on a transparent 8x8 mask (coin, dot grid, star,
  mob face, crate, flame, portal, brick, slab, stairs, ...). Objects take the
  colour the editor knows for them (`ObjectStyle`), so a red coin is red; a block
  takes its hue, saturation, brightness and glyph from a hash of its own id
  (FNV-1a), so one more PNG in the texture pack leaves every other icon as it
  was. The palette draws the PNG on a dark chip, so the
  transparent part of the glyph reads as a shape; the letter is only a fallback
  when the file is missing.
* The surface view draws the same PNG as a small tile (18 px, 22 px when
  selected) instead of the coloured disc; the disc with its letter stays as the
  fallback, and a teleporter keeps its destination number on a corner badge.
* The 3D preview draws the icons too: `PreviewOverlay` puts one tile per marker
  on top of the OpenGL, Vulkan or software frame (the marker now carries its
  kind), with the same teleporter badge.
* One helper draws every tile (`Rendering/IconTile.cs`): dark rounded square,
  crisp pixels, coloured disc with the letter as the fallback, teleporter
  badge. The surface map, the 3D overlay and the palettes all use it
  (`IconTileControl` is the same tile as a control).
* The Vulkan devkit (glslang + Vulkan headers) lives in `third_party/vulkan/`
  and is installed by `tools/install_vulkan_devkit.ps1`; `tools/build_shaders.ps1`
  turns the GLSL into `Render/PreviewShaders.g.cs`.

## 4b. Editor UI additions

* The main grid is three equal columns; the left panel has a 430 px minimum and
  no splitter, so it cannot be shrunk away.
* `Affichage > Rendu 3D` hides the 3D pane; the surface view then spans the two
  right columns. `Vue surface plein écran` does the same in one click.
* Mobs / Boss / Objets / Décor / Objectifs open a searchable palette; the picked
  kind arms click-to-place in the surface view, and `Aucun` disarms it.
* `Choisir le bloc de remplacement…` opens a searchable picker with the 16x16
  texture of every target.
* The object list shows X, Y and Z in editable cells (Enter or focus loss
  commits, comma or dot accepted). Focusing a cell selects its row and its
  marker.
* `Échap` disarms the placement tool.
* Undo/redo (`Ctrl+Z`, `Ctrl+Y`, `Ctrl+Shift+Z`) restores the objects of a zone
  from a snapshot taken before each edit. Stacks are per project uid and are
  mirrored to `clipboard.data` in the shared appdata folder, like the Python
  editor (`history.py`, same v3 format).
* `Texte du panneau…` edits the pages of the selected sign; the exporter turns
  them into dialog boxes exactly like Python.
* Signs, true blue coins and torch flames are now written to `main.lua`
  (`PANELS`, `BLUECOINS`, `TORCHES` tables plus the panel, blue-coin and torch
  behaviours), so the `not exported by this port yet` warnings are gone.
* `Ciel de la section (skybox)` (Section tab): the nine engine skies (plus none
  and default) are stored per section and exported per area (the Lua hook calls
  `set_override_skybox` with the loaded section's sky). A custom image
  (`Choisir une image…`, 16 MB max, shared by the whole level: the first image
  found is used) exports 64 `sky_XX.rgba16.png` tiles and a
  `GEO_BACKGROUND(<lvl>_sky_ptrlist, …)` line, and the Lua entry uses skybox 10.
* `Couleurs des blocs gris` (Section tab): four colour pickers set the colour
  multiplied into grey leaves, grass (`short_grass`, `tall_grass`),
  `grass_block` and water (`water_still`, `water_flow`) textures. Defaults are
  the historical tints (`#59AE30`, `#59AE30`, `#91BD59`, `#5096FF`). Tinting
  only multiplies R, G and B, so the alpha of water is kept in the preview and
  in the exported PNG (checked by `selftest`). Each zone stores its own
  `tints` object in the `.sm64proj` (written only when it differs from the
  defaults), so each section (and each level) can have its own colours.
  Preview, block thumbnails, top view, flat export and textured export all
  use the section's colours; in a multi-section level a tinted texture used
  with different section colours gets one `tex_XX.rgba16.png` per colour and
  each section's mesh reads its own slots (untinted textures stay shared).
  For `grass_block`, the side
  is a composite: `grass_block_side.png` (dirt) stays untouched and only
  `grass_block_side_overlay.png` is multiplied by the colour; preview, averages
  and exported PNGs share it.
* `Preset` button next to the colours: opens a popup with the built-in presets
  `default`, `Summer`, `Winter`, `early_autumn`, `late_autumn`, `pinkworld`,
  `magical` and `ashes`. Applying a preset changes only the four colours of
  the section. The popup can save the current four colours as a custom preset
  (a second popup shows the colour recap and asks for a name) in
  `%APPDATA%/JMD/SM64xMinecraft/tint_presets/*.json`, and delete custom
  presets; built-in presets can never be deleted or overwritten. `dirt_path` is
  a 15/16-high block (shape `path`, side UV skips the transparent top row of
  `dirt_path_side.png`) in preview, model, collision and editor floors; coplanar
  path faces merge into larger quads and shared inner sides between adjacent
  path cells are culled, keeping the 15/16 height, per-block UVs and collision. Water surfaces sit
  1/16 block lower: visual plane at 15/16, engine `COL_WATER_BOX` level and
  Lua water-override levels lowered by the same amount. Checked by `selftest`
  (893 checks); not tested in the window or in game.
* Slabs merge their coplanar faces and drop their inner faces: two adjacent
  slabs of the same half lose both touching side faces, a top slab over a
  bottom slab loses the two touching horizontal faces, and an opaque slab
  keeps one face where the neighbour is transparent. A 2x2 slab floor of the
  same half gives six quads in export and preview (ten before, with four inner
  side pairs; 24 raw slab faces); a mixed bottom/top row keeps its 12 faces. Slab side faces keep their half-texture UVs and never
  merge with a full cube side or the opposite half. The half-block height and
  the slab collision shape are kept (collision keeps the outer shell only).
  Checked by `selftest` (893 checks); not tested in the window or in game.
* `Dupliquer` (also `Ctrl+D`) copies the selected object to the nearest solid
  neighbour, like the Python editor.
* A filter box above the object list, and a `Téléport →` destination picker
  for the selected teleporter.
* Shortcuts are caught on the way down, before a text field sees them, so
  `Ctrl+Z` and `Ctrl+Y` work with the caret in a coordinate cell or in the
  filter box. A half-typed coordinate is dropped when an undo starts.
* `R` and `Supprimer` do nothing while a text field has the caret, so typing a
  coordinate cannot rotate or delete an object.
* A coordinate cell holds a link to its object, not its row number. After an
  undo, a redo or a delete it can no longer write a value into another object.
* The `Téléport →` picker is rebuilt with the object list, so an undo, a redo
  or a delete cannot leave a stale destination in it. After an undo, a redo or
  a delete nothing is selected (`Ctrl+D`, `Supprimer` and the rotate key wait
  for a new click).
* The object palette and the block picker share one dialog shell
  (`PickerWindow<T>`): same search, same buttons, one place to fix behaviour.
* The left tabs are `Projet` (project name, start zone, compile, scale, alpha,
  collision, face merge, culling, block textures, teleporter marker, default
  surface, Minecraft folder), `Zone` (active zone, zone type hub/level/bonus,
  level stars, section tree with `Modifier la section sélectionnée → Objets`,
  arrival section and active section pickers), `Section` (parent level picker,
  **Retourner la structure**, skybox, grey block colours, coin panel, world
  limit), `Blocs`, `Objets` and `Journal`.
* The build offset is gone (December 2026): there is no `Décalage du build`
  field and no Shift + drag of the whole build. Every zone sits at 0/0. The
  project file no longer writes an `offset` array, and an old project that has
  one is opened at 0/0, so its map appears at the origin instead of being
  shifted. The top view, the click-to-place conversion and the zone framing
  all use plain build coordinates now.
* The `Objets` tab has two floor arrows, `↑` and `↓`, next to `Placer au
  centre` (same feature as the Python editor). They move the selected object
  to the nearest exposed floor above or below its own column (`Terrain.
  NearestFloor`), skipping the current height. Spawns, teleporters, pipes,
  secret pads and the two spot kinds also need three air cells, like the
  Python `MIN_HEADROOM`. No other floor in that direction prints a message and
  moves nothing.
* A click in the surface view now places on the highest solid top inside the
  visible layer range (`Terrain.TopFloor`), which is the surface the map
  draws. Before, `Terrain.ClickFloor` preferred a roofed floor, so a click on
  a cave roof placed the object under the roof. `Placer au centre` uses the
  same rule.
* The layer fields follow the zone height: their maximum is the top layer, and
  a typed value is put back inside the range on focus loss (below 0 or below
  the low layer for the high field, above the top layer for both). Shift +
  click on an arrow of the high field steps ten layers (Shift + `+10` on the
  upper arrow, `-10` on the lower one); a plain click still steps one.
* `Affichage > Visibilité des icônes` lists Mobs, Boss, Objets, Décor and
  Objectif with a green tick or a red cross per kind, plus `Tout afficher` /
  `Tout masquer`. A hidden kind loses its marker on the surface map and on the
  3D preview; the object stays in the project and in the exported mod
  (`IconVisibility`). The hidden kinds are saved as `hidden_icons` in
  `[settings]` of `folders.ini`, so the choice survives a restart.
* `Affichage > Vraies icônes sur le modèle 3D` (on by default) draws the 8x8
  item icon on each 3D marker; off draws the coloured disc with its letter.
  The marker border is 1 px. Saved as `real_icons_3d` in `[settings]`.
* The 3D pane takes the keyboard when clicked: Up moves the view forward (the
  way the top of the screen points), Down back, Left and Right strafe by 32 px.
  Holding the right button and dragging turns the view (yaw and pitch), like a
  first-person camera; the left button keeps the same drag.
* The `Section` tab shows the coin panel of the Python editor: yellow + red + blue
  counts (`n (m IP)` for the switch coins), then the value of the free coins,
  the value of the enemy coins and the level total. A value is red below 100
  coins, yellow when the level reaches 100 with it, green from 100
  (`CoinReport`). Mob values, checked against the SM64CoopDX C source: goomba 1,
  bob-omb 1, boo 1 (a Boo carries a coin), fly guy 2, snufit 2, scuttlebug 3,
  spindrift 3, piranha 5 (blue coin), chuckya 5; thwomp, heave-ho, amp, bullet
  bill, spiny and monty mole give none. The koopa is 5 for its blue coin, while
  the C code only shows a 1-coin shell.

## 4c. Second actor batch (December 2026)

* Nine more enemies, placeable from the `Mobs` palette, with the coin values
  the user gave: whomp 10 (`MODEL_WHOMP`, `bhvSmallWhomp`), giant goomba 5
  (`MODEL_GOOMBA`, `bhvGoomba`, size byte 1 = 3.5× scale), snowman 3
  (`MODEL_CCM_SNOWMAN_BASE`, `bhvBigSnowmanWhole`), Mr. I 5 (`MODEL_MR_I`,
  `bhvMrI`), swoop 1 (`MODEL_SWOOP`, `bhvSwoop`), bully 1 (`MODEL_BULLY`,
  `bhvSmallBully`), pokey 5 (`bhvPokey`, head and body models loaded), money
  bag 5 (`MODEL_MONEYBAG`, `bhvMoneybag`) and skeeter 3 (`MODEL_SKEETER`,
  `bhvSkeeter`).
* Seven bosses in their own `Boss` palette and icon category, worth no coins:
  big bob-omb (`bhvKingBobomb`), Whomp King (`bhvWhompKingBoss`), big Boo
  (`bhvBalconyBigBoo`), big Mr. I (`bhvMrI`, size byte 1 = scale 2, same
  pinned `MODEL_MR_I` 0x67 as Mr. I; Whomp moves to a free alias slot), big bully
  (`bhvBigBully`), eyerok (`bhvEyerokBoss`, both hands loaded) and chill bully
  (`bhvBigChillBully`).
* New objects: fireball (`MODEL_RED_FLAME`, `bhvStaticObject`), crate
  (`MODEL_BREAKABLE_BOX`, `bhvBreakableBox`), tree (`MODEL_BOB_BUBBLY_TREE`,
  `bhvTree`), and the three cap blocks (`MODEL_EXCLAMATION_BOX`,
  `bhvExclamationBox`, content 0 wing / 1 metal / 2 vanish, high behaviour byte
  1 = already open).
* The stake is a Lua object, not a level-script entry: `STAKES` spawns a post
  (`E_MODEL_WOODEN_POST`) whose `bhvZoneStake` counts three ground pounds in
  `oAction`, sinks it and gives one coin.
* The rotating fire bar was removed: its flames moved through the level
  collision and could not be used as they were. An old project keeps the
  object in its file, but the export skips it with a warning.
* The generated `main.lua` parses cleanly with `luaparser` 4.2 (Lua 5.3
  syntax). Every field, function and constant the Lua behaviors use was checked
  against `autogen/lua_definitions` (`oBehParams`, `oAction`,
  `lateral_dist_between_objects`, …). The stake stops counting after the third
  pound, so a missing default from the engine cannot loop the behavior.
* A crate counts one free yellow coin in the coin panel (`CoinReport`), like
  the engine's breakable box, which spawns one coin.
* The warp pipe (`MODEL_BITS_WARP_PIPE`, `id_bhvZoneWarp`) is a second warp kind:
  it shares the teleporter destination picker and the Lua warp code, stands on
  the floor under its marker, and carries bit 0 of its low behaviour bytes in
  the level script. The Lua trigger reads that bit: a pipe uses a quarter of
  the teleporter radius and a 40 unit height, so it triggers at the mouth.
* The crazed crate was removed: a crate that bounces while Mario carries it
  needs carry physics the editor does not generate. The arrow sign was removed
  too: SM64 has arrow platforms and lifts, but no arrow signpost model.
* Death is real again: the Lua no longer cancels `HOOK_ON_DEATH`. The engine
  plays the death, removes one life and warps Mario to the zone spawn (node
  `0x0A`); that warp calls `init_mario()`, so a death pose (a Whomp squash) no
  longer stays on the respawn. The same-level warp keeps the loaded area and
  its objects. The old `respawn_zone` also raised `set_field on invalid key '1'`:
  `m.faceAngle` is a `Vec3s`, set with `.y`, not `[1]`.
* Known limits, not tested in game: the snowman uses the whole-snowman
  behaviour of Snowman's Land; the stake has not been run in the engine. With
  `bubbleDeath` on and another visible player, the engine still bubbles Mario
  instead of killing him.

## 4d. Physics, boss stars and zone settings (December 2026)

* Pipes and stakes: the engine behavior `bhvWarpPipe` loads the vanilla
  pipe collision itself (`warp_pipe_seg3_collision_03009AC8`): an octagonal
  hollow tube 205 tall, outer radius 154, inner radius 102, a floor at the
  bottom and an open top. The exporter adds no collision box for those
  pipes (`LevelObjects.SolidColliders` skips the objects that became
  `bhvWarpPipe`): the old five-face box (four walls and a top, 180 wide, 200
  tall) closed the mouth, so Mario could stand on the pipe but not drop in
  and warp. A pipe that keeps the Lua trigger (destination is a new level)
  gets the same vanilla tube in the level collision, in engine units from
  the level centre, so it is solid outside and open on top at every scale.
  The stake keeps its half-block box (0.4 block wide, 1 high). A hub entry
  marker stands 220 units behind a pipe instead of 140 (the pipe collision
  has a 154-unit outer radius, so 140 was inside the wall). The Lua pipe
  trigger uses a 90-unit radius (vanilla hitbox 50 plus Mario's radius)
  instead of a quarter of the teleporter radius; its window still starts 40
  units under the base and ends at the top of the pipe.
* Big Mr. I no longer shows the Whomp model: `MODEL_MR_I` and `MODEL_WHOMP`
  share the id `0x67` (and `MODEL_MR_I_IRIS` shares `0x66` with
  `MODEL_MONEYBAG`). Mr. I stays pinned on `0x67`, its iris loads on `0x66`
  (`mr_i_iris_geo`), and Whomp moves to a free alias slot with its
  `OBJECT(...)` rewritten; when Moneybag keeps `0x66`, the iris moves to a
  free slot and `main.lua` adds a `HOOK_OBJECT_SET_MODEL` redirect for
  `bhvMrIBody`. Its size byte is now 1, the vanilla big Mr. I scale, not 5.
* Mr. I and Big Mr. I throw `MODEL_PURPLE_MARBLE` particles, so their zones
  now load it too (`MODEL_PURPLE_MARBLE`, `purple_marble_geo`, id `0xAA`).
  Without that load the particles drew as the error box.
* Boss stars appear at the boss spawn: the vanilla boss code spawns the course
  star itself, but at a fixed level position. The Lua writes the editor marker
  into `gLevelValues.starPositions.<Boss>StarPos` for the loaded zone (King
  Bob-omb, Whomp King, Big Boo, Mr. I, Big Bully, Eyerok, Chill Bully).
* Boss stars are real course stars: the seven boss kinds are star sources
  (`LevelObjects.StarSources`), with a slot, an order in `Étoiles de la zone…`
  and a default name (`BIG BOB-OMB`, `KING WHOMP`, `BIG BOO`, `BIG MR. I`,
  `BIG BULLY`, `EYEROK`, `CHILL BULLY`). The level script writes the slot in
  the high byte of the boss behaviour parameters (`(act << 24) | own bytes`):
  the vanilla boss spawns its star with its own `oBehParams`, and
  `bhv_collect_star_init` reads the slot from `oBehParams >> 24`. With the
  high byte at 0 the star took slot 0 (course star 1). Big Mr. I keeps its
  size byte `1 << 16`. Big Bully uses `BigBullyTrioStarPos`, the field its
  `bhvBigBully` death code fills (not `BigBullyStarPos`). A zone with only a
  boss now loads `MODEL_STAR` too. Not tested in game.
* Water boxes stay per connected basin, including columns above a dry room or
  a lower pool (the engine box is 2D, `find_water_level()` reads x and z
  only): with the box covering them, a player in the dry room below the lake
  was pulled up to the surface (`set_water_plunge_action` sets
  `m->pos[1] = m->waterLevel - 100`). The exporter now writes vertical water
  profiles per zone in `main.lua` (`WaterOverrides`: merged block rectangles
  with their water segments bottom to top) and a `HOOK_ON_FIND_WATER_LEVEL`
  callback: when the queried x and z are the local player's column, it
  returns the highest segment whose bottom is at or below `m.pos.y`, or
  `gLevelValues.floorLowerLimit` in a dry room; other callers (objects, camera)
  keep the box level. A segment takes its body's basin level when the body
  has one open surface (covered basin) and its own run top when the body has
  several open surfaces (the lake falling into a lower basin through a
  cascade). In the shipped project: manor has 38 override columns (24 with
  lower water at level 6 and the lake at level 13, 14 lake-above-room with no
  water below), shaft has 151 (lake level 20, cave below none); beach and
  spawn have none. Boxes are back to 5 / 8 / 7 / 1 and the touchable water
  surface is unchanged. Checked on the schematics, the exported Lua and
  `selftest`; not tested in game.
* Waterlogged blocks (`waterlogged=true` on slabs, stairs, ...) stay solid
  (shape, collision, texture) and count as full water cells over the whole
  block: any shape (bottom or top slab, normal or upside-down stair,
  `stairslope`) and any block, including an unknown block such as
  `horn_coral_wall_fan` or one mapped to `ignore` (the ignored block becomes a
  plain water cell with no solid geometry). Every waterlogged cell joins the
  water surface merge, `COL_WATER_BOX` and the vertical profiles.
  `sample_test/debugwater.schem` now exports a single `COL_WATER_BOX`.
  Checked by `selftest` and the exported `debugwater` collision; not tested in
  game.
* The Lua water override hook accepts queries up to 64 units away (was 1) so
  the shell quarter step (`find_water_level` up to ~16 units ahead) keeps the
  right column while Mario rides a shell; the ledge-below-water teleport with a
  shell is fixed. Death/Exit level returns to the hub at full health: the Lua
  `HOOK_ON_WARP` sets `health = 0x880`, `healCounter = 0`, `hurtCounter = 0`
  when `levelNum == ENTRY`. Checked by `selftest` (Lua text); not tested in
  game.
* **Retourner la structure** (Section tab): `↺ Tourner 90°`, `↻ Tourner 90°`,
  `Miroir largeur (X)` (left/right) and `Miroir longueur (Z)` (front/back).
  The whole zone moves together: voxel grid, oriented block states (`facing`,
  `axis`, `rotation`, stair `shape`, door `hinge`, fence sides), structure
  markers and every placed object (position and `Facing`). The transformed
  grid is written back as Sponge v3 `.schem` bytes inside the project
  (`StructureWriter`), so the block mapping and the zone name stay and the
  project saves, reloads and exports normally. Undo/redo (`Ctrl+Z`, `Ctrl+Y`)
  restores the old structure bytes and objects; history snapshots with a
  structure survive a reload. The four buttons are disabled while the active
  zone has no structure. Checked by `selftest` (893 checks), including a copy
  of the shipped `voxelized` spawn zone rotated, reloaded (every cell short
  name and every object position/facing checked) and exported; not tested in
  the window or in game. Minecraft block-entity data (chest contents, sign
  text) was never imported and is not written in the new `.schem`.
* Block textures follow the pack models: every wood family (`oak`, `spruce`,
  `birch`, `jungle`, `acacia`, `dark_oak`, `mangrove`, `cherry`, `pale_oak`,
  `poplar`, `crimson`, `warped`, `bamboo`) has explicit entries. A log/stem
  uses its `_top` PNG on top and bottom and its bark PNG on the sides; a
  wood/hyphae uses the bark PNG on all six faces; stripped variants use the
  stripped PNGs; planks and leaves use their own PNG. Other full cubes with
  distinct faces (sandstone family, podzol, mycelium, dirt path, farmland,
  nylium, bookshelf, hay, cactus, quartz, tuff, blackstone, lodestone,
  mangrove roots, reinforced deepslate, jukebox, pumpkins, smoker, beehive,
  bee nest, dispenser, dropper, sculk catalyst, creaking heart, chiseled
  bookshelf, trial spawner, vault, crafter, respawn anchor, frosted ice,
  suspicious sand/gravel) and the fixed `deepslate` top and `quartz_block`
  bottom (pack model uses `quartz_block_top` on both ends) are explicit too.
  The 20 copper blocks (oxidation stages, cut, chiseled, grate, bulb) are
  explicit; `waxed_*` variants reuse the unwaxed target instead of falling
  on `raw_copper_block`. Only greyscale leaves (`oak`, `spruce`, `birch`,
  `jungle`, `acacia`, `dark_oak`, `mangrove`) get the leaves tint; cherry,
  azalea, pale oak and poplar leaves keep their colour. Preview and export
  share `BlockTextures.TintedTextures()` (the old blanket `_leaves` tint in
  `ModExporter` is gone). Old automatic mappings (`spruce_wood -> oak_log`,
  `smooth_sandstone -> sandstone`, `dirt_path -> dirt`, ...) are corrected
  when a project loads; a hand-picked target that differs from the old
  fallback is kept. Checked by `selftest` (893 checks), including a
  cherry-leaves export; not tested in the window or in game.
* Imported schematic markers follow the sm64entityviewer datapack:
  `yellow_coin`, `red_coin`, `blue_coin` (true blue coin),
  `switchable_blue_coin` (hidden blue coin, interru-piece), `blue_coin_switch`
  (blue coin switch), `world_spawn` (Mario spawn), `star`, `secret`,
  `star_redcoin` and `star_secret` (red-coin and secret star spawn spots),
  `star_boxe` (star box), `coins_boxe`, `shell_boxe` and `hpup_boxe` (coin,
  shell and 1-up boxes), `metalcap_boxe`, `vanishcap_boxe` and `wingcap_boxe`
  (cap power-up boxes), the `place/object` kinds under their own tag (`warppipe`,
  `teleporter`, `secrettp`, `heart`, `oneup`: the datapack has their placement
  functions, particle files under `zsys/particles/object/` and loop lines),
  and every enemy, boss and decor kind under its own tag
  (`goomba`, `koopa`, `bobomb`, `boo`, `chuckya`, `thwomp`, `bigbobomb`, ...,
  `blizzard`, `chillbully`, `bigchillbully`, `snowman`).
  The structure writer keeps the same markers (with the `sm64` tag) when a
  zone is rotated or mirrored. At import, an enemy, boss or snowman marker drops to
  the highest walkable floor at or below its Y (water, lava, torches and ignored
  blocks such as barriers or fences are not ground; no floor below keeps the
  marker height); other markers keep their height. Checked by `selftest`
  (893 checks); not tested in Minecraft.
* Remembered folders work for every picker: the structure import dialog and
  the texture picker now start in their saved folder (like the project and
  export pickers); the structure folder is saved before the file is parsed, so
  an import that fails keeps the picked path, and the export folder is saved
  before the export runs. Opening a project remembers its assets folder, and
  the texture folder is stored as the user picked it and resolved at startup
  (resource-pack root, `minecraft` folder or assets folder). Checked by
  `selftest` (893 checks); not tested in the window.
* The project is renamed **MCintoSM64**: folder `App/MCintoSM64`, solution and
  projects `MCintoSM64.*`, namespaces `MCintoSM64.*`, app exe `MCintoSM64.exe`,
  CLI `mcintosm64-cli.exe`, generated Lua header, window title, scripts and docs.
  The exported-mod level list is `.mcintosm64_levels`; an older export's
  `.poca_levels` list is still read. The shared
  `%APPDATA%/JMD/SM64xMinecraft/folders.ini` path and the `.sm64proj` format
  are unchanged.
* `Étoiles du niveau…` (Zone tab) sets the order of the star sources and the
  name of each of the six slots. Selecting a star box, a star, a boss, the
  red-coin star spot or the secret star spot in the object list shows
  `Nom de l'étoile`: edit the name of that star's slot there (24 characters
  max, empty keeps the default name). The custom name also shows on the object
  row in the list (`starbox — MY STAR`), with the full label in the tooltip.
  Stored as `star_order` (`o<index>`, `-1` red coin, `-2` secrets) and
  `star_names` in the zone; the export writes the names to
  `smlua_text_utils_course_acts_replace`. The window's left list now shows the
  typed name followed by the source type in parentheses (for example
  `1. Bomb Island (Big Bob-omb)`) and updates as you type, so two stars of the
  same type stay distinguishable; a custom name moves with its star when the
  star is reordered with `Monter` / `Descendre`. The automatic five-secret star
  is labelled `Étoile des 5 secrets`. Undo/redo stores the star names and
  order with the zone state. Checked by `selftest` (903 checks) for the export
  side; the window was not opened.
* Only the controls of the selected object are shown: `Texte du panneau…` for
  a sign, `Téléport →` for a teleporter or a pipe, `Canal` for a secret pad,
  `Nom de l'étoile` for a star source.
* The object list shows the destination zone name for a warp or pipe
  (`warppipe → hub`) instead of its zone number; an out-of-range target keeps
  the `zone N` fallback. Not tested in the window.
* Leaving the mod is temporary: when the current level is not one of the mod's
  levels, the Lua warps back to the start zone after two seconds.
* A teleporter enters its zone with one warp, act 1, at the node every level
  script writes (`0x0A`). There is no act-0 attempt and no star-select screen:
  that path was a guess and could leave Mario in a level that never starts.
  When `warp_to_level` refuses, the trigger waits 30 frames and tries again, and
  Mario stays where he stands. Not tested in game.
* Star-select screen, checked in the engine source (December 2026). It is not a
  function or a screen you can open: it is area 2 of the menu level
  (`levels/menu/script.c:60`, object `bhvActSelector` plus
  `geo_menu_act_selector_strings`). Only the hardcoded main loop runs it
  (`levels/scripts.c:152`), after `lvl_set_current_level` returns 1
  (`src/game/level_update.c:1964`). A mod warp goes through
  `DynOS_Warp_ToLevel`, which returns the target level script directly
  (`data/dynos_warps.cpp:199`, `src/engine/level_script.c:1138`), so that loop
  never runs and the hook `HOOK_USE_ACT_SELECT` never fires. **The screen is
  not callable from Lua.** Act 0 does not open it either:
  `gCurrActNum = MAX(0, act * (course <= COURSE_STAGES_MAX))`
  (`data/dynos_warps.cpp:186`) only sets act 0. Entering with act 1 is the final
  solution. `lvl_set_current_level` is exposed to Lua but must not be called:
  it changes `gCurrLevelNum` and `gCurrCourseNum` without loading the level.
  The screen itself cannot block the player (11 frames, then A/START/B, and
  `star_select_finish_selection` always sets an act), but it reads the current
  course for its name and stars, and a zone without a course would show an
  empty selector (`bhv_act_selector_init` returns when `gCurrCourseNum == 0`).
  The two official mods use the hook only to turn the screen off
  (`examplemods/SM64 Green Comet/main.lua:61`, `mods/hide-and-seek.lua:538`).
* New secret teleporter (`secrettp`, `Téléporteur secret (canal)`): standing
  still on the pad for half a second drifts Mario to the other pad of the same
  channel (3 frames, movement cancelled). The channel is lowercased on blur
  (`ProjectNames.NormalizeChannel`). A export warning is written and both pads
  are   left out when a channel does not name exactly two pads of the zone. A zone
  with exactly two `secrettp` pads pairs them automatically at export under a
  unique channel (`auto`, `auto2`...) when they do not already share a
  non-empty channel. The pad spawns `E_MODEL_NONE` now: the blue coin that
  used to mark it is gone.
* Particles are a per-object option now, in the `Paramètres` tab that opens
  with the teleporter controls: `Particules` adds a `bhvSparkleSpawn` 50
  units over that teleporter, classic or secret (`particles` in the object
  JSON). Each secret pad keeps its own switch. A pipe has no such tab. The
  old `Auto placement` menu and its two project options are gone; a project
  that still has `secret_particles: true` gets the switch on every secret
  pad when it loads. The pad trigger and the sparkles stay local objects.
* A secret trigger (`secret`, the five that open the star) adds a yellow coin
  at the same place in the editor (`Project.AddObject`, duplicate included,
  `auto_coin` in the object JSON). That coin is a normal level-script
  `bhvYellowCoin`, shared by every client. It follows the secret when the
  secret moves and it is deleted with the secret. Nothing is added to the
  secret teleporters.
* Object pickers are disjoint: `Objets` no longer repeats the `Objectifs`
  kinds, so a coin, a star or a receptacle is in exactly one list (palette
  windows and the icon menu use the same lists). The `Décor` picker holds
  the two flames, the tree, the crate,   the fireball and the stake; the icon
  menu puts them in the same category. A structure rotation or mirror keeps
  those kinds with their zone objects.

* The coin panel counts one per red coin and five per blue or switch coin:
  `50 + 8 + 0 (15 IP)` gives 133. The engine still pays two coins for a red
  coin, so the in-game HUD can count more than the panel estimate.
* The pipe collision is the vanilla tube (307 wide, 205 tall, 36 vertices,
  50 triangles) in exact engine units, with an open mouth. The selftest emits
  the collision at scales 60, 150, 333 and 1500 and checks the bounds, the
  open top (no top triangle covers the mouth), the vertex and triangle count
  and that an engine pipe adds no box.
* Layer fields: a click on − / + moves the cut by one layer, Shift + click by
  ten; the window tracks the Shift key itself because `Click` carries no
  modifier. Verified in the running app with UIAutomation (0→1→0, Shift 0→10,
  cut 25→23→toutes, Shift toutes→14).
* The layer fields are `− value +` rows; Shift + click on a button moves the
  cut by ten layers and the typed bounds are clamped on Enter or blur.
* Textured cutout faces (leaves, glass, copper grates, plants) are
  depth-writing cutouts in **LAYER_ALPHA** (`G_RM_AA_ZB_TEX_EDGE`). The engine
  draws that layer before LAYER_TRANSPARENT, so a tree or other blended model
  drawn later depth-tests against the cutout instead of showing through it.
  Semi-transparent textures (`*_stained_glass`, `tinted_glass`, `ice`,
  `frosted_ice`, `slime_block`), water and untextured alpha faces use
  LAYER_TRANSPARENT with the XLU blend mode. Not tested in game.
* The layer restores are separate: `_revert_alpha` (LAYER_ALPHA) restores
  `G_RM_AA_ZB_TEX_EDGE` and the cutout test, `_revert_transparent`
  (LAYER_TRANSPARENT) restores `G_RM_AA_ZB_XLU_SURF`. The single
  `_revert_alpha` put XLU inside LAYER_ALPHA, so a base-game alpha object
  drawn after the level lost its depth write and a later alpha face could
  show through it. Not tested in game.
* The cutout/blend decision is in one function, `LevelCExporter.Pass`; the
  model, the materials and the geo read it, so a face cannot land in different
  display lists in the C sources and in `geo.inc.c`. The selftest checks both
  restores, both mesh endings and the chunk flags.
* The block scale goes down to **60** (was 150); a new project still starts
  at 150 (`Project.ScaleDefault`) and an old file without a scale keeps 150.
  The loader clamps to 60..1500, so existing projects keep their value. Not
  tested in game.
* A slope block shows one texture (its top texture) on every face (ramp,
  back, both side triangles, bottom), stretched over the whole face, in the
  preview and in the export. A 45 degree ramp keeps V on the height and U on
  the width (the old test could take a ramp for a horizontal face and rotate
  its texture); world-space projection no longer shears it. The selftest
  checks the east ramp axes, that every wedge face spans exactly one texture
  (0..16 in the preview), and that a grass slope uses one texture only. Not
  tested in game.
* New block shape **`stairslope`** (Zone tab, « Forme » list): the block has
  the stair model and textures (two boxes, top/side/bottom textures like
  `stairs`, `half=top` and `facing` kept) but the hitbox of a `slope` (the
  same wedge as `slope`, in the collision list only). Every stair block now
  defaults to `stairslope` (catalogue entries and auto `*_stairs` mappings);
  `stairs` stays selectable. Old projects whose saved default `*_stairs`
  mapping still says `stairs` move to `stairslope` when they load (a hand-picked
  other target is kept). The stair faces never
  enter the collision list; the wedge is emitted as hidden faces (`Layer =
  "hidden"`, texture `none`) and filtered out of the model, preview and
  textures. Waterlogged `stairslope` counts as a full water cell like every
  waterlogged block. Preview layer clipping now cuts
  the visual-only faces like normal faces. Checked by `selftest`: visual
  faces match `stairs` and hitbox faces match `slope` for the 4 facings and
  both halves, the mesh stats ignore hidden faces, a mapping reloads, plus a
  full export of one grass-mapped block (3 stair textures, 10 collision
  triangles: 8 wedge + 2 death plane). Not tested in the window or in game.
* `Log dev (console du mod)` in the Project tab writes `dev_log` in the
  project; the exported Lua then sets `DEV_LOG = true` and prints level init,
  warps, deaths, pause exits, teleporter hits, secret pad warps, spawned extra
  counts, the outside-mod guard and a position line every 120 frames.
* Death and `Exit level` no longer leave a black screen. `HOOK_BEFORE_WARP`
  only reads a table (`docs/lua/guides/hooks.md`); the old `return level, 1,
  0x0A, arg` was three plain values, so the override was ignored and both
  warps kept destination level 0 (`LEVEL_NONE`). The hook now returns
  `{ destLevel = last_custom_level, destArea = 1, destWarpNode = 0x0A }`.
  `Exit to Castle` keeps the vanilla destination instead (level
  `LEVEL_CASTLE`, node `0x1F`, the `hardcoded.c` values); the outside-mod
  guard still brings the player back to the start zone. Not tested in game.

* Alpha passes: stained glass, tinted glass, ice, frosted ice and slime block
  blend in `mesh_layer_3` (`LAYER_TRANSPARENT`, XLU, texel alpha) instead of
  passing a hard cutout test; glass, copper grates (and oxidation variants),
  leaves and plants stay cutouts in `mesh_layer_2` (`LAYER_ALPHA`, TEX_EDGE).
  `AlphaBlocks` covers `*_stained_glass`, `tinted_glass`, `slime_block`,
  `copper_grate` and its variants, and the catalogue lists `tinted_glass`, the
  16 stained glasses and `slime_block` explicitly. Checked by `selftest` (893
  checks), including an export of copper grate + ice + white stained glass
  (layers 2 and 3, exported PNG alpha channels); not tested in the window or
  in game.
* Water plants: `seagrass`, `tall_seagrass`, `kelp` and `kelp_plant` count as
  water cells for the volume, the `COL_WATER_BOX`, the level and the visible
  water surface (level lowered by 1/16), while their crossed 2D quads stay in
  the solid cells and the alpha layer without collision. Checked by `selftest`
  (893 checks), including a basin export (water box, layers 2 and 3); not
  tested in game.
* Model slots: models spawned or set by engine code with a vanilla id (Mr. I,
  Mr. I iris, Pokey head/body, Eyerok hands, Koopa shell, black Bob-omb, Mr. I
  purple marble) keep their vanilla slot; the other model on a shared id is
  aliased into a free slot and placed `OBJECT(...)` entries are rewritten.
  Mr. I now loads `mr_i_geo` (0x67) and `mr_i_iris_geo` (0x66), so it no longer
  shows the Whomp model; when the moneybag keeps 0x66 the iris uses a free slot
  and `main.lua` adds a `HOOK_OBJECT_SET_MODEL` redirect for `bhvMrIBody`.
  Extra models spawned by supported behaviours are loaded too: piranha purple
  marble, snufit bowling ball (`bowling_ball_geo`, pinned `0xB4`), Mr. Blizzard
  white particle snowball (`white_particle_geo`, `0xA0`), small bully
  and moneybag yellow coins (smoke, explosion, pebble, 1-up and idle water
  wave are permanent engine models). Checked by `selftest` (893 checks),
  including exports with and without the moneybag; not tested in game.
* Ferns (`fern`, `large_fern` both halves) use the grass tint group like
  `short_grass` and `tall_grass`. `copper_grate` (and exposed/weathered/oxidized)
  defaults to `SURFACE_HANGABLE`; `soul_sand` and `soul_soil` default to
  `SURFACE_SLOW` (already automatic), and the automatic surface follows the
  target block when the source has none. Checked by `selftest` (893 checks),
  including an export with `COL_TRI_INIT(SURFACE_SLOW)` and
  `COL_TRI_INIT(SURFACE_HANGABLE)`; not tested in the window or in game.
* Copper bulbs pick their state texture: `_powered` when `powered=true`, `_lit`
  when `lit=true`, `_lit_powered` when both, else the base texture; the four
  oxidation stages and the `waxed_*` variants (unwaxed target) share this rule;
  only a copper bulb source gets the state suffix, so another block mapped to
  `copper_bulb` keeps the base texture. `sample_test/alltest.schem` now holds 32
  copper bulbs covering the four oxidation stages, waxed and unwaxed, and the
  four `lit`/`powered` states; real import and `BuildCells` are checked by
  `selftest` (893 checks), including an export with the state PNGs; not tested
  in game.
* Mr. Blizzard (`blizzard`) is a new mob: `MODEL_MR_BLIZZARD` (`mr_blizzard_geo`,
  0x56, aliased if the slot is taken), `bhvMrBlizzard`, 3 coins; its snowball
  child `MODEL_WHITE_PARTICLE` (`white_particle_geo`, 0xA0) is loaded with it,
  and `MODEL_YELLOW_COIN` for its three dropped coins.
  Marker tag `blizzard` imports and round-trips. The snowman is now in the
  Décor palette and icon category (`DecorKinds`), still 3 coins and floor
  height, and its marker still drops to the floor on import; the datapack
  placement file moved to `place/object/snowman.mcfunction`.
* The chill bully kinds are normalized like the bully pair: `chillbully` is
  the small non-boss one (`MODEL_CHILL_BULLY`, `chilly_chief_geo`,
  `bhvSmallChillBully`, 1 coin, and `MODEL_YELLOW_COIN` loaded for its
  dropped coin) and `bigchillbully` is the boss (`MODEL_BIG_CHILL_BULLY`,
  `bhvBigChillBully`). Both carry `BULLY_STYPE_CHILL`,
  so the vanilla `ChillBullyDeathPosY` (1030 units, Snowman's Land height)
  killed them at spawn in a lower zone: on the first frame the engine runs
  object behaviours before `HOOK_UPDATE`. The generated Lua now sets
  `gBehaviorValues.ChillBullyDeathPosY = ZONES[zi].death_y + 100` in
  `HOOK_ON_LEVEL_INIT` (before the first object update), with the same value
  in `HOOK_UPDATE` as fallback, and `death_y` shares the floor of the
  exported collision death plane. A boss pushed off the level still dies
  above the death plane and drops its star. In the datapack the small chill
  bully is `place/mob/chillbully.mcfunction`, the boss is
  `place/boss/bigchillbully.mcfunction`, the other boss placement files moved
  to `place/boss/`, and the particle files and loop lines follow the new
  tags. Checked by `selftest` (893 checks), including the hook placement;
  not tested in game.
* The `Blocs` tab has a search box and two buttons: `Nom` sorts the list A→Z,
  `Forme` cycles the shape filter (plein bloc, escaliers, dalles, pentes, 2D,
  torches); `BlockCatalog.ShapeGroup` classifies a row from its explicit
  mapping shape or its source suffix / target default shape. When the filter
  hides the selected block, the detail panel clears and the shape, surface
  and replacement controls are disabled. Checked by `selftest` (893 checks);
  not tested in the window.
* The application icon comes from `src/MCintoSM64.Core/icon.png`: its multi-size
  `src/MCintoSM64.Core/icon.ico` is embedded in the exe and every window loads it
  (PNG on Linux/macOS); packaging scripts use the same source. The built exe
  icon was extracted and compared; the window was not opened.
* Stairs mapped to `stairslope` use `SURFACE_NOT_SLIPPERY` (`0x15`) by default,
  even when the source/target block has another default surface or the project
  surface is slippery; a surface picked by hand in the Surface column stays in
  charge. Checked by `selftest`: auto and explicit surfaces of an `oak_stairs`
  mapping, and the exported collision (`SURFACE_NOT_SLIPPERY` by default,
  explicit surface kept); not tested in game.
* New `Paramètre` menu (bar and right-click on the left tab panel, `Ctrl+,`)
  opens a tabbed settings window (`SettingsWindow`). Its first tab « Général »
  has the « Poser les pièces au sol » box with `Pièce bleue`, `Pièce rouge` and
  `Pièces` checkboxes (off by default). Each change is saved at once in the
  shared `folders.ini` (`[settings]`: `ground_blue_coins`, `ground_red_coins`,
  `ground_yellow_coins`), so it applies to every project. At export time,
  `CoinGrounder` moves each checked coin to the nearest walkable floor below
  it; a coin in the air above water goes to the water surface (cell top minus
  1/16), a coin inside a water cell is not moved. Floors are read from the
  compiled cells, so the mapping and shape match the exported collision
  (bottom slab 1/2, top slab/cube/stairs/slope 1, dirt path 15/16; ignored
  blocks, water and water plants are not floors). Yellow coins include the
  coins generated by a coin line/circle; a line/circle placed inside water
  keeps its generated coins at their height, and the automatic red-coin star
  uses the grounded red coins. The project keeps the original object positions.
  The editor and the CLI exports (`export`, `import`, `inspect --export`) read
  the three switches from `folders.ini`.
  Checked by `selftest`: reload of the three keys, floor/bottom slab/water/
  waterlogged slab/in-water placement, a coin line and a coin circle above
  and inside water, level-script coin, Lua blue coin, auto red-coin star and a
  full export with the switches on; the window and menu were not viewed.
* New zone kind `Bonus` (`bonus` in the project file, `Bonus` in the Zone tab):
  a secret course like the switch palaces. It replaces the six vanilla secret
  levels in order (`pss`/`LEVEL_PSS`/19, `cotmc`/`LEVEL_COTMC`/20,
  `totwc`/`LEVEL_TOTWC`/21, `vcutm`/`LEVEL_VCUTM`/22, `wmotr`/`LEVEL_WMOTR`/23,
  `sa`/`LEVEL_SA`/24); beyond six, bonus zones fall back to new levels on
  course 0 with a warning. The level script writes `SET_REG(19..24)`, the hub
  gets entry node `0x93..0x98`, and these stars count as castle secret stars
  in the pause-menu total (engine `save_file.c`: course star slots 19..24 are
  summed with the secret flags). Course and act names go through
  `smlua_text_utils_course_acts_replace`, and bonus courses stay out of the
  coin-score sync (`LEVEL_COURSE` only 1..15) because they have no coin
  high-score slot. Courses 20..22 normally start Mario with Metal/Wing/Vanish
  Cap from the course number (`set_mario_initial_cap_powerup`); the generated
  Lua removes that starting cap once per level load (`HOOK_MARIO_UPDATE`), so a
  bonus zone starts as normal Mario while a cap picked up inside still works.
  Checked by `selftest`: project round-trip with a bonus zone, missing-hub fix
  keeps it, full export under `levels/pss` with `SET_REG(19)`, hub node `0x93`,
  Lua kind/course/name, the `LEVEL_COURSE` restriction, the cap-removal code
  and a 7th bonus zone exported as a new level on course 0 with its warning;
  not tested in game.

### Multi-section levels (areas)

A zone is now a parent level (hub, level or bonus, with its course and six
stars) holding sections (`ZoneArea`). Sections are the SM64 areas of that
level, in list order (engine areas 1..15); one section can be marked as the
entry area. Projects are written in version 8 (`areas[]` per zone, `entry_area`,
`active_area`, `target_area` on teleporters); version 7 and older projects load
with one section.

* Each section has its own structure, mapping, objects, skybox, world limit and
  tints. Each section's four colours tint its own exported texture PNGs: a
  tinted texture used with different colours gets one PNG per colour and each
  section's mesh reads its own slots; untinted textures stay shared. Red coins,
  the red-coin star and the five secrets are checked and exported per section,
  so a level can hold one complete red-coin star and one five-secret star per
  area. All star sources still share the six course star slots of the parent;
  keys of sections other than the first are prefixed `a<section>:`.
* Teleporters (`Téléport →` combo) target a grouped `Zone › Section`
  destination. A warp to the same section is ignored.
* Export writes one `model.inc.c` per level, `areas/<n>/{geo,collision,macro}.inc.c`
  per section, a `script.c` with one `AREA(n, ...)` block per section, a
  `WARP_NODE` with the destination area for vanilla targets, and area bits in
  the Lua warp parameters for new levels. The Lua tables and hooks are indexed
  by `(level, area)` (`zi`, `ai`), and `/slug-warp <zone> [section]` accepts a
  section name. Hub entry nodes remember the hub section that holds the marker.
* Interface: the `Zone` tab holds the active zone, zone type (Hub/Niveau/Bonus),
  level stars, the section tree (add, rename, remove, move up/down, preflight
  check, and `Modifier la section sélectionnée → Objets` which opens the Objets
  tab on that zone and section), the arrival section picker and the active
  section picker. The `Section` tab holds the `Parent` picker (moves the active
  section, with its objects, to another level; teleporters that pointed at it
  follow it, an old level that had only this section keeps an empty one, and
  the stale undo/redo entries of the old level are dropped),
  structure rotation, per-section skybox, grey block colours, coin panel and
  world limit. The import dialog offers: replace the current section, new
  section in the current level, new parent level, or cancel. Undo/redo records
  and selects the section of the entry.
* Checked by `selftest` (1049 checks): per-section tinted texture PNGs and
  flat colours (shared colour reused, untinted texture single, each section
  reads its own model slots, grass_block side composite per section, halved
  texture with one 8x8 PNG per colour), v7→v8 migration, section round-trip,
  target and star-order remapping, moving a section to another parent level
  (and dropping stale undo/redo entries of the old level), per-section red
  coins/secrets and preflight, parent star slots/names, a two-section export
  with two areas, per-section engine skies in the C geo and Lua table, hub
  return to the second hub area, Lua tables/hooks by `(zi, ai)` and a
  new-level area warp encoding.
  The window, the import dialog and in-game behaviour were not tested.

## 5. Deliberate differences

* Undo snapshots of a structure transform add an optional `structure` object
  (base64 `.schem`, name, ext, size) to the history entry in `clipboard.data`.
  The Python editor reads and ignores that field; when it saves the file the
  entry loses the structure snapshot and only restores objects, so a transform
  undo is complete only in the C# editor.
* The preview atlas packs textures into one RGBA texture (Python uploaded a
  `GL_TEXTURE_2D_ARRAY`); the visible result is the same.
* The GPU preview draws directly in an Avalonia GL control instead of an
  offscreen context + `ReadPixels`; there is no frame readback, so no copy and
  no 20 s timeout thread.
* `folders.ini` gains a `render_backend` key (`auto`/`gpu`/`vulkan`/`software`)
  and a `fps_limit` key (60/30/0) next to the shared `[folders]` and
  `auto_render` values. The Python app ignores both. A `real_icons_3d` key
  (true/false) keeps the 3D icon choice; missing means on. A `hidden_icons` key
  (comma-separated kinds) keeps the icon visibility of the `Affichage` menu;
  the Python app does not write it, so saving `folders.ini` from the Python
  editor shows every icon again. `ground_blue_coins`, `ground_red_coins` and
  `ground_yellow_coins` (true/false, off by default) keep the export
  coin-grounding choices of the Paramètre window in the same file.
* PNG decode/encode uses SkiaSharp (`Imaging/Bitmap.cs`) instead of Pillow:
  same 16x16 RGBA output, same first-frame rule for animated strips, same
  4x4 average for the fallback colours. SkiaSharp is MIT and already part of
  the Avalonia stack, so no extra native library ships. Images are decoded to
  unpremultiplied RGBA (`SKCodec`) so semi-transparent texels keep the exact
  Pillow values; the only remaining difference is the RGB under alpha 0,
  which Skia zeroes and no renderer can see.
