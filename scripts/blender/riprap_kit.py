"""Procedural riprap (blasted-rock revetment) library for Zombera.

Runs inside Blender via the MCP bridge:
    python scripts/blender_mcp_client.py exec --file scripts/blender/riprap_kit.py

Why convex hulls
----------------
Blasted quarry rock is defined by FLAT facets and SHARP edges. Smooth noise blobs
cannot produce that. A convex hull of jittered points produces exactly flat
n-gon facets natively, so it is the correct primitive here. Steps:

  1. 14-22 points on a radius-jittered, anisotropically scaled sphere
  2. convex_hull -> flat faceted solid
  3. nudge a subset of hull verts inward -> breaks perfect convexity (real rock
     has concavities); safe, since moving hull verts inward can never self-intersect
  4. bevel edges -> chamfers catch light and read as weathered stone
  5. triangulate + flat shade (smooth shading would erase the facets entirely)

Placement contract
------------------
Every asset has its origin at the BASE CENTRE: XY bounding-box centre, min Z
exactly 0. Rocks therefore drop onto terrain without floating, and Unity scatter
can simply sink them ~10% to bury the base.

UVs are BOX-PROJECTED IN WORLD UNITS (UV_SCALE metres per UV tile), not
normalised 0..1 per rock. That keeps texel density identical across a 1.78 m
wedge and a 0.68 m shard, which a per-rock 0..1 unwrap would destroy.

Clusters are pre-fused piles of 4-6 rocks in one mesh, to cut instance count on
long shoreline runs where individual rocks are not individually readable.
"""

import math
import os
import random

import bmesh
import bmesh.types
import bpy
from mathutils import Matrix, Vector

# --------------------------------------------------------------------------
# Configuration
# --------------------------------------------------------------------------
OUT_DIR = r"A:\Zombera\Assets\01_Game\02_World\Terrain\Meshes"
BLEND_PATH = r"A:\Zombera\artifacts\blender\riprap_kit.blend"
COLLECTION = "RIPRAP_KIT"
MATERIAL = "M_Riprap"

UV_SCALE = 1.0          # metres per UV tile -> consistent texel density
# Fewer hull points => fewer, LARGER flat planes. Blasted rock reads as roughly
# 6-10 big facets, so a dense hull looks like a faceted gem instead of stone.
HULL_POINTS = (9, 15)
RADIUS_JITTER = (-0.30, 0.16)
CONCAVE_CHANCE = 0.45
CONCAVE_DEPTH = (0.04, 0.14)
BEVEL_FRACTION = 0.022   # of max dimension; small, to keep edges crisp
TILT_DEGREES = 8.0

# name, target max-dimension (m), style, seed.
# Real riprap boulders top out around 1.5 m; oversizing this class makes the
# pile read as broken concrete pavement rather than stone.
ROCKS = (
    ("Rock_L_Block_A", 1.35, "block", 1001),
    ("Rock_L_Slab_A", 1.20, "slab", 1002),
    ("Rock_L_Wedge_A", 1.50, "wedge", 1003),
    ("Rock_L_Boulder_A", 1.10, "boulder", 1004),
    ("Rock_M_Block_B", 0.85, "block", 1005),
    ("Rock_M_Slab_B", 0.72, "slab", 1006),
    ("Rock_M_Wedge_B", 0.82, "wedge", 1007),
    ("Rock_M_Shard_A", 0.62, "shard", 1008),
    # Small filler class. Riprap packs its voids with smaller stone; without
    # these the wall reads as a sparse line rather than a dense berm.
    ("Rock_S_Block_C", 0.40, "block", 1009),
    ("Rock_S_Wedge_C", 0.46, "wedge", 1010),
    ("Rock_S_Slab_C", 0.34, "slab", 1011),
)

#          sx     sy     sz    taper
STYLES = {
    "block": (1.00, 0.80, 0.62, 0.06),
    "slab": (1.00, 0.72, 0.44, 0.12),
    "wedge": (1.00, 0.88, 0.66, 0.42),
    "boulder": (0.90, 1.00, 0.58, 0.10),
    "shard": (0.52, 1.00, 0.48, 0.34),
}

