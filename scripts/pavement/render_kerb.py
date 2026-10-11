"""Render the kerb showcase: straight section beside a driveway crossing.

A dedicated camera rather than reusing the street one, because a kerb is only
legible from a low, oblique angle. Looking down at it - which is what the street
overview does - collapses the whole section into a line.

Run:
    blender.exe --background --factory-startup --python scripts/pavement/render_kerb.py
"""

import math
import os
import sys

import bpy
from mathutils import Vector

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import preview as pv  # noqa: E402

BLEND = r"A:\Zombera\artifacts\pavement\pavement_preview.blend"
OUT = r"A:\Zombera\artifacts\pavement\preview\kerb-showcase.png"


def hide_all_but(kerb_only):
    for name in ("Street", "Compare", "ScaleRef", "Kerb"):
        col = bpy.data.collections.get(name)
        if col is None:
            continue
        vis = (name == "Kerb") if kerb_only else (name != "Kerb")
        # Both flags: hide_viewport alone still renders the collection.
        col.hide_viewport = not vis
        col.hide_render = not vis


def main():
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    bpy.ops.wm.open_mainfile(filepath=BLEND)

    sc = bpy.context.scene
    available = [e.identifier for e in sc.render.bl_rna.properties['engine'].enum_items]
    for c in ('CYCLES', 'BLENDER_EEVEE_NEXT', 'BLENDER_EEVEE'):
        if c in available:
            sc.render.engine = c
            break
    sc.cycles.samples = 48
    sc.cycles.device = 'CPU'
    sc.render.resolution_x = 1900
    sc.render.resolution_y = 820
    sc.view_settings.view_transform = 'Standard'

    hide_all_but(True)

    # Facing the kerb SQUARE-ON from the road side, a little above kerb height.
    #
    # The first framing sat well off to the side at 2.5 m, which put the kerb face
    # almost edge-on - and a 0.16 m vertical face seen at that incidence is a
    # sliver, so the section that this whole scene exists to show was the least
    # visible thing in it. This is roughly the view a driver has of a kerb, which
    # is also the view it has to work in.
    data = bpy.data.cameras.new("KerbCam")
    data.lens = 42.0
    cam = bpy.data.objects.new("KerbCam", data)
    sc.collection.objects.link(cam)
    # Pulled back far enough to hold BOTH runs with air around them. Closer
    # framings filled the frame with pavement and cropped the thing being shown -
    # the first attempt framed the kerb face so tightly that only the face was
    # visible, which is a detail shot of a dimension rather than a comparison.
    eye = Vector((-5.0, 11.5, 2.20))
    target = Vector((1.60, 3.60, 0.02))
    cam.location = eye
    cam.rotation_euler = (target - eye).to_track_quat('-Z', 'Y').to_euler()
    sc.camera = cam

    # Dimmer and more neutral than the street scene. The surrounding concrete here
    # is a plain grey chosen to recede, so the standard street lighting renders it
    # as a bright featureless field and the kerb has nothing to read against.
    pv.set_world_strength(0.30)

    sc.render.filepath = OUT
    bpy.ops.render.render(write_still=True)
    print("KERB_RENDER=%s exists=%s" % (OUT, os.path.isfile(OUT)))
    print("KERB_RENDER_DONE")


if __name__ == "__main__":
    main()
