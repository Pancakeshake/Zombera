"""Procedural modular cliff kit for Zombera (sibling of riprap_kit.py, headless).

  blender --background --factory-startup --threads 4 --python scripts/blender/cliff_kit.py -- \
      --out A:/ZomberaTemp/cliff-kit [--seed 4100] [--families cliff,foreshore,rocks] [--preview]

Tiling contract
---------------
Every face is a sheet displaced horizontally (along the air-side normal) from a path line. The
displacement is SHARED(u, z) + weight * interior, where SHARED is periodic in W along the path and
in STACK_PERIOD up the face, and weight is 0 on every border. So every border carries the same
profile: any piece meets any other side by side, and any height stacks on any height.
Corners are paths that turn 90 degrees; they span 2W of face, so their ends sit on the grid.
Overhang: sides and top tile, bottom does not (ground row only). Cap: its front row is the face top
edge. Talus: tiles side by side. Flat shading keeps the faceted riprap look and hides normal seams.

Frames (Blender; FBX maps Blender -Y to Unity +Z and +X to Unity -X):
  straight/overhang: bottom-centre of the face line, face along X, air at -Y, rock at +Y.
  corners: origin at the grid corner; leg 1 runs (-W,0)->(0,0), leg 2 to (0,+W) outer / (0,-W) inner.
  cap: front-edge centre at the cliff top, runs back to +Y. talus: face-foot centre, runs out to -Y.
UVs are box-projected in world units like riprap (triplanar-friendly); no metallic.

The face/noise/builder code lives in cliff_kit_faces.py; this module keeps Blender plumbing,
export, manifest and the seam check.
"""

import importlib
import json
import os
import sys

import bpy

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import cliff_kit_faces as faces  # noqa: E402 - needs the sibling on sys.path

# ---------------------------------------------------------------------------
# Configuration
# ---------------------------------------------------------------------------
W, STACK_PERIOD = faces.W, faces.STACK_PERIOD
LODS = (("LOD0", 0.4), ("LOD1", 0.8), ("LOD2", 1.6))  # grid step (m); LOD0 ~12.5 tris/m2, riprap clusters 9-27
COLLIDER_STEP = 2.0
UV_SCALE = 1.0                   # metres per UV tile, same as riprap
SEAM_TOL = 1e-5
MATERIAL = "M_CliffRock"
FAMILIES = ("cliff", "foreshore", "rocks")


# ---------------------------------------------------------------------------
# Seam self-check on the LOD0 grids (the exact numbers that go into the meshes)
# ---------------------------------------------------------------------------
def _border_err(v, at_s, expect):
    (px, py), (nx, ny) = at_s
    ox, oy = v[0] - px, v[1] - py
    return max(abs(ox * -ny + oy * nx), abs(ox * nx + oy * ny - expect))  # off the end plane, profile error


def _column_err(got, ref, at_got, at_ref):
    """Compare two vertical columns in their own path frames: (tangent, normal, z)."""
    worst = 0.0

    def local(v, at_s):
        (px, py), (nx, ny) = at_s
        ox, oy = v[0] - px, v[1] - py
        return ox * -ny + oy * nx, ox * nx + oy * ny, v[2]

    for a, b in zip(got, ref):
        la, lb = local(a, at_got), local(b, at_ref)
        worst = max(worst, abs(la[0] - lb[0]), abs(la[1] - lb[1]), abs(la[2] - lb[2]))
    return worst


def seam_errors(role, span, height, rows, step):
    worst = 0.0
    if role in ("cap", "talus"):
        for a, b in zip(rows[0], rows[-1]):
            worst = max(worst, abs(b[0] - a[0] - W), abs(b[1] - a[1]), abs(b[2] - a[2]))
        if role == "cap":
            for i, col in enumerate(rows):
                worst = max(worst, abs(col[0][1] + faces.shared(span * i / (len(rows) - 1), 0.0)), abs(col[0][2]))
        return worst
    if role in ("cap_corner_out", "cap_corner_in"):
        sigma = 1 if role == "cap_corner_out" else -1
        at, length = faces.path_corner(sigma)
        nu = len(rows) - 1
        for i, col in enumerate(rows):  # front row = the matching corner's top edge
            u = span * i / nu
            worst = max(worst, _border_err(col[0], at(u * length / span), faces.shared(u, 0.0)))
        ref = faces._cap(faces.SEED + 500)(step)
        ref_at, _ = faces.path_straight(W)
        worst = max(worst, _column_err(rows[0], ref[0], at(0.0), ref_at(0.0)))
        worst = max(worst, _column_err(rows[-1], ref[-1], at(length), ref_at(W)))
        return worst
    if role in ("talus_corner_out", "talus_corner_in"):
        sigma = 1 if role == "talus_corner_out" else -1
        at, length = faces.path_corner(sigma)
        ref = faces._talus(faces.SEED + 600)(step)
        ref_at, _ = faces.path_straight(W)
        worst = max(worst, _column_err(rows[0], ref[0], at(0.0), ref_at(0.0)))
        worst = max(worst, _column_err(rows[-1], ref[-1], at(length), ref_at(W)))
        return worst
    at, length = faces.path_straight(span) if role in ("straight", "overhang", "cliff_end") \
        else faces.path_corner(1 if role == "corner_out" else -1)
    for col, s in ((rows[0], 0.0), (rows[-1], length)):
        for v in col:
            worst = max(worst, _border_err(v, at(s), faces.shared(0.0, v[2])))
    nu = len(rows) - 1
    for i, col in enumerate(rows):
        u = span * i / nu
        if role == "overhang":
            ends = (col[-1],)          # top tiles; bottom is the ground row
        elif role == "cliff_end":
            ends = (col[0],)           # free top tapers, only the bottom tiles
        else:
            ends = (col[0], col[-1])
        for v in ends:
            worst = max(worst, _border_err(v, at(u * length / span), faces.shared(u, 0.0)))
    return worst