# name, target footprint (m), rock count, seed
CLUSTERS = (
    ("RockCluster_A", 2.8, 4, 5001),
    ("RockCluster_B", 3.5, 5, 5002),
    ("RockCluster_C", 4.2, 6, 5003),
)

BEVEL_FAILURES = []


# --------------------------------------------------------------------------
# Rock construction
# --------------------------------------------------------------------------
def _delete_hull_leftovers(bm, hull):
    """Remove interior/unused geometry left by convex_hull.

    convex_hull's result lists can repeat the same element (which makes
    bmesh.ops.delete raise "used multiple times"), and `geom_unused` mixes verts
    with edges, so elements are de-duplicated by identity and deleted per type.
    """
    unique = {}
    for el in list(hull.get("geom_unused", [])) + list(hull.get("geom_interior", [])):
        unique[id(el)] = el

    doomed_verts = [e for e in unique.values()
                    if isinstance(e, bmesh.types.BMVert) and e.is_valid]
    if doomed_verts:
        bmesh.ops.delete(bm, geom=doomed_verts, context="VERTS")

    holes = [f for f in hull.get("geom_holes", []) if getattr(f, "is_valid", False)]
    if holes:
        bmesh.ops.delete(bm, geom=holes, context="FACES")


def _rock_bmesh(seed, style, bevel=True):
    """Angular blasted-rock bmesh, unit-ish scale, centred on its own bounds."""
    rng = random.Random(seed)
    sx, sy, sz, taper = STYLES[style]

    bm = bmesh.new()
    count = rng.randint(*HULL_POINTS)
    pts = []
    for _ in range(count):
        while True:
            d = Vector((rng.uniform(-1.0, 1.0), rng.uniform(-1.0, 1.0),
                        rng.uniform(-1.0, 1.0)))
            if d.length > 1e-5:
                break
        d.normalize()
        r = 1.0 + rng.uniform(*RADIUS_JITTER)
        z = d.z
        shrink = 1.0 - taper * (z + 1.0) * 0.5      # taper toward +Z
        pts.append(Vector((d.x * r * sx * shrink,
                           d.y * r * sy * shrink,
                           d.z * r * sz)))

    for p in pts:
        bm.verts.new(p)
    bm.verts.ensure_lookup_table()

    hull = bmesh.ops.convex_hull(bm, input=list(bm.verts), use_existing_faces=False)
    _delete_hull_leftovers(bm, hull)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()

    # break perfect convexity: hull verts moved inward cannot self-intersect
    for v in bm.verts:
        if rng.random() < CONCAVE_CHANCE:
            v.co *= 1.0 - rng.uniform(*CONCAVE_DEPTH)

    # a little tilt so rocks do not all sit dead flat
    bm.transform(Matrix.Rotation(math.radians(rng.uniform(-TILT_DEGREES, TILT_DEGREES)),
                                 4, "X"))
    bm.transform(Matrix.Rotation(math.radians(rng.uniform(-TILT_DEGREES, TILT_DEGREES)),
                                 4, "Y"))

    if bevel:
        _bevel(bm, style)

    bmesh.ops.triangulate(bm, faces=list(bm.faces))
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    return bm


def _bm_dimensions(bm):
    """BMesh has no .dimensions, so measure the bounding box directly."""
    xs = [v.co.x for v in bm.verts]
    ys = [v.co.y for v in bm.verts]
    zs = [v.co.z for v in bm.verts]
    if not xs:
        return Vector((0.0, 0.0, 0.0))
    return Vector((max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs)))


