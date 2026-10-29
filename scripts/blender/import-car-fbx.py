r"""Import a Meshy car FBX into a clean, pipeline-ready .blend, and measure it.

WHY THIS SCRIPT EXISTS. The car pipeline extracts from a .blend by object name. A Meshy
delivery is an FBX whose single object is generically named `Mesh_0`, carrying four
separate texture files (base colour, normal, metallic, roughness) that are NOT the
embedded JPEGs the FBX itself points at. So something has to turn the FBX into one
named object with a material that samples the delivered base-colour and normal maps,
and that is exactly what every later stage addresses.

WHY IT ALSO MEASURES. The pipeline's split and scale stages derive orientation and
wheel positions from the mesh, but they only report after the fact. The raw numbers -
triangle count before any fill, connected components, wheel candidates, overhangs,
open boundaries - are what make the later "4 of 4 wheels found" claim checkable.

THE FRAME. The brief wants the car standing on its wheels with the origin at ground
centre. `--frame ground` (the default) shifts the mesh so its bounding-box centre is at
x=y=0 and its lowest vertex is at z=0, leaving the object origin at (0,0,0). Nose
direction is NOT changed: the caller measures it here first, and the report states
which way it points.

Usage:
    blender -b --factory-startup --python import-car-fbx.py -- ^
        --fbx <source.fbx> --object-name Police_Interceptor ^
        --out artifacts\cars\police\Police_Interceptor_raw.blend ^
        --report artifacts\cars\police\measure-raw.json ^
        [--basecolor <png>] [--normal <png>] [--frame ground|raw]

    # verify an exported LOD (no blend written, no join):
    blender -b --factory-startup --python import-car-fbx.py -- ^
        --fbx artifacts\export_cars\Police_Interceptor_LOD0.fbx --verify ^
        --report artifacts\cars\police\verify-LOD0.json
"""
import argparse
import json
import os
import sys
from collections import defaultdict

import bmesh
import bpy
from mathutils import Matrix, Vector

STATE = {"report": {}}


