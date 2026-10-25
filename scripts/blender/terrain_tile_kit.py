"""Procedural modular terrain tile kit for Zombera (runs inside Blender).

Design
------
Tiles are TILE_SIZE metres square, centred on the object origin, Blender Z-up,
1 Blender unit = 1 m. Every height field is *exactly* TILE_SIZE-periodic in both
axes, and every tile type blends to ONE shared edge profile across EDGE_BAND
metres of border. Because the blend weight is exactly 0 on the border ring, the
border height is `EDGE_AMP * edge_profile` for every type -> any tile's edge
matches any neighbour's edge bit-for-bit, so the whole kit is any-to-any
seamless, not just same-type-with-same-type.

Noise normalisation
-------------------
Averaging fBm octaves collapses the distribution toward 0.5 (measured std is
~0.12, not ~0.29), so raw `fbm - 0.5` produces ~10x weaker relief than the
declared amplitude suggests. Every noise field is therefore min/max normalised
over its own domain before use, so a declared amplitude is a real half-range in
metres. Normalisation is deterministic and cached per seed.

Mesh per tile: top surface grid (SEGS x SEGS quads, smooth shaded) plus a
perimeter skirt extruded down to a shared base plane (flat shaded) so tiles read
as solid slabs and never show through.

Run via the MCP bridge:
    python scripts/blender_mcp_client.py exec --file scripts/blender/terrain_tile_kit.py
"""

import math
import os

import bpy

# --------------------------------------------------------------------------
# Configuration
# --------------------------------------------------------------------------
TILE_SIZE = 100.0          # metres, square footprint
SEGS = 100                 # quads per side -> 1 m grid
SKIRT_DEPTH = 12.0         # skirt drops to this Z below the origin
EDGE_BAND = 18.0           # metres of border over which interior blends away
EDGE_AMP = 1.5             # real border relief, +/- metres
SEAM_TOLERANCE = 1e-4      # metres, seam check limit; mesh verts are float32, so 0.1 mm is noise

OUT_DIR = r"A:\Zombera\Assets\01_Game\02_World\Terrain\Meshes"
BLEND_PATH = r"A:\Zombera\artifacts\blender\terrain_kit.blend"
COLLECTION = "TERRAIN_KIT"

# Octave periods are lattice cells across the whole tile. Each MUST divide SEGS
# exactly, or the field stops being tile-periodic and the seams break.
OCTAVES = ((2, 1.0), (5, 0.5), (10, 0.25), (25, 0.12))
EDGE_SEED = 20260924
NORM_SAMPLES = 24          # per axis when measuring a field's true range

TILE_TYPES = ("flat", "rolling", "hills", "basin", "mound", "plateau")


# --------------------------------------------------------------------------
# Deterministic, tile-periodic noise
# --------------------------------------------------------------------------
def _hash01(ix, iy, seed):
    """Stable integer hash -> [0,1). Independent of PYTHONHASHSEED."""
    h = (ix * 374761393 + iy * 668265263 + seed * 1442695041) & 0xFFFFFFFF
    h = ((h ^ (h >> 13)) * 1274126177) & 0xFFFFFFFF
    h ^= h >> 16
    return (h & 0xFFFFFF) / 16777216.0


def _smooth(t):
    """Smoothstep, C1 continuous on [0,1]."""
    if t <= 0.0:
        return 0.0
    if t >= 1.0:
        return 1.0
    return t * t * (3.0 - 2.0 * t)


def _clamp01(t):
    return 0.0 if t < 0.0 else (1.0 if t > 1.0 else t)


def _value_noise(u, v, period, seed):
    """Value noise that repeats exactly every TILE_SIZE metres in u and v."""
    x = u / TILE_SIZE * period
    y = v / TILE_SIZE * period
    xf, yf = math.floor(x), math.floor(y)
    fx, fy = _smooth(x - xf), _smooth(y - yf)
    x0, y0 = int(xf) % period, int(yf) % period
    x1, y1 = (x0 + 1) % period, (y0 + 1) % period
    n00 = _hash01(x0, y0, seed)
    n10 = _hash01(x1, y0, seed)
    n01 = _hash01(x0, y1, seed)
    n11 = _hash01(x1, y1, seed)
    a = n00 + (n10 - n00) * fx
    b = n01 + (n11 - n01) * fx
    return a + (b - a) * fy


def _fbm(u, v, seed):
    total = 0.0
    norm = 0.0
    for period, amp in OCTAVES:
        total += amp * _value_noise(u, v, period, seed)
        norm += amp
    return total / norm


