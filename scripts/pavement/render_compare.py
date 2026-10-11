"""Render verification views from the saved preview .blend, with a lighting sweep.

Separate from build_blend.py on purpose: that script's job is to produce a file a
human then drives, and a render step inside it would make every revisit pay for
an image nobody asked for. This one only reads the saved file.

WHY THERE IS A SWEEP MODE. A SUN light in Blender carries IRRADIANCE, and a
diffuse surface returns albedo * irradiance / PI. Concrete here has an albedo of
about 0.30, so a sun strength of 2.8 predicts an sRGB value near 229 - which is
exactly the blown-out white the first renders produced, and it looked like a
texture bug for two rounds. Rather than derive the right number, this renders a
small ladder of them and measures the result against the target the texture was
authored to (149.5 mean, measured from the albedo PNG itself).

Run:
    blender.exe --background --factory-startup --python scripts/pavement/render_compare.py
    blender.exe ... -- --sweep
"""

import os
import sys

import bpy

BLEND = r"A:\Zombera\artifacts\pavement\pavement_preview.blend"
OUT_DIR = r"A:\Zombera\artifacts\pavement\preview"

# What the sidewalk albedo actually measures, in sRGB bytes. The lighting is
# tuned to reproduce THIS on a sunlit surface, so "is it too bright" has a
# number rather than an opinion.
TARGET_SRGB = 149.5

# A patch of open pavement in the hero framing, in normalised image coords
# (x0, y0, x1, y1). Chosen low and centre where the run is unobstructed, and
# deliberately away from the kerb, the manhole and the scale-reference blocks.
PAVEMENT_BOX = (0.30, 0.05, 0.60, 0.20)


def _argv():
    a = sys.argv
    return a[a.index("--") + 1:] if "--" in a else []


def _arg(name, default):
    a = _argv()
    if name in a:
        i = a.index(name)
        if i + 1 < len(a):
            return a[i + 1]
    return default


def set_lighting(sun, sky, sun_disc=None):
    """Retune the opened file's existing sun and sky.

    Retuned rather than re-created: a second sun would double the illumination
    and the sweep would be measuring two lights while reporting one number.

    `sun_disc` is the switch that actually matters here, and finding it took a
    sweep that made no sense. A Nishita sky with sun_disc=True carries its OWN
    sun at physical magnitude - tens of thousands of W/m^2/sr in the disc - so
    it dominates every lamp in the scene. Measured: a 5.6x change in the sun
    lamp's energy moved the rendered pavement by 0.7 sRGB (193.7 -> 194.4),
    because the lamp was a rounding error beside the sky's own sun. Turning the
    disc off leaves the sky as pure ambient and makes the lamp the only
    directional light, which is both predictable and what the material is being
    judged against.
    """
    for obj in bpy.context.scene.objects:
        if obj.type == 'LIGHT' and obj.data.type == 'SUN':
            obj.data.energy = sun
    world = bpy.context.scene.world
    if not (world and world.use_nodes):
        return
    for node in world.node_tree.nodes:
        if node.type == 'BACKGROUND':
            node.inputs['Strength'].default_value = sky
        elif node.type == 'TEX_SKY' and sun_disc is not None:
            if hasattr(node, 'sun_disc'):
                node.sun_disc = sun_disc


def set_collections(street, compare, scale):
    want = {"Street": street, "Compare": compare, "ScaleRef": scale}
    for name, visible in want.items():
        col = bpy.data.collections.get(name)
        if col is None:
            continue
        # Both flags: hide_viewport alone leaves the collection in the RENDER,
        # which is the confusing half of this pair - the object vanishes from the
        # viewport and still appears in the output.
        col.hide_viewport = not visible
        col.hide_render = not visible


def add_cam(name, loc, target, lens=50.0):
    from mathutils import Vector
    data = bpy.data.cameras.new(name)
    data.lens = lens
    obj = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = Vector(loc)
    obj.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler()
    return obj


def measure_region(path, box):
    """Mean sRGB luminance (0-255) over a crop of a rendered PNG.

    Uses Blender's own image API rather than an external library - the render
    just wrote this file and adding an imaging dependency to answer "is this
    blown out" would be silly.

    Blender stores image pixels LINEAR, so the sRGB conversion has to happen
    here. Skipping it makes the measurement incomparable to the texture's own
    bytes, which are sRGB, and the whole sweep would be tuning against the wrong
    scale.
    """
    img = bpy.data.images.load(path, check_existing=False)
    w, h = img.size
    px = list(img.pixels)
    x0, y0, x1, y1 = box
    total = 0.0
    n = 0
    for y in range(int(y0 * h), int(y1 * h)):
        row = y * w
        for x in range(int(x0 * w), int(x1 * w)):
            o = (row + x) * 4
            lin = 0.2126 * px[o] + 0.7152 * px[o + 1] + 0.0722 * px[o + 2]
            srgb = (lin * 12.92 if lin <= 0.0031308
                    else 1.055 * (lin ** (1.0 / 2.4)) - 0.055)
            total += srgb
            n += 1
    bpy.data.images.remove(img)
    return (total / n * 255.0) if n else -1.0


