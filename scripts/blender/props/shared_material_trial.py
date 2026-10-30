"""Shared-material trial: build the set and output JSON/CSV.

Run in Blender (needs FBX area measurement):
  blender --background --python shared_material_trial.py -- build
"""
import colorsys
import csv
import json
import math
import os
import shutil
import sys

import bpy

ROOT = r"A:\Condran_Game_Assets\Condran_Cleaned_Models"
OUT = r"A:\Zombera\artifacts\prop-bake\_sharedmat"
BAKERY = r"A:\Zombera\artifacts\prop-bake\_provenance\bakery-proxy\report.json"
PROPS = [
    ("TwinHeadStreetLamp", r"StreetEquipment\Lighting\TwinHeadStreetLamp"),
    ("AngledHeadTrafficLight", r"StreetEquipment\Lighting\AngledHeadTrafficLight"),
    ("FrontFacingTrafficLight", r"StreetEquipment\Lighting\FrontFacingTrafficLight"),
    ("BusStopShelter", r"StreetEquipment\Outdoor\BusStopShelter"),
    ("CurvedSlatReceptionDesk", r"OfficeFurniture\Tables\CurvedSlatReceptionDesk"),
    ("WoodSlatReceptionDesk", r"OfficeFurniture\Tables\WoodSlatReceptionDesk"),
    ("RoundReceptionCounter", r"OfficeFurniture\Tables\RoundReceptionCounter"),
    ("WoodDoorSideboard", r"OfficeFurniture\Storage\WoodDoorSideboard"),
    ("TieredMetalShelf", r"Decor\Storage\TieredMetalShelf"),
    ("AtmMachine", r"MallEquipment\Electronics\AtmMachine"),
]


def srgb(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def lab(rgb):
    r, g, b = (srgb(max(0.0, min(1.0, v))) for v in rgb[:3])
    x = (r * 0.4124 + g * 0.3576 + b * 0.1805) / 0.95047
    y = (r * 0.2126 + g * 0.7152 + b * 0.0722) / 1.0
    z = (r * 0.0193 + g * 0.1192 + b * 0.9505) / 1.08883

    def f(t):
        return t ** (1 / 3) if t > 0.008856 else 7.787 * t + 16 / 116
    fx, fy, fz = f(x), f(y), f(z)
    return (116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz))


def de2000(c1, c2):
    L1, a1, b1 = lab(c1)
    L2, a2, b2 = lab(c2)
    C1, C2 = math.hypot(a1, b1), math.hypot(a2, b2)
    Cb = (C1 + C2) / 2
    G = 0.5 * (1 - math.sqrt(Cb ** 7 / (Cb ** 7 + 25 ** 7))) if Cb else 0
    a1p, a2p = a1 * (1 + G), a2 * (1 + G)
    C1p, C2p = math.hypot(a1p, b1), math.hypot(a2p, b2)
    h1 = math.degrees(math.atan2(b1, a1p)) % 360
    h2 = math.degrees(math.atan2(b2, a2p)) % 360
    dL = L2 - L1
    dC = C2p - C1p
    dh = h2 - h1
    if C1p * C2p == 0:
        dh = 0
    elif dh > 180:
        dh -= 360
    elif dh < -180:
        dh += 360
    dH = 2 * math.sqrt(C1p * C2p) * math.sin(math.radians(dh / 2))
    Lbp = (L1 + L2) / 2
    Cbp = (C1p + C2p) / 2
    hbp = h1 + h2
    if C1p * C2p and abs(h1 - h2) > 180:
        hbp = (h1 + h2 + 360) / 2 if h1 + h2 < 360 else (h1 + h2 - 360) / 2
    elif C1p * C2p:
        hbp = (h1 + h2) / 2
    T = (1 - 0.17 * math.cos(math.radians(hbp - 30))
         + 0.24 * math.cos(math.radians(2 * hbp))
         + 0.32 * math.cos(math.radians(3 * hbp + 6))
         - 0.20 * math.cos(math.radians(4 * hbp - 63)))
    dtheta = 30 * math.exp(-((hbp - 275) / 25) ** 2)
    Rc = 2 * math.sqrt(Cbp ** 7 / (Cbp ** 7 + 25 ** 7)) if Cbp else 0
    Sl = 1 + 0.015 * (Lbp - 50) ** 2 / math.sqrt(20 + (Lbp - 50) ** 2)
    Sc = 1 + 0.045 * Cbp
    Sh = 1 + 0.015 * Cbp * T
    Rt = -math.sin(math.radians(2 * dtheta)) * Rc
    return math.sqrt((dL / Sl) ** 2 + (dC / Sc) ** 2 + (dH / Sh) ** 2
                     + Rt * (dC / Sc) * (dH / Sh))


