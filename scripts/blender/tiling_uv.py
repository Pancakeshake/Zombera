"""UVTile: a second UV set with ONE texel density, for repeating/tiling fabrics.

WHY A SECOND SET. UV0 is a packed atlas: the bake script scales islands to fill 0..1, so a 30 cm pocket
and a 1.5 m sleeve can share the same number of texels. A tiling fabric needs the opposite - a fixed
number of texels per metre so one weave tile repeats at the same physical size everywhere. `UVTile`
keeps UV0 untouched (it stays active and `active_render`) and writes a second layer that may extend
past 0..1, which is legal for a repeating sampler.

THE UNIT. `density` is METRES PER UV UNIT, default 0.5 m. One UV unit = 50 cm, so at 2048 px a texel is
0.244 mm and a 1 m panel is 2 UV units wide. That is a common cloth-tile scale: a 2048 fabric tile covers
a 0.5 m square, fine enough for denim twill and coarse enough that a jacket needs only a handful of
repeats. The scale is a parameter so a future material system can choose per fabric.

DETERMINISM. Islands are discovered by mesh-edge + UV connectivity, sorted by a stable key, rotated by
an angle derived from a least-squares tangent frame, scaled to the target density, and shelf-packed in
that order. There is no randomness, no hash-order iteration, and no dependency on Blender for the maths:
`compute_tiling` is pure. `add_tiling_uv` is the thin bpy adapter.

The module is import-safe under a plain Python interpreter (`pipeline.py --check`); bpy is optional.
"""

import math

try:                                        # noqa: SIM105 - bpy is absent in the pure self-checks
    import bpy
except Exception:                           # noqa: BLE001
    bpy = None

DEFAULT_DENSITY_M = 0.5                     # metres per UV unit
TEX_RES = 2048                              # the bake resolution the density numbers are quoted at
UV_EPS = 1e-6


# ---------------------------------------------------------------------------------------------------
# pure helpers
def _mat_point(matrix, p):
    if matrix is None:
        return p
    m = list(matrix)
    x, y, z = p
    return (m[0] * x + m[1] * y + m[2] * z + m[3],
            m[4] * x + m[5] * y + m[6] * z + m[7],
            m[8] * x + m[9] * y + m[10] * z + m[11])


def _sub(a, b):
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def _cross(a, b):
    return (a[1] * b[2] - a[2] * b[1],
            a[2] * b[0] - a[0] * b[2],
            a[0] * b[1] - a[1] * b[0])


def _dot(a, b):
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def _len(a):
    return math.sqrt(max(0.0, _dot(a, a)))


class _DSU:
    def __init__(self, n):
        self.parent = list(range(n))

    def find(self, a):
        while self.parent[a] != a:
            self.parent[a] = self.parent[self.parent[a]]
            a = self.parent[a]
        return a

    def union(self, a, b):
        ra, rb = self.find(a), self.find(b)
        if ra != rb:
            if ra < rb:
                self.parent[rb] = ra
            else:
                self.parent[ra] = rb


def _uv_close(a, b, eps=UV_EPS):
    return abs(a[0] - b[0]) <= eps and abs(a[1] - b[1]) <= eps


def find_islands(loops, polygons, uv):
    """Polygon-index sets connected across mesh edges whose two endpoint UVs match.

    This is a UV-island test, not a mesh-island one: two faces that share a mesh edge but sit on
    opposite sides of a UV seam have different UVs at that edge, so they stay separate.
    """
    edge_map = {}
    for pi, (start, total) in enumerate(polygons):
        for k in range(total):
            l0 = start + k
            l1 = start + (k + 1) % total
            v0, v1 = loops[l0], loops[l1]
            a, b = uv[l0], uv[l1]
            if v0 < v1:
                key, aligned = (v0, v1), (a, b)
            else:
                key, aligned = (v1, v0), (b, a)
            edge_map.setdefault(key, []).append((pi, aligned))

    dsu = _DSU(len(polygons))
    for entries in edge_map.values():
        if len(entries) < 2:
            continue
        for i in range(len(entries)):
            for j in range(i + 1, len(entries)):
                pi, ea = entries[i]
                pj, eb = entries[j]
                if _uv_close(ea[0], eb[0]) and _uv_close(ea[1], eb[1]):
                    dsu.union(pi, pj)

    groups = {}
    for pi in range(len(polygons)):
        groups.setdefault(dsu.find(pi), []).append(pi)
    return [groups[k] for k in sorted(groups)]


