"""Open the CLOSED cap where a garment kind's opening is missing; leave every real aperture alone.

WHY. `cut_transfer.py` removes the fill a remesher leaves across an opening the authored mesh HAD. A shell
authored CLOSED has no fill to recognise, so the cut reports `openings 0 -> 0` and the gate fails. Measured on
build 236 (`--until cut`, base build218): Hi_Vis_Pants `found=leg,leg missing=waist`, Brown_Leather_Jacket
`found=- missing=front,cuff,cuff`, Fur_Rimmed_Jacket `found=collar,cuff missing=hem,cuff`. `open_leg_ends.py`
covered ankles and `open_cuffs.py` glove wrists (left unchanged).

RULES, fractions of the mesh's own bbox, measured once (`mesh_facts`). A patch is deleted only when none of its
edges is an open boundary (a 1-face edge); a 3+/4-face edge is a non-manifold seam, not a hole (Fur has one at
the back hem seam), and a RIP loop (equiv. radius <= 10 mm, `garment_openings.is_rip`) is not an opening.
* `waist`/`collar`/`neck`: highest closed upward cap in the top `UP_BAND` 0.06, centroid in `CENTRAL` 0.35 and
  reaching the top. Measured: Hi_Vis_Pants waist 44 faces z_frac 0.943-0.999, lateral 0.004; Brown collar 28
  faces z_frac 0.941-0.998 (the whole upward shoulder patch starts 0.748).
* `hem`: every central face (`HEM_LATERAL` 0.40) with a vertex in the bottom `HEM_BAND` 0.07 - the whole ring
  (Brown 82 faces, Fur 210). The measured hem edge is lateral 0.35; 0.40 is 1.14x it and 0.30 below the sleeves.
* `cuff`: per side, the connected end band within the outer `CUFF_END` 0.03 of the full width (Brown 17 faces,
  Fur 12). A normal-cone patch opened a 33 cm slit down Fur's knit sleeve; the slab opens the tube's end. The
  OPEN cuff's patch is not closed, so it is skipped - how the one missing cuff is found without being told the side.
* `leg`: `open_leg_ends.py`'s rule unchanged (`LEG_BAND` 0.07, normal.z <= -0.5, per side). On the build-229
  pre-opener Police_Pants both openers delete 14 faces and leave r 60.50 mm loops.
* `front`: a closed shell has 0 boundary edges (the open front is texture), so answer with the jacket kind's
  accepted closed option (hem + collar + two cuffs) and print `front` deleted=0. `wrist` stays with the glove path.

    blender --background <cut.blend> --python AgentScripts\\open_missing.py -- --object Hi_Vis_Pants \
        --kind legwear --missing waist [--write] [--out opened.blend]
"""

import argparse
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "scripts", "blender"))
import garment_openings  # noqa: E402  (pure: walk_loops only)

RIP_EQ_RADIUS_M = 0.010
UP_BAND, UP_TOP_MARGIN, CENTRAL = 0.06, 0.03, 0.35
HEM_BAND, HEM_LATERAL = 0.07, 0.40
CUFF_END = 0.03
LEG_BAND, LEG_CAP_NZ = 0.07, -0.5
COLLAR_Z, FRONT_Z_HI, HEM_Z_LO = 0.55, 0.80, 0.20
CUFF_MIN_LATERAL, LEG_MIN_LATERAL = 0.45, 0.40

def face_centres(verts, polys):
    return [(sum(verts[v][0] for v in p) / len(p), sum(verts[v][1] for v in p) / len(p),
             sum(verts[v][2] for v in p) / len(p)) for p in polys]

