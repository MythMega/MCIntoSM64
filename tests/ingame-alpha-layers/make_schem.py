"""Write alpha_layers60.schem: a 20x12x20 test build for LAYER_ALPHA.

Layout (x, z, y), 20 x 20 blocks on the ground:
  y=0      stone base
  y=1      grass
  x 1..6   z 1..6   glass room, walls y=2..4, roof y=5, door on +z (x 3..4)
  x 8..17  z 12    free glass wall, y=2..4
  x 11     z 4     oak trunk y=2..7, leaves canopy x 8..14 / y 8..10 / z 1..7
  x 13     z 6     glass column y=7..8, the upper block sits inside the canopy
  x 12..18 z 13..19 stone rim y=1..3, water x 13..17 / z 14..18 / y=1..3

Two tree objects stand at z=9, behind the glass wall (z=12): they are drawn
after the level, and `bubbly_tree_geo` has no render mode of its own, so they
show the LAYER_ALPHA restore.

Only the standard library is used; the NBT is written by hand (Sponge v3).
"""

import base64
import gzip
import json
import os

W, H, L = 20, 12, 20

AIR, STONE, GRASS, GLASS, LEAVES, LOG, WATER = range(7)
NAMES = [
    "minecraft:air", "minecraft:stone", "minecraft:grass_block",
    "minecraft:glass", "minecraft:oak_leaves", "minecraft:oak_log",
    "minecraft:water",
]

grid = [AIR] * (W * H * L)


def put(x, y, z, block):
    assert 0 <= x < W and 0 <= y < H and 0 <= z < L, (x, y, z)
    grid[(y * L + z) * W + x] = block


def box(x0, y0, z0, x1, y1, z1, block):
    for y in range(y0, y1 + 1):
        for z in range(z0, z1 + 1):
            for x in range(x0, x1 + 1):
                put(x, y, z, block)


# ground
box(0, 0, 0, W - 1, 0, L - 1, STONE)
box(0, 1, 0, W - 1, 1, L - 1, GRASS)

# glass room: hollow walls, glass roof, a door on the +z side
for y in range(2, 5):
    for x in range(1, 7):
        for z in range(1, 7):
            edge = x in (1, 6) or z in (1, 6)
            if edge:
                put(x, y, z, GLASS)
for z in range(2, 6):
    for x in range(3, 5):
        put(x, 2, 6, AIR)
        put(x, 3, 6, AIR)
box(1, 5, 1, 6, 5, 6, GLASS)

# free glass wall, between the spawn and the two tree objects
box(8, 2, 12, 17, 4, 12, GLASS)

# tree
box(11, 2, 4, 11, 7, 4, LOG)
box(8, 8, 1, 14, 10, 7, LEAVES)
put(13, 7, 6, GLASS)
put(13, 8, 6, GLASS)

# water pool: three blocks of water, a stone rim two blocks above the grass
box(12, 1, 13, 18, 3, 19, STONE)
box(13, 1, 14, 17, 3, 18, WATER)
box(12, 4, 13, 18, 4, 19, AIR)


def tag(tag_id, name, payload):
    return bytes([tag_id]) + name.encode("utf-8").__len__().to_bytes(2, "big") \
        + name.encode("utf-8") + payload


def compound(name, children):
    return tag(10, name, b"".join(children) + b"\x00")


def short(name, value):
    return tag(2, name, int(value).to_bytes(2, "big", signed=True))


def integer(name, value):
    return tag(3, name, int(value).to_bytes(4, "big", signed=True))


def byte_array(name, data):
    return tag(7, name, len(data).to_bytes(4, "big", signed=True) + bytes(data))


def varint(value):
    out = bytearray()
    while value >= 0x80:
        out.append((value & 0x7F) | 0x80)
        value >>= 7
    out.append(value & 0xFF)
    return bytes(out)


palette = compound("Palette", [integer(NAMES[i].split(":")[1], i) for i in range(len(NAMES))])
blocks = compound("Blocks", [palette, byte_array("Data", b"".join(varint(v) for v in grid))])
root_children = [
    integer("Version", 3),
    integer("DataVersion", 3465),
    short("Width", W),
    short("Height", H),
    short("Length", L),
    palette,
    blocks,
]
schem = compound("Schematic", root_children)

here = os.path.dirname(os.path.abspath(__file__))
schem_path = os.path.join(here, "alpha_layers60.schem")
with open(schem_path, "wb") as handle:
    handle.write(gzip.compress(schem, 9))

project = {
    "version": 7,
    "name": "Alpha Layers 60",
    "uid": "a1b2c3d4e5f60718293a4b5c6d7e8f90",
    "build": {
        "scale": 60,
        "alpha": True,
        "collision": True,
        "optimize": True,
        "cull": True,
        "textures": True,
        "surface": "SURFACE_DEFAULT",
        "tp_marker": True,
    },
    "assets_dir": os.path.abspath(
        os.path.join(here, "..", "..", "..", "..", "texture_minecraft", "assets", "minecraft")),
    "active_zone": 0,
    "start_zone": 0,
    "zones": [{
        "name": "glass_leaves_water",
        "kind": "hub",
        "structure": {
            "name": "alpha_layers60.schem",
            "ext": ".schem",
            "size": [W, H, L],
            "data": base64.b64encode(gzip.compress(schem, 9)).decode("ascii"),
        },
        "offset": [0.0, 0.0, 0.0],
        "mapping": {
            "stone": {"target": "stone", "shape": "auto"},
            "grass_block": {"target": "grass_block", "shape": "auto"},
            "glass": {"target": "glass", "shape": "auto"},
            "oak_leaves": {"target": "oak_leaves", "shape": "auto"},
            "oak_log": {"target": "oak_log", "shape": "auto"},
            "water": {"target": "water", "shape": "auto"},
        },
        "objects": [
            {"kind": "spawn", "x": 10, "y": 2, "z": 18, "facing": 180},
            {"kind": "tree", "x": 10, "y": 2, "z": 9},
            {"kind": "tree", "x": 14, "y": 2, "z": 9},
            {"kind": "coin", "x": 3, "y": 2, "z": 3},
            {"kind": "goomba", "x": 5, "y": 2, "z": 4, "facing": 90},
        ],
        "world_limit": False,
        "skybox": -1,
        "skybox_image": {},
    }],
}

project_path = os.path.join(here, "alpha_layers60.sm64proj")
with open(project_path, "w", encoding="utf-8", newline="\n") as handle:
    json.dump(project, handle, indent=1)
    handle.write("\n")

print(schem_path)
print(project_path)