def island_density(loops, polygons, uv, verts, matrix, polys_in_island):
    """(uv_area, world_area, sqrt(uv_area/world_area)) for one island, by fan triangulation."""
    uv_area = 0.0
    world_area = 0.0
    for pi in polys_in_island:
        start, total = polygons[pi]
        if total < 3:
            continue
        for k in range(1, total - 1):
            l0, l1, l2 = start, start + k, start + k + 1
            p0 = _mat_point(matrix, verts[loops[l0]])
            p1 = _mat_point(matrix, verts[loops[l1]])
            p2 = _mat_point(matrix, verts[loops[l2]])
            a = (uv[l0][0] * (uv[l1][1] - uv[l2][1]) +
                 uv[l1][0] * (uv[l2][1] - uv[l0][1]) +
                 uv[l2][0] * (uv[l0][1] - uv[l1][1])) * 0.5
            uv_area += abs(a)
            world_area += 0.5 * _len(_cross(_sub(p1, p0), _sub(p2, p0)))
    ratio = math.sqrt(uv_area / world_area) if world_area > 1e-12 else 0.0
    return uv_area, world_area, ratio


def _up_direction(loops, polygons, uv, verts, matrix, polys_in_island):
    """UV-space direction of world +Z, least-squares over the island's triangles.

    For a triangle with 3D edges e1/e2 and UV edges t1/t2, dP/du and dP/dv solve
    [e1 e2] = [dPdu dPdv] * [t1 t2]. World up U is then expressed as a*dPdu + b*dPdv, and (a,b) is the
    direction in UV space that +Z runs along. Accumulating the 2x2 normal equations weighted by triangle
    area finds the best single direction for the island; on a horizontal patch U is nearly the surface
    normal and the direction is genuinely undefined, so the caller falls back to no rotation.
    """
    aa = ab = bb = au = bu = 0.0
    up = (0.0, 0.0, 1.0)
    for pi in polys_in_island:
        start, total = polygons[pi]
        if total < 3:
            continue
        for k in range(1, total - 1):
            l0, l1, l2 = start, start + k, start + k + 1
            p0 = _mat_point(matrix, verts[loops[l0]])
            p1 = _mat_point(matrix, verts[loops[l1]])
            p2 = _mat_point(matrix, verts[loops[l2]])
            e1, e2 = _sub(p1, p0), _sub(p2, p0)
            t1 = (uv[l1][0] - uv[l0][0], uv[l1][1] - uv[l0][1])
            t2 = (uv[l2][0] - uv[l0][0], uv[l2][1] - uv[l0][1])
            det = t1[0] * t2[1] - t1[1] * t2[0]
            if abs(det) < 1e-12:
                continue
            dPdu = ((e1[0] * t2[1] - e2[0] * t1[1]) / det,
                    (e1[1] * t2[1] - e2[1] * t1[1]) / det,
                    (e1[2] * t2[1] - e2[2] * t1[1]) / det)
            dPdv = ((-e1[0] * t2[0] + e2[0] * t1[0]) / det,
                    (-e1[1] * t2[0] + e2[1] * t1[0]) / det,
                    (-e1[2] * t2[0] + e2[2] * t1[0]) / det)
            w = 0.5 * _len(_cross(e1, e2))
            if w <= 1e-12:
                continue
            duu, dvv, duv = _dot(dPdu, dPdu), _dot(dPdv, dPdv), _dot(dPdu, dPdv)
            aa += w * duu
            ab += w * duv
            bb += w * dvv
            au += w * _dot(dPdu, up)
            bu += w * _dot(dPdv, up)
    det = aa * bb - ab * ab
    if abs(det) < 1e-15:
        return None
    a = (au * bb - bu * ab) / det
    b = (bu * aa - au * ab) / det
    return (a, b)


def _percentiles(values, qs=(5, 50, 95)):
    if not values:
        return {("p%d" % q): 0.0 for q in qs}
    vals = sorted(values)
    n = len(vals)
    out = {}
    for q in qs:
        i = min(n - 1, max(0, int(round((q / 100.0) * (n - 1)))))
        out["p%d" % q] = vals[i]
    return out