def face_normals(verts, polys):
    """Newell normals, same orientation as bmesh's face.normal for the same winding."""
    out = []
    for poly in polys:
        nx = ny = nz = 0.0
        for i, a in enumerate(poly):
            pa, pb = verts[a], verts[poly[(i + 1) % len(poly)]]
            nx += (pa[1] - pb[1]) * (pa[2] + pb[2])
            ny += (pa[2] - pb[2]) * (pa[0] + pb[0])
            nz += (pa[0] - pb[0]) * (pa[1] + pb[1])
        length = math.sqrt(nx * nx + ny * ny + nz * nz) or 1.0
        out.append((nx / length, ny / length, nz / length))
    return out

def _edge_key(a, b):
    return (a, b) if a < b else (b, a)

def _loop_radius(verts, loop):
    ax = ay = az = 0.0
    for i, a in enumerate(loop):
        pa, pb = verts[a], verts[loop[(i + 1) % len(loop)]]
        ax += pa[1] * pb[2] - pa[2] * pb[1]
        ay += pa[2] * pb[0] - pa[0] * pb[2]
        az += pa[0] * pb[1] - pa[1] * pb[0]
    return math.sqrt(0.5 * math.sqrt(ax * ax + ay * ay + az * az) / math.pi)

def mesh_facts(verts, polys):
    """Everything the rules read, measured once from this mesh's own bbox and boundary loops."""
    centres, normals = face_centres(verts, polys), face_normals(verts, polys)
    edge_faces = {}
    for index, poly in enumerate(polys):
        for i, a in enumerate(poly):
            edge_faces.setdefault(_edge_key(a, poly[(i + 1) % len(poly)]), []).append(index)
    face_edges = [[_edge_key(p[i], p[(i + 1) % len(p)]) for i in range(len(p))] for p in polys]
    xs = [v[0] for v in verts]
    zs = [v[2] for v in verts]
    cx, half = (min(xs) + max(xs)) * 0.5, max((max(xs) - min(xs)) * 0.5, 1e-9)
    zmin, zmax = min(zs), max(zs)
    height = max(zmax - zmin, 1e-9)
    rip, loops = set(), []
    boundary = [edge for edge, faces in edge_faces.items() if len(faces) == 1]
    for loop in garment_openings.walk_loops(boundary):
        if len(loop) < 3:
            continue
        pts = [verts[i] for i in loop]
        radius = _loop_radius(verts, loop)
        lx, zl = sum(p[0] for p in pts) / len(pts), [p[2] for p in pts]
        loops.append({"radius": radius, "signed_x": lx - cx, "lateral": abs(lx - cx) / half,
                      "z_frac": (sum(zl) / len(zl) - zmin) / height,
                      "z_lo": (min(zl) - zmin) / height, "z_hi": (max(zl) - zmin) / height})
        if radius <= RIP_EQ_RADIUS_M:
            rip.update(_edge_key(a, loop[(i + 1) % len(loop)]) for i, a in enumerate(loop))
    return {"n": len(polys), "verts": verts, "polys": polys, "centres": centres, "normals": normals,
            "edge_faces": edge_faces, "face_edges": face_edges, "cx": cx, "half": half,
            "zmin": zmin, "zmax": zmax, "height": height, "rip": rip, "loops": loops}

def _lateral(facts, i):
    return abs(facts["centres"][i][0] - facts["cx"]) / facts["half"]

def _component(facts, seed, allowed):
    group, seen, stack = [], {seed}, [seed]
    while stack:
        face = stack.pop()
        group.append(face)
        for edge in facts["face_edges"][face]:
            for other in facts["edge_faces"][edge]:
                if other in allowed and other not in seen:
                    seen.add(other)
                    stack.append(other)
    return group

def _closed(facts, patch):
    """No 1-face edge in the patch (a rip loop is not an opening; a 3+/4-face edge is a seam, not a hole)."""
    return all(not (len(facts["edge_faces"][e]) == 1 and e not in facts["rip"])
               for face in patch for e in facts["face_edges"][face])

