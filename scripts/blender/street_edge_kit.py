"""Street-edge kit for Zombera: kerbs, footpaths, kerb ramp, driveway apron, retaining walls (headless).

  blender --background --factory-startup --threads 4 --python scripts/blender/street_edge_kit.py -- \
      --out A:/ZomberaTemp/street-edge-kit [--preview]

Sibling of cliff_kit.py; reuses its UV + FBX plumbing and cliff_kit_preview's render/sheet helpers.
Kerb + footpath numbers are the live RoadMeshBuilder section measured in scripts/pavement/kerb_showcase.py
(PROFILE_STRAIGHT, kerb top 0.12 m over asphalt), and the driveway apron uses that file's crossing dip
(_crossing_factor/_dip_blend, 0.10 m drop, 9 m crossing), so kit pieces sit flush with the meshed band.

Tiling contract: every piece is a closed cross-section swept along a road-edge path and capped. Both ends of
every piece are exactly its family's profile at the same LOD, so any two pieces of a family meet end to end.
Module 2 m (the footpath expansion-joint bay); straights are whole modules, corner ends land on the 2 m grid.

Build frame: road-edge line (kerb face foot / wall face foot) starts at the pivot and runs forward; lot or
retained soil on the left, road on the right; z=0 is the asphalt (or low ground) top. Meshes are stored
turned so Blender -Y is forward, which the FBX export (same as cliff_kit) makes Unity +Z:
Unity local: forward +Z, lot -X, road +X, up +Y.
"""

import json
import math
import os
import sys

import bmesh
import bpy
from mathutils import Vector

_HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, _HERE)
sys.path.insert(0, os.path.join(os.path.dirname(_HERE), "pavement"))
import cliff_kit as ck  # noqa: E402 - box_project_uvs, export_fbx
import cliff_kit_preview as ckp  # noqa: E402 - _material, _setup, _tiles, _perspective, _render, _composite
import kerb_showcase as ks  # noqa: E402 - live kerb section + crossing dip

# ---------------------------------------------------------------------------
# Configuration
# ---------------------------------------------------------------------------
P = ks.PROFILE_STRAIGHT  # (across m from road edge, height m); 9 points, road edge -> lot edge
assert len(P) == 9, "kerb_showcase.PROFILE_STRAIGHT changed shape; re-check the kerb/footpath split"
MODULE = 2.0
KERB_W = 0.40  # RoadNetworkSettings.kerbWidthMeters
TOP = P[3][1]  # 0.12 kerb / footpath top over asphalt
KERB_BASE, SLAB_BASE = -0.25, -0.10  # buried bottoms
LODS = (("LOD0", 0.5, 4), ("LOD1", 1.0, 2), ("LOD2", 2.0, 1))  # along step m (curves/dips), across densify
COLLIDER_STEP = 1.0
CORNER_RADII = (6.0, 12.0)  # kerb face radius
WALL_HEIGHTS = (1, 2, 3)
WALL_T, WALL_TOE, WALL_HEEL, FOOT = 0.30, 0.30, 0.60, 0.30
WALL_HEAVY = {4: (0.40, 0.40, 1.20, 0.40)}  # H4 (straight only): base 2.0 m = 0.5 H vs 1.2 m = 0.4 H on H3
WALL_R = 2.0  # wall face radius at corners; > heel depth so the inside never folds
RAMP_LEN, RAMP_LANDING, RAMP_FLARE, RAMP_REACH = 4.0, 1.2, 1.0, 1.2  # kerb ramp, ~1:12 across
APRON_LEN, APRON_LIP = 10.0, 0.5  # kerb_showcase.build_run: half_cross = 4.5
SEAM_TOL = 1e-5
COLS = 7
MATS = {"kerb": ("M_Pavement_Kerb", (0.62, 0.61, 0.58)),
        "footpath": ("M_Pavement_Slab", (0.55, 0.54, 0.51)),
        "wall": ("M_RetainingWall", (0.47, 0.46, 0.44))}


