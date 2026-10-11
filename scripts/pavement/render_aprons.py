"""Render the reset apron scene from both angles.

The plan view answers "is the apron the width of the driveway and on the road side of
the kerb"; the driver's view answers "does it actually meet the kerb face", which is
the question five attempts at the real city could not settle.

Run:
    blender.exe --background --factory-startup --python scripts/pavement/render_aprons.py
"""

import os
import sys

import bpy

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import preview as pv  # noqa: E402

BLEND = r"A:\Zombera\zombera_city_export\aprons.blend"
OUT_DIR = r"A:\Zombera\zombera_city_export"

SHOTS = [
    ("Cam_Three4", "render-apron-three4.png", 1600, 900),
    ("Cam_Plan", "render-apron-plan.png", 1400, 1000),
    ("Cam_Drive", "render-apron-drive.png", 1600, 900),
]


def main():
    bpy.ops.wm.open_mainfile(filepath=BLEND)
    sc = bpy.context.scene
    pv.setup_render(1024, 64, 'CYCLES')

    for cam_name, out_name, rx, ry in SHOTS:
        cam = bpy.data.objects.get(cam_name)
        if cam is None:
            print("APRON_RENDER skip missing %s" % cam_name)
            continue
        sc.camera = cam
        sc.render.resolution_x = rx
        sc.render.resolution_y = ry
        sc.render.filepath = os.path.join(OUT_DIR, out_name)
        bpy.ops.render.render(write_still=True)
        print("APRON_RENDER=%s" % sc.render.filepath)

    print("APRON_RENDER_DONE")


if __name__ == "__main__":
    main()