# ---------------------------------------------------------------------------
# Blender plumbing
# ---------------------------------------------------------------------------
def ensure_material():
    mat = bpy.data.materials.get(MATERIAL) or bpy.data.materials.new(MATERIAL)
    try:
        mat.use_nodes = True
    except AttributeError:
        pass
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.40, 0.38, 0.35, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.92
    bsdf.inputs["Metallic"].default_value = 0.0
    return mat


def box_project_uvs(mesh):
    """Per-face projection along the dominant normal axis, in world units (copied from riprap_kit)."""
    layer = mesh.uv_layers.new(name="UVMap")
    for poly in mesh.polygons:
        ax, ay, az = (abs(c) for c in poly.normal)
        for li in poly.loop_indices:
            co = mesh.vertices[mesh.loops[li].vertex_index].co
            u, v = (co.x, co.y) if az >= ax and az >= ay else ((co.x, co.z) if ay >= ax else (co.y, co.z))
            layer.data[li].uv = (u / UV_SCALE, v / UV_SCALE)


def mesh_to_object(verts, faces_, smooth, name, coll, mat):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(verts, [], faces_)
    mesh.validate(verbose=False)
    if mat is not None:
        box_project_uvs(mesh)
        mesh.materials.append(mat)
    for poly in mesh.polygons:
        poly.use_smooth = smooth
    obj = bpy.data.objects.new(name, mesh)
    coll.objects.link(obj)
    return obj, sum(len(poly.vertices) - 2 for poly in mesh.polygons)


def rows_to_object(rows, name, coll, mat):
    nz = len(rows[0])
    verts = [v for col in rows for v in col]
    quads = [(i * nz + j, (i + 1) * nz + j, (i + 1) * nz + j + 1, i * nz + j + 1)
             for i in range(len(rows) - 1) for j in range(nz - 1)]
    return mesh_to_object(verts, quads, False, name, coll, mat)


def obj_dims(obj):
    co = [v.co for v in obj.data.vertices]
    return [round(max(c[i] for c in co) - min(c[i] for c in co), 3) for i in range(3)]


def export_fbx(root, out_dir):
    bpy.ops.object.select_all(action="DESELECT")
    root.select_set(True)
    for child in root.children:
        child.select_set(True)
    bpy.context.view_layer.objects.active = root
    path = os.path.join(out_dir, root.name + ".fbx")
    bpy.ops.export_scene.fbx(
        filepath=path, use_selection=True, global_scale=1.0, apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y",
        object_types={"EMPTY", "MESH"}, use_mesh_modifiers=False, mesh_smooth_type="OFF",
        bake_anim=False, embed_textures=False, path_mode="AUTO",
    )
    return path


# ---------------------------------------------------------------------------
# Build + manifest
# ---------------------------------------------------------------------------
def _entry(name, role, family, fbx, dims, tris, **extra):
    entry = {"name": name, "kind": name, "role": role, "family": family,
             "fbx": os.path.basename(fbx), "dims_m": dims, "tris": tris}
    entry.update(extra)
    return entry