# ---------------------------------------------------------------------------
# Profiles: closed loops of (across, z), one per LOD0/LOD1/LOD2/Collider
# ---------------------------------------------------------------------------
def kerb_loops():
    lod0 = [(0.0, KERB_BASE), P[0], P[1], P[2], (KERB_W, TOP), (KERB_W, KERB_BASE)]
    lod1 = [(0.0, KERB_BASE), P[0], P[1], (KERB_W, TOP), (KERB_W, KERB_BASE)]
    lod2 = [(0.0, KERB_BASE), (P[1][0], TOP), (KERB_W, TOP), (KERB_W, KERB_BASE)]
    return [lod0, lod1, lod2, lod2]


def footpath_loops():
    edge = P[-1][0]
    lod0 = [(KERB_W, SLAB_BASE), (KERB_W, TOP)] + list(P[4:]) + [(edge, SLAB_BASE)]
    lod1 = [(KERB_W, SLAB_BASE), (KERB_W, TOP), P[4], P[6], P[8], (edge, SLAB_BASE)]
    lod2 = [(KERB_W, SLAB_BASE), (KERB_W, TOP), P[4], P[8], (edge, SLAB_BASE)]
    return [lod0, lod1, lod2, lod2]


def wall_loops(h):
    t, toe, heel_w, foot = WALL_HEAVY.get(h, (WALL_T, WALL_TOE, WALL_HEEL, FOOT))
    base, heel = -foot, t + heel_w
    lod1 = [(0.0, base), (0.0, h - 0.03), (0.03, h), (t, h), (t, base)]
    footing = [(heel, base), (heel, base - foot), (-toe, base - foot), (-toe, base)]
    stem = [(0.0, base), (0.0, h), (t, h), (t, base)]
    return [lod1 + footing, lod1, stem, stem]


# ---------------------------------------------------------------------------
# Dips (kerb ramp, driveway apron): metres to lower a point at (along s, across y)
# ---------------------------------------------------------------------------
def _smooth(t):
    t = min(1.0, max(0.0, t))
    return t * t * (3.0 - 2.0 * t)


def _top_weight(z):
    """The dip moves the walking surface, not the buried base."""
    return min(1.0, max(0.0, (z - P[0][1]) / (TOP - P[0][1])))


def apron_dip(s, y, length=APRON_LEN):
    return ks.ROAD_EDGE_DROP_M * (1.0 - ks._dip_blend(y)) * ks._crossing_factor(s, length / 2, length / 2 - APRON_LIP)


def ramp_dip(s, y):
    along = 1.0 - _smooth((abs(s - RAMP_LEN / 2) - RAMP_LANDING / 2) / RAMP_FLARE)
    across = 1.0 - _smooth((y - KERB_W) / RAMP_REACH)
    return ks.ROAD_EDGE_DROP_M * along * across


# ---------------------------------------------------------------------------
# Paths: (length, at(s) -> (px, py, nx, ny)); n is the left (lot-side) normal, build frame +X forward
# ---------------------------------------------------------------------------
def path_straight(length):
    return length, lambda s: (s, 0.0, 0.0, 1.0)


def path_arc(r, turn):
    """turn +1: left, lot inside the arc (CornerOut, block corner); -1: right, road inside (CornerIn)."""
    def at(s):
        th = s / r
        return r * math.sin(th), turn * r * (1.0 - math.cos(th)), -turn * math.sin(th), math.cos(th)
    return r * math.pi / 2, at


def sweep(loop, length, at, n, dip):
    rows = []
    for i in range(n + 1):
        s = length * i / n
        px, py, nx, ny = at(s)
        col = []
        for y, z in loop:
            z -= dip(s, y) * _top_weight(z) if dip else 0.0
            x_b, y_b = px + nx * y, py + ny * y
            col.append((y_b, -x_b, z))  # build frame -> Blender (forward -Y)
        rows.append(col)
    return rows


# ---------------------------------------------------------------------------
# Mesh building
# ---------------------------------------------------------------------------
def build_object(name, sections, coll, mats):
    """sections: [rows]; each a closed loop swept along the rows, capped at both ends, material = index."""
    verts, faces, fmat, ends = [], [], [], []
    for mi, rows in enumerate(sections):
        m, base = len(rows[0]), len(verts)
        for col in rows:
            verts.extend(col)
        for i in range(len(rows) - 1):
            for j in range(m):
                a, b = base + i * m + j, base + i * m + (j + 1) % m
                faces.append((a, b, b + m, a + m))
                fmat.append(mi)
        last = base + (len(rows) - 1) * m
        faces += [tuple(range(base + m - 1, base - 1, -1)), tuple(range(last, last + m))]
        fmat += [mi, mi]
        ends.append((base, last, m))
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(verts, [], faces)
    for poly, mi in zip(mesh.polygons, fmat):
        poly.material_index = mi
    if mesh.validate(verbose=False):
        raise ValueError(f"Blender had to repair {name}")
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(mesh)
    bm.free()
    for mat in mats:
        mesh.materials.append(mat)
    if mats:
        ck.box_project_uvs(mesh)
    obj = bpy.data.objects.new(name, mesh)
    coll.objects.link(obj)
    mesh.calc_loop_triangles()
    return obj, len(mesh.loop_triangles), ends


