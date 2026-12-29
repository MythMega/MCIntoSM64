# MCintoSM64

C# / Avalonia port of **POCPython-GPU**: an editor that turns a Minecraft
structure (`.schem`, `.schematic`, `.litematic`, `.nbt`) into a **SM64CoopDX**
mod, one real level per zone, with collision, objects, textures and a `main.lua`.

The port keeps the Python file formats and folders, so an existing project
opens unchanged:

| Data | Location / format |
| --- | --- |
| Project | `.sm64proj`, JSON **version 7**, structure embedded in base64 |
| Remembered folders + settings | `%APPDATA%/JMD/SM64xMinecraft/folders.ini` (same file as the Python app) |
| Textures | the user's Minecraft assets folder (`textures/block`) |
| Export | `<out>/<slug>/main.lua`, `levels/<slug>_z<i>/…`, `commands.txt` |

## Build

| Target | Command | Output |
| --- | --- | --- |
| Windows | `build_windows.bat` | `publish/win64/MCintoSM64.exe` + zip |
| Quick test | `fast_build.bat` | `dist/MCintoSM64.exe` (no tests, no zip, needs .NET 9) |
| Linux | `./build_linux_appimage.sh` | `publish/MCintoSM64-x86_64.AppImage` + tar.gz |
| macOS | `./build_macos.sh` | `publish/MCintoSM64-<arch>.app` + zip |

Every release script runs the build, then the parity selftest, then the publish.
`fast_build.bat` only builds the editor exe into `dist/` for a quick test.
The Windows zip is self-contained: the game machine needs no .NET runtime.

## Run from source

```bash
dotnet run --project src/MCintoSM64.App            # editor
dotnet run --project src/MCintoSM64.App -- build.sm64proj
dotnet run --project src/MCintoSM64.Cli -- selftest  # headless checks
dotnet run --project src/MCintoSM64.Cli -- export my.sm64proj out/
dotnet run --project src/MCintoSM64.Cli -- bench        # mesh + frame timings
dotnet run --project src/MCintoSM64.Cli -- vulkan f.png # one Vulkan frame + capture
dotnet run --project src/MCintoSM64.Cli -- icons       # 8x8 item icons -> assets/sm64icons
dotnet run --project src/MCintoSM64.Cli -- inspect <assetsDir> build.schem --export  # block mapping
```

## Rendering

The 3D preview has four modes, saved in `folders.ini`:

* **Auto (GPU if possible)** — OpenGL through Avalonia, then Vulkan, then
  software when a step is refused;
* **GPU (OpenGL)** — one vertex buffer, one texture atlas, depth-tested opaque
  pass, alpha sorted far-to-near;
* **GPU (Vulkan)** — same geometry and atlas, drawn by an offscreen Vulkan
  pipeline and copied back as a bitmap. No window system integration is
  needed, so it also runs headless in `mcintosm64-cli`;
