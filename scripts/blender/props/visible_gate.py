"""Visible-colour gate: compare beauty pixels that are the same material in both ID passes."""
import colorsys
import json
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Vector

OUT = r"A:\Zombera\artifacts\prop-bake\_sharedmat\visible-gate"
HIGH, SRC, REPORT, TAG = sys.argv[sys.argv.index("--") + 1:]
D = os.path.join(OUT, TAG)
os.makedirs(D, exist_ok=True)
rep = json.load(open(REPORT, encoding="utf-8"))
JSON = os.path.join(D, "gate.json")


def srgb(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def lin(c):
    return c * 12.92 if c <= 0.04045 else 1.055 * c ** (1 / 2.4) - 0.055


def lab(rgb):
    r, g, b = (srgb(max(0, min(1, v))) for v in rgb[:3])
    x = (r * .4124 + g * .3576 + b * .1805) / .95047
    y = r * .2126 + g * .7152 + b * .0722
    z = (r * .0193 + g * .1192 + b * .9505) / 1.08883
    f = lambda t: t ** (1 / 3) if t > .008856 else 7.787 * t + 16 / 116
    fx, fy, fz = f(x), f(y), f(z)
    return (116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz))


def de(a, b):
    L1, a1, b1 = lab(a)
    L2, a2, b2 = lab(b)
    C1, C2 = math.hypot(a1, b1), math.hypot(a2, b2)
    Cb = (C1 + C2) / 2
    G = .5 * (1 - math.sqrt(Cb ** 7 / (Cb ** 7 + 25 ** 7))) if Cb else 0
    A1, A2 = a1 * (1 + G), a2 * (1 + G)
    C1p, C2p = math.hypot(A1, b1), math.hypot(A2, b2)
    h1 = math.degrees(math.atan2(b1, A1)) % 360
    h2 = math.degrees(math.atan2(b2, A2)) % 360
    dL, dC = L2 - L1, C2p - C1p
    dh = h2 - h1
    if C1p * C2p == 0:
        dh = 0
    elif dh > 180:
        dh -= 360
    elif dh < -180:
        dh += 360
    dH = 2 * math.sqrt(C1p * C2p) * math.sin(math.radians(dh / 2))
    Lp, Cp = (L1 + L2) / 2, (C1p + C2p) / 2
    hp = (h1 + h2) / 2
    if C1p * C2p and abs(h1 - h2) > 180:
        hp = (h1 + h2 + 360) / 2 if h1 + h2 < 360 else (h1 + h2 - 360) / 2
    T = (1 - .17 * math.cos(math.radians(hp - 30)) + .24 * math.cos(math.radians(2 * hp))
         + .32 * math.cos(math.radians(3 * hp + 6)) - .20 * math.cos(math.radians(4 * hp - 63)))
    th = 30 * math.exp(-((hp - 275) / 25) ** 2)
    Rc = 2 * math.sqrt(Cp ** 7 / (Cp ** 7 + 25 ** 7)) if Cp else 0
    Sl = 1 + .015 * (Lp - 50) ** 2 / math.sqrt(20 + (Lp - 50) ** 2)
    Sc, Sh = 1 + .045 * Cp, 1 + .015 * Cp * T
    return math.sqrt((dL / Sl) ** 2 + (dC / Sc) ** 2 + (dH / Sh) ** 2
                     - math.sin(math.radians(2 * th)) * Rc * (dC / Sc) * (dH / Sh))


# 19 material/object IDs -> saturated sRGB palette
PAL = [(colorsys.hsv_to_rgb(i / 19.0, .95, .95)) for i in range(19)]


def pal_lin(i):
    r, g, b = PAL[i]
    return (lin(r), lin(g), lin(b), 1)


def setup(res=(640, 640), idpass=False):
    sc = bpy.context.scene
    sc.render.engine = 'BLENDER_EEVEE'
    sc.render.resolution_x = sc.render.resolution_y = res[0]
    sc.render.resolution_percentage = 100
    sc.render.film_transparent = False
    sc.view_settings.view_transform = 'Standard'
    sc.world = bpy.data.worlds.new("VG")
    sc.world.use_nodes = True
    sc.world.node_tree.nodes["Background"].inputs[0].default_value = (.42, .44, .47, 1)
    sc.world.node_tree.nodes["Background"].inputs[1].default_value = 0.0 if idpass else .7
    sun = bpy.data.lights.new("VGS", 'SUN')
    sun.energy = 2.0
    so = bpy.data.objects.new("VGS", sun)
    sc.collection.objects.link(so)
    so.rotation_euler = (math.radians(52), 0, math.radians(38))


def camera(points, yaw=30, pitch=18, mul=2.6, lens=50):
    lo = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
    hi = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
    target = (lo + hi) / 2
    radius = (hi - lo).length / 2
    cam = bpy.data.objects.new("VGC", bpy.data.cameras.new("VGC"))
    bpy.context.scene.collection.objects.link(cam)
    bpy.context.scene.camera = cam
    cam.data.lens = lens
    d = Vector((math.sin(math.radians(yaw)) * math.cos(math.radians(pitch)),
                -math.cos(math.radians(yaw)) * math.cos(math.radians(pitch)),
                math.sin(math.radians(pitch))))
    cam.location = target + d * radius / math.tan(math.radians(36)) * mul
    cam.rotation_euler = (target - cam.location).to_track_quat('-Z', 'Y').to_euler()


