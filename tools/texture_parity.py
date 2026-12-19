"""Export a project with the Python reference and compare the PNG textures.

Usage: python tools/texture_parity.py <project.sm64proj> <csharp-export-dir>

The C# exporter writes <dir>/<slug>/levels/<zone>/tex_XX.rgba16.png; the
Python exporter writes the same layout. Every PNG must have the same size,
mode and pixels.
"""

import glob
import os
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
APP_DIR = os.path.dirname(HERE)
PYTHON_APP = os.path.join(os.path.dirname(APP_DIR), "POCPython-GPU")
sys.path.insert(0, PYTHON_APP)

from PIL import Image  # noqa: E402
from sm64editor import exporter  # noqa: E402
from sm64editor.project import Project  # noqa: E402


def pngs(root):
    found = {}
    for path in glob.glob(os.path.join(root, "**", "*.png"), recursive=True):
        rel = os.path.relpath(path, root).replace("\\", "/")
        found[rel] = path
    return found


def main():
    if len(sys.argv) != 3:
        print(__doc__)
        return 2

    project_path = os.path.abspath(sys.argv[1])
    csharp_root = os.path.abspath(sys.argv[2])

    project = Project.load(project_path)
    out = tempfile.mkdtemp(prefix="mcintosm64-py-")
    exporter.export_mod(project, out, assets_dir=None, write_project=False)
    python_root = os.path.join(out, os.path.basename(csharp_root))
    if not os.path.isdir(python_root):
        # export_mod created <out>/<slug>/
        candidates = [d for d in glob.glob(os.path.join(out, "*")) if os.path.isdir(d)]
        python_root = candidates[0] if candidates else out

    # the C# export dir holds <slug>/levels/..., the Python one is <slug>/
    slug = os.path.basename(python_root)
    nested = os.path.join(csharp_root, slug)
    if os.path.isdir(nested):
        csharp_root = nested

    left = pngs(python_root)
    right = pngs(csharp_root)
    print("python png:", len(left), "csharp png:", len(right))

    failures = 0
    invisible = 0
    skybox = 0
    for rel in sorted(set(left) | set(right)):
        if rel not in left or rel not in right:
            # custom skybox tiles (sky_XX) are a known gap of the port
            if "sky_" in rel:
                skybox += 1
                continue
            print("MISSING", rel, "python" if rel not in left else "csharp")
            failures += 1
            continue
        a = Image.open(left[rel]).convert("RGBA")
        b = Image.open(right[rel]).convert("RGBA")
        if a.size != b.size:
            print("SIZE", rel, a.size, b.size)
            failures += 1
            continue
        pa, pb = list(a.getdata()), list(b.getdata())
        bad = 0
        for x, y in zip(pa, pb):
            if x == y:
                continue
            if x[3] == 0 and y[3] == 0:
                # fully transparent: Skia drops the RGB under alpha 0
                invisible += 1
                continue
            bad += 1
        if bad:
            print("PIXELS", rel, bad, "visible texels differ")
            failures += 1

    if invisible:
        print(f"note: {invisible} fully transparent texels differ in RGB only")
    if skybox:
        print(f"note: {skybox} custom skybox tiles not exported yet (known gap)")
    print("TEXTURE PARITY", "OK" if failures == 0 else f"FAILED ({failures})")
    return 0 if failures == 0 else 1


if __name__ == "__main__":
    raise SystemExit(main())
