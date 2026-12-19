"""Generate parity data for the C# port.

Runs the Python reference implementation on the repository fixtures and
writes sizes, cell counts and mesh statistics to tests/parity.json. The C#
``mcintosm64-cli selftest`` command replays the same fixtures and fails when a value
differs.
"""

import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
APP_DIR = os.path.dirname(HERE)                       # App/MCintoSM64
REPO_ROOT = os.path.dirname(os.path.dirname(APP_DIR)) # repo root
PYTHON_APP = os.path.join(os.path.dirname(APP_DIR), "POCPython-GPU")
sys.path.insert(0, PYTHON_APP)
print("python app:", PYTHON_APP, file=sys.stderr)

from sm64editor import structures  # noqa: E402
from sm64editor import exporter  # noqa: E402
from sm64editor.project import Project  # noqa: E402

FIXTURES = [
    "sample_test/schem.schem",
    "sample_test/structurenbt.nbt",
    "sample_test/litematic_test.litematic",
    "sample_test/PEP_rocks24.schematic",
    "mini_zone_test/structures/hub.schem",
    "mini_zone_test/structures/cave.schem",
    "mini_feature_test/structures/alpha_world.schem",
    "mini_feature_test/structures/slope_test.schem",
]


def full(path):
    return os.path.join(REPO_ROOT, path)


def mesh_entry(path):
    st = structures.read_structure(full(path))
    project = Project()
    zone = project.zone
    with open(full(path), "rb") as fh:
        zone.attach_structure(st, fh.read(), os.path.basename(path))
    faces, stats = exporter.compile_zone(zone, project)
    return {
        "path": path.replace("\\", "/"),
        "size": list(st.size),
        "cells": st.cell_count,
        "faces": stats["faces"],
        "tris": stats["tris"],
        "textures": stats["textures"],
    }


def project_entry(path):
    project = Project.load(full(path))
    zones = []
    for zone in project.zones:
        if zone.structure is None:
            zones.append({"name": zone.name, "size": list(zone.size), "cells": 0,
                          "faces": 0, "tris": 0, "objects": len(zone.objects)})
            continue
        faces, stats = exporter.compile_zone(zone, project)
        zones.append({"name": zone.name, "size": list(zone.size),
                      "cells": stats.get("cells", 0), "faces": stats["faces"],
                      "tris": stats["tris"], "objects": len(zone.objects)})
    return {
        "path": path.replace("\\", "/"),
        "name": project.name,
        "scale": project.scale,
        "start_zone": project.start_zone_index(),
        "zones": zones,
    }


def main():
    data = {
        "fixtures": [mesh_entry(p) for p in FIXTURES],
        "projects": [project_entry(p) for p in (
            "mini_zone_test/mini_zone_test.sm64proj",
            "mini_feature_test/mini_feature_test.sm64proj",
        )],
    }
    out = os.path.join(APP_DIR, "tests", "parity.json")
    os.makedirs(os.path.dirname(out), exist_ok=True)
    with open(out, "w", encoding="utf-8") as fh:
        json.dump(data, fh, indent=1)
    print("wrote", out)
    for entry in data["fixtures"]:
        print(entry["path"], entry["size"], entry["cells"], entry["faces"], entry["tris"])


if __name__ == "__main__":
    main()