_RANGE_CACHE = {}


def _range_of(seed, ring_only=False):
    """Measured (min,max) of one fBm seed over the tile (or just its border)."""
    key = (seed, ring_only)
    if key in _RANGE_CACHE:
        return _RANGE_CACHE[key]
    n = NORM_SAMPLES
    step = TILE_SIZE / n
    lo, hi = 1e18, -1e18
    for a in range(n + 1):
        u = a * step
        for b in range(n + 1):
            v = b * step
            if ring_only and 0 < a < n and 0 < b < n:
                continue
            val = _fbm(u, v, seed)
            lo = min(lo, val)
            hi = max(hi, val)
    _RANGE_CACHE[key] = (lo, hi)
    return lo, hi


def _nfbm(u, v, seed, ring_only=False):
    """fBm min/max normalised over its own domain -> a true [-1,1] range."""
    lo, hi = _range_of(seed, ring_only)
    span = (hi - lo) or 1.0
    return ((_fbm(u, v, seed) - lo) / span) * 2.0 - 1.0


# --------------------------------------------------------------------------
# Shared border profile + blend
# --------------------------------------------------------------------------
def _edge_profile(u, v):
    """Border relief in metres. Identical for every tile type -> universal seams."""
    return EDGE_AMP * _nfbm(u, v, EDGE_SEED, ring_only=True)


def _edge_weight(u, v):
    """0 exactly on the border ring, ramping to 1 at EDGE_BAND inside."""
    d = min(u, TILE_SIZE - u, v, TILE_SIZE - v)
    return _smooth(d / EDGE_BAND) if d < EDGE_BAND else 1.0


def _radial(u, v, radius_frac):
    r = math.hypot(u - TILE_SIZE * 0.5, v - TILE_SIZE * 0.5)
    return _clamp01(1.0 - r / (TILE_SIZE * radius_frac))


# --------------------------------------------------------------------------
# Per-type interior height (metres). Amplitudes below are real half-ranges.
# --------------------------------------------------------------------------
def _h_flat(u, v):
    return 0.25 * _nfbm(u, v, 1101)


def _h_rolling(u, v):
    return 2.20 * _nfbm(u, v, 2202)


def _h_hills(u, v):
    return 5.50 * _nfbm(u, v, 3303)


def _h_basin(u, v):
    return -3.80 * _smooth(_radial(u, v, 0.50)) + 0.90 * _nfbm(u, v, 4404)


def _h_mound(u, v):
    return 7.00 * _smooth(_radial(u, v, 0.45)) + 0.90 * _nfbm(u, v, 5505)


def _h_plateau(u, v):
    top = min(1.0, _smooth(_radial(u, v, 0.50)) * 2.2)
    return 6.50 * top + 0.70 * _nfbm(u, v, 6606)


_INTERIOR = {
    "flat": _h_flat,
    "rolling": _h_rolling,
    "hills": _h_hills,
    "basin": _h_basin,
    "mound": _h_mound,
    "plateau": _h_plateau,
}


def height_at(u, v, tile_type):
    """Final height in metres for local tile coordinate (u,v) on [0,TILE_SIZE]."""
    w = _edge_weight(u, v)
    return _edge_profile(u, v) * (1.0 - w) + _INTERIOR[tile_type](u, v) * w


# --------------------------------------------------------------------------
# Grid cache: the shared border term is identical for every tile type, so it is
# evaluated once and reused, roughly halving total build time.
# --------------------------------------------------------------------------
_GRID = None


def _grid():
    global _GRID
    if _GRID is None:
        step = TILE_SIZE / SEGS
        half = TILE_SIZE * 0.5
        rows = []
        for i in range(SEGS + 1):
            u = i * step
            for j in range(SEGS + 1):
                v = j * step
                rows.append((u, v, u - half, v - half,
                             _edge_profile(u, v), _edge_weight(u, v)))
        _GRID = rows
    return _GRID


# --------------------------------------------------------------------------
# Mesh construction
# --------------------------------------------------------------------------
def _perimeter_ring():
    """Grid vertex indices of the border ring, counter-clockwise from +Z."""
    n = SEGS
    ring = []
    ring += [(0, j) for j in range(n)]                 # -X edge, +Y travel
    ring += [(i, n) for i in range(n)]                 # +Y edge, +X travel
    ring += [(n, n - j) for j in range(n)]             # +X edge, -Y travel
    ring += [(n - i, 0) for i in range(n)]             # -Y edge, -X travel
    return ring