# ---------------------------------------------------------------------------
# End check: read the real mesh ends back and compare with the family profile
# ---------------------------------------------------------------------------
def _seg_dist(p, a, b):
    ax, az, bx, bz = a[0], a[1], b[0], b[1]
    dx, dz = bx - ax, bz - az
    t = 0.0 if dx == dz == 0 else max(0.0, min(1.0, ((p[0] - ax) * dx + (p[1] - az) * dz) / (dx * dx + dz * dz)))
    return math.hypot(p[0] - ax - t * dx, p[1] - az - t * dz)


def _loop_dist(p, loop):
    return min(_seg_dist(p, loop[k], loop[(k + 1) % len(loop)]) for k in range(len(loop)))


def end_error(mesh, start, m, frame, loop):
    """Off-plane distance plus two-way distance between the end section and the canonical loop."""
    px, py, nx, ny = frame
    worst, sec = 0.0, []
    for k in range(start, start + m):
        xb, yb, z = mesh.vertices[k].co
        dx, dy = -yb - px, xb - py  # Blender -> build frame
        worst = max(worst, abs(dx * ny - dy * nx))
        sec.append((dx * nx + dy * ny, z))
    return max([worst] + [_loop_dist(q, loop) for q in sec] + [_loop_dist(q, sec) for q in loop])


def grid_error(frame):
    """End of a piece must land on the 2 m grid, facing along an axis."""
    px, py, nx, ny = frame
    off = max(abs(v - MODULE * round(v / MODULE)) for v in (px, py))
    return max(off, min(abs(nx), abs(ny)))


def self_test():
    loop = kerb_loops()[0]
    assert _loop_dist((0.2, TOP), loop) < 1e-9 and _loop_dist((0.2, TOP + 0.01), loop) > 0.009
    for r in CORNER_RADII:
        assert grid_error(path_arc(r, 1)[1](r * math.pi / 2)) < 1e-9
    assert grid_error((1.0, 0.0, 0.0, 1.0)) == 1.0
    for n in (APRON_LEN, 6.0):
        assert apron_dip(0.0, 0.0, n) == 0.0 and abs(apron_dip(n / 2, 0.0, n) - ks.ROAD_EDGE_DROP_M) < 1e-9
    assert ramp_dip(0.0, 0.0) == 0.0 and ramp_dip(RAMP_LEN / 2, KERB_W + RAMP_REACH) == 0.0


# ---------------------------------------------------------------------------
# Pieces
# ---------------------------------------------------------------------------
def piece_table():
    kerb, path = ("kerb", kerb_loops()), ("footpath", footpath_loops())
    t = []

    def add(name, role, route, sections, dip=None, replaces=None):
        t.append({"name": name, "role": role, "route": route, "sections": sections, "dip": dip,
                  "replaces": replaces})

    for fam in (kerb, path):
        cap = fam[0].capitalize()
        add(f"SM_{cap}_Straight_02", "straight", path_straight(MODULE), [fam])
        for r in CORNER_RADII:
            add(f"SM_{cap}_CornerOut_R{r:02.0f}", "corner_out", path_arc(r, 1), [fam])
            add(f"SM_{cap}_CornerIn_R{r:02.0f}", "corner_in", path_arc(r, -1), [fam])
    for name, role, length, dip in (("SM_KerbRamp_04", "ramp", RAMP_LEN, ramp_dip),
                                    ("SM_DrivewayApron_10", "apron", APRON_LEN, apron_dip),
                                    ("SM_DrivewayApron_06", "apron", 6.0, lambda s, y: apron_dip(s, y, 6.0))):
        n = int(length / MODULE)
        add(name, role, path_straight(length), [kerb, path], dip,
            {"SM_Kerb_Straight_02": n, "SM_Footpath_Straight_02": n})
    for h in WALL_HEIGHTS:
        wall = ("wall", wall_loops(h))
        add(f"SM_RetWall_Straight_H{h}", "straight", path_straight(MODULE), [wall])
        add(f"SM_RetWall_CornerOut_H{h}", "corner_out", path_arc(WALL_R, 1), [wall])
        add(f"SM_RetWall_CornerIn_H{h}", "corner_in", path_arc(WALL_R, -1), [wall])
    for h in WALL_HEAVY:
        add(f"SM_RetWall_Straight_H{h}", "straight", path_straight(MODULE), [("wall", wall_loops(h))])
    return t