def _bevel(bm, style):
    """Chamfer edges so facets catch light; a bevel that bites nothing is a failure.

    bmesh.ops.bevel does not raise when it cannot bite (offset clamped away by
    clamp_overlap, degenerate edges) - it returns no new faces - so the face count is
    compared before and after and a no-op is recorded, not passed off as success.
    """
    bm.faces.ensure_lookup_table()
    dim = max(_bm_dimensions(bm)) or 1.0
    offset = dim * BEVEL_FRACTION
    faces_before = len(bm.faces)
    try:
        bmesh.ops.bevel(
            bm,
            geom=list(bm.edges) + list(bm.verts),
            offset=offset,
            offset_type="OFFSET",
            segments=1,
            profile=0.5,
            affect="EDGES",
            clamp_overlap=True,
        )
    except Exception as exc:  # noqa: BLE001 - record and keep the rock un-bevelled
        BEVEL_FAILURES.append("%s: %s" % (style, exc))
        return

    if len(bm.faces) <= faces_before:
        BEVEL_FAILURES.append(
            "%s: bevel produced no geometry (offset=%.5f, faces %d -> %d)"
            % (style, offset, faces_before, len(bm.faces)))


def _normalize(bm, target_size):
    """Scale to target max dimension and put the origin at the base centre."""
    dims = _bm_dimensions(bm)
    biggest = max(dims.x, dims.y, dims.z) or 1.0
    factor = target_size / biggest
    bmesh.ops.scale(bm, vec=Vector((factor, factor, factor)), verts=list(bm.verts))

    xs = [v.co.x for v in bm.verts]
    ys = [v.co.y for v in bm.verts]
    zs = [v.co.z for v in bm.verts]
    shift = Vector((-(min(xs) + max(xs)) * 0.5,
                    -(min(ys) + max(ys)) * 0.5,
                    -min(zs)))
    bmesh.ops.translate(bm, vec=shift, verts=list(bm.verts))


def _append(dst, src, matrix):
    """Copy src geometry into dst under matrix (src must be triangulated)."""
    vmap = {}
    for v in src.verts:
        vmap[v] = dst.verts.new(matrix @ v.co)
    dst.verts.ensure_lookup_table()
    for f in src.faces:
        try:
            dst.faces.new([vmap[v] for v in f.verts])
        except ValueError:
            pass  # duplicate/reversed face where rocks overlap; harmless


# --------------------------------------------------------------------------
# Blender object plumbing
# --------------------------------------------------------------------------
def ensure_collection(name):
    coll = bpy.data.collections.get(name)
    if coll is None:
        coll = bpy.data.collections.new(name)
        bpy.context.scene.collection.children.link(coll)
    return coll


def ensure_material():
    mat = bpy.data.materials.get(MATERIAL)
    if mat is None:
        mat = bpy.data.materials.new(MATERIAL)
        mat.use_nodes = True
        bsdf = mat.node_tree.nodes.get("Principled BSDF")
        if bsdf:
            bsdf.inputs["Base Color"].default_value = (0.42, 0.43, 0.44, 1.0)
            bsdf.inputs["Roughness"].default_value = 0.85
    return mat


def _drop_existing(name):
    old = bpy.data.objects.get(name)
    if old is not None:
        data = old.data
        bpy.data.objects.remove(old, do_unlink=True)
        if data is not None and data.users == 0:
            bpy.data.meshes.remove(data)


def box_project_uvs(mesh, scale):
    """Per-face projection along the dominant normal axis, in world units."""
    layer = mesh.uv_layers.new(name="UVMap")
    for poly in mesh.polygons:
        n = poly.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        for li in poly.loop_indices:
            co = mesh.vertices[mesh.loops[li].vertex_index].co
            if az >= ax and az >= ay:
                u, v = co.x, co.y
            elif ax >= ay:
                u, v = co.y, co.z
            else:
                u, v = co.x, co.z
            layer.data[li].uv = (u / scale, v / scale)


