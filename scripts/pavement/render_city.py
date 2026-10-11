"""Render the imported city: a top view for comparison, and a street view for kerbs.

The top view exists to be held against a screenshot of the game - if the import
is mirrored, rotated or mis-scaled, that comparison shows it immediately, and a
mirrored city is the single easiest mistake to make and the hardest to notice on
a symmetric street grid.

Run:
    blender.exe --background --factory-startup --python scripts/pavement/render_city.py
"""

import os
import sys

import bpy
from mathutils import Vector

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import preview as pv  # noqa: E402

BLEND = r"A:\Zombera\zombera_city_export\CityBlocks.blend"
OUT_DIR = r"A:\Zombera\zombera_city_export"


def _closeup(name, eye, target, lens=40.0):
    """A camera placed to look at one thing, added per shot.

    The city scene ships two cameras - a top view and a street view - and neither
    is close enough to judge a 10 mm joint. Rather than overwrite the saved ones,
    each render adds its own, so re-running this never destroys a framing that was
    set up deliberately.
    """
    data = bpy.data.cameras.new(name)
    data.lens = lens
    obj = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = Vector(eye)
    obj.rotation_euler = (Vector(target) - Vector(eye)).to_track_quat('-Z', 'Y').to_euler()
    return obj


def main():
    bpy.ops.wm.open_mainfile(filepath=BLEND)
    sc = bpy.context.scene
    sc.render.engine = 'CYCLES'
    sc.cycles.samples = 48
    sc.cycles.device = 'CPU'
    sc.view_settings.view_transform = 'Standard'

    # Top-down first. Orthographic so it lines up with an in-game top view, which
    # is how it will be compared.
    top = bpy.data.objects.get("Cam_Top")
    if top is not None:
        sc.camera = top
        sc.render.resolution_x = 1400
        sc.render.resolution_y = 1400
        sc.render.filepath = os.path.join(OUT_DIR, "render-top.png")
        bpy.ops.render.render(write_still=True)
        print("CITY_RENDER=%s" % sc.render.filepath)

    hero = bpy.data.objects.get("Cam_Street")
    if hero is not None:
        sc.camera = hero
        sc.render.resolution_x = 1600
        sc.render.resolution_y = 900
        sc.render.filepath = os.path.join(OUT_DIR, "render-street.png")
        bpy.ops.render.render(write_still=True)
        print("CITY_RENDER=%s" % sc.render.filepath)

    # Close on a kerb, from the road, at roughly the eye height a pedestrian has.
    # This is the shot the kerb work is judged on: a vertical face, an arris and a
    # 10 mm joint are all invisible from any distance greater than a few metres.
    close = _closeup("Cam_Kerb", (26.0, -88.0, 1.35), (22.0, -76.0, 0.10), lens=50.0)
    sc.camera = close
    sc.render.resolution_x = 1600
    sc.render.resolution_y = 900
    sc.render.filepath = os.path.join(OUT_DIR, "render-kerb.png")
    bpy.ops.render.render(write_still=True)
    print("CITY_RENDER=%s" % sc.render.filepath)

    # The apron check: framed so the CARRIAGEWAY is beyond it, because that is the
    # direction the thing ramps down in.
    #
    # The first version put the camera on the driveway side and looked into the lot,
    # so the shot showed a clean apron against grass and nothing about whether it met
    # the road - which is the only question the render exists to answer. The apron
    # group is in Blender X/Y with x = Unity x and y = Unity z, and the ramp runs
    # along whichever axis is longer, so both are DERIVED from the mesh rather than
    # assumed: long axis = ramp, and the camera goes to the low end of it.
    apron = bpy.data.collections.get("Aprons")
    if apron is not None and len(apron.objects) > 0:
        first = sorted(apron.objects, key=lambda o: o.name)[0]
        co = [first.matrix_world @ v.co for v in first.data.vertices]
        cx = sum(p.x for p in co) / len(co)
        cy = sum(p.y for p in co) / len(co)
        span_x = max(p.x for p in co) - min(p.x for p in co)
        span_y = max(p.y for p in co) - min(p.y for p in co)

        if span_x > span_y:
            # Ramp along x: the kerb end is the low x, so look back along +x.
            eye = (cx - 6.0, cy - 2.2, 1.5)
            look = (cx + 3.0, cy, 0.06)
        else:
            # Ramp along y: the kerb end is the low y, so look back along +y.
            eye = (cx - 2.2, cy - 6.0, 1.5)
            look = (cx, cy + 3.0, 0.06)

        cam = _closeup("Cam_Apron", eye, look, lens=45.0)
        sc.camera = cam
        sc.render.resolution_x = 1600
        sc.render.resolution_y = 900
        sc.render.filepath = os.path.join(OUT_DIR, "render-apron.png")
        bpy.ops.render.render(write_still=True)
        print("CITY_APRON_AT=(%.1f,%.1f) ramp_axis=%s" %
              (cx, cy, "x" if span_x > span_y else "y"))
        print("CITY_RENDER=%s" % sc.render.filepath)

    print("CITY_RENDER_DONE")


if __name__ == "__main__":
    main()