def build_piece(p, coll, mats):
    length, at = p["route"]
    dense = p["role"] != "straight"
    root = bpy.data.objects.new(p["name"], None)
    coll.objects.link(root)
    tris, worst, lod0 = {}, grid_error(at(length)), None
    levels = [(lod, step, per, i) for i, (lod, step, per) in enumerate(LODS)] + [("Collider", COLLIDER_STEP, 1, 3)]
    for lod, step, per, li in levels:
        n = max(1, round(length / step)) if dense else 1
        secs = []
        for _, loops in p["sections"]:
            loop = loops[li]
            if p["dip"] and per > 1:
                loop = ks._resample(loop + [loop[0]], per)[:-1]
            secs.append(sweep(loop, length, at, n, p["dip"]))
        use = [] if lod == "Collider" else [mats[fam] for fam, _ in p["sections"]]
        obj, tris[lod], ends = build_object(f"{p['name']}_{lod}", secs, coll, use)
        obj.parent = root
        for (_, loops), (s0, s1, m) in zip(p["sections"], ends):
            worst = max(worst, end_error(obj.data, s0, m, at(0.0), loops[li]),
                        end_error(obj.data, s1, m, at(length), loops[li]))
        lod0 = lod0 or obj
    return root, lod0, tris, worst


def manifest_entry(p, fbx, tris, err):
    length, at = p["route"]
    px, py, nx, ny = at(length)
    turn = {"corner_out": "left", "corner_in": "right"}.get(p["role"], "none")
    pts = [(round(q[0], 4), round(q[1], 4)) for _, loops in p["sections"] for q in loops[0]]
    return {"name": p["name"], "kind": p["name"], "family": "+".join(f for f, _ in p["sections"]),
            "role": p["role"], "fbx": os.path.basename(fbx), "length_m": round(length, 4),
            "end_unity": [round(-py, 4) + 0.0, 0.0, round(px, 4) + 0.0], "end_turn": turn,
            "end_yaw_unity_deg": {"left": -90, "right": 90, "none": 0}[turn],
            "across_m": [min(q[0] for q in pts), max(q[0] for q in pts)],
            "height_m": [min(q[1] for q in pts), max(q[1] for q in pts)],
            "materials": [MATS[f][0] for f, _ in p["sections"]], "replaces": p["replaces"],
            "tris": tris, "seam_err_m": round(err, 9)}


# ---------------------------------------------------------------------------
# Preview: one tile per piece (LOD0) plus a street corner and wall runs
# ---------------------------------------------------------------------------
def _chain(coll, lookup, ends, start, steps):
    x, y, h = start
    for names in steps:
        for nm in names:
            o = lookup[nm].copy()
            o.parent, o.hide_render = None, False
            o.location, o.rotation_euler = (y, -x, 0.0), (0.0, 0.0, h)  # build frame -> Blender
            coll.objects.link(o)
        ex, ey, dh = ends[names[0]]
        x, y, h = x + ex * math.cos(h) - ey * math.sin(h), y + ex * math.sin(h) + ey * math.cos(h), h + dh