def family(rec):
    if rec["glass"]:
        return "Glass"
    L, a, b = lab(rec["base"])
    C = math.hypot(a, b)
    h = math.degrees(math.atan2(b, a)) % 360
    if L < 22:
        return "Black"
    if C < 12:
        if rec["rough"] is not None and rec["rough"] < 0.35 and L < 75:
            return "Metal"
        return "White" if L > 82 else "Grey"
    if rec["rough"] is not None and rec["rough"] < 0.35 and C < 25:
        return "Metal"
    if 15 <= h <= 65 and C > 10 and L < 80:
        return "Wood"
    if h < 20 or h > 340:
        return "Red"
    if h < 45:
        return "Orange"
    if h < 70:
        return "Yellow"
    if h < 160:
        return "Green"
    if h < 200:
        return "Cyan"
    if h < 260:
        return "Blue"
    return "Purple"


def fbx_areas(path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path)
    areas = {}
    for ob in [o for o in bpy.data.objects if o.type == 'MESH']:
        s = ob.matrix_world.to_scale()
        fac = max(1e-12, abs(s.x * s.y * s.z) ** (2.0 / 3.0))
        slots = [sl.material.name if sl.material else "" for sl in ob.material_slots]
        for p in ob.data.polygons:
            name = slots[p.material_index] if p.material_index < len(slots) else ""
            areas[name] = areas.get(name, 0.0) + float(p.area) * fac
    return areas


def load_prop(name, rel):
    jpath = os.path.join(ROOT, rel, name + ".json")
    data = json.load(open(jpath, encoding="utf-8"))
    fbx = os.path.join(ROOT, rel, data["outputs"]["fbx"])
    dst_dir = os.path.join(OUT, name)
    os.makedirs(dst_dir, exist_ok=True)
    dst_fbx = os.path.join(dst_dir, os.path.basename(fbx))
    if not os.path.isfile(dst_fbx):
        shutil.copy2(fbx, dst_fbx)
    areas = fbx_areas(dst_fbx)
    recs = []
    for m in data.get("materials", []):
        tex = m.get("textures") or []
        tex_recs = []
        for t in tex:
            role = t.get("role")
            sha = t.get("sha1")
            pub = os.path.join(ROOT, rel, "Textures", t.get("file", ""))
            tex_recs.append({"role": role, "sha1": sha,
                             "path": pub if os.path.isfile(pub) else None,
                             "file": t.get("file")})
        recs.append({
            "prop": name, "name": m["name"], "base": m.get("base_color", [1, 1, 1, 1]),
            "rough": m.get("roughness"), "alpha": m.get("alpha", 1.0),
            "glass": bool(m.get("glass")), "translucent": bool(m.get("translucent")),
            "cutout": bool(m.get("cutout")), "area": areas.get(m["name"], 0.0),
            "textures": tex_recs,
            "textured": any(t["role"] and "BaseColor" in t["role"] and t["sha1"]
                            for t in tex_recs),
            "json": data,
        })
    return recs


def load_bakery():
    path = BAKERY
    if not os.path.isfile(path):
        path = BAKERY.replace("bakery-proxy", "bakery-proxy-v1")
    data = json.load(open(path, encoding="utf-8"))
    recs = []
    for m in data["source_materials"]:
        fixed = m.get("fixed") or m.get("initial") or {}
        tex_recs = []
        for t in m.get("textures", []):
            tex_recs.append({"role": t.get("role", ""), "sha1": t.get("sha1"),
                             "path": t.get("extracted_path") or t.get("source_path"),
                             "file": t.get("file")})
        recs.append({
            "prop": "bakery", "name": m["original_name"],
            "base": fixed.get("base_color") or [1, 1, 1, 1],
            "rough": fixed.get("roughness"), "alpha": fixed.get("alpha", 1.0),
            "glass": bool(m.get("glass")), "translucent": bool(m.get("translucent")),
            "cutout": bool(m.get("cutout")),
            "area": float(m.get("low_area_m2") or m.get("high_area_m2") or 0.0),
            "textures": tex_recs,
            "textured": any(t["role"] and "BaseColor" in t["role"] for t in tex_recs),
            "json": data,
        })
    return recs