def bmesh_to_object(bm, name, target_size, coll, mat):
    _normalize(bm, target_size)
    _drop_existing(name)

    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    mesh.validate(verbose=False)

    box_project_uvs(mesh, UV_SCALE)
    for poly in mesh.polygons:
        poly.use_smooth = False          # flat shading preserves the facets
    mesh.materials.append(mat)
    mesh.update()

    obj = bpy.data.objects.new(name, mesh)
    coll.objects.link(obj)
    return obj


def export_fbx(obj, out_dir):
    os.makedirs(out_dir, exist_ok=True)
    path = os.path.join(out_dir, obj.name + ".fbx")
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        global_scale=1.0,
        apply_unit_scale=True,
        # FBX_SCALE_ALL ("FBX All") bakes the unit conversion into the mesh data.
        # With FBX_SCALE_NONE, Blender writes metres but declares cm, so Unity
        # compensates with a 100x scale on the imported root - world size is right
        # but localScale maths is a trap (setting it to 1 shrinks the rock 100x).
        apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z",
        axis_up="Y",
        object_types={"MESH"},
        use_mesh_modifiers=False,
        mesh_smooth_type="OFF",
        bake_anim=False,
        embed_textures=False,
        path_mode="AUTO",
    )
    return path


# --------------------------------------------------------------------------
# Cluster assembly: a berm pile, bigger course at the base
# --------------------------------------------------------------------------
def build_cluster(name, footprint, count, seed, coll, mat):
    rng = random.Random(seed)
    combo = bmesh.new()

    base = footprint * 0.52
    for i in range(count):
        rock_seed = seed * 100 + i
        style = ("block", "wedge", "boulder", "slab")[i % 4]
        rock = _rock_bmesh(rock_seed, style)

        if i < count - 1:                      # base course
            size = base * rng.uniform(0.60, 0.82)
            angle = (i / max(1, count - 1)) * math.tau + rng.uniform(-0.4, 0.4)
            radius = footprint * rng.uniform(0.10, 0.22)
            pos = Vector((math.cos(angle) * radius, math.sin(angle) * radius, 0.0))
            pos.z = -size * rng.uniform(0.05, 0.15)
        else:                                  # capstone
            size = base * rng.uniform(0.45, 0.60)
            pos = Vector((rng.uniform(-0.10, 0.10) * footprint,
                          rng.uniform(-0.10, 0.10) * footprint,
                          base * rng.uniform(0.30, 0.45)))

        _normalize(rock, size)
        mtx = (Matrix.Translation(pos)
               @ Matrix.Rotation(rng.uniform(0, math.tau), 4, "Z")
               @ Matrix.Rotation(math.radians(rng.uniform(-12, 12)), 4, "X"))
        _append(combo, rock, mtx)
        rock.free()

    bmesh.ops.recalc_face_normals(combo, faces=list(combo.faces))
    return bmesh_to_object(combo, name, footprint, coll, mat)


# --------------------------------------------------------------------------
# Main
# --------------------------------------------------------------------------
def describe(obj):
    mesh = obj.data
    tris = sum(len(p.vertices) - 2 for p in mesh.polygons)
    smooth = sum(1 for p in mesh.polygons if p.use_smooth)
    zs = [v.co.z for v in mesh.vertices]
    return {
        "verts": len(mesh.vertices),
        "tris": tris,
        "dims": (obj.dimensions.x, obj.dimensions.y, obj.dimensions.z),
        "min_z": min(zs),
        "smooth_faces": smooth,
        "uv_layers": len(mesh.uv_layers),
    }