def log(m):
    print("[import-car] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="import-car-fbx")
    p.add_argument("--fbx", required=True)
    p.add_argument("--object-name", dest="object_name", default="Police_Interceptor")
    p.add_argument("--out", default=None, help="write the framed, named .blend here")
    p.add_argument("--basecolor", default=None)
    p.add_argument("--normal", default=None)
    p.add_argument("--frame", choices=("ground", "raw"), default="ground",
                   help="ground: bbox centre on x=y=0, lowest vertex on z=0; raw: leave the import transform")
    p.add_argument("--verify", action="store_true",
                   help="measure an exported FBX as it is: no join, no rename, no blend written")
    p.add_argument("--report", default=None)
    return p.parse_args(args)


def world_bounds(objs):
    pts = [o.matrix_world @ v.co for o in objs for v in o.data.vertices]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


def tri_count(obj):
    return sum(len(f.vertices) - 2 for f in obj.data.polygons)


def join_meshes(meshes):
    """Join every mesh into the largest one, with a context override for --background."""
    target = max(meshes, key=lambda o: len(o.data.polygons))
    bpy.ops.object.select_all(action="DESELECT")
    for o in meshes:
        o.hide_render = False
        o.select_set(True)
    bpy.context.view_layer.objects.active = target
    with bpy.context.temp_override(active_object=target, selected_editable_objects=meshes,
                                   selected_objects=meshes):
        bpy.ops.object.join()
    return bpy.data.objects.get(target.name)


def bake_transform(obj):
    """Bake the object matrix into the vertices so the object matrix is identity.

    The FBX importer currently returns an identity matrix for these Meshy files, but a
    non-identity one would make every later stage measure local coordinates as if they
    were world. Baking it here removes the possibility.
    """
    mw = obj.matrix_world.copy()
    if mw != Matrix.Identity(4):
        obj.data.transform(mw)
        obj.matrix_world = Matrix.Identity(4)
        obj.data.update()


def ground_frame(obj):
    """Shift vertices so bbox centre x/y = 0 and lowest vertex z = 0. Origin stays at 0."""
    lo, hi = world_bounds([obj])
    shift = Vector((-(lo.x + hi.x) * 0.5, -(lo.y + hi.y) * 0.5, -lo.z))
    for v in obj.data.vertices:
        v.co += shift
    obj.data.update()
    return shift


def build_material(obj, object_name, basecolor, normal):
    """One clean URP-sized material: base colour -> Principled, normal -> Normal Map.

    The metallic and roughness maps are deliberately NOT wired: the brief wants them
    packed into one MetallicSmoothness PNG by `pack-orm-for-unity.py`, and an image a
    material samples is an image `export-car-fbx.py` also writes beside the FBX. Wiring
    them here would ship two extra loose maps nobody asked for.
    """
    mat = bpy.data.materials.new(object_name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    out.location = (600, 0)
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.location = (300, 0)
    bsdf.inputs["Metallic"].default_value = 0.0
    bsdf.inputs["Roughness"].default_value = 0.45
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    base = bpy.data.images.load(basecolor, check_existing=False)
    base.name = "%s_basecolor" % object_name
    base.colorspace_settings.name = "sRGB"
    base.pack()
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.name = "Base Color"
    tex.image = base
    tex.location = (-400, 180)
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])

    nrm = bpy.data.images.load(normal, check_existing=False)
    nrm.name = "%s_normal" % object_name
    nrm.colorspace_settings.name = "Non-Color"
    nrm.pack()
    ntex = nt.nodes.new("ShaderNodeTexImage")
    ntex.name = "Normal"
    ntex.image = nrm
    ntex.location = (-400, -160)
    nmap = nt.nodes.new("ShaderNodeNormalMap")
    nmap.location = (-100, -160)
    nt.links.new(ntex.outputs["Color"], nmap.inputs["Color"])
    nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])

    obj.data.materials.clear()
    obj.data.materials.append(mat)
    for i, poly in enumerate(obj.data.polygons):
        poly.material_index = 0

    keep = {base.name, nrm.name}
    for img in list(bpy.data.images):
        if img.name not in keep:
            bpy.data.images.remove(img)
    for old in list(bpy.data.materials):
        if old is not mat:
            bpy.data.materials.remove(old)
    return mat


def components(bm):
    """Connected components with face groups and world-space (identity matrix) stats."""
    parent = list(range(len(bm.verts)))

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    for e in bm.edges:
        a, b = find(e.verts[0].index), find(e.verts[1].index)
        if a != b:
            parent[b] = a
    groups = {}
    for f in bm.faces:
        groups.setdefault(find(f.verts[0].index), []).append(f)
    parts = []
    for faces in groups.values():
        pts = [v.co for f in faces for v in f.verts]
        lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
        hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
        parts.append({"faces": faces, "tris": sum(len(f.verts) - 2 for f in faces),
                      "lo": lo, "hi": hi, "centre": (lo + hi) * 0.5, "size": hi - lo})
    parts.sort(key=lambda p: p["tris"], reverse=True)
    return parts


def disc_score(size, axle):
    spans = sorted((size[i] for i in range(3) if i != axle), reverse=True)
    if spans[0] <= 1e-9:
        return 0.0
    return (spans[1] / spans[0]) * max(0.0, 1.0 - size[axle] / spans[0])