* **Logiciel** — the Pillow-equivalent rasteriser (painter's algorithm), used
  when no GPU is available.

All three renderers share the camera and the framing (`PreviewProjection`) and
the geometry builder (`PreviewGeometry`), so the markers land on the same
blocks.

The status line gives two numbers: the renderer time and the frames really
shown (`Vulkan · 2 ms · 57 fps`). The second number is measured on the frames
that reached the screen; a preview only draws when something changes, so a
still camera has no frame rate at all.

The icons of the two views are switched in **Affichage > Visibilité des
icônes**; the hidden kinds are saved as `hidden_icons` in `folders.ini` and
come back after a restart.

The **Limite d'images** list next to the renderer caps the preview at 60, 30 or
no limit; the value is saved as `fps_limit` in `folders.ini`. Measured while
dragging (Vulkan, synthetic pointer at about 250 moves/s): 57 frames/s with the
60 limit, 29 with 30, 64 with none. An orbit frame costs 0.3 ms at the 0.28x
orbit size, so the limit and the pointer rate set the rate, not the renderer.
When the pointer pauses the view pauses too, by design.

A release ends the drag: the full frame starts and any orbit frame that is
still queued or rendering is dropped, so a slow drag frame cannot appear on top
of the full picture. One counter decides this: it changes when a full frame
starts and again when a full frame lands on screen, so an orbit frame queued
before either event is dropped. `tools/verify_orbit_race.ps1` repeats fast
releases and checks the log: 63 releases gave 0 orbit frames after a release (2
orbit frames dropped, GPU, limit 60); the code before the fix showed 4 frames
landing after a release.

Measured with `mcintosm64-cli bench` on a 96×48×96 zone (122 285 cells, 5 099 faces),
Windows 11, RTX 4070 Ti SUPER:

| Frame | Software | Vulkan |
| --- | --- | --- |
| 640×460 | 3.8 ms | 1.7 ms |
| 1280×960 | 10.8 ms | 3.2 ms |

Mesh compile of that zone: about 85 ms (`mcintosm64-cli bench`). The Vulkan frame is
fast because the readback buffer uses `HOST_CACHED` memory: the same copy took
30 ms per frame with write-combined memory.

### Vulkan devkit

The project needs no system Vulkan SDK: `tools/install_vulkan_devkit.ps1`
(PowerShell) downloads `glslang` and the Vulkan headers into
`third_party/vulkan/` (binary + headers stay in the repository). The loader is
the driver one (`vulkan-1.dll`). Shaders are GLSL in
`src/MCintoSM64.Core/Render/Shaders/`; `tools/build_shaders.ps1` compiles them to
SPIR-V and writes `Render/PreviewShaders.g.cs`, so a normal build never needs
the devkit.

## Layout

```
src/MCintoSM64.Core/            no UI: models, NBT readers, mesher, export, render
  Models/                    .sm64proj model, object kinds, coin totals
  Structures/Nbt.cs          dependency-free NBT reader (10 tag types)
  Structures/StructureReader 4 Minecraft formats
  Blocks/                    block catalogue, surfaces, PNG loading
  Mesh/Mesher.cs             half-block lattice, sub-block shapes, dense pre-cull,
                             greedy merge, alpha layers
  Mesh/Terrain.cs            safe floor / cavity floor queries
  Export/ZoneCompiler.cs     cells, water volumes, s16-aware chunking
  Export/LevelCExporter.cs   script.c / model.inc.c / geo / collision text
  Export/ModExporter.cs      mod folder, textures, preflight
  Export/LuaWriter.cs        main.lua, commands.txt
  Render/                    software renderer, Vulkan renderer, projection,
                             layer clipping, SPIR-V shaders (Shaders/, .g.cs)
  Icons/ItemIcons.cs         8x8 base-colour icon of every placeable item
src/MCintoSM64.App/             Avalonia 11 window, GPU preview, overlays
src/MCintoSM64.Cli/             headless selftest and export
tests/parity.json            Python reference values (regenerate with tools/parity_dump.py)
tools/parity_dump.py         produces parity.json from the Python app
tools/texture_parity.py      compares exported PNGs with the Python exporter
```

## Checks

`mcintosm64-cli selftest` replays the repository fixtures against `tests/parity.json`:
sizes, cell counts, face/triangle/texture counts of the mesh, plus zone names,
scale, start zone and object counts of the two mini projects.
Regenerate the reference after an intentional change:

```bash
App/POCPython-GPU/.venv/Scripts/python.exe tools/parity_dump.py
```

Exported textures can be compared with the Python exporter too (the C# export
must exist first):

```bash
mcintosm64-cli export ../../mini_feature_test/mini_feature_test.sm64proj /tmp/mcintosm64-export
App/POCPython-GPU/.venv/Scripts/python.exe tools/texture_parity.py \
    ../../mini_feature_test/mini_feature_test.sm64proj /tmp/mcintosm64-export
```

Status and remaining gaps: [docs/PORT-STATUS.md](docs/PORT-STATUS.md).


# creating a mod

## install required
required :
- Minecraft 26.3 +
- litematica / worldedit / structure block knowledge

optional :
- [SM64intoMC Data Pack](https://github.com/MythMega/MCIntoSM64-Datapack) -> allow you to easy place mobs and objects through Minecraft
- Axiom -> allow you to edit move and view name of every sm64 objects you placed in the map
- [SM64intoMC_RessourcePack](https://github.com/MythMega/MCIntoSM64-RessourcePack) -> allow you to place items without commands -> search for it in your inventory tab, __require SM64intoMC Data Pack__


## Create worlds
(tbd)