def preview(built, ends, out_dir):
    ckp.COLS, ckp.VIEW, ckp.DEFAULT_VIEW = COLS, {}, (-1.0, 0.45, 0.8)
    os.makedirs(out_dir, exist_ok=True)
    sc, cam, label = ckp._setup()
    tiles = ckp._tiles(sc, cam, label, built, ("street",), out_dir)
    label.hide_render = True
    for o in sc.objects:
        if o.type == "MESH":
            o.hide_render = True
    coll = bpy.data.collections.new("preview_assembly")
    sc.collection.children.link(coll)
    lookup = {b[0]: b[3] for b in built}
    kf = ("SM_Kerb_Straight_02", "SM_Footpath_Straight_02")
    out6 = ("SM_Kerb_CornerOut_R06", "SM_Footpath_CornerOut_R06")
    _chain(coll, lookup, ends, (-24.0, 0.0, 0.0),
           [kf, kf, ("SM_DrivewayApron_10",), kf, kf, ("SM_KerbRamp_04",), out6, kf, kf, kf, kf])
    wall = [("SM_RetWall_Straight_H2",)]
    _chain(coll, lookup, ends, (-24.0, 8.0, 0.0), wall * 3 + [("SM_RetWall_CornerOut_H2",)] + wall * 2)
    _chain(coll, lookup, ends, (-12.0, 8.0, 0.0), [("SM_RetWall_Straight_H1",)] * 2 + [("SM_RetWall_CornerIn_H1",)])
    _chain(coll, lookup, ends, (-4.0, 8.0, 0.0), [("SM_RetWall_Straight_H3",)] * 2)
    me = bpy.data.meshes.new("preview_ground")
    me.from_pydata([(-40, -40, -0.002), (40, -40, -0.002), (40, 60, -0.002), (-40, 60, -0.002)], [], [(0, 1, 2, 3)])
    me.materials.append(ckp._material("preview_asphalt", (0.09, 0.09, 0.1)))
    coll.objects.link(bpy.data.objects.new("preview_ground", me))
    views = []
    for i, (target, offset) in enumerate(((Vector((6, 10, 0)), Vector((-30, 14, 24))),
                                          (Vector((0.8, 4, 0)), Vector((-5, 3.5, 1.5))))):  # low on the kerb ramp
        ckp._perspective(cam, target, offset)
        views.append(os.path.join(out_dir, "assembly_%d.png" % i))
        ckp._render(sc, views[-1], ckp.ASSEMBLY)
    sheet = os.path.join(out_dir, "street-edge-kit-sheet.png")
    ckp._composite(tiles, views, sheet)


# ---------------------------------------------------------------------------
# Main
# ---------------------------------------------------------------------------
def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out = argv[argv.index("--out") + 1] if "--out" in argv else r"A:\ZomberaTemp\street-edge-kit"
    return out, "--preview" in argv


def main():
    out_dir, want_preview = parse_args()
    self_test()
    os.makedirs(out_dir, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    coll = bpy.context.scene.collection
    mats = {fam: ckp._material(*spec) for fam, spec in MATS.items()}
    manifest, built, ends, worst = [], [], {}, 0.0
    for p in piece_table():
        root, lod0, tris, err = build_piece(p, coll, mats)
        worst = max(worst, err)
        fbx = ck.export_fbx(root, out_dir)
        manifest.append(manifest_entry(p, fbx, tris, err))
        built.append((p["name"], p["role"], "street", lod0, tris))
        length, at = p["route"]
        px, py, nx, ny = at(length)
        ends[p["name"]] = (px, py, math.atan2(-nx, ny))
        print("PIECE %-28s LOD0=%5d LOD1=%5d LOD2=%5d Collider=%4d seam=%.2e"
              % (p["name"], tris["LOD0"], tris["LOD1"], tris["LOD2"], tris["Collider"], err))
    with open(os.path.join(out_dir, "kit-manifest.json"), "w") as fh:
        json.dump({"kit": "street-edge", "module_m": MODULE, "kerb_top_m": TOP, "kerb_width_m": KERB_W,
                   "frame": "pivot = start of road-edge line at asphalt top; Unity forward +Z, lot -X, road +X",
                   "pieces": manifest}, fh, indent=2)
    seam_ok = worst < SEAM_TOL
    print("SEAM_CHECK %s worst=%.2e tol=%.0e" % ("PASS" if seam_ok else "FAIL", worst, SEAM_TOL))
    print("KIT_PIECES=%d" % len(manifest))
    print("KIT_OUT=" + out_dir)
    if want_preview:
        preview(built, ends, os.path.join(out_dir, "preview"))
    if not seam_ok:
        raise SystemExit(1)
    print("KIT_DONE")


if __name__ == "__main__":
    main()