def merge_wheel_assemblies(obj):
    """Weld each wheel's tyre, rim and brake parts into ONE connected component.

    WHY. Meshy ships a wheel as several shells: the tyre, the rim, and a brake disc.
    `split-car-wheels.py` classifies connected components and picks the wheel within a
    quadrant as "the largest DISC-LIKE part". On this car the front tyres are 0.63 as
    wide as they are tall (the rears are 0.40), so their disc score is 0.35-0.39 and
    falls below the splitter's 0.5 floor while the thin rims score 0.65. The splitter
    would therefore take each front RIM as the wheel, leaving the front tyres on the
    body and giving the front wheels a 40 mm radius instead of 67 mm. That is a
    silent, plausible-looking failure - four wheels found, two of them wrong.

    The fix is at the source, not in the splitter: a wheel is one physical assembly, so
    its shells are joined here. The join is a single hidden triangle per extra shell,
    placed between the nearest vertices of the tyre and the shell - it adds no visible
    surface (the rim covers the tyre's inner hole) and no vertices, and the split stage
    then sees one wheel component with the tyre's own bounding box.

    Returns a report of what was merged, for `measure-raw.json`.
    """
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.verts.ensure_lookup_table()

    parent = list(range(len(bm.verts)))

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    for e in bm.edges:
        a, b = find(e.verts[0].index), find(e.verts[1].index)
        if a != b:
            parent[b] = a
    verts_by_root, faces_by_root = {}, {}
    for v in bm.verts:
        verts_by_root.setdefault(find(v.index), []).append(v)
    for f in bm.faces:
        faces_by_root.setdefault(find(f.verts[0].index), []).append(f)
    roots = list(verts_by_root)
    parts = [verts_by_root[r] for r in roots]
    part_tris = {r: sum(len(f.verts) - 2 for f in faces_by_root[r]) for r in roots}
    part_faces = {r: faces_by_root[r] for r in roots}

    def stats(vs):
        pts = [v.co for v in vs]
        lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
        hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
        return lo, hi, (lo + hi) * 0.5, hi - lo

    all_lo = Vector((min(v.co.x for v in bm.verts), min(v.co.y for v in bm.verts),
                     min(v.co.z for v in bm.verts)))
    all_hi = Vector((max(v.co.x for v in bm.verts), max(v.co.y for v in bm.verts),
                     max(v.co.z for v in bm.verts)))
    span = all_hi - all_lo
    centre = (all_lo + all_hi) * 0.5
    forward = 0 if span.x >= span.y else 1
    axle = 1 - forward
    low_cut = all_lo.z + span.z * 0.45
    out_cut = span[axle] * 0.15
    wide_cut = span[axle] * 0.25

    stats_by_part = [stats(vs) for vs in parts]
    body_i = max(range(len(parts)), key=lambda i: len(parts[i]))
    quadrants = {}
    for i, (lo, hi, c, size) in enumerate(stats_by_part):
        if i == body_i or c.z >= low_cut:
            continue
        if abs(c[axle] - centre[axle]) <= out_cut or size[axle] > wide_cut:
            continue
        quadrants.setdefault((c[forward] > centre[forward], c[axle] > centre[axle]), []).append(i)

    report = []
    for key in sorted(quadrants):
        # The tyre is the LARGEST part in the quadrant, not the most disc-like one: this
        # is exactly where the splitter's score fails on the front wheels.
        tyre_i = max(quadrants[key], key=lambda k: len(parts[k]))
        lo, hi, c, size = stats_by_part[tyre_i]
        radius = max(size[j] for j in range(3) if j != axle) * 0.5
        half = size[axle] * 0.5 * 1.35
        group = list(parts[tyre_i])
        joined = []
        for i, (lo2, hi2, c2, size2) in enumerate(stats_by_part):
            if i == tyre_i:
                continue
            if not all((sum((v.co[j] - c[j]) ** 2 for j in range(3) if j != axle) ** 0.5
                        <= radius * 1.10 and abs(v.co[axle] - c[axle]) <= half)
                       for v in parts[i]):
                continue
            # Connect the shell to the growing wheel group with one hidden triangle.
            best = None
            for va in group:
                for vb in parts[i]:
                    d = (va.co - vb.co).length_squared
                    if best is None or d < best[0]:
                        best = (d, va, vb)
            _, va, vb = best
            nbr = None
            for e in va.link_edges:
                other = e.other_vert(va)
                if other is not vb and (other.co - va.co).length > 1e-7:
                    nbr = other
                    break
            if nbr is not None:
                try:
                    bm.faces.new((va, nbr, vb))
                except ValueError:
                    # A face already exists there; the edge graph may already connect them.
                    pass
            group.extend(parts[i])
            joined.append({"tris": part_tris[roots[i]],
                           "centre": [round(v, 4) for v in c2]})
        report.append({
            "quadrant": {"forward_positive": key[0], "axle_positive": key[1]},
            "tyre_centre": [round(v, 4) for v in c],
            "tyre_radius_raw": round(radius, 4),
            "tyre_tris": part_tris[roots[tyre_i]],
            "joined_shells": joined,
            "wheel_tris_after": part_tris[roots[tyre_i]] + sum(j["tris"] for j in joined),
        })
    bm.to_mesh(obj.data)
    obj.data.update()
    bm.free()
    return report