def _already(facts, label, side=None):
    """True when a real (non-rip) boundary loop already satisfies this label - the opener is idempotent."""
    for loop in facts["loops"]:
        if loop["radius"] <= RIP_EQ_RADIUS_M:
            continue
        central = loop["lateral"] <= CENTRAL
        if label in ("waist", "collar", "neck"):
            if central and (loop["z_frac"] >= COLLAR_Z or
                            (label == "collar" and loop["z_hi"] >= FRONT_Z_HI)):
                return True
        elif label == "hem":
            if loop["lateral"] <= HEM_LATERAL and loop["z_lo"] <= HEM_Z_LO:
                return True
        elif label == "cuff" and loop["lateral"] >= CUFF_MIN_LATERAL and loop["signed_x"] * side > 0:
            return True
        elif (label == "leg" and loop["lateral"] >= LEG_MIN_LATERAL and loop["signed_x"] * side > 0
              and loop["z_frac"] <= garment_openings.LEG_MAX_Z_FRAC):
            return True
    return False

def upward_cap(facts):
    slab = {i for i, c in enumerate(facts["centres"]) if c[2] >= facts["zmax"] - UP_BAND * facts["height"]}
    best, best_top, seen = None, None, set()
    for seed in slab:
        if seed in seen:
            continue
        group = _component(facts, seed, slab)
        seen.update(group)
        centroid_x = sum(facts["centres"][i][0] for i in group) / len(group)
        top = max(facts["centres"][i][2] for i in group)
        if (abs(centroid_x - facts["cx"]) / facts["half"] <= CENTRAL
                and top >= facts["zmax"] - UP_TOP_MARGIN * facts["height"] and _closed(facts, group)
                and (best is None or top > best_top)):
            best, best_top = group, top
    return best

def hem_band(facts):
    central = [i for i in range(facts["n"]) if _lateral(facts, i) <= HEM_LATERAL]
    if not central:
        return None
    zcut = min(facts["centres"][i][2] for i in central) + HEM_BAND * facts["height"]
    patch = [i for i in central if min(facts["verts"][v][2] for v in facts["polys"][i]) <= zcut]
    return patch if _closed(facts, patch) else None

def cuff_cap(facts, side):
    """The end band at one sleeve's extreme lateral end (a slab across the tube, not a normal cone)."""
    seed = max(range(facts["n"]), key=lambda i: (facts["centres"][i][0] - facts["cx"]) * side)
    end = abs(facts["centres"][seed][0] - facts["cx"])
    allowed = {i for i in range(facts["n"])
               if (facts["centres"][i][0] - facts["cx"]) * side > 0
               and abs(facts["centres"][i][0] - facts["cx"]) >= end - CUFF_END * facts["half"] * 2.0}
    patch = _component(facts, seed, allowed)
    return patch if _closed(facts, patch) else None

def leg_cap(facts, side):
    """open_leg_ends.py's rule, unchanged: the downward cap in the bottom band on one side."""
    faces = [i for i in range(facts["n"]) if (facts["centres"][i][0] - facts["cx"]) * side > 0]
    if not faces:
        return None
    floor = min(facts["centres"][i][2] for i in faces)
    allowed = {i for i in faces if facts["centres"][i][2] <= floor + LEG_BAND * facts["height"]
               and facts["normals"][i][2] <= LEG_CAP_NZ}
    if not allowed:
        return None
    patch = _component(facts, min(allowed, key=lambda i: facts["centres"][i][2]), allowed)
    return patch if _closed(facts, patch) else None