def _build_cliff(coll, mat, out_dir):
    manifest, built, worst = [], [], 0.0
    for name, role, span, height, build in faces.piece_table():
        root = bpy.data.objects.new(name, None)
        coll.objects.link(root)
        tris, lod0, err = {}, None, 0.0
        for lod, step in LODS:
            rows = build(step)
            obj, tris[lod] = rows_to_object(rows, "%s_%s" % (name, lod), coll, mat)
            obj.parent = root
            if lod == "LOD0":
                lod0 = obj
                err = seam_errors(role, span, height, rows, step)
                worst = max(worst, err)
        col_obj, tris["Collider"] = rows_to_object(build(COLLIDER_STEP), name + "_Collider", coll, None)
        col_obj.parent = root
        fbx = export_fbx(root, out_dir)
        manifest.append(_entry(name, role, "cliff", fbx, obj_dims(lod0), tris,
                               width_m=span, height_m=height, seam_err_m=round(err, 7),
                               stacks=role in ("straight", "corner_out", "corner_in"),
                               on_ground_only=role == "overhang"))
        built.append((name, role, "cliff", lod0, tris))
        print("PIECE %-24s %-10s LOD0=%5d LOD1=%5d LOD2=%4d Collider=%4d seam=%.2e"
              % (name, role, tris["LOD0"], tris["LOD1"], tris["LOD2"], tris["Collider"], err))
    return manifest, built, worst


def _load_family(family):
    try:
        return importlib.import_module("rock_kit_" + family)
    except ImportError as exc:
        print("SKIP_FAMILY %s (%s)" % (family, exc))
        return None


def _build_family(family, coll, mat, out_dir, seed):
    module = _load_family(family)
    if module is None:
        return [], []
    manifest, built = [], []
    for piece in module.pieces(seed):
        name, role = piece["name"], piece["role"]
        fam = piece.get("family", family)
        root = bpy.data.objects.new(name, None)
        coll.objects.link(root)
        tris, lod0 = {}, None
        for lod in ("LOD0", "LOD1", "LOD2", "Collider"):
            verts, fcs, smooth = piece["build"](lod)
            use_mat = mat if lod != "Collider" else None
            obj, tris[lod] = mesh_to_object(verts, fcs, smooth, "%s_%s" % (name, lod), coll, use_mat)
            obj.parent = root
            if lod == "LOD0":
                lod0 = obj
        fbx = export_fbx(root, out_dir)
        dims = obj_dims(lod0)
        manifest.append(_entry(name, role, fam, fbx, dims, tris, width_m=dims[0], height_m=dims[2],
                               stacks=False, on_ground_only=False))
        built.append((name, role, fam, lod0, tris))
        print("PIECE %-24s %-10s LOD0=%5d LOD1=%5d LOD2=%4d Collider=%4d seam=0.00e+00"
              % (name, role, tris["LOD0"], tris["LOD1"], tris["LOD2"], tris["Collider"]))
    return manifest, built


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out = argv[argv.index("--out") + 1] if "--out" in argv else r"A:\ZomberaTemp\cliff-kit"
    seed = int(argv[argv.index("--seed") + 1]) if "--seed" in argv else faces.SEED
    families = list(FAMILIES)
    if "--families" in argv:
        families = [f.strip() for f in argv[argv.index("--families") + 1].split(",") if f.strip()]
    return out, seed, "--preview" in argv, families


def main():
    out_dir, seed, preview, families = parse_args()
    faces.set_seed(seed)
    os.makedirs(out_dir, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    coll = bpy.context.scene.collection
    mat = ensure_material()
    manifest, built, worst = [], [], 0.0
    if "cliff" in families:
        m, b, worst = _build_cliff(coll, mat, out_dir)
        manifest += m
        built += b
    for family in ("foreshore", "rocks"):
        if family in families:
            m, b = _build_family(family, coll, mat, out_dir, seed)
            manifest += m
            built += b
    with open(os.path.join(out_dir, "kit-manifest.json"), "w") as fh:
        json.dump({"kit": "cliff", "seed": seed, "module_width_m": W, "stack_period_m": STACK_PERIOD,
                   "frames": "Blender: face air side -Y (Unity +Z); corners leg (-W,0)->(0,0)->(0,+W outer|-W inner)"
                             " = Unity legs +X and -Z (outer) | +Z (inner); stack +H; side by side +-W",
                   "pieces": manifest}, fh, indent=2)
    seam_ok = worst <= SEAM_TOL
    if "cliff" in families:
        print("SEAM_CHECK %s worst=%.2e tol=%.0e" % ("PASS" if seam_ok else "FAIL", worst, SEAM_TOL))
    print("KIT_PIECES=%d" % len(manifest))
    print("KIT_OUT=" + out_dir)
    if preview:
        import cliff_kit_preview  # noqa: E402 - sibling script, only needed for renders
        cliff_kit_preview.render(built, os.path.join(out_dir, "preview"))
    if not seam_ok:
        raise SystemExit(1)
    print("KIT_DONE")


if __name__ == "__main__":
    main()