def analyse(obj):
    """Everything the brief asks a raw measurement to contain."""
    me = obj.data
    lo, hi = world_bounds([obj])
    span = hi - lo
    centre = (lo + hi) * 0.5
    rep = {
        "verts": len(me.vertices), "polys": len(me.polygons), "tris": tri_count(obj),
        "bbox_lo": [round(v, 5) for v in lo], "bbox_hi": [round(v, 5) for v in hi],
        "dimensions": [round(v, 5) for v in span],
        "origin": [round(v, 5) for v in obj.matrix_world.translation],
        "origin_minus_bbox_centre": [round(obj.matrix_world.translation[i] - centre[i], 5)
                                     for i in range(3)],
        "origin_height_above_lowest": round(obj.matrix_world.translation.z - lo.z, 5),
        "uv_layers": [u.name for u in me.uv_layers],
        "materials": [{"name": m.name, "images": sorted({n.image.name for n in m.node_tree.nodes
                                                        if n.type == "TEX_IMAGE" and n.image})}
                      for m in me.materials],
        "images": [{"name": im.name, "size": list(im.size), "packed": im.packed_file is not None}
                   for im in bpy.data.images],
    }

    up, horiz = 2, [0, 1]
    forward = horiz[0] if span[horiz[0]] >= span[horiz[1]] else horiz[1]
    axle = 1 - forward
    rep["up"] = "XYZ"[up]
    rep["forward_axis"] = "XYZ"[forward]
    rep["axle_axis"] = "XYZ"[axle]
    rep["bbox_centre"] = [round(v, 5) for v in centre]

    bm = bmesh.new()
    bm.from_mesh(me)
    parts = components(bm)
    rep["components"] = len(parts)
    rep["component_list"] = [{
        "tris": p["tris"],
        "centre": [round(v, 4) for v in p["centre"]],
        "size": [round(v, 4) for v in p["size"]],
    } for p in parts[:20]]
    rep["loose_verts"] = sum(1 for v in bm.verts if not v.link_faces)
    rep["loose_edges"] = sum(1 for e in bm.edges if not e.link_faces)
    open_edges = [e for e in bm.edges if len(e.link_faces) == 1]
    rep["open_boundary_edges"] = len(open_edges)
    # Boundary loops, largest first - a count of edges alone cannot tell one hole from many.
    remaining = set(open_edges)
    loops = []
    while remaining:
        seed = remaining.pop()
        group = [seed]
        stack = [seed]
        while stack:
            e = stack.pop()
            for v in e.verts:
                for other in v.link_edges:
                    if other in remaining and len(other.link_faces) == 1:
                        remaining.discard(other)
                        group.append(other)
                        stack.append(other)
        pts = [v.co for e in group for v in e.verts]
        size_l = Vector((max(p.x for p in pts) - min(p.x for p in pts),
                         max(p.y for p in pts) - min(p.y for p in pts),
                         max(p.z for p in pts) - min(p.z for p in pts)))
        loops.append({"edges": len(group), "diag": round(size_l.length, 4)})
    loops.sort(key=lambda l: l["edges"], reverse=True)
    rep["open_loops"] = loops

    # Duplicate verts within 0.1 mm: bucket by a 0.1 mm grid and confirm exactly.
    bucket = defaultdict(list)
    dups = 0
    for v in bm.verts:
        p = v.co
        k = (round(p.x / 0.0001), round(p.y / 0.0001), round(p.z / 0.0001))
        for other in bucket[k]:
            if (p - other).length <= 0.0001:
                dups += 1
        bucket[k].append(p)
    rep["duplicate_vert_pairs_0_1mm"] = dups

    # --- wheel candidates: four low, outboard, axle-thin components in four quadrants.
    body = parts[0]
    low_cut = lo.z + span.z * 0.45
    out_cut = span[axle] * 0.15
    wide_cut = span[axle] * 0.25
    cands = []
    for p in parts[1:]:
        if p["centre"].z >= low_cut:
            continue
        if abs(p["centre"][axle] - centre[axle]) <= out_cut:
            continue
        if p["size"][axle] > wide_cut:
            continue
        cands.append({"part": p, "score": disc_score(p["size"], axle)})
    groups = defaultdict(list)
    for c in cands:
        ct = c["part"]["centre"]
        groups[(ct[forward] > centre[forward], ct[axle] > centre[axle])].append(c)
    wheels = []
    for key in sorted(groups, key=lambda k: (not k[0], not k[1])):
        group = groups[key]
        discy = [c for c in group if c["score"] >= 0.5]
        tyre = max(discy or group, key=lambda c: c["part"]["tris"])
        p = tyre["part"]
        wheels.append({
            "quadrant": {"forward_positive": key[0], "axle_positive": key[1]},
            "centre": [round(v, 4) for v in p["centre"]],
            "size": [round(v, 4) for v in p["size"]],
            "tyre_tris": p["tris"], "radius": round(max(p["size"][i] for i in range(3)
                                                        if i != axle) * 0.5, 4),
            "disc": round(tyre["score"], 3), "group_parts": len(group),
        })
    rep["wheel_candidates"] = wheels
    rep["wheel_layout"] = "four quadrants" if len(wheels) == 4 else "%d quadrant(s)" % len(wheels)

    # --- nose evidence: overhang, high-region (cabin) offset, and the light bar.
    if len(wheels) == 4:
        fvals = sorted(w["centre"][forward] for w in wheels)
        ax_neg, ax_pos = fvals[0], fvals[-1]
        over_neg = abs(ax_neg - lo[forward])
        over_pos = abs(hi[forward] - ax_pos)
        rep["wheelbase_raw"] = round(ax_pos - ax_neg, 4)
        rep["wheelbase_over_length"] = round((ax_pos - ax_neg) / span[forward], 4)
        rep["overhang_negative_end"] = round(over_neg, 4)
        rep["overhang_positive_end"] = round(over_pos, 4)
        rep["nose_by_overhang"] = "-" if over_neg < over_pos else "+"
        rep["nose_axis"] = ("-" if over_neg < over_pos else "+") + "XYZ"[forward]
    zcut = lo.z + span.z * 0.85
    high = [v.co for v in bm.verts if v.co.z >= zcut]
    rep["high_region"] = {
        "z_cut": round(zcut, 4), "verts": len(high),
        "forward_mean": round(sum(p[forward] for p in high) / len(high), 4) if high else None,
        "forward_range": [round(min(p[forward] for p in high), 4),
                          round(max(p[forward] for p in high), 4)] if high else None,
    }
    if len(wheels) == 4:
        mid = (ax_neg + ax_pos) * 0.5
        rep["high_region"]["forward_vs_wheelbase_mid"] = round(
            rep["high_region"]["forward_mean"] - mid, 4)
    # Height profile in 10 bins, so a windscreen slope is a number rather than a guess.
    prof = []
    for i in range(10):
        a = lo[forward] + span[forward] * i / 10.0
        b = lo[forward] + span[forward] * (i + 1) / 10.0
        zs = [v.co.z for v in bm.verts if a <= v.co[forward] <= b]
        if zs:
            prof.append({"bin": i, "from": round(a, 4), "to": round(b, 4),
                         "zmax": round(max(zs), 4), "zmin": round(min(zs), 4)})
    rep["height_profile_along_forward"] = prof
    # A police light bar is the wide, thin, high component - reported because it is the
    # asymmetric landmark that survives a texture-free measurement.
    bars = []
    for p in parts[1:]:
        h_frac = (p["centre"].z - lo.z) / span.z if span.z else 0
        if h_frac > 0.65 and p["size"][axle] > span[axle] * 0.35 and p["size"].z < span.z * 0.25:
            bars.append({"tris": p["tris"], "forward": round(p["centre"][forward], 4),
                         "height_fraction": round(h_frac, 3),
                         "width": round(p["size"][axle], 4)})
    rep["light_bar_candidates"] = bars

    bm.free()
    return rep