def build():
    os.makedirs(OUT, exist_ok=True)
    recs = []
    for name, rel in PROPS:
        recs.extend(load_prop(name, rel))
    recs.extend(load_bakery())
    flat = [r for r in recs if not r["textured"]]
    textured = [r for r in recs if r["textured"]]
    parent = list(range(len(flat)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for i in range(len(flat)):
        for j in range(i + 1, len(flat)):
            a, b = flat[i], flat[j]
            if (a["glass"], a["translucent"], a["cutout"]) != \
                    (b["glass"], b["translucent"], b["cutout"]):
                continue
            if a["rough"] is None or b["rough"] is None:
                if a["rough"] != b["rough"]:
                    continue
            elif abs(a["rough"] - b["rough"]) > 0.1:
                continue
            if abs((a["alpha"] or 1) - (b["alpha"] or 1)) > 0.05:
                continue
            if de2000(a["base"], b["base"]) <= 3.0:
                ra, rb = find(i), find(j)
                if ra != rb:
                    parent[rb] = ra
    groups = {}
    for i in range(len(flat)):
        groups.setdefault(find(i), []).append(i)
    shared = []
    fam_counts = {}
    for ids in groups.values():
        members = [flat[i] for i in ids]
        total = sum(m["area"] for m in members) or 1.0
        col = [sum(m["base"][k] * (m["area"] or 1e-9) for m in members) / total
               for k in range(3)]
        rec = {"glass": members[0]["glass"], "translucent": members[0]["translucent"],
               "cutout": members[0]["cutout"], "base": col,
               "rough": members[0]["rough"], "alpha": members[0]["alpha"]}
        fam = family(rec)
        fam_counts[fam] = fam_counts.get(fam, 0) + 1
        shared.append({
            "name": "M_Shared_%s_%02d" % (fam, fam_counts[fam]),
            "family": fam, "params": {"base_color": col, "roughness": rec["rough"],
                                       "alpha": rec["alpha"], "metallic": 0.0},
            "flags": {"glass": rec["glass"], "translucent": rec["translucent"],
                      "cutout": rec["cutout"]},
            "textures": [], "members": [{"prop": m["prop"], "original": m["name"]}
                                         for m in members],
            "total_area": round(total, 6),
        })
    # textured: fingerprint by sha1 (or file name); unique if no match
    tex_groups = {}
    for r in textured:
        fp = tuple(sorted((t["role"], t["sha1"] or t["file"]) for t in r["textures"]
                          if t["sha1"] or t["file"]))
        tex_groups.setdefault(fp, []).append(r)
    n = 0
    for fp, members in tex_groups.items():
        n += 1
        total = sum(m["area"] for m in members) or 0.0
        shared.append({
            "name": "M_Shared_Tex_%02d" % n, "family": "Textured",
            "params": {"base_color": members[0]["base"], "roughness": members[0]["rough"],
                       "alpha": members[0]["alpha"], "metallic": 0.0},
            "flags": {"glass": members[0]["glass"], "translucent": False,
                      "cutout": members[0]["cutout"]},
            "textures": members[0]["textures"],
            "members": [{"prop": m["prop"], "original": m["name"]} for m in members],
            "total_area": round(total, 6), "unique": len(members) == 1,
        })
    # map
    by_member = {}
    for s in shared:
        for m in s["members"]:
            by_member[(m["prop"], m["original"])] = s
    rows = []
    for r in recs:
        s = by_member.get((r["prop"], r["name"]))
        if s is None:
            continue
        rows.append({"prop": r["prop"], "original": r["name"], "shared": s["name"],
                     "delta_e": round(de2000(r["base"], s["params"]["base_color"]), 4),
                     "area": round(r["area"], 6)})
    json.dump({"shared": shared, "rows": rows, "materials": len(shared)},
              open(os.path.join(OUT, "shared-materials.json"), "w", encoding="utf-8"),
              indent=2)
    with open(os.path.join(OUT, "shared-map.csv"), "w", newline="", encoding="utf-8") as f:
        w = csv.DictWriter(f, fieldnames=["prop", "original", "shared", "delta_e", "area"])
        w.writeheader()
        w.writerows(rows)
    print("SHARED shared=%d props=%d flat=%d textured=%d" % (
        len(shared), len(set(r["prop"] for r in recs)), len(flat), len(textured)))
    print(json.dumps({"shared": len(shared),
                      "families": sorted({s["family"] for s in shared}),
                      "largest": sorted([{"name": s["name"], "members": len(s["members"]),
                                          "area": s["total_area"]} for s in shared],
                                        key=lambda x: -x["areas"] if "areas" in x else -x["area"])[:8]},
                     indent=2))


if __name__ == "__main__":
    if "build" in sys.argv:
        build()