def compute_tiling(verts, loops, polygons, uv0, matrix=None, density=DEFAULT_DENSITY_M,
                   margin=4.0 / TEX_RES, tex_res=TEX_RES):
    """Pure core: return (new_loop_uvs, stats) for a UVTile layer.

    verts     : [(x,y,z), ...] mesh vertices
    loops     : [vertex_index, ...] one per mesh loop
    polygons  : [(loop_start, loop_total), ...]
    uv0       : [(u,v), ...] one per mesh loop (read only)
    matrix    : optional 16-float row-major world matrix for the 3D lengths
    density   : metres per UV unit (0.5 -> 2 UV per metre)
    """
    if density <= 0.0:
        raise ValueError("density is metres per UV unit and must be > 0")
    if len(loops) != len(uv0):
        raise ValueError("loops=%d uv0=%d - one UV per loop is required" % (len(loops), len(uv0)))
    target_ratio = 1.0 / density             # UV units per metre

    islands = find_islands(loops, polygons, uv0)
    stats = {
        "density_m_per_uv": density,
        "uv_per_m": target_ratio,
        "tex_res": tex_res,
        "islands": len(islands),
        "skipped": None,
        "before": {},
        "after": {},
        "up_residual_deg": {},
        "bounds": None,
    }
    if not islands:
        stats["skipped"] = "no polygons"
        return list(uv0), stats

    before = []
    degenerate = 0
    for polys in islands:
        _ua, wa, ratio = island_density(loops, polygons, uv0, verts, matrix, polys)
        # Degenerate faces (zero world area) carry no visible texels, but their UV area can be non-zero
        # and would otherwise dominate the spread report as a fake millions-of-px/m island.
        if wa <= 1e-9:
            degenerate += 1
            continue
        if ratio > 0.0:
            before.append(ratio * tex_res)
    stats["degenerate_islands"] = degenerate
    stats["before"] = _percentiles(before)

    # Per-island local frame: scale to the target density, rotate so +Z is as close to +V as possible.
    local = []
    for isl_i, polys in enumerate(islands):
        luv = []
        for pi in polys:
            start, total = polygons[pi]
            luv.extend(uv0[start:start + total])
        cx = sum(p[0] for p in luv) / len(luv)
        cy = sum(p[1] for p in luv) / len(luv)
        ua, wa, ratio = island_density(loops, polygons, uv0, verts, matrix, polys)
        scale = (target_ratio / ratio) if ratio > 1e-12 else 1.0
        up = _up_direction(loops, polygons, uv0, verts, matrix, polys)
        angle = 0.0
        if up is not None and math.hypot(up[0], up[1]) > 1e-9:
            angle = math.pi * 0.5 - math.atan2(up[1], up[0])
        ca, sa = math.cos(angle), math.sin(angle)

        q = {}
        qlist = []
        for pi in polys:
            start, total = polygons[pi]
            for k in range(total):
                l = start + k
                u = (uv0[l][0] - cx) * scale
                v = (uv0[l][1] - cy) * scale
                qlist.append((l, (ca * u - sa * v, sa * u + ca * v)))
        for l, p in qlist:
            q[l] = p
        xs = [p[0] for p in q.values()]
        ys = [p[1] for p in q.values()]
        local.append({
            "index": isl_i,
            "loops": q,
            "w": (max(xs) - min(xs)) if xs else 0.0,
            "h": (max(ys) - min(ys)) if ys else 0.0,
            "angle": angle,
            "min_x": min(xs) if xs else 0.0,
            "min_y": min(ys) if ys else 0.0,
        })

    # Shelf pack. The bin width is chosen once and never normalised afterwards: UVs above 1 are legal
    # for a tiling sampler, and normalising would destroy the fixed texel density.
    total_area = sum(max(0.0, i["w"]) * max(0.0, i["h"]) for i in local)
    bin_w = max([max(0.0, i["w"]) for i in local] + [math.sqrt(max(0.0, total_area)) * 1.05, 1e-6])
    order = sorted(local, key=lambda i: (-round(i["h"], 12), -round(i["w"], 12), i["index"]))
    x = margin
    y = margin
    shelf_h = 0.0
    new_uv = list(uv0)
    for item in order:
        if x > margin + 1e-12 and x + item["w"] > bin_w + margin:
            x = margin
            y += shelf_h + margin
            shelf_h = 0.0
        ox = x - item["min_x"]
        oy = y - item["min_y"]
        for l, p in item["loops"].items():
            new_uv[l] = (p[0] + ox, p[1] + oy)
        x += item["w"] + margin
        shelf_h = max(shelf_h, item["h"])

    after = []
    up_res = []
    for polys in islands:
        _ua, wa, ratio = island_density(loops, polygons, new_uv, verts, matrix, polys)
        if wa <= 1e-9:
            continue
        if ratio > 0.0:
            after.append(ratio * tex_res)
        up = _up_direction(loops, polygons, new_uv, verts, matrix, polys)
        if up is not None and math.hypot(up[0], up[1]) > 1e-9:
            # angle between the mapped +Z direction and +V
            ang = abs(math.degrees(math.atan2(up[0], up[1])))
            up_res.append(min(ang, 180.0 - ang))
    stats["after"] = _percentiles(after)
    stats["up_residual_deg"] = _percentiles(up_res)
    stats["bounds"] = [round(min(p[0] for p in new_uv), 6), round(min(p[1] for p in new_uv), 6),
                       round(max(p[0] for p in new_uv), 6), round(max(p[1] for p in new_uv), 6)]
    stats["bin_width"] = round(bin_w, 6)
    return new_uv, stats