def verify(fbx, report_path):
    """Measure an exported FBX exactly as it imports: objects, hierarchy, tris, frame."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=fbx)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if not meshes:
        raise SystemExit("no mesh objects in %s" % fbx)
    lo, hi = world_bounds(meshes)
    body = max(meshes, key=lambda o: len(o.data.polygons))
    body_lo, body_hi = world_bounds([body])
    objects = []
    for o in sorted(meshes, key=lambda o: o.name):
        objects.append({
            "name": o.name, "parent": o.parent.name if o.parent else None,
            "tris": tri_count(o), "verts": len(o.data.vertices),
            "origin": [round(v, 4) for v in o.matrix_world.translation],
            "origin_height_above_lowest": round(o.matrix_world.translation.z -
                                                world_bounds([o])[0].z, 4),
        })
    # Nose axis from the two axle clusters along the body's long horizontal axis.
    span = hi - lo
    forward = 0 if span.x >= span.y else 1
    ax_positions = []
    for o in meshes:
        if "wheel" in o.name.lower():
            ol, oh = world_bounds([o])
            ax_positions.append((ol[forward] + oh[forward]) * 0.5)
    nose = None
    if ax_positions:
        over_neg = min(ax_positions) - lo[forward]
        over_pos = hi[forward] - max(ax_positions)
        nose = ("-" if over_neg < over_pos else "+") + "XYZ"[forward]
        # Which way the model FACES is the opposite end from the longer overhang, and
        # this is only a claim: the splitter's own overhang heuristic uses the same rule.
    rep = {
        "fbx": fbx, "objects": objects,
        "object_names": [o["name"] for o in objects],
        "hierarchy": {o["name"]: o["parent"] for o in objects},
        "tris_total": sum(o["tris"] for o in objects),
        "tris_body": tri_count(body),
        "tris_wheels": sum(tri_count(o) for o in meshes if o is not body),
        "dims": [round(v, 4) for v in span],
        "bbox_lo": [round(v, 4) for v in lo], "bbox_hi": [round(v, 4) for v in hi],
        "origin": [round(v, 4) for v in bpy.data.objects[body.name].matrix_world.translation],
        "origin_height_above_lowest": round(bpy.data.objects[body.name].matrix_world.translation.z - lo.z, 4),
        "forward_axis": "XYZ"[forward],
        "nose_axis_by_overhang": nose,
    }
    path = report_path or (os.path.splitext(fbx)[0] + ".verify.json")
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(rep, fh, indent=2)
    print("[import-car] VERIFY %s tris=%d objects=%d dims=%s origin_h=%.4f nose=%s"
          % (os.path.basename(fbx), rep["tris_total"], len(objects), rep["dims"],
             rep["origin_height_above_lowest"], nose), flush=True)
    for o in objects:
        print("   %-28s tris=%-5d parent=%-28s origin_z_above_low=%.4f"
              % (o["name"], o["tris"], o["parent"], o["origin_height_above_lowest"]), flush=True)
    print("[import-car] report: %s" % path, flush=True)
    return rep


def build(opts):
    rep = STATE["report"]
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=opts.fbx)
    rep["source_fbx"] = opts.fbx
    rep["source_objects"] = []
    for o in bpy.data.objects:
        rep["source_objects"].append({
            "name": o.name, "type": o.type,
            "parent": o.parent.name if o.parent else None,
            "dims": [round(v, 4) for v in o.dimensions] if o.type == "MESH" else None,
            "verts": len(o.data.vertices) if o.type == "MESH" else None,
            "tris": tri_count(o) if o.type == "MESH" else None,
        })
    log("imported: %d object(s), %d mesh" % (len(bpy.data.objects),
                                             sum(1 for o in bpy.data.objects if o.type == "MESH")))
    log("raw bbox before framing: lo=%s hi=%s"
        % (tuple(round(v, 4) for v in world_bounds([o for o in bpy.data.objects if o.type == "MESH"])[0]),
           tuple(round(v, 4) for v in world_bounds([o for o in bpy.data.objects if o.type == "MESH"])[1])))

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if not meshes:
        raise SystemExit("no mesh objects in %s" % opts.fbx)
    # Drain every non-mesh datablock the FBX brought in (empties, cameras, lights): the
    # pipeline expects one mesh and later counts objects to decide the draw-call shape.
    for o in list(bpy.data.objects):
        if o.type != "MESH":
            bpy.data.objects.remove(o, do_unlink=True)
    obj = join_meshes(meshes) if len(meshes) > 1 else meshes[0]
    obj.name = opts.object_name
    obj.data.name = opts.object_name
    bake_transform(obj)
    if opts.frame == "ground":
        shift = ground_frame(obj)
        rep["ground_shift"] = [round(v, 5) for v in shift]
    bpy.context.view_layer.update()

    basecolor = opts.basecolor or os.path.join(
        os.path.dirname(opts.fbx), os.path.basename(opts.fbx).replace(".fbx", ".png"))
    normal = opts.normal or os.path.join(
        os.path.dirname(opts.fbx), os.path.basename(opts.fbx).replace(".fbx", "_normal.png"))
    if not os.path.isfile(basecolor) or not os.path.isfile(normal):
        raise SystemExit("base colour / normal not found: %r %r" % (basecolor, normal))
    mat = build_material(obj, opts.object_name, basecolor, normal)
    rep["material"] = mat.name
    rep["basecolor_source"] = basecolor
    rep["normal_source"] = normal

    rep["wheel_assemblies_merged"] = merge_wheel_assemblies(obj)
    for w in rep["wheel_assemblies_merged"]:
        log("merged wheel %s: tyre %d tris + %d shell(s) -> %d tris"
            % (w["tyre_centre"], w["tyre_tris"], len(w["joined_shells"]), w["wheel_tris_after"]))

    rep.update(analyse(obj))
    log("framed: dims=%s  origin=%s  origin height above lowest=%.5f"
        % (rep["dimensions"], rep["origin"], rep["origin_height_above_lowest"]))
    log("components=%d  wheels=%s  nose=%s (overhang %s vs %s)"
        % (rep["components"], rep["wheel_layout"], rep.get("nose_axis"),
           rep.get("overhang_negative_end"), rep.get("overhang_positive_end")))
    log("open boundary edges=%d over %d loop(s); duplicates=0.1mm -> %d; loose verts=%d edges=%d"
        % (rep["open_boundary_edges"], len(rep["open_loops"]),
           rep["duplicate_vert_pairs_0_1mm"], rep["loose_verts"], rep["loose_edges"]))

    if opts.out:
        os.makedirs(os.path.dirname(os.path.abspath(opts.out)), exist_ok=True)
        bpy.context.preferences.filepaths.save_version = 0
        bpy.ops.wm.save_as_mainfile(filepath=opts.out)
        log("SAVED %s (%.1f MB)" % (opts.out, os.path.getsize(opts.out) / 1024 / 1024))
    print("DONE_IMPORT", flush=True)


def main():
    opts = parse_opts()
    if opts.verify:
        verify(opts.fbx, opts.report)
        return
    build(opts)
    path = opts.report or (os.path.splitext(opts.out or opts.fbx)[0] + ".import.json")
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(STATE["report"], fh, indent=2)
    print("[import-car] report: %s" % path)


main()