def plan(facts, kind, missing):
    """[(label, face indices, why)] for the probe's missing labels; `wrist`/`armhole` are not ours."""
    ops, need = [], []
    for label in missing:
        if label == "front" and kind == "jacket":
            ops.append(("front", [], "no closed front seam; closed-jacket option"))
            need += ["hem", "collar"]
        elif label == "front":
            ops.append((label, [], "no seam rule for this kind"))
        else:
            need.append(label)
    order = ("waist", "collar", "neck", "hem", "leg", "cuff")
    need.sort(key=lambda label: order.index(label) if label in order else 99)
    used_cuff, used_leg = set(), set()
    for label in need:
        if label in ("waist", "collar", "neck"):
            patch = None if _already(facts, label) else upward_cap(facts)
            ops.append((label, patch or [], "upward cap in the top slab" if patch else "no closed upward cap"))
        elif label == "hem":
            patch = None if _already(facts, "hem") else hem_band(facts)
            ops.append((label, patch or [], "central bottom ring" if patch else "no closed bottom band"))
        elif label == "cuff":
            for side in (1, -1):
                if side in used_cuff or _already(facts, "cuff", side):
                    continue
                patch = cuff_cap(facts, side)
                if patch:
                    used_cuff.add(side)
                    ops.append((label, patch, "sleeve end on %s" % ("+x" if side > 0 else "-x")))
                    break
            else:
                ops.append((label, [], "no closed sleeve cap (already open on both sides?)"))
        elif label == "leg":
            for side in (1, -1):
                if side in used_leg or _already(facts, "leg", side):
                    continue
                patch = leg_cap(facts, side)
                if patch:
                    used_leg.add(side)
                    ops.append((label, patch, "leg end on %s" % ("+x" if side > 0 else "-x")))
                    break
            else:
                ops.append((label, [], "no closed downward leg cap on either side"))
        else:
            ops.append((label, [], "no rule for this label"))
    return ops

def _boundary_after(facts, deleted):
    return sum(1 for faces in facts["edge_faces"].values()
               if sum(1 for face in faces if face not in deleted) == 1)

def run(name, verts, polys, kind, missing):
    """Print one OPEN_MISSING line per label; return the ops in deletion order."""
    facts = mesh_facts(verts, polys)
    ops, deleted = plan(facts, kind, missing), set()
    for label, faces, why in ops:
        before = len(deleted)
        deleted.update(faces)
        print("OPEN_MISSING|%s|label=%s|deleted=%d|boundary_edges=%d|why=%s"
              % (name, label, len(deleted) - before, _boundary_after(facts, deleted), why))
    return ops, facts

def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    parser = argparse.ArgumentParser(description="Open the CLOSED cap of a missing opening.")
    parser.add_argument("--object", required=True)
    parser.add_argument("--kind", required=True)
    parser.add_argument("--missing", required=True, help="comma list from the probe's missing= field")
    parser.add_argument("--write", action="store_true")
    parser.add_argument("--out", default="")
    opt = parser.parse_args(argv)
    missing = [label for label in opt.missing.split(",") if label and label != "-"]
    import bmesh
    import bpy
    obj = bpy.data.objects.get(opt.object)
    if obj is None or obj.type != "MESH":
        raise SystemExit("no mesh %r" % opt.object)
    mesh = obj.data
    ops, _facts = run(obj.name, [tuple(v.co) for v in mesh.vertices],
                      [list(p.vertices) for p in mesh.polygons], opt.kind, missing)
    doomed = sorted({face for _label, faces, _why in ops for face in faces})
    if doomed and opt.write:
        bm = bmesh.new()
        bm.from_mesh(mesh)
        bm.faces.ensure_lookup_table()
        bmesh.ops.delete(bm, geom=[bm.faces[index] for index in doomed], context="FACES")
        bm.to_mesh(mesh)
        mesh.update()
        bm.free()
        print("OPEN_MISSING_DELETED|%s|%d" % (obj.name, len(doomed)))
        if opt.out:
            bpy.context.preferences.filepaths.save_version = 0
            bpy.ops.wm.save_as_mainfile(filepath=opt.out)
        else:
            bpy.context.preferences.filepaths.save_version = 0
            bpy.ops.wm.save_mainfile()
        print("SAVED %s" % (opt.out or bpy.data.filepath))
    elif not doomed:
        print("OPEN_MISSING_NONE|%s|nothing closed to open" % obj.name)

if __name__ == "__main__":
    main()