def main():
    bpy.ops.object.select_all(action="DESELECT")
    coll = ensure_collection(COLLECTION)
    mat = ensure_material()

    lines = []
    for name, size, style, seed in ROCKS:
        full = "SM_" + name
        obj = bmesh_to_object(_rock_bmesh(seed, style), full, size, coll, mat)
        export_fbx(obj, OUT_DIR)
        info = describe(obj)
        lines.append(
            "%-22s tris=%4d dims=%.2fx%.2fx%.2f minZ=%+.4f smooth=%d uv=%d"
            % (full, info["tris"], info["dims"][0], info["dims"][1],
               info["dims"][2], info["min_z"], info["smooth_faces"],
               info["uv_layers"]))

    for name, footprint, count, seed in CLUSTERS:
        full = "SM_" + name
        obj = build_cluster(full, footprint, count, seed, coll, mat)
        export_fbx(obj, OUT_DIR)
        info = describe(obj)
        lines.append(
            "%-22s tris=%4d dims=%.2fx%.2fx%.2f minZ=%+.4f smooth=%d uv=%d (%d rocks)"
            % (full, info["tris"], info["dims"][0], info["dims"][1],
               info["dims"][2], info["min_z"], info["smooth_faces"],
               info["uv_layers"], count))

    print("=== RIPRAP LIBRARY ===")
    for line in lines:
        print(line)
    print("ASSETS=%d  (rocks=%d clusters=%d)"
          % (len(ROCKS) + len(CLUSTERS), len(ROCKS), len(CLUSTERS)))
    print("UV_SCALE=%.2f m per UV tile (world-unit box projection)" % UV_SCALE)
    if BEVEL_FAILURES:
        print("BEVEL_FAILURES(%d): %s" % (len(BEVEL_FAILURES), BEVEL_FAILURES[:3]))
    else:
        print("BEVEL_OK: all assets chamfered")

    os.makedirs(os.path.dirname(BLEND_PATH), exist_ok=True)
    try:
        # copy=True. A plain save_as_mainfile writes the CURRENT session to BLEND_PATH
        # and then re-points the session at it, so an MCP run (which happens inside the
        # artist's live GUI session) publishes whatever they had open into this artifact
        # and their next Ctrl+S lands there instead of in their own file. copy=True
        # writes the same file and leaves the session on the file it came from.
        bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH, copy=True)
        print("SAVED_BLEND:", BLEND_PATH)
    except Exception as exc:  # exports above are already on disk
        print("BLEND_SAVE_FAILED: %s: %s" % (type(exc).__name__, exc))
    print("OUT_DIR:", OUT_DIR)
    if BEVEL_FAILURES:
        # Every asset was asked for a chamfer, and that chamfer is the only thing making
        # the facets catch light, so a recorded bevel failure is a failed build - not a note.
        raise RuntimeError("%d requested bevel(s) failed or produced no geometry: %s"
                           % (len(BEVEL_FAILURES), BEVEL_FAILURES[:3]))


def drop_temp_scene(scene):
    """Remove the throwaway scene, leaving the artist's own scene exactly as it was.

    The kit's collection, meshes and material are deliberately NOT deleted: they are in
    bpy.data, which is where riprap_preview.py reads the RIPRAP_KIT collection from, so
    the documented "run riprap_kit.py, then riprap_preview.py" flow still works. They
    are unlinked from every scene once this scene goes, so a later save of the artist's
    own file does not carry them.
    """
    bpy.data.scenes.remove(scene)


def run():
    """Build in a throwaway scene, then hand a live session its own scene back.

    The documented invocation is `blender_mcp_client.py exec`, i.e. inside a GUI
    session whose open file is somebody's work. ensure_collection() links into
    bpy.context.scene.collection and main() clears the selection, so building straight
    into that scene edits it, and read_factory_settings would DESTROY it (the
    wall-rail builder's header records exactly that). A temp scene gives the same
    isolation build_arch_kit3.py uses and is removed afterwards.
    """
    if bpy.app.background or bpy.context.window is None:
        main()
        return

    original = bpy.context.window.scene
    temp = bpy.data.scenes.new("RiprapKit_BUILD")
    bpy.context.window.scene = temp
    print("MCP_SAFE_MODE original_scene=%r temp_scene=%r" % (original.name, temp.name))
    try:
        main()
    finally:
        bpy.context.window.scene = original
        drop_temp_scene(temp)
        print("MCP_RESTORED scene=%r scenes_now=%s" % (
            bpy.context.window.scene.name,
            ",".join(s.name for s in bpy.data.scenes)))


run()