def emit_mat(i):
    m = bpy.data.materials.new("ID_%d" % i)
    m.use_nodes = True
    nt = m.node_tree
    for n in list(nt.nodes):
        if n.type != 'OUTPUT_MATERIAL':
            nt.nodes.remove(n)
    o = next(n for n in nt.nodes if n.type == 'OUTPUT_MATERIAL')
    e = nt.nodes.new('ShaderNodeEmission')
    e.inputs["Color"].default_value = pal_lin(i)
    nt.links.new(e.outputs["Emission"], o.inputs["Surface"])
    return m


def shoot(path):
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


# high ID pass
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=HIGH)
high = [o for o in bpy.data.objects if o.type == 'MESH']
pts = [o.matrix_world @ Vector(c) for o in high for c in o.bound_box]
setup(idpass=True)
for i, ob in enumerate(sorted(high, key=lambda o: o.name)):
    ob.data.materials.clear()
    ob.data.materials.append(emit_mat(i))
    if "19" in ob.name.split("_")[-1]:
        ob.hide_render = True
for view, args in (("whole", (30, 18, 2.6, 50)), ("goods", (30, 28, 1.05, 50)),
                   ("boxes", (30, 28, .95, 50))):
    camera(pts, *args)
    shoot(os.path.join(D, "high-id-%s.png" % view))

# low ID pass
bpy.ops.wm.open_mainfile(filepath=SRC)
lowobjs = [o for o in bpy.data.objects if o.type == 'MESH']
lpts = [o.matrix_world @ Vector(c) for o in lowobjs for c in o.bound_box]
for ob in lowobjs:
    if "glass" in ob.name.lower():
        ob.hide_render = True
    for i, slot in enumerate(ob.material_slots):
        slot.material = emit_mat(i)
setup(idpass=True)
for view, args in (("whole", (30, 18, 2.6, 50)), ("goods", (30, 28, 1.05, 50)),
                   ("boxes", (30, 28, .95, 50))):
    camera(pts, *args)
    shoot(os.path.join(D, "low-id-%s.png" % view))
print("VISIBLE_ID_DONE", D, flush=True)


def img_arr(path):
    im = bpy.data.images.load(path, check_existing=False)
    w, h = im.size
    px = __import__("numpy").empty(w * h * 4, dtype="float32")
    im.pixels.foreach_get(px)
    return px.reshape(h, w, 4)[:, :, :3], w, h


def decode_id(arr):
    import numpy as np
    pal = np.array(PAL, dtype=np.float32)
    d = ((arr[:, :, None, :] - pal[None, None, :, :]) ** 2).sum(axis=3)
    idx = d.argmin(axis=2)
    err = np.sqrt(d.min(axis=2))
    mx = arr.max(axis=2); mn = arr.min(axis=2)
    sat = (mx - mn) / np.maximum(mx, 1e-6)
    return idx, err, sat


beauty = os.environ.get("BEAUTY", r"A:\Zombera\artifacts\prop-bake\_sharedmat\bakery-v3-v9")
rows = {}
mats = rep["source_materials"]
for view in ("whole", "goods", "boxes"):
    hi, w, h = img_arr(os.path.join(D, "high-id-%s.png" % view))
    lo, _, _ = img_arr(os.path.join(D, "low-id-%s.png" % view))
    hid, herr, hsat = decode_id(hi)
    lid, lerr, lsat = decode_id(lo)
    hb, _, _ = img_arr(os.path.join(beauty, "original-%s.png" % view))
    lb, _, _ = img_arr(os.path.join(beauty, "a-%s.png" % view))
    hb = hb[:h, :w]
    lb = lb[:h, :w]
    print("DBG", view, int(hid.min()), int(hid.max()), float(herr.min()), float(herr.max()),
          [(int(j), int((hid == j).sum())) for j in range(19) if (hid == j).sum() > 0][:4], flush=True)
    for m in mats:
        i = m["index"]
        visible = (hid == i) & (herr < 1.0) & (hsat > 0.2)
        both = visible & (lid == i) & (lerr < 1.0) & (lsat > 0.2)
        share = float(visible.sum()) / max(1, h * w)
        if share < .01 or both.sum() < 30:
            continue
        a = hb[both].mean(axis=0)
        b = lb[both].mean(axis=0)
        ys, xs = np.where(both)
        dvals = np.array([de(hb[y, x], lb[y, x]) for y, x in zip(ys, xs)])
        med = float(np.median(dvals))
        p75 = float(np.percentile(dvals, 75))
        tex = any("BaseColor" in (t.get("role") or "") for t in m.get("textures", []))
        lim = 12 if tex else 8
        rows.setdefault(m["original_name"], {"index": i, "share": round(share, 4),
                                             "textured": tex, "views": {}})
        rows[m["original_name"]]["views"][view] = {
            "delta_e_mean": round(float(de(a, b)), 2), "median": round(med, 2),
            "p75": round(p75, 2), "px": int(both.sum()),
            "high_rgb": [round(float(v), 3) for v in a],
            "low_rgb": [round(float(v), 3) for v in b], "limit": lim,
            "pass": bool(med <= lim)}
json.dump(rows, open(JSON, "w"), indent=2)
for name, r in rows.items():
    worst = max(v["median"] for v in r["views"].values())
    print("VGATE %-28s share=%.3f worstDE=%.2f %s" % (
        name, r["share"], worst,
        "PASS" if all(v["pass"] for v in r["views"].values()) else "FAIL"))