def build_tile_mesh(tile_type):
    """Return (verts, faces, smooth_flags) for one tile."""
    interior = _INTERIOR[tile_type]
    verts = []
    for u, v, x, y, edge_z, w in _grid():
        verts.append((x, y, edge_z * (1.0 - w) + interior(u, v) * w))

    def vid(i, j):
        return i * (SEGS + 1) + j

    faces = []
    smooth = []
    for i in range(SEGS):
        for j in range(SEGS):
            faces.append((vid(i, j), vid(i + 1, j), vid(i + 1, j + 1), vid(i, j + 1)))
            smooth.append(True)

    base_z = -SKIRT_DEPTH
    ring = _perimeter_ring()
    skirt_start = len(verts)
    for (i, j) in ring:
        x, y, _z = verts[vid(i, j)]
        verts.append((x, y, base_z))

    count = len(ring)
    for k in range(count):
        p0 = vid(*ring[k])
        p1 = vid(*ring[(k + 1) % count])
        s0 = skirt_start + k
        s1 = skirt_start + (k + 1) % count
        faces.append((p0, p1, s1, s0))
        smooth.append(False)

    return verts, faces, smooth


def build_uvs(verts, top_count):
    """Planar 0..1 UVs so a repeating texture continues across tile borders.

    Top surface maps straight to tile space. Skirt quads project along the
    dominant horizontal axis of whichever border they belong to, with V driven
    by depth, so wall textures are not stretched along the wall.
    """
    half = TILE_SIZE * 0.5
    inv = 1.0 / TILE_SIZE
    uvs = []
    for x, y, _z in verts[:top_count]:
        uvs.append(((x + half) * inv, (y + half) * inv))
    for x, y, z in verts[top_count:]:
        depth_v = z / SKIRT_DEPTH                # 0 at surface, 1 at base plane
        if abs(abs(x) - half) < 1e-6:            # on a +/-X wall -> run along Y
            uvs.append(((y + half) * inv, depth_v))
        else:                                    # on a +/-Y wall -> run along X
            uvs.append(((x + half) * inv, depth_v))
    return uvs


def ensure_collection(name):
    coll = bpy.data.collections.get(name)
    if coll is None:
        coll = bpy.data.collections.new(name)
        bpy.context.scene.collection.children.link(coll)
    return coll


def ensure_material():
    mat = bpy.data.materials.get("M_TerrainTile")
    if mat is None:
        mat = bpy.data.materials.new("M_TerrainTile")
        mat.use_nodes = True
        bsdf = mat.node_tree.nodes.get("Principled BSDF")
        if bsdf:
            bsdf.inputs["Base Color"].default_value = (0.22, 0.26, 0.16, 1.0)
            bsdf.inputs["Roughness"].default_value = 0.9
    return mat


def create_tile(tile_type, coll, mat):
    name = "SM_Terrain_%s_%dm" % (tile_type.capitalize(), int(TILE_SIZE))

    # idempotent: replace any previous build of this tile
    old = bpy.data.objects.get(name)
    if old is not None:
        mesh_old = old.data
        bpy.data.objects.remove(old, do_unlink=True)
        if mesh_old.users == 0:
            bpy.data.meshes.remove(mesh_old)

    verts, faces, smooth = build_tile_mesh(tile_type)
    top_count = (SEGS + 1) ** 2

    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(verts, [], faces)
    mesh.validate(verbose=False)

    uv_layer = mesh.uv_layers.new(name="UVMap")
    uvs = build_uvs(verts, top_count)
    for loop_idx, loop in enumerate(mesh.loops):
        uv_layer.data[loop_idx].uv = uvs[loop.vertex_index]

    for poly, is_smooth in zip(mesh.polygons, smooth):
        poly.use_smooth = is_smooth

    mesh.materials.append(mat)
    mesh.update()

    obj = bpy.data.objects.new(name, mesh)
    coll.objects.link(obj)
    return obj


# --------------------------------------------------------------------------
# Export + report
# --------------------------------------------------------------------------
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


def edge_signature(tile_type):
    """Border heights from the generator. This is the REFERENCE the built mesh is checked against."""
    step = TILE_SIZE / SEGS
    bottom = [height_at(i * step, 0.0, tile_type) for i in range(SEGS + 1)]
    top = [height_at(i * step, TILE_SIZE, tile_type) for i in range(SEGS + 1)]
    left = [height_at(0.0, j * step, tile_type) for j in range(SEGS + 1)]
    right = [height_at(TILE_SIZE, j * step, tile_type) for j in range(SEGS + 1)]
    return bottom, top, left, right