# ---------------------------------------------------------------------------------------------------
# bpy adapter
def add_tiling_uv(obj, density=DEFAULT_DENSITY_M, name="UVTile", log=None):
    """Add (or rewrite) `name` as an even-density tiling UV set. UV0 is never modified.

    Returns the stats dict; `stats['skipped']` is set when there is no UV0 / no geometry.
    """
    mesh = getattr(obj, "data", None)
    if mesh is None or getattr(mesh, "uv_layers", None) is None:
        return {"skipped": "object has no mesh UV layers"}
    uv0 = mesh.uv_layers.active
    if uv0 is None:
        return {"skipped": "no active UV layer (UV0)"}
    # Prefer a layer literally named UVMap when it exists: that is the bake's UV0 in this pipeline.
    named0 = mesh.uv_layers.get("UVMap")
    if named0 is not None:
        uv0 = named0
    if len(mesh.loops) == 0 or len(mesh.polygons) == 0:
        return {"skipped": "no polygons"}

    verts = [(v.co[0], v.co[1], v.co[2]) for v in mesh.vertices]
    loops = [l.vertex_index for l in mesh.loops]
    polygons = [(p.loop_start, p.loop_total) for p in mesh.polygons]
    uv = [(uv0.data[i].uv[0], uv0.data[i].uv[1]) for i in range(len(loops))]
    mw = getattr(obj, "matrix_world", None)
    if mw is None:
        matrix = None
    elif len(mw) == 16 and not hasattr(mw[0], "__len__"):
        matrix = list(mw)                    # already a flat row-major 4x4 (tests / plain data)
    else:
        matrix = [v for row in mw for v in row]

    new_uv, stats = compute_tiling(verts, loops, polygons, uv, matrix=matrix, density=density)
    tile = mesh.uv_layers.get(name)
    if tile is None:
        tile = mesh.uv_layers.new(name=name)
    for i in range(len(new_uv)):
        tile.data[i].uv = new_uv[i]

    # UV0 stays the render UV. The tiling set is data for a future material, never the active render one.
    uv0.active_render = True
    tile.active_render = False
    mesh.uv_layers.active = uv0
    stats["name"] = name
    if log is not None:
        log("UVTILE|%s|islands=%d|before p5/p50/p95=%.1f/%.1f/%.1f px/m|"
            "after=%.1f/%.1f/%.1f px/m|uv0=%s|active_render=%s"
            % (getattr(obj, "name", "?"), stats.get("islands", 0),
               stats["before"].get("p5", 0), stats["before"].get("p50", 0), stats["before"].get("p95", 0),
               stats["after"].get("p5", 0), stats["after"].get("p50", 0), stats["after"].get("p95", 0),
               uv0.name, uv0.active_render))
    return stats