def setup_render(w=1600, h=900):
    sc = bpy.context.scene
    sc.render.engine = 'CYCLES'
    sc.cycles.samples = 48
    sc.cycles.use_denoising = True
    sc.cycles.device = 'CPU'
    sc.render.resolution_x = w
    sc.render.resolution_y = h
    sc.view_settings.view_transform = 'Standard'
    sc.view_settings.look = 'None'
    sc.view_settings.exposure = 0.0


def render_to(name):
    sc = bpy.context.scene
    path = os.path.join(OUT_DIR, name + ".png")
    sc.render.filepath = path
    bpy.ops.render.render(write_still=True)
    return path


def sweep():
    """Render a ladder of lighting settings and report the pavement's measured value.

    The sun lamp is held fixed and the SKY is swept, because the first version of
    this swept the lamp and measured a 0.7 sRGB change across a 5.6x range - proof
    that the lamp was not the light source being measured.
    """
    print("SWEEP_TARGET_SRGB=%.1f" % TARGET_SRGB)
    set_collections(street=True, compare=False, scale=False)
    cam = add_cam("SweepCam", (1.4, -7.5, 1.65), (-1.8, 8.0, 0.02), lens=50.0)
    bpy.context.scene.camera = cam

    best = None
    for sky in (0.005, 0.02, 0.05, 0.12, 0.25, 0.50):
        set_lighting(3.0, sky, sun_disc=False)
        path = render_to("sweep-sky%04d" % int(sky * 1000))
        got = measure_region(path, PAVEMENT_BOX)
        err = abs(got - TARGET_SRGB)
        print("SWEEP sun=3.00 sky=%.3f disc=off pavement_srgb=%.1f err=%.1f"
              % (sky, got, err))
        if best is None or err < best[0]:
            best = (err, sky, got)
    print("SWEEP_BEST sun=3.00 sky=%.3f pavement_srgb=%.1f err=%.1f"
          % (best[1], best[2], best[0]))


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    bpy.ops.wm.open_mainfile(filepath=BLEND)
    setup_render()

    if "--sweep" in _argv():
        sweep()
        print("RENDER_DONE")
        return

    sun = float(_arg("--sun", "1.0"))
    sky = float(_arg("--sky", "0.10"))
    set_lighting(sun, sky)

    # Cards run from x=0 to ~8 m at y=9.5, tilted back. Framed from in front.
    set_collections(street=False, compare=True, scale=False)
    cam = add_cam("CamCards", (4.0, 2.4, 2.5), (4.0, 9.5, 1.7), lens=40.0)
    p = render_to("compare-wall")
    print("RENDER_FILE=%s exists=%s mean_srgb=%.1f"
          % (p, os.path.isfile(p), measure_region(p, PAVEMENT_BOX)))

    # Street from a raised three-quarter, which shows the run, the drain bay,
    # the tactile panel AND the single manhole all in one frame.
    set_collections(street=True, compare=False, scale=True)
    cam.location = (6.0, -9.0, 4.2)
    from mathutils import Vector
    cam.rotation_euler = (Vector((-1.6, 4.0, 0.4)) - Vector(cam.location)) \
        .to_track_quat('-Z', 'Y').to_euler()
    p = render_to("street-overview")
    print("RENDER_FILE=%s exists=%s mean_srgb=%.1f"
          % (p, os.path.isfile(p), measure_region(p, PAVEMENT_BOX)))

    # Eye-level hero: the framing the file opens on, so the verification shot
    # and the interactive view cannot drift apart.
    set_collections(street=True, compare=False, scale=False)
    cam.location = (1.2, -2.0, 1.75)
    cam.rotation_euler = (Vector((-1.9, 3.0, 0.05)) - Vector(cam.location)) \
        .to_track_quat('-Z', 'Y').to_euler()
    p = render_to("street-hero")
    print("RENDER_FILE=%s exists=%s mean_srgb=%.1f"
          % (p, os.path.isfile(p), measure_region(p, PAVEMENT_BOX)))

    print("RENDER_DONE")


if __name__ == "__main__":
    main()