def mesh_edge_signature(obj):
    """Border heights read from the BUILT MESH's top ring, in the same order as edge_signature.

    Sampling `height_at` here compared the generator to itself and could not fail: the border
    weight is `_smooth(0) = 0`, so every type's border is `_edge_profile`, and `_edge_profile`
    is `% period`-periodic, so bottom vs top was the same function too. Both deltas were
    0.000000 by construction, and a seam introduced in `build_tile_mesh` (index order, the
    skirt, the `from_pydata` call) could not move them. These come from the vertices that are
    actually exported, so they can.
    """
    def z_at(i, j):
        return obj.data.vertices[i * (SEGS + 1) + j].co.z

    bottom = [z_at(i, 0) for i in range(SEGS + 1)]
    top = [z_at(i, SEGS) for i in range(SEGS + 1)]
    left = [z_at(0, j) for j in range(SEGS + 1)]
    right = [z_at(SEGS, j) for j in range(SEGS + 1)]
    return bottom, top, left, right


def main():
    bpy.ops.object.select_all(action="DESELECT")
    coll = ensure_collection(COLLECTION)
    mat = ensure_material()

    report = []
    sigs = {}
    mesh_sigs = {}
    for tile_type in TILE_TYPES:
        obj = create_tile(tile_type, coll, mat)
        sigs[tile_type] = edge_signature(tile_type)
        mesh_sigs[tile_type] = mesh_edge_signature(obj)
        # relief excludes the skirt, which all sit at exactly -SKIRT_DEPTH
        top_zs = [v.co.z for v in obj.data.vertices if v.co.z > -SKIRT_DEPTH + 1e-6]
        path = export_fbx(obj, OUT_DIR)
        report.append(
            "%-9s verts=%5d faces=%5d  relief=[%+.2f,%+.2f] span=%.2fm  %s"
            % (tile_type, len(obj.data.vertices), len(obj.data.polygons),
               min(top_zs), max(top_zs), max(top_zs) - min(top_zs),
               os.path.basename(path))
        )

    # --- seam verification: every type's MESH border must equal the reference, and every MESH
    #     border must equal the generator it was built from ---
    ref = mesh_sigs[TILE_TYPES[0]]
    worst = 0.0
    for tile_type in TILE_TYPES[1:]:
        for a, b in zip(mesh_sigs[tile_type], ref):
            for x, y in zip(a, b):
                worst = max(worst, abs(x - y))
    # opposite edges of one tile must also match (self-tiling)
    self_worst = 0.0
    for tile_type in TILE_TYPES:
        bottom, top, left, right = mesh_sigs[tile_type]
        self_worst = max(self_worst,
                         max(abs(p - q) for p, q in zip(bottom, top)),
                         max(abs(p - q) for p, q in zip(left, right)))
    # mesh against the generator: the two sides of this one are separate code paths, so it can fail
    build_worst = 0.0
    for tile_type in TILE_TYPES:
        for a, b in zip(mesh_sigs[tile_type], sigs[tile_type]):
            for x, y in zip(a, b):
                build_worst = max(build_worst, abs(x - y))

    print("=== TERRAIN TILE KIT ===")
    for line in report:
        print(line)
    print("TILE_SIZE=%.0f  SEGS=%d  skirt_base=%.0f  edge_amp=%.2f"
          % (TILE_SIZE, SEGS, -SKIRT_DEPTH, EDGE_AMP))
    print("BORDER range = [%+.3f, %+.3f] m"
          % (min(ref[0]), max(ref[0])))
    print("SEAM max |mesh border - reference mesh border| = %.6f m" % worst)
    print("SELF max |opposite edge delta|                = %.6f m" % self_worst)
    print("MESH max |mesh border - height_at border|     = %.6f m" % build_worst)
    seam_ok = max(worst, self_worst, build_worst) <= SEAM_TOLERANCE
    print("SEAM_CHECK %s  tolerance=%.4f m"
          % ("PASS" if seam_ok else "FAIL", SEAM_TOLERANCE))

    os.makedirs(os.path.dirname(BLEND_PATH), exist_ok=True)
    try:
        bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH, copy=True)
        print("SAVED_BLEND:", BLEND_PATH)
    except Exception as exc:  # exports above are already on disk; do not lose them
        print("BLEND_SAVE_FAILED: %s: %s" % (type(exc).__name__, exc))
    print("OUT_DIR:", OUT_DIR)

    # gate: exports and the blend are already on disk, so a failed check costs nothing on disk -
    # but it must fail the process, or this verifier is a line of stdout like the old pair was
    if not seam_ok:
        raise SystemExit(1)


main()
