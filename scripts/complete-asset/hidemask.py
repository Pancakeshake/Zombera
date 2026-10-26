"""Per-triangle body-slot masks: the data a Unity `MeshHideAsset` needs (v2).

RULE (v2) - a body triangle may be hidden ONLY when the garment OCCLUDES it from outside.

  From each of the triangle's 3 vertices and its centroid, 9 rays are cast outward over a
  cone of half-angle 35 degrees around the body normal.  ALL 9 rays must hit the garment
  within 40 mm.  A point that the cloth covers from every one of those directions is behind
  the cloth; a point above an open waistband has no cloth above it and its upward rays miss,
  which is what v1 got wrong.

  * Inside / hull (nearest-normal sign, 3-ray parity, per-piece convex hull) is kept as an
    ADDITIONAL condition for double-walled shoes and gloves - never as a substitute.
  * Open rims (waistband, hems, cuffs, collar, shoe collar; every one-face edge of the
    garment) are measured.  A triangle within 15 mm of a rim is hidden only when the rays
    prove occlusion, and a triangle whose centroid is within 5 mm of a rim is always held
    back, so a mask can never reach across an open garment boundary.
  * The occluded set is eroded by one triangle ring, then written out.  Nothing is filled
    in, so no hidden triangle exists without its own ray proof.

The v1 hole check re-asked the same wrong coverage test, so it could never see the holes it
created.  v2's authoritative check is a PIXEL test: per cell, 8 views at 512 px with one
camera and lighting, (a) full body, (b) masked body, (c) masked body + garment.  A HOLE is a
pixel that is body in (a), background in (b), and not garment in (c).  Cells with holes have
their mask dropped (hide nothing) and are reported.

This module is importable without bpy (pure rules, pixel classification and the selftest);
the geometry functions import bpy and `scorecard_blender` lazily.

MEASUREMENT ONLY.  No .blend is saved, no Unity file is touched.
"""
import json
import math
import os
import sys

# The scorecard sibling is imported by name; Blender does not add the script's directory.
_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

ROOT = r"A:\Zombera"
OUT_DEFAULT = os.path.join(ROOT, "artifacts", "hidemask2")
SLOT_JSON = {"M": os.path.join(ROOT, "master-shirt-export", "uma-body.json"),
             "F": os.path.join(ROOT, "master-shirt-export", "uma-body-female.json")}
SLOT_ORDER = ("Torso", "Legs", "Feet", "Hands")
SLOT_NAMES = {
    "M": {"Torso": "MaleTorso", "Legs": "MaleLegs", "Feet": "MaleFeet",
          "Hands": "MaleHands", "Head": "M_High poly Head"},
    "F": {"Torso": "FemaleTorso", "Legs": "FemaleLegs", "Feet": "FemaleFeet",
          "Hands": "FemaleHands", "Head": "F_High poly head"},
}
HEAD_CLASSES = ("hats",)

# ---- the v2 rule (all distances in metres) ----
MAX_OCCLUSION_M = 0.040        # a ray must hit the garment within this distance
CONE_HALF_DEG = 35.0           # cone half-angle around the body normal
N_RAYS = 9                     # centre + 8 on the cone
RIM_NEAR_M = 0.015             # triangles this close to an open rim need full proof
RIM_HOLD_M = 0.005             # a centroid this close to a rim is always held back
OPEN_RIM_SAMPLE_M = 0.002      # rim edge is sampled this finely for distance queries

# ---- inside / hull support (shoes, gloves) ----
INSIDE_M = 0.0015              # nearest-normal sign that counts as inside (m)
MIN_COMPONENT_VERTS = 50       # decoration pieces (laces, eyelets) are not a cover surface
PENETRATION_MAX_M = 0.12       # ignore body vertices further than this from the cloth

MIN_HIDDEN_ISLAND = 3          # drop hidden islands smaller than this (triangles)

# ---- pixel test ----
PIXEL_RES = 512
PIXEL_VIEWS = (("front", 0.0, 12.0), ("back", 180.0, 12.0),
               ("left", 90.0, 12.0), ("right", 270.0, 12.0),
               ("front_left", 45.0, -12.0), ("front_right", 315.0, -12.0),
               ("back_left", 135.0, -12.0), ("back_right", 225.0, -12.0))
PIXEL_BODY_R = 0.75            # red channel above this = body
PIXEL_BODY_G = 0.10
PIXEL_BG = 0.15                # both channels below this = background
PIXEL_GARMENT_G = 0.35         # green channel above this = garment


# =================================================================================================
# pure mask / erosion helpers (no bpy, covered by selftest)
# =================================================================================================
def triangle_edges(tri):
    a, b, c = int(tri[0]), int(tri[1]), int(tri[2])
    return ((a, b) if a < b else (b, a),
            (b, c) if b < c else (c, b),
            (a, c) if a < c else (c, a))


def edge_face_map(polys):
    ef = {}
    for ti, tri in enumerate(polys):
        for e in triangle_edges(tri):
            ef.setdefault(e, []).append(ti)
    return ef


def adjacency(n_tris, tris):
    """Face neighbours that share an edge; boundary edges have a single face."""
    edge_faces = edge_face_map(tris)
    nb = [set() for _ in range(n_tris)]
    for faces in edge_faces.values():
        for i in faces:
            for j in faces:
                if i != j:
                    nb[i].add(j)
    return nb, edge_faces


def components(members, nb):
    """Connected components of an index set under face adjacency.  Returns list of sets."""
    left = set(int(x) for x in members)
    out = []
    while left:
        seed = left.pop()
        comp = {seed}
        stack = [seed]
        while stack:
            cur = stack.pop()
            for j in nb[cur]:
                if j in left:
                    left.remove(j)
                    comp.add(j)
                    stack.append(j)
        out.append(comp)
    return out


def erode_one_ring(hidden, nb):
    """Remove every hidden triangle that shares an edge with a NON-hidden triangle."""
    hidden = set(int(x) for x in hidden)
    return {ti for ti in hidden if all(j in hidden for j in nb[ti])}


def drop_tiny_islands(hidden, nb, min_island=MIN_HIDDEN_ISLAND):
    """Drop hidden islands smaller than `min_island`.  Never adds a triangle."""
    hidden = set(int(x) for x in hidden)
    dropped = 0
    for comp in components(hidden, nb):
        if len(comp) < min_island:
            hidden -= comp
            dropped += len(comp)
    return hidden, dropped


def boundary_edges(hidden, tris, edge_faces):
    """Edges on the visible border of the mask: mesh boundary or a hidden/non-hidden pair.

    Returns a sorted list of (a, b) and the boundary vertex set.
    """
    hidden = set(int(x) for x in hidden)
    edges = set()
    for e, faces in edge_faces.items():
        if not any(f in hidden for f in faces):
            continue
        if len(faces) == 1:
            edges.add(e)                                   # the slot's own open boundary
        elif any(f not in hidden for f in faces):
            edges.add(e)                                   # hidden meets visible
    verts = set()
    for a, b in edges:
        verts.add(a)
        verts.add(b)
    return sorted(edges), verts


def mask_from_occlusion(keep, tris):
    """Pure mask step: occlusion flags -> drop tiny islands -> erode ONE ring.

    `keep[ti]` must be True only when triangle `ti` has full ray proof (and, for shoes /
    gloves, the additional inside/hull proof).  Nothing is filled in; the mask can only lose
    triangles here.
    """
    n = len(tris)
    nb, edge_faces = adjacency(n, tris)
    raw = {ti for ti, ok in enumerate(keep) if ok}
    dropped = 0
    if raw:
        raw, dropped = drop_tiny_islands(raw, nb)
    eroded = 0
    if raw:
        before = len(raw)
        raw = erode_one_ring(raw, nb)
        eroded = before - len(raw)
    edges, verts = boundary_edges(raw, tris, edge_faces)
    return raw, {"raw": len(raw) + eroded, "hidden": len(raw), "eroded": eroded,
                 "dropped_islands": dropped, "boundary_edges": len(edges),
                 "boundary_verts": sorted(verts)}


# =================================================================================================
# pure ray rule (no bpy; used by the selftest and mirrored by GarmentOccluder)
# =================================================================================================
def _unit(v):
    ln = math.sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2])
    if ln < 1e-12:
        return (0.0, 0.0, 1.0)
    return (v[0] / ln, v[1] / ln, v[2] / ln)


def _cross(a, b):
    return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2],
            a[0] * b[1] - a[1] * b[0])


def cone_directions(normal, half_deg=CONE_HALF_DEG, n_rays=N_RAYS):
    """`n_rays` directions: the normal itself plus n_rays-1 on the cone of `half_deg`."""
    n = _unit(normal)
    up = (0.0, 0.0, 1.0) if abs(n[2]) <= 0.9 else (1.0, 0.0, 0.0)
    u = _unit(_cross(n, up))
    v = _cross(n, u)
    t = math.radians(half_deg)
    ct, st = math.cos(t), math.sin(t)
    out = [n]
    for k in range(int(n_rays) - 1):
        a = 2.0 * math.pi * k / max(1, int(n_rays) - 1)
        ca, sa = math.cos(a), math.sin(a)
        out.append(_unit((n[0] * ct + u[0] * ca * st + v[0] * sa * st,
                          n[1] * ct + u[1] * ca * st + v[1] * sa * st,
                          n[2] * ct + u[2] * ca * st + v[2] * sa * st)))
    return out


class MeshRayCaster:
    """Tiny pure Möller-Trumbore ray caster, for the synthetic selftest only."""

    def __init__(self, verts, polys):
        self.tris = []
        for p in polys:
            if len(p) >= 3:
                self.tris.append((verts[int(p[0])], verts[int(p[1])], verts[int(p[2])]))

    def hit(self, origin, direction, max_dist=MAX_OCCLUSION_M):
        ox, oy, oz = origin
        dx, dy, dz = direction
        for a, b, c in self.tris:
            e1 = (b[0] - a[0], b[1] - a[1], b[2] - a[2])
            e2 = (c[0] - a[0], c[1] - a[1], c[2] - a[2])
            pv = _cross((dx, dy, dz), e2)
            det = e1[0] * pv[0] + e1[1] * pv[1] + e1[2] * pv[2]
            if abs(det) < 1e-12:
                continue
            inv = 1.0 / det
            tv = (ox - a[0], oy - a[1], oz - a[2])
            u = (tv[0] * pv[0] + tv[1] * pv[1] + tv[2] * pv[2]) * inv
            if u < -1e-9 or u > 1.0 + 1e-9:
                continue
            qv = _cross(tv, e1)
            vv = (dx * qv[0] + dy * qv[1] + dz * qv[2]) * inv
            if vv < -1e-9 or u + vv > 1.0 + 1e-9:
                continue
            t = (e2[0] * qv[0] + e2[1] * qv[1] + e2[2] * qv[2]) * inv
            if 0.0 <= t <= max_dist:
                return True
        return False


class AlwaysHitCaster:
    """A caster that hits every ray; isolates the rim-hold logic in the selftest."""

    def hit(self, origin, direction, max_dist=MAX_OCCLUSION_M):
        return True


def rays_all_hit(caster, point, normal, max_m=MAX_OCCLUSION_M,
                 half_deg=CONE_HALF_DEG, n_rays=N_RAYS):
    """True only when ALL cone rays from `point` hit the occluder within `max_m`."""
    for d in cone_directions(normal, half_deg, n_rays):
        if not caster.hit(point, d, max_m):
            return False
    return True


def rim_distance_fn(samples):
    """Distance (m) from a point to the nearest open-rim sample; +inf when there is no rim."""
    pts = [tuple(float(x) for x in p) for p in samples]

    def dist(p):
        if not pts:
            return float("inf")
        return min(math.dist(p, q) for q in pts)
    return dist


def triangle_rule(points, normals, caster, rim_dist, max_m=MAX_OCCLUSION_M,
                  near_m=RIM_NEAR_M, hold_m=RIM_HOLD_M):
    """The v2 hide rule for one triangle.

    `points` are the 3 vertices, `normals` their body normals.  Returns
    (hide, detail) where detail records which proof failed / whether the rim held it back.
    """
    if len(points) != 3 or len(normals) != 3:
        return False, {"ray_ok": False, "centroid_ok": False, "near_rim": False,
                       "rim_held": False}
    verts_ok = all(rays_all_hit(caster, points[i], normals[i], max_m)
                   for i in range(3))
    cx = sum(float(p[0]) for p in points) / 3.0
    cy = sum(float(p[1]) for p in points) / 3.0
    cz = sum(float(p[2]) for p in points) / 3.0
    centroid = (cx, cy, cz)
    cn = _unit((sum(float(n[0]) for n in normals),
                sum(float(n[1]) for n in normals),
                sum(float(n[2]) for n in normals)))
    centroid_ok = rays_all_hit(caster, centroid, cn, max_m)
    rim_c = rim_dist(centroid)
    near = rim_c < near_m or any(rim_dist(p) < near_m for p in points)
    held = bool(near and rim_c < hold_m)
    ray_ok = bool(verts_ok and centroid_ok)
    return bool(ray_ok and not held), {"ray_ok": ray_ok, "centroid_ok": bool(centroid_ok),
                                       "near_rim": bool(near), "rim_held": held,
                                       "rim_dist_centroid_mm": 1000.0 * rim_c}


# =================================================================================================
# pure pixel classification (used by the Blender pixel test and the selftest)
# =================================================================================================
def pixel_is_body(rgb):
    r, g = rgb[0], rgb[1]
    return r > PIXEL_BODY_R and g < PIXEL_BODY_G


def pixel_is_background(rgb):
    return rgb[0] < PIXEL_BG and rgb[1] < PIXEL_BG


def pixel_is_garment(rgb):
    return rgb[1] > PIXEL_GARMENT_G and rgb[0] < PIXEL_GARMENT_G


def hole_mask(a, b, c):
    """HOLE = body in (a), background in (b), and not garment in (c)."""
    return [bool(pixel_is_body(a[i]) and pixel_is_background(b[i])
                 and not pixel_is_garment(c[i])) for i in range(len(a))]


# =================================================================================================
# mask file I/O + validation
# =================================================================================================
def load_masks(path):
    """Load masks.json.  Returns the payload; `mask_cell(payload, item, race, source)` selects."""
    with open(path, encoding="utf-8") as fh:
        data = json.load(fh)
    if "cells" not in data:
        raise ValueError("%s: no cells" % path)
    return data


def mask_cell(payload, item, race, source="shipped"):
    for cell in payload.get("cells") or []:
        if cell.get("item") == item and cell.get("race") == race \
                and cell.get("source", "shipped") == source:
            return cell
    return None


def validate_cell(cell, n_slots):
    """Check every triangle index is an int in range and unique.  Returns (ok, errors)."""
    errors = []
    for slot, data in (cell.get("slots") or {}).items():
        n = n_slots.get(slot, {}).get("total")
        tris = data.get("triangles") or []
        if n is None:
            errors.append("%s: unknown slot" % slot)
            continue
        if any((not isinstance(i, int)) or i < 0 or i >= n for i in tris):
            errors.append("%s: triangle index out of range 0..%d" % (slot, n - 1))
        if len(set(tris)) != len(tris):
            errors.append("%s: duplicate triangle index" % slot)
        if any(tris[i] > tris[i + 1] for i in range(len(tris) - 1)):
            errors.append("%s: triangle indices not sorted" % slot)
        if data.get("hidden") != len(tris):
            errors.append("%s: hidden=%s but %d indices" % (slot, data.get("hidden"), len(tris)))
    return (not errors), errors


# =================================================================================================
# geometry (bpy)
# =================================================================================================
def slot_key(tag, slot):
    return SLOT_NAMES[tag][slot]


def slots_for_class(cls):
    out = list(SLOT_ORDER)
    if cls in HEAD_CLASSES:
        out.append("Head")
    return out


def place_slots(tag, frames=None, body_verts=None):
    """Every UMA slot of `tag` placed in blend space with the exporter's per-race solve."""
    import numpy as np
    import scorecard_blender as SB
    if frames is None:
        frames = SB.build_slot_frames({tag: body_verts})[tag]
    sign = np.array([-1.0, -1.0, 1.0])
    offset = np.asarray(frames["offset"], dtype=np.float64)
    out = {}
    for name, verts, polys in SB.load_slot_json(SLOT_JSON[tag]):
        out[name] = {"verts": verts * sign + offset, "polys": polys}
    return {"residual_m": frames.get("residual_m"), "offset": offset, "slots": out}


def slot_surface(placed, tag, slot):
    key = slot_key(tag, slot)
    data = placed["slots"].get(key)
    if data is None:
        return None
    return {"name": key, "verts": data["verts"], "polys": data["polys"]}


class GarmentCover:
    """The scorecard's inside test, reused as the ADDITIONAL shoes/gloves condition.

    It is never used alone in v2: a triangle must also pass the ray-occlusion rule.
    """

    def __init__(self, verts, polys, edges, cls, min_component_verts=MIN_COMPONENT_VERTS):
        import numpy as np
        import scorecard_blender as SB
        self.cls = cls
        gv, gp, ge = SB.kept_penetration_mesh(verts, polys, edges, min_component_verts)
        self.verts = np.asarray(gv, dtype=np.float64)
        self.polys = gp
        self.edges = ge
        self.bvh = SB.bvh_of(self.verts, self.polys)
        self.lo = self.verts.min(axis=0) - 2.0 * RIM_NEAR_M
        self.hi = self.verts.max(axis=0) + 2.0 * RIM_NEAR_M
        self.use_hull = cls in ("shoes", "gloves")
        self._vols = None

    def _build_vols(self):
        import scorecard_blender as SB
        import numpy as np
        _comps, comp_of, vols = SB.component_volumes(self.verts, self.polys, self.edges)
        self.face_comp = np.array([comp_of[int(p[0])] if len(p) else -1
                                   for p in self.polys], dtype=np.int64)
        self.vols = vols
        self._vols = vols

    def _hull_covers(self, p, face_idx):
        from mathutils import Vector
        if self._vols is None:
            self._build_vols()
        if face_idx is None or face_idx < 0 or face_idx >= len(self.face_comp):
            return False
        ci = int(self.face_comp[face_idx])
        if ci < 0 or ci >= len(self.vols):
            return False
        vol = self.vols[ci]
        if vol.get("hull") is None:
            return False
        hl = vol["hull"].find_nearest(Vector(p), 2.0)
        if hl[0] is None or hl[1] is None:
            return False
        if float((Vector(p) - hl[0]).dot(hl[1])) >= -0.0005:
            return False
        n, c = vol.get("plane_n"), vol.get("plane_c")
        if n is not None and c is not None:
            if float((p - c).dot(n)) < -0.001:
                return False                  # beyond the cuff / opening plane
        return True

    def covered_and_strict(self, points):
        """One geometry pass for both arrays: (build-rule coverage, strictly inside)."""
        import numpy as np
        from mathutils import Vector
        import scorecard_blender as SB
        pts = np.asarray(points, dtype=np.float64)
        cov = np.zeros(len(pts), dtype=bool)
        ins = np.zeros(len(pts), dtype=bool)
        for i, p in enumerate(pts):
            if (p < self.lo).any() or (p > self.hi).any():
                continue
            loc, nor, idx, d = self.bvh.find_nearest(Vector(p), PENETRATION_MAX_M)
            if loc is None or nor is None:
                continue
            s = float((p - loc).dot(nor))
            if s < -INSIDE_M:
                ins[i] = True
            elif SB._inside_majority(self.bvh, Vector(p)):
                ins[i] = True
            elif self.use_hull and self._hull_covers(p, idx):
                ins[i] = True
            cov[i] = cov[i] or ins[i]
        return cov, ins

    def covered(self, points):
        return self.covered_and_strict(points)[0]

    def inside(self, points):
        return self.covered_and_strict(points)[1]


class GarmentOccluder:
    """The v2 proof: 9 outward rays from each sample must hit the cloth within 40 mm."""

    def __init__(self, verts, polys, edges, min_component_verts=MIN_COMPONENT_VERTS):
        import numpy as np
        import scorecard_blender as SB
        gv, gp, ge = SB.kept_penetration_mesh(verts, polys, edges, min_component_verts)
        self.verts = np.asarray(gv, dtype=np.float64)
        self.polys = gp
        self.edges = ge
        self.bvh = SB.bvh_of(self.verts, self.polys)
        samples = []
        ef = edge_face_map(self.polys)
        for (a, b), faces in ef.items():
            if len(faces) != 1:
                continue
            pa = self.verts[a]
            pb = self.verts[b]
            seg = float(np.linalg.norm(pb - pa))
            n = max(1, int(math.ceil(seg / OPEN_RIM_SAMPLE_M)))
            for k in range(n + 1):
                samples.append(pa + (pb - pa) * (float(k) / n))
        self.rim_samples = np.asarray(samples, dtype=np.float64) if samples \
            else np.zeros((0, 3), dtype=np.float64)
        self._rim_kd = None
        if len(self.rim_samples):
            from mathutils import kdtree
            kd = kdtree.KDTree(len(self.rim_samples))
            for i, s in enumerate(self.rim_samples):
                kd.insert((float(s[0]), float(s[1]), float(s[2])), i)
            kd.balance()
            self._rim_kd = kd

    def rim_dist_m(self, points):
        import numpy as np
        from mathutils import Vector
        pts = np.asarray(points, dtype=np.float64)
        out = np.full(len(pts), float("inf"), dtype=np.float64)
        if self._rim_kd is None:
            return out
        for i, p in enumerate(pts):
            hit = self._rim_kd.find(Vector(p))
            if hit[0] is not None:
                out[i] = float(hit[2])
        return out

    def rays_all(self, points, normals):
        """Per point: True only when all 9 cone rays hit the garment within 40 mm."""
        import numpy as np
        from mathutils import Vector
        pts = np.asarray(points, dtype=np.float64)
        nrm = np.asarray(normals, dtype=np.float64)
        out = np.zeros(len(pts), dtype=bool)
        for i, p in enumerate(pts):
            ok = True
            for d in cone_directions(nrm[i]):
                hit = self.bvh.ray_cast(Vector(p), Vector(d), MAX_OCCLUSION_M)
                if hit[0] is None:
                    ok = False
                    break
            out[i] = ok
        return out

    def nearest_dist_m(self, points):
        import numpy as np
        from mathutils import Vector
        pts = np.asarray(points, dtype=np.float64)
        out = np.zeros(len(pts), dtype=np.float64)
        for i, p in enumerate(pts):
            hit = self.bvh.find_nearest(Vector(p), 2.0)
            out[i] = float(hit[3]) if hit[0] is not None else 2.0
        return out


def cell_mask(garment_v, garment_polys, garment_edges, cls, tag, placed, tol=None):
    """Mask every class slot of one item/race with the v2 ray-occlusion rule."""
    import numpy as np
    import scorecard_blender as SB
    occ = GarmentOccluder(garment_v, garment_polys, garment_edges)
    cover = GarmentCover(garment_v, garment_polys, garment_edges, cls)
    slots = {}
    for slot in slots_for_class(cls):
        surf = slot_surface(placed, tag, slot)
        if surf is None:
            continue
        verts, polys = surf["verts"], surf["polys"]
        pts = np.asarray(verts, dtype=np.float64)
        normals = SB.body_vertex_normals(pts, polys)
        v_ok = occ.rays_all(pts, normals)
        v_rim = occ.rim_dist_m(pts)
        centroids = np.asarray([(pts[int(t[0])] + pts[int(t[1])] + pts[int(t[2])]) / 3.0
                                for t in polys], dtype=np.float64)
        c_norm = np.asarray([normals[list(t)].sum(axis=0) for t in polys], dtype=np.float64)
        ln = np.linalg.norm(c_norm, axis=1)
        ln[ln < 1e-12] = 1.0
        c_norm = c_norm / ln[:, None]
        c_ok = occ.rays_all(centroids, c_norm)
        c_rim = occ.rim_dist_m(centroids)
        if cls in ("shoes", "gloves"):
            _cv, ins_v = cover.covered_and_strict(pts)
            _cc, ins_c = cover.covered_and_strict(centroids)
        else:
            ins_v = ins_c = None
        keep = [False] * len(polys)
        ray_rejected = rim_held = inside_rejected = 0
        for ti, tri in enumerate(polys):
            occluded = bool(v_ok[int(tri[0])] and v_ok[int(tri[1])]
                            and v_ok[int(tri[2])] and c_ok[ti])
            near = bool(min(v_rim[int(tri[0])], v_rim[int(tri[1])],
                            v_rim[int(tri[2])], c_rim[ti]) < RIM_NEAR_M)
            held = bool(near and c_rim[ti] < RIM_HOLD_M)
            inside = True
            if cls in ("shoes", "gloves"):
                inside = bool(ins_v[int(tri[0])] and ins_v[int(tri[1])]
                              and ins_v[int(tri[2])] and ins_c[ti])
            if not occluded:
                ray_rejected += 1
                continue
            if held:
                rim_held += 1
                continue
            if not inside:
                inside_rejected += 1
                continue
            keep[ti] = True
        hidden, stats = mask_from_occlusion(keep, polys)
        data = {"slot_name": surf["name"], "total": len(polys),
                "triangles": sorted(int(i) for i in hidden),
                "hidden": len(hidden),
                "fraction": (len(hidden) / len(polys)) if polys else 0.0,
                "raw": stats["raw"], "eroded": stats["eroded"],
                "dropped_islands": stats["dropped_islands"],
                "rim_held": rim_held, "ray_rejected": ray_rejected,
                "inside_rejected": inside_rejected,
                "boundary_edges": stats["boundary_edges"]}
        bverts = stats["boundary_verts"]
        if bverts:
            d = occ.nearest_dist_m(pts[bverts])
            data["boundary_cloth_dist_min_mm"] = float(1000.0 * d.min())
        else:
            data["boundary_cloth_dist_min_mm"] = None
        # Ray holes: a hidden triangle that does not have its own full ray proof.  It cannot
        # happen by construction; the value is recomputed so the gate is not self-fulfilling.
        holes = 0
        for ti in data["triangles"]:
            tri = polys[ti]
            if not (v_ok[int(tri[0])] and v_ok[int(tri[1])]
                    and v_ok[int(tri[2])] and c_ok[ti]):
                holes += 1
        data["holes"] = holes
        data["exposed_hidden_verts"] = None
        slots[slot] = data
    return {"slots": slots}


def build_game_body(placed, tag):
    """One triangle mesh of the main UMA slots, for game-faithful renders and penetration."""
    import numpy as np
    verts, polys, face_slot = [], [], []
    slot_faces = {}
    for slot in ("Torso", "Legs", "Feet", "Hands", "Head"):
        surf = slot_surface(placed, tag, slot)
        if surf is None:
            continue
        base = len(verts)
        verts.extend([tuple(p) for p in surf["verts"]])
        for k, p in enumerate(surf["polys"]):
            polys.append(tuple(int(i) + base for i in p))
            face_slot.append(slot)
            slot_faces.setdefault(slot, []).append(len(polys) - 1)
    return {"verts": np.asarray(verts, dtype=np.float64), "polys": polys,
            "face_slot": face_slot, "slot_faces": slot_faces}


def hidden_vertices(body, cell):
    """Vertices fully removed: every incident triangle of that slot is in the mask."""
    import numpy as np
    n = len(body["verts"])
    incident = np.zeros(n, dtype=np.int64)
    hidden_inc = np.zeros(n, dtype=np.int64)
    tris_by_slot = {}
    for ti, p in enumerate(body["polys"]):
        s = body["face_slot"][ti]
        for v in p:
            incident[v] += 1
        tris_by_slot.setdefault(s, []).append(ti)
    masks = (cell or {}).get("slots") or {}
    for s, face_ids in tris_by_slot.items():
        hidden = set((masks.get(s) or {}).get("triangles") or [])
        local = {face_id: k for k, face_id in enumerate(body["slot_faces"][s])}
        for face_id in face_ids:
            if local[face_id] in hidden:
                for v in body["polys"][face_id]:
                    hidden_inc[v] += 1
    return (hidden_inc >= incident) & (incident > 0)


def _slot_occlusion_arrays(occ, surf, cls, cover):
    import numpy as np
    import scorecard_blender as SB
    pts = np.asarray(surf["verts"], dtype=np.float64)
    polys = surf["polys"]
    normals = SB.body_vertex_normals(pts, polys)
    v_ok = occ.rays_all(pts, normals)
    centroids = np.asarray([(pts[int(t[0])] + pts[int(t[1])] + pts[int(t[2])]) / 3.0
                            for t in polys], dtype=np.float64)
    c_norm = np.asarray([normals[list(t)].sum(axis=0) for t in polys], dtype=np.float64)
    ln = np.linalg.norm(c_norm, axis=1)
    ln[ln < 1e-12] = 1.0
    c_norm = c_norm / ln[:, None]
    c_ok = occ.rays_all(centroids, c_norm)
    v_rim = occ.rim_dist_m(pts)
    c_rim = occ.rim_dist_m(centroids)
    if cls in ("shoes", "gloves"):
        _cv, ins_v = cover.covered_and_strict(pts)
        _cc, ins_c = cover.covered_and_strict(centroids)
    else:
        ins_v = ins_c = None
    return {"pts": pts, "polys": polys, "v_ok": v_ok, "c_ok": c_ok,
            "v_rim": v_rim, "c_rim": c_rim, "ins_v": ins_v, "ins_c": ins_c}


def _triangle_rule_flags(arr, cls, ti, tri):
    """(occluded, held, inside) for triangle `ti` from precomputed arrays."""
    occluded = bool(arr["v_ok"][int(tri[0])] and arr["v_ok"][int(tri[1])]
                    and arr["v_ok"][int(tri[2])] and arr["c_ok"][ti])
    near = bool(min(arr["v_rim"][int(tri[0])], arr["v_rim"][int(tri[1])],
                    arr["v_rim"][int(tri[2])], arr["c_rim"][ti]) < RIM_NEAR_M)
    held = bool(near and arr["c_rim"][ti] < RIM_HOLD_M)
    inside = True
    if cls in ("shoes", "gloves"):
        inside = bool(arr["ins_v"][int(tri[0])] and arr["ins_v"][int(tri[1])]
                      and arr["ins_v"][int(tri[2])] and arr["ins_c"][ti])
    return occluded, held, inside


def evaluate_mask_cell(cell, garment_v, garment_polys, garment_edges, cls, tag, placed,
                       game, wardrobe):
    """Re-check a stored mask against the CURRENT garment (the scorecard's --mask gate).

    `ray_holes` are recomputed live with the v2 ray rule.  `hole_pixels` is the stored
    authoritative pixel-test result from `hidemask.py --pixel`; when absent the pixel gate
    is skipped (the ray gate still runs).
    """
    import numpy as np
    if cell.get("dropped_for_pixel_holes"):
        return {"present": False,
                "reason": "pixel hole test: %s px -> mask dropped, nothing hidden"
                          % cell.get("dropped_for_pixel_holes"),
                "holes": 0, "ray_holes": 0, "rule_violations": 0, "hole_pixels": 0,
                "invalid": 0}
    occ = GarmentOccluder(garment_v, garment_polys, garment_edges)
    cover = GarmentCover(garment_v, garment_polys, garment_edges, cls)
    slots = {}
    ray_total = 0
    invalid_total = 0
    for slot in (cell.get("slots") or {}):
        surf = slot_surface(placed, tag, slot)
        if surf is None:
            continue
        total = len(surf["polys"])
        raw = list((cell["slots"][slot] or {}).get("triangles") or [])
        invalid = [t for t in raw if not isinstance(t, int) or t < 0 or t >= total]
        tris = sorted({int(t) for t in raw if isinstance(t, int) and 0 <= t < total})
        arr = _slot_occlusion_arrays(occ, surf, cls, cover)
        ray_holes = 0
        rule_violations = 0
        for ti in tris:
            occluded, held, inside = _triangle_rule_flags(arr, cls, ti, surf["polys"][ti])
            if not occluded:
                ray_holes += 1
            if not (occluded and not held and inside):
                rule_violations += 1
        slots[slot] = {"hidden": len(tris), "total": total, "holes": ray_holes,
                       "rule_violations": rule_violations, "invalid": len(invalid)}
        ray_total += ray_holes
        invalid_total += len(invalid)
    pen = penetration_variants(garment_v, garment_polys, garment_edges, game, tag, cell,
                               wardrobe, slots_for_class(cls) + list(slots))
    pixel_holes = cell.get("hole_pixels")
    return {"present": True, "slots": slots, "holes": ray_total,
            "ray_holes": ray_total, "rule_violations": sum(
                int(s.get("rule_violations") or 0) for s in slots.values()),
            "hole_pixels": pixel_holes,
            "invalid": invalid_total,
            "boundary_overlap_min_mm": None,
            "body_through": pen["mask"], "penetration": pen}


# =================================================================================================
# measurement run
# =================================================================================================
def _manifest_rows(blend_dir=None, blend_path=None):
    import bpy
    base = blend_dir or os.path.dirname(bpy.data.filepath)
    path = os.path.join(base, "manifest.json")
    if not os.path.exists(path) and blend_path:
        path = os.path.join(os.path.dirname(blend_path), "manifest.json")
    if os.path.exists(path):
        with open(path, encoding="utf-8") as fh:
            return json.load(fh).get("objects_manifest") or []
    rows = []
    for ob in bpy.data.objects:
        if ob.type != "MESH" or ob.name.startswith("UMA_Human"):
            continue
        rows.append({"object": ob.name, "item": _strip_tag(ob.name),
                     "tag": "M" if ob.name.endswith("_M") else "F"})
    return rows


def _strip_tag(name):
    for suffix in ("_M", "_F"):
        if name.endswith(suffix):
            return name[:-2]
    return name


def penetration_variants(garment_v, garment_polys, garment_edges, body, tag, cell,
                         wardrobe, slots):
    """no-hide / whole-slot / mask visible poke-through on the game body.

    The scorecard's `body_penetration` is run on the UMA slot mesh, with the body vertices the
    variant removes skipped.  A vertex is visible while ANY incident triangle is visible, so the
    boundary of a mask is still counted (that is where a hole would show).
    """
    import numpy as np
    import scorecard_blender as SB
    body_v, body_polys = body["verts"], body["polys"]
    normals = SB.body_vertex_normals(body_v, body_polys)
    prepared = SB.prepare_penetration(garment_v, garment_polys, garment_edges)
    cell_slots = (cell or {}).get("slots") or {}
    if wardrobe in ("Legs", "Feet", "Hands"):
        want = {wardrobe}
    else:
        want = set(s for s in body["slot_faces"]
                   if int((cell_slots.get(s) or {}).get("hidden") or 0) > 0)
    idx = sorted({v for s in want for ti in body["slot_faces"].get(s, [])
                  for v in body["polys"][ti]})
    if not idx:
        idx = list(range(len(body_v)))
    idx = np.asarray(idx, dtype=np.int64)
    sub_v, sub_n = body_v[idx], normals[idx]

    def run(skip_global):
        skip = np.zeros(len(sub_v), dtype=bool)
        if skip_global is not None:
            if isinstance(skip_global, np.ndarray) and skip_global.dtype == bool:
                gs = np.nonzero(skip_global)[0]
            else:
                gs = skip_global
            pos = {int(g): i for i, g in enumerate(idx)}
            for g in gs:
                j = pos.get(int(g))
                if j is not None:
                    skip[j] = True
        return SB.body_penetration(garment_v, garment_polys, garment_edges, sub_v, sub_n,
                                   skip=skip, prepared=prepared)

    mask_hidden = hidden_vertices(body, cell)
    nohide = run(None)
    masked = run(mask_hidden)
    if wardrobe in ("Legs", "Feet", "Hands"):
        whole = {"covered": 0, "through": 0, "through_pct": 0.0,
                 "depth_p95_mm": 0.0, "depth_max_mm": 0.0, "dots": []}
    else:
        whole = dict(nohide)
    out = {"no_hide": nohide, "whole_slot": whole, "mask": masked}
    # The denominator stays the no-hide covered count, so a mask that removes most of a
    # covered slot cannot inflate the percentage of the few boundary vertices left visible.
    base = max(1, int(out["no_hide"].get("covered") or 0))
    for k in out:
        out[k]["through_pct"] = 100.0 * int(out[k].get("through") or 0) / base
        out[k]["covered_reference"] = base
        out[k].pop("dots", None)
    return out


def rule_dict():
    """The v2 rule, recorded in masks.json so a consumer can see what was proven."""
    return {
        "occlusion": "%d rays within %.0f deg of the body normal from each of the 3 vertices "
                     "and the centroid must ALL hit the garment within %d mm"
                     % (N_RAYS, CONE_HALF_DEG, MAX_OCCLUSION_M * 1000.0),
        "additional": "shoes/gloves: the inside/parity/hull test is AND-ed, never a substitute; "
                      "the v1 3 mm-outside band is not a hide rule",
        "open_rim": "triangles within %d mm of an open rim need full ray proof; a centroid within "
                    "%d mm of a rim is always held back"
                    % (RIM_NEAR_M * 1000.0, RIM_HOLD_M * 1000.0),
        "erosion": "one triangle ring at the hidden border, nothing filled in",
        "tiny_islands": "hidden <%d dropped" % MIN_HIDDEN_ISLAND,
        "hole_test": "pixel test, 8 views x 512 px: body in (a), background in (b), not garment "
                     "in (c)",
    }


def measure_source(out_dir, source="shipped", items=None, limit=None,
                   gloveshell=None, blend=None):
    """Compute masks for every shipped cell (or the glove shells) and write masks.json."""
    import bpy
    import scorecard_blender as SB
    import scorecard as SC

    if blend and os.path.abspath(bpy.data.filepath) != os.path.abspath(blend):
        bpy.ops.wm.open_mainfile(filepath=blend, load_ui=False)
    SB.rest_pose()
    SB.force_visible()
    bodies = {}
    for tag, name in (("M", "UMA_Human_Male"), ("F", "UMA_Human_Female")):
        ob = bpy.data.objects.get(name)
        if ob is None:
            raise RuntimeError("body missing: %s" % name)
        v, p, e = SB.evaluated_mesh(ob)
        bodies[tag] = {"ob": ob, "verts": v, "polys": p, "bvh": SB.bvh_of(v, p)}
    frames = SB.build_slot_frames({t: bodies[t]["verts"] for t in "MF"})
    placed = {t: place_slots(t, frames=frames[t]) for t in "MF"}
    game = {t: build_game_body(placed[t], t) for t in "MF"}
    print("HM_FRAMES M=%.4f m F=%.4f m" % (frames["M"]["residual_m"],
                                           frames["F"]["residual_m"]), flush=True)

    rows = _manifest_rows()
    if source == "gloveshell2":
        rows = append_gloveshell(gloveshell, rows)
    if items:
        want = {x.strip().lower() for x in items}
        rows = [r for r in rows if r["item"].lower() in want]
    rows = sorted(rows, key=lambda r: (r["item"], r["tag"]))
    if limit:
        rows = rows[:int(limit)]

    cells = []
    for i, r in enumerate(rows, 1):
        item, tag = r["item"], r["tag"]
        ob = bpy.data.objects.get(r["object"])
        if ob is None:
            print("HM_MISSING %s" % r["object"], flush=True)
            continue
        cls = SC.classify_item(item)
        wardrobe = SC.item_slot(item)
        gv, gp, ge = SB.evaluated_mesh(ob)
        try:
            cell = cell_mask(gv, gp, ge, cls, tag, placed[tag])
            cell.update({"item": item, "race": tag, "source": source,
                         "object": r["object"], "class": cls, "wardrobe_slot": wardrobe})
            pen = penetration_variants(gv, gp, ge, game[tag], tag, cell, wardrobe,
                                       slots_for_class(cls))
            cell["penetration"] = {k: {kk: vv for kk, vv in v.items() if kk != "dots"}
                                   for k, v in pen.items()}
            cells.append(cell)
            bits = []
            for s in slots_for_class(cls):
                d = cell["slots"].get(s) or {}
                if d.get("hidden"):
                    bits.append("%s %d/%d (rim held %d, ray rej %d, holes %d)" % (
                        s, d["hidden"], d["total"], d.get("rim_held") or 0,
                        d.get("ray_rejected") or 0, d.get("holes") or 0))
            print("HM %2d/%2d %-24s %s %-6s %s | through no/whole/mask %s/%s/%s" % (
                i, len(rows), item, tag, cls, "; ".join(bits) or "-",
                pen["no_hide"]["through"], pen["whole_slot"]["through"],
                pen["mask"]["through"]), flush=True)
        except Exception as exc:
            import traceback
            print("HM_FAIL %s %s: %s" % (item, tag, exc), flush=True)
            traceback.print_exc()
    payload = {"generated_by": "scripts/complete-asset/hidemask.py",
               "version": 2,
               "source": source,
               "rule": rule_dict(),
               "slots": list(SLOT_ORDER), "cells": cells}
    os.makedirs(out_dir, exist_ok=True)
    path = os.path.join(out_dir, "masks.json" if source == "shipped"
                        else "masks_%s.json" % source)
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(payload, fh, indent=1)
    if source != "shipped":
        main = os.path.join(out_dir, "masks.json")
        if os.path.exists(main):
            with open(main, encoding="utf-8") as fh:
                main_data = json.load(fh)
            main_data["cells"] = [c for c in (main_data.get("cells") or [])
                                  if c.get("source") != source] + cells
            main_data.setdefault("variants", {})[source] = path
            with open(main, "w", encoding="utf-8") as fh:
                json.dump(main_data, fh, indent=1)
            print("HM_MERGED %s source=%s" % (main, source), flush=True)
    print("HM_WROTE %s cells=%d" % (path, len(cells)), flush=True)
    return path, payload


def append_gloveshell(path, rows):
    """Append the glove-shell objects into the loaded blend, renamed and un-parented safely."""
    import bpy
    if not path or not os.path.exists(path):
        raise RuntimeError("glove shell blend missing: %s" % path)
    with bpy.data.libraries.load(path, link=False) as (src, dst):
        names = [n for n in src.objects if n.endswith(("_M", "_F"))]
        dst.objects = names
    added = []
    for src_name, ob in zip(list(names), list(dst.objects)):
        if ob is None:
            continue
        base = ob.name
        if base.startswith("GLVSHELL_"):
            base = base[len("GLVSHELL_"):]
        if "." in base:
            head, tail = base.rsplit(".", 1)
            if tail.isdigit():
                base = head
        tag = "M" if base.endswith("_M") else "F"
        ob.name = "GLVSHELL_" + base
        parent = bpy.data.objects.get("Hips" if tag == "M" else "Hips_Female")
        if parent is not None:
            ob.parent = parent
        for m in list(ob.modifiers):
            ob.modifiers.remove(m)
        if ob.name not in bpy.context.scene.collection.objects:
            try:
                bpy.context.scene.collection.objects.link(ob)
            except Exception:
                pass
        bpy.context.view_layer.update()
        added.append({"object": ob.name, "item": _strip_tag(base), "tag": tag,
                      "source": "gloveshell2"})
    return added


def write_gloveshell(out_dir, gloveshell, items=None, limit=None):
    import bpy
    return measure_source(out_dir, source="gloveshell2", items=items, limit=limit,
                          gloveshell=gloveshell)


# =================================================================================================
# pixel hole test (authoritative): 8 views x 512 px, a/b/c, in Blender
# =================================================================================================
def _flat_emit(name, color):
    import bpy
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    em = nt.nodes.new("ShaderNodeEmission")
    em.inputs["Color"].default_value = color
    em.inputs["Strength"].default_value = 1.0
    nt.links.new(em.outputs["Emission"], out.inputs["Surface"])
    return mat


def _mesh_object(name, verts, polys, mat, hide=True):
    import bpy
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(float(x) for x in v) for v in verts], [],
                   [tuple(int(i) for i in p) for p in polys])
    me.update()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    ob.data.materials.append(mat)
    ob.hide_render = hide
    return ob


def _pixel_setup(res):
    import bpy
    scene = bpy.context.scene
    try:
        scene.render.engine = "BLENDER_EEVEE_NEXT"
    except Exception:
        try:
            scene.render.engine = "BLENDER_EEVEE"
        except Exception:
            pass
    scene.render.film_transparent = False
    world = bpy.data.worlds.get("HM_PixelWorld") or bpy.data.worlds.new("HM_PixelWorld")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs[0].default_value = (0.0, 0.0, 0.0, 1.0)
        bg.inputs[1].default_value = 0.0
    try:
        scene.view_settings.view_transform = "Standard"
        scene.view_settings.look = "None"
        scene.view_settings.exposure = 0.0
        scene.view_settings.gamma = 1.0
    except Exception:
        pass
    scene.render.filter_size = 0.01
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGB"
    scene.render.image_settings.color_depth = "8"
    scene.render.resolution_x = res
    scene.render.resolution_y = res
    scene.render.resolution_percentage = 100
    try:
        scene.eevee.taa_render_samples = 1
    except Exception:
        pass


def _view_direction(az_deg, elev_deg):
    from mathutils import Vector
    a = math.radians(az_deg)
    e = math.radians(elev_deg)
    return Vector((math.sin(a) * math.cos(e), -math.cos(a) * math.cos(e), math.sin(e)))


def _frame_view(cam, lo, hi, az_deg):
    import numpy as np
    from mathutils import Vector
    lo = np.asarray(lo, dtype=np.float64)
    hi = np.asarray(hi, dtype=np.float64)
    c = (lo + hi) / 2.0
    ext = hi - lo
    a = abs(float(az_deg)) % 180.0
    if a < 1e-6:
        span = max(float(ext[0]), float(ext[2])) * 1.16
    elif abs(a - 90.0) < 1e-6:
        span = max(float(ext[1]), float(ext[2])) * 1.16
    else:
        span = max(float(ext[0]) * 1.05 + float(ext[1]) * 1.05,
                   float(ext[2])) * 1.10
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = max(span, 0.02)
    cam.data.clip_start = 0.01
    cam.data.clip_end = 40.0
    return Vector((float(c[0]), float(c[1]), float(c[2])))


def _render_to(path):
    import bpy
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


def _load_rgb(path):
    import bpy
    import numpy as np
    img = bpy.data.images.load(path, check_existing=False)
    try:
        img.colorspace_settings.name = "Non-Color"
    except Exception:
        pass
    w, h = int(img.size[0]), int(img.size[1])
    buf = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(buf)
    bpy.data.images.remove(img)
    return buf.reshape(h, w, 4)[::-1, :, :3]


def _pixel_counts(paths):
    """Hole pixels per view from the three renders; numpy, no PIL."""
    import numpy as np
    out = {}
    for view, pa, pb, pc in paths:
        a = _load_rgb(pa)
        b = _load_rgb(pb)
        c = _load_rgb(pc)
        r, g = a[..., 0], a[..., 1]
        body_a = (r > PIXEL_BODY_R) & (g < PIXEL_BODY_G)
        body_b = (b[..., 0] > PIXEL_BODY_R) & (b[..., 1] < PIXEL_BODY_G)
        bg_b = (b[..., 0] < PIXEL_BG) & (b[..., 1] < PIXEL_BG)
        garment_c = (c[..., 1] > PIXEL_GARMENT_G) & (c[..., 0] < PIXEL_GARMENT_G)
        hole = body_a & bg_b & (~garment_c)
        loose = body_a & (~body_b) & (~garment_c)
        out[view] = {"hole": int(hole.sum()), "loose": int(loose.sum()),
                     "_hole_mask": hole, "_a": a}
    return out


def _write_overlay(path, a, hole, view):
    import bpy
    import numpy as np
    h, w = hole.shape
    arr = np.clip(a.copy(), 0.0, 1.0)
    arr[hole] = np.array([1.0, 0.0, 1.0], dtype=np.float32)
    rgba = np.ones((h, w, 4), dtype=np.float32)
    rgba[..., :3] = arr
    img = bpy.data.images.new("HM_HoleOverlay_" + view, width=w, height=h, alpha=False)
    img.pixels.foreach_set(rgba[::-1].ravel())
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)


def _masked_game_polys(game, cell):
    drop = set()
    for slot, data in (cell.get("slots") or {}).items():
        face_ids = game["slot_faces"].get(slot, [])
        for tri in data.get("triangles") or []:
            if 0 <= int(tri) < len(face_ids):
                drop.add(face_ids[int(tri)])
    return [p for i, p in enumerate(game["polys"]) if i not in drop]


def _pixel_summary(cells):
    summary = {"views": [v[0] for v in PIXEL_VIEWS], "res": PIXEL_RES,
               "cells": 0, "cell_holes": {}, "dropped": [],
               "hole_pixels_total": 0}
    for cell in cells or []:
        if cell.get("hole_pixels") is None:
            continue
        key = "%s %s %s" % (cell.get("item"), cell.get("race"),
                            cell.get("source", "shipped"))
        summary["cells"] += 1
        summary["cell_holes"][key] = int(cell.get("hole_pixels") or 0)
        summary["hole_pixels_total"] += int(cell.get("hole_pixels") or 0)
        if cell.get("dropped_for_pixel_holes"):
            summary["dropped"].append({"cell": key,
                                       "holes_before_drop":
                                           int(cell.get("dropped_for_pixel_holes"))})
    return summary


def refresh_pixel_summary(out_dir):
    """Rewrite each masks*.json's top-level pixel summary from its own cell records."""
    for name in ("masks.json", "masks_gloveshell2.json"):
        path = os.path.join(out_dir, name)
        if not os.path.exists(path):
            continue
        with open(path, encoding="utf-8") as fh:
            data = json.load(fh)
        data["pixel_test"] = _pixel_summary(data.get("cells") or [])
        with open(path, "w", encoding="utf-8") as fh:
            json.dump(data, fh, indent=1)
        print("PIXEL_SUMMARY %s cells=%d holes=%d dropped=%d" % (
            path, data["pixel_test"]["cells"], data["pixel_test"]["hole_pixels_total"],
            len(data["pixel_test"]["dropped"])), flush=True)


def _patch_pixel_results(out_dir, records):
    """Merge pixel-test records into masks.json and masks_gloveshell2.json (by cell key)."""
    by_key = {(r["item"], r["race"], r["source"]): r for r in records}
    for name in ("masks.json", "masks_gloveshell2.json"):
        path = os.path.join(out_dir, name)
        if not os.path.exists(path):
            continue
        with open(path, encoding="utf-8") as fh:
            data = json.load(fh)
        for cell in data.get("cells") or []:
            rec = by_key.get((cell.get("item"), cell.get("race"),
                              cell.get("source", "shipped")))
            if rec is None:
                continue
            cell["pixel"] = {k: v for k, v in rec.items() if not k.startswith("_")}
            cell["hole_pixels"] = int(rec["hole_pixels"])
            if rec.get("dropped"):
                cell["slots"] = {}
                cell["hidden"] = 0
                cell["dropped_for_pixel_holes"] = int(rec.get("holes_before_drop") or 0)
                cell["dropped_reason"] = ("pixel hole test: %d hole pixels; mask dropped, "
                                          "nothing hidden" % int(rec.get("holes_before_drop") or 0))
            else:
                cell.pop("dropped_for_pixel_holes", None)
                cell.pop("dropped_reason", None)
        data["pixel_test"] = _pixel_summary(data.get("cells") or [])
        with open(path, "w", encoding="utf-8") as fh:
            json.dump(data, fh, indent=1)


def pixel_test(out_dir, mask_path=None, items=None, races="MF", res=PIXEL_RES,
               gloveshell=None, sources=("shipped",), limit=None):
    """The authoritative hole test.  Renders a/b/c per cell/view, drops masks with holes."""
    import bpy
    import scorecard_blender as SB
    out_dir = os.path.abspath(out_dir)
    payload = load_masks(mask_path or os.path.join(out_dir, "masks.json"))
    if gloveshell:
        append_gloveshell(gloveshell, [])
    SB.rest_pose()
    SB.force_visible()
    for ob in bpy.data.objects:
        if ob.type == "MESH":
            ob.hide_render = True
    body_v = {}
    for tag, name in (("M", "UMA_Human_Male"), ("F", "UMA_Human_Female")):
        ob = bpy.data.objects.get(name)
        if ob is None:
            raise RuntimeError("body missing: %s" % name)
        body_v[tag] = SB.evaluated_mesh(ob)[0]
    frames = SB.build_slot_frames(body_v)
    placed = {tag: place_slots(tag, frames=frames[tag]) for tag in "MF"}
    game = {tag: build_game_body(placed[tag], tag) for tag in "MF"}
    _pixel_setup(res)
    cam = SB.make_camera()
    body_mat = _flat_emit("HM_PX_Body", (1.0, 0.0, 0.0, 1.0))
    gar_mat = _flat_emit("HM_PX_Garment", (0.0, 1.0, 0.0, 1.0))
    full = {tag: _mesh_object("HM_PX_full_" + tag, game[tag]["verts"], game[tag]["polys"],
                              body_mat) for tag in "MF"}
    pixel_dir = os.path.join(out_dir, "pixel")
    overlay_dir = os.path.join(out_dir, "overlays")
    os.makedirs(pixel_dir, exist_ok=True)
    os.makedirs(overlay_dir, exist_ok=True)
    cells = []
    for cell in payload.get("cells") or []:
        if cell.get("source", "shipped") not in sources:
            continue
        if cell.get("race") not in races:
            continue
        if items and cell.get("item") not in items:
            continue
        cells.append(cell)
    cells = sorted(cells, key=lambda c: (c.get("item"), c.get("race"), c.get("source")))
    if limit:
        cells = cells[:int(limit)]
    records = []
    for idx, cell in enumerate(cells, 1):
        item, tag = cell["item"], cell["race"]
        src = cell.get("source", "shipped")
        ob = bpy.data.objects.get(cell.get("object"))
        if ob is None and src == "shipped":
            ob = bpy.data.objects.get("%s_%s" % (item, tag))
        if ob is None:
            print("PIXEL_MISSING %s %s %s" % (item, tag, cell.get("object")), flush=True)
            continue
        safe = item.replace(" ", "_")
        cell_dir = os.path.join(pixel_dir, "%s_%s_%s" % (safe, tag, src))
        os.makedirs(cell_dir, exist_ok=True)
        gv, gp, _ge = SB.evaluated_mesh(ob)
        gar = _mesh_object("HM_PX_gar_%s_%s" % (safe, tag), gv, gp, gar_mat)
        lo, hi = SB.garment_bounds(ob)
        masked = _mesh_object("HM_PX_mask_%s_%s" % (safe, tag),
                              game[tag]["verts"], _masked_game_polys(game[tag], cell), body_mat)
        paths = []
        for view, az, elev in PIXEL_VIEWS:
            centre = _frame_view(cam, lo, hi, az)
            d = _view_direction(az, elev)
            SB.aim(cam, centre, d, 6.0)
            pa = os.path.join(cell_dir, "%s_a.png" % view)
            pb = os.path.join(cell_dir, "%s_b.png" % view)
            pc = os.path.join(cell_dir, "%s_c.png" % view)
            full[tag].hide_render = False
            masked.hide_render = True
            gar.hide_render = True
            _render_to(pa)
            full[tag].hide_render = True
            masked.hide_render = False
            _render_to(pb)
            gar.hide_render = False
            _render_to(pc)
            gar.hide_render = True
            masked.hide_render = True
            paths.append((view, pa, pb, pc))
        counts = _pixel_counts(paths)
        holes = sum(v["hole"] for v in counts.values())
        view_counts = {v: counts[v]["hole"] for v in counts}
        rec = {"item": item, "race": tag, "source": src,
               "object": cell.get("object"),
               "hole_pixels": 0, "holes_before_drop": int(holes),
               "dropped": False, "views": view_counts,
               "dir": os.path.relpath(cell_dir, out_dir).replace("\\", "/")}
        if holes:
            worst = max(counts, key=lambda v: counts[v]["hole"])
            overlay = os.path.join(overlay_dir, "%s_%s_%s_holes.png" % (safe, tag, src))
            _write_overlay(overlay, counts[worst]["_a"], counts[worst]["_hole_mask"], worst)
            rec["overlay"] = os.path.relpath(overlay, out_dir).replace("\\", "/")
            rec["overlay_view"] = worst
            print("PIXEL_HOLES %s %s %s: %d -> dropping mask" % (item, tag, src, holes),
                  flush=True)
            cell["slots"] = {}
            cell["hidden"] = 0
            rec["dropped"] = True
            masked.hide_render = True
            for view, az, elev in PIXEL_VIEWS:
                centre = _frame_view(cam, lo, hi, az)
                SB.aim(cam, centre, _view_direction(az, elev), 6.0)
                pb = os.path.join(cell_dir, "%s_b.png" % view)
                pc = os.path.join(cell_dir, "%s_c.png" % view)
                full[tag].hide_render = False
                gar.hide_render = True
                _render_to(pb)
                gar.hide_render = False
                _render_to(pc)
                gar.hide_render = True
            counts2 = _pixel_counts(paths)
            holes2 = sum(v["hole"] for v in counts2.values())
            rec["views_after_drop"] = {v: counts2[v]["hole"] for v in counts2}
            rec["hole_pixels_after_drop"] = int(holes2)
            rec["hole_pixels"] = int(holes2)
        else:
            rec["hole_pixels"] = int(holes)
        records.append(rec)
        masked.hide_render = True
        gar.hide_render = True
        bpy.data.objects.remove(masked, do_unlink=True)
        bpy.data.objects.remove(gar, do_unlink=True)
        print("PIXEL %2d/%2d %-24s %s %-7s holes=%d%s" % (
            idx, len(cells), item, tag, src, rec["hole_pixels"],
            " (dropped %d)" % holes if holes else ""), flush=True)
    _patch_pixel_results(out_dir, records)
    print("PIXEL_DONE cells=%d -> %s" % (len(records), pixel_dir), flush=True)
    return records


# =================================================================================================
# game-faithful renders (the 3-column cells sheet)
# =================================================================================================
def _skin_material():
    import bpy
    mat = bpy.data.materials.get("HM_Skin")
    if mat is None:
        mat = bpy.data.materials.new("HM_Skin")
    mat.use_nodes = True
    mat.use_backface_culling = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Base Color"].default_value = (1.0, 0.15, 0.48, 1.0)
    if "Roughness" in bsdf.inputs:
        bsdf.inputs["Roughness"].default_value = 0.62
    if "Subsurface Weight" in bsdf.inputs:
        bsdf.inputs["Subsurface Weight"].default_value = 0.05
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    return mat


def _body_object(name, body, keep_faces, mat):
    import bpy
    me = bpy.data.meshes.new("HM_" + name)
    polys = [body["polys"][i] for i in keep_faces]
    me.from_pydata([tuple(v) for v in body["verts"]], [], polys)
    me.update()
    ob = bpy.data.objects.new("HM_" + name, me)
    bpy.context.scene.collection.objects.link(ob)
    ob.data.materials.append(mat)
    ob.hide_render = True
    return ob


def _build_bodies(placed, game, tag, mat):
    """No-hide, each whole-slot removal, and per-item masked bodies (built on demand)."""
    import bpy
    out = {"nohide": _body_object("body_%s_nohide" % tag, game,
                                  range(len(game["polys"])), mat),
           "whole": {}}
    for take in ("Legs", "Feet", "Hands", "Torso", "Head"):
        if take not in game["slot_faces"]:
            continue
        drop = set(game["slot_faces"][take])
        keep = [i for i in range(len(game["polys"])) if i not in drop]
        out["whole"][take] = _body_object("body_%s_no_%s" % (tag, take), game, keep, mat)
    out["mask"] = {}
    return out


def _mask_body(bodies, game, tag, cell, mat):
    drop = set()
    for slot, data in (cell.get("slots") or {}).items():
        face_ids = game["slot_faces"].get(slot, [])
        for tri in data.get("triangles") or []:
            if 0 <= int(tri) < len(face_ids):
                drop.add(face_ids[int(tri)])
    keep = [i for i in range(len(game["polys"])) if i not in drop]
    key = "%s|%s" % (cell.get("item"), cell.get("race"))
    if key not in bodies["mask"]:
        bodies["mask"][key] = _body_object("body_%s_mask_%s" % (
            tag, cell.get("item")), game, keep, mat)
    return bodies["mask"][key]


def _hide_all_bodies(bodies):
    bodies["nohide"].hide_render = True
    for ob in bodies["whole"].values():
        ob.hide_render = True
    for ob in bodies["mask"].values():
        ob.hide_render = True


def render_cells(out_dir, mask_path=None, items=None, races="MF", variants=None,
                 res=600, limit=None):
    """Per item: 3 columns (no hide / whole slot / mask v2) x 3 views x M/F, 600 px."""
    import bpy
    import scorecard_blender as SB
    variants = variants or ("nohide", "whole", "mask")
    out_dir = os.path.abspath(out_dir)
    payload = load_masks(mask_path or os.path.join(out_dir, "masks.json"))
    cells = [c for c in (payload.get("cells") or [])
             if c.get("source", "shipped") == "shipped"]
    SB.rest_pose()
    SB.force_visible()
    SB.textured_setup()
    SB.ensure_lighting()
    cam = SB.make_camera()
    mat = _skin_material()
    bodies, games, placed = {}, {}, {}
    body_v = {}
    for tag in "MF":
        body_v[tag] = SB.evaluated_mesh(bpy.data.objects.get(
            "UMA_Human_Male" if tag == "M" else "UMA_Human_Female"))[0]
    frames = SB.build_slot_frames(body_v)
    for tag in "MF":
        placed[tag] = place_slots(tag, frames=frames[tag])
        games[tag] = build_game_body(placed[tag], tag)
        bodies[tag] = _build_bodies(placed[tag], games[tag], tag, mat)
    garments = [o for o in bpy.data.objects
                if o.type == "MESH" and not o.name.startswith(("UMA_Human", "HM_"))]
    for ob in garments:
        ob.hide_render = True
    for name in ("UMA_Human_Male", "UMA_Human_Female"):
        ob = bpy.data.objects.get(name)
        if ob is not None:
            ob.hide_render = True
    tile_dir = os.path.join(out_dir, "tiles")
    cells_dir = os.path.join(out_dir, "cells")
    os.makedirs(tile_dir, exist_ok=True)
    os.makedirs(cells_dir, exist_ok=True)
    by_item = {}
    for cell in cells:
        by_item.setdefault(cell["item"], {})[cell["race"]] = cell
    items = sorted(by_item) if not items else [i for i in items if i in by_item]
    if limit:
        items = items[:int(limit)]
    front = {"M": -1.0, "F": -1.0}
    rendered = []
    for item in items:
        for tag in races:
            cell = by_item.get(item, {}).get(tag)
            if cell is None:
                continue
            ob = bpy.data.objects.get(cell["object"])
            if ob is None:
                print("HM_RENDER_MISSING %s %s" % (item, cell.get("object")), flush=True)
                continue
            _hide_all_bodies(bodies[tag])
            ob.hide_render = False
            lo, hi = SB.garment_bounds(ob)
            wardrobe = cell.get("wardrobe_slot")
            mb = _mask_body(bodies[tag], games[tag], tag, cell, mat)
            show = {"nohide": bodies[tag]["nohide"], "mask": mb,
                    "whole": (bodies[tag]["whole"].get(wardrobe)
                              if wardrobe in bodies[tag]["whole"] else bodies[tag]["nohide"])}
            for view in ("front", "side", "back"):
                look = SB.frame_box(cam, lo, hi, view, 1.30)
                for var in variants:
                    _hide_all_bodies(bodies[tag])
                    show[var].hide_render = False
                    path = os.path.join(tile_dir, "%s_%s_%s_%s.png" % (item, tag, var, view))
                    SB.render_view(cam, look, view, path, res, front[tag])
                    rendered.append(path)
            show["nohide"].hide_render = True
            if show["whole"] is not show["nohide"]:
                show["whole"].hide_render = True
            mb.hide_render = True
            ob.hide_render = True
            print("HM_RENDER %s %s" % (item, tag), flush=True)
    print("HM_RENDER_DONE tiles=%d -> %s" % (len(rendered), tile_dir), flush=True)
    return rendered


# =================================================================================================
# contact sheets (host Python + PIL)
# =================================================================================================
COLUMNS = (("nohide", "no hide"), ("whole", "whole slot (today)"),
           ("mask", "triangle mask v2"))
ROWS = (("M", "front"), ("M", "side"), ("M", "back"),
        ("F", "front"), ("F", "side"), ("F", "back"))


def compose(out_dir, items=None, tile=600):
    """One image per item: 3 columns x (M/F front/side/back), plus a contact sheet."""
    from PIL import Image, ImageDraw, ImageFont
    out_dir = os.path.abspath(out_dir)
    tile_dir = os.path.join(out_dir, "tiles")
    cells_dir = os.path.join(out_dir, "cells")
    os.makedirs(cells_dir, exist_ok=True)
    cell_files = sorted(f for f in os.listdir(tile_dir) if f.endswith(".png")) \
        if os.path.isdir(tile_dir) else []
    items_found = set()
    for f in cell_files:
        for tag in ("_M_", "_F_"):
            if tag in f:
                items_found.add(f.split(tag)[0])
    items = sorted(items_found) if not items else [i for i in items if i in items_found]
    label_w, header_h = 130, 46
    width = label_w + len(COLUMNS) * tile
    height = header_h + len(ROWS) * tile
    try:
        font = ImageFont.truetype(r"C:\Windows\Fonts\arial.ttf", 22)
        small = ImageFont.truetype(r"C:\Windows\Fonts\arial.ttf", 16)
        tiny = ImageFont.truetype(r"C:\Windows\Fonts\arial.ttf", 12)
    except Exception:
        font = small = tiny = ImageFont.load_default()
    made = []
    for item in items:
        sheet = Image.new("RGB", (width, height), (18, 18, 22))
        draw = ImageDraw.Draw(sheet)
        draw.text((10, 14), item[:22], fill=(235, 235, 240), font=small)
        for ci, (_key, label) in enumerate(COLUMNS):
            draw.text((label_w + ci * tile + 10, 14), label, fill=(210, 210, 215), font=font)
        for ri, (tag, view) in enumerate(ROWS):
            y = header_h + ri * tile
            draw.text((10, y + 10), "%s %s" % (tag, view), fill=(210, 210, 215), font=small)
            for ci, (key, _label) in enumerate(COLUMNS):
                path = os.path.join(tile_dir, "%s_%s_%s_%s.png" % (item, tag, key, view))
                x = label_w + ci * tile
                if not os.path.exists(path):
                    draw.rectangle([x, y, x + tile - 1, y + tile - 1], fill=(38, 38, 44))
                    draw.text((x + 10, y + 10), "no render", fill=(150, 150, 150), font=small)
                    continue
                im = Image.open(path).convert("RGB")
                if im.size != (tile, tile):
                    im = im.resize((tile, tile), Image.LANCZOS)
                sheet.paste(im, (x, y))
                draw.rectangle([x, y, x + tile - 1, y + tile - 1], outline=(55, 55, 62))
        path = os.path.join(cells_dir, "%s.png" % item)
        sheet.save(path)
        made.append(path)
        print("WROTE %s" % path, flush=True)
    if made:
        thumb_w = 240
        thumbs = []
        for path in made:
            im = Image.open(path).convert("RGB")
            h = int(round(thumb_w * im.height / im.width))
            thumbs.append((os.path.basename(path)[:-4],
                           im.resize((thumb_w, h), Image.LANCZOS)))
        cols = 8
        rows = (len(thumbs) + cols - 1) // cols
        ch = max(t.height for _n, t in thumbs) + 26
        cw = thumb_w + 12
        contact = Image.new("RGB", (cols * cw + 12, rows * ch + 12), (14, 14, 18))
        cd = ImageDraw.Draw(contact)
        for i, (name, im) in enumerate(thumbs):
            x = 12 + (i % cols) * cw
            y = 12 + (i // cols) * ch
            contact.paste(im, (x, y))
            cd.text((x, y + im.height + 4), name[:30], fill=(215, 215, 220), font=tiny)
        spath = os.path.join(out_dir, "sheet.png")
        contact.save(spath)
        print("WROTE %s (%d items)" % (spath, len(made)), flush=True)
    return made


# =================================================================================================
# selftest - pure Python, no bpy
# =================================================================================================
def _cylinder(radius, z0, z1, seg=16, caps=True):
    verts, polys = [], []
    for k in range(seg):
        a = 2.0 * math.pi * k / seg
        verts.append((radius * math.cos(a), radius * math.sin(a), z0))
    for k in range(seg):
        a = 2.0 * math.pi * k / seg
        verts.append((radius * math.cos(a), radius * math.sin(a), z1))
    for k in range(seg):
        k2 = (k + 1) % seg
        polys.append((k, k2, seg + k2))
        polys.append((k, seg + k2, seg + k))
    if caps:
        polys.append(tuple(range(seg))[::-1])
        polys.append(tuple(range(seg, 2 * seg)))
    return verts, polys


def selftest():
    passed = failed = 0
    details = []

    def check(name, ok, detail=""):
        nonlocal passed, failed
        if ok:
            passed += 1
        else:
            failed += 1
            details.append("%s%s" % (name, (": " + detail) if detail else ""))

    # a chain of four triangles: 0-1-2-3, each pair sharing one edge
    tris = [(0, 3, 1), (1, 3, 4), (1, 4, 2), (2, 4, 5)]
    nb, ef = adjacency(4, tris)
    check("adjacency_shares_edges", nb[0] == {1} and nb[1] == {0, 2} and nb[3] == {2},
          "%s" % nb)
    check("adjacency_mesh_boundary", len(ef[(0, 3)]) == 1)

    keep = [True] * 4
    hidden, st = mask_from_occlusion(keep, tris)
    check("all_occluded_all_hidden", hidden == {0, 1, 2, 3}, "%s" % sorted(hidden))
    check("all_occluded_no_erosion", st["eroded"] == 0, "%s" % st)

    keep = [True, True, True, False]
    hidden, st = mask_from_occlusion(keep, tris)
    check("one_not_occluded_drops_triangle", 3 not in hidden, "%s" % sorted(hidden))
    check("erosion_removes_border", hidden == {0, 1}, "%s" % sorted(hidden))
    check("erosion_count", st["eroded"] == 1, "%s" % st)

    keep = [True, False, False, False]
    hidden, st = mask_from_occlusion(keep, tris)
    check("tiny_island_dropped", not hidden and st["dropped_islands"] == 1, "%s" % st)

    edges, verts = boundary_edges({1, 2}, tris, ef)
    check("boundary_has_border_edges", (1, 3) in edges and (2, 4) in edges, "%s" % edges)
    check("boundary_vertices", {1, 2, 3, 4} <= verts, "%s" % sorted(verts))

    # rule constants
    check("occlusion_40mm", abs(MAX_OCCLUSION_M - 0.040) < 1e-12)
    check("cone_35deg_9rays", abs(CONE_HALF_DEG - 35.0) < 1e-12 and N_RAYS == 9)
    check("rim_15mm_hold_5mm", abs(RIM_NEAR_M - 0.015) < 1e-12
          and abs(RIM_HOLD_M - 0.005) < 1e-12)
    dirs = cone_directions((0.0, 0.0, 1.0))
    check("cone_count_9", len(dirs) == 9, "%d" % len(dirs))

    def _ang(d):
        return math.degrees(math.acos(max(-1.0, min(1.0, d[2]))))

    check("cone_angles",
          all(abs(_ang(d) - (0.0 if i == 0 else CONE_HALF_DEG)) < 1e-6
              for i, d in enumerate(dirs)),
          "%s" % [round(_ang(d), 3) for d in dirs])

    # synthetic open-rim case: a garment tube around a body cylinder.  Nothing above the rim
    # may hide, and a triangle whose centroid is within 5 mm of the rim is held back.
    gar_v, gar_p = _cylinder(0.060, -0.150, 0.050, seg=24, caps=False)
    caster = MeshRayCaster(gar_v, gar_p)
    seg = 24
    rim_pts = [gar_v[k] for k in range(seg)] + [gar_v[seg + k] for k in range(seg)]
    rim_dist = rim_distance_fn(rim_pts)

    def body_point(angle, z, r=0.050):
        return (r * math.cos(angle), r * math.sin(angle), z)
    above_ok = True
    for z in (0.060, 0.080, 0.120, 0.180):
        for k in range(8):
            a = 2.0 * math.pi * k / 8
            p = body_point(a, z)
            n = (math.cos(a), math.sin(a), 0.0)
            hit = rays_all_hit(caster, p, n)
            hide, _d = triangle_rule([p, body_point(a + 0.1, z), body_point(a + 0.2, z)],
                                     [n, n, n], caster, rim_dist)
            if hit or hide:
                above_ok = False
    check("open_rim_nothing_above_hides", above_ok)
    inside_ok = True
    for z in (-0.120, -0.080, -0.030, 0.000):
        for k in range(4):
            a = 2.0 * math.pi * k / 4
            p = body_point(a, z)
            n = (math.cos(a), math.sin(a), 0.0)
            if not rays_all_hit(caster, p, n):
                inside_ok = False
    check("tube_inside_fully_occluded", inside_ok)
    p = body_point(0.0, 0.048, r=0.057)
    n = (1.0, 0.0, 0.0)
    hide_always, det_hold = triangle_rule(
        [body_point(0.0, 0.048, r=0.057), body_point(0.01, 0.048, r=0.057),
         body_point(0.02, 0.048, r=0.057)], [n, n, n],
        AlwaysHitCaster(), rim_dist)
    check("rim_hold_near_centroid", (not hide_always) and det_hold["rim_held"], "%s" % det_hold)
    hide_mid, det_mid = triangle_rule(
        [body_point(0.0, -0.060), body_point(0.1, -0.060), body_point(0.2, -0.060)],
        [n, n, n], AlwaysHitCaster(), rim_dist)
    check("rim_allows_middle", hide_mid and not det_mid["rim_held"], "%s" % det_mid)

    # pixel classification
    a = [(1.0, 0.0, 0.0)] * 4
    b = [(1.0, 0.0, 0.0), (0.0, 0.0, 0.0), (1.0, 0.0, 0.0), (1.0, 0.0, 0.0)]
    c_bad = [(1.0, 0.0, 0.0), (0.0, 0.0, 0.0), (0.0, 1.0, 0.0), (1.0, 0.0, 0.0)]
    holes = hole_mask(a, b, c_bad)
    check("pixel_hole_detected", holes == [False, True, False, False], "%s" % holes)
    c_ok = [(1.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 1.0, 0.0), (1.0, 0.0, 0.0)]
    check("pixel_garment_covers", not any(hole_mask(a, b, c_ok)))
    check("pixel_body_not_removed", not any(hole_mask(a, a, c_bad)))

    # mask JSON validation
    cell = {"slots": {"Feet": {"total": 4, "hidden": 2, "triangles": [0, 2]}}}
    ok, errs = validate_cell(cell, {"Feet": {"total": 4}})
    check("validate_ok", ok, "; ".join(errs))
    bad = {"slots": {"Feet": {"total": 4, "hidden": 2, "triangles": [0, 4]}}}
    ok, errs = validate_cell(bad, {"Feet": {"total": 4}})
    check("validate_out_of_range", not ok and errs, "%s" % errs)
    bad = {"slots": {"Feet": {"total": 4, "hidden": 2, "triangles": [2, 0]}}}
    ok, errs = validate_cell(bad, {"Feet": {"total": 4}})
    check("validate_sorted", not ok and errs, "%s" % errs)
    bad = {"slots": {"Feet": {"total": 4, "hidden": 2, "triangles": [0, 1, 2]}}}
    ok, errs = validate_cell(bad, {"Feet": {"total": 4}})
    check("validate_count", not ok and errs, "%s" % errs)

    payload = {"cells": [{"item": "A", "race": "M", "source": "shipped", "slots": {}},
                         {"item": "A", "race": "M", "source": "gloveshell2", "slots": {}}]}
    check("mask_cell_shipped", mask_cell(payload, "A", "M") is payload["cells"][0])
    check("mask_cell_source", mask_cell(payload, "A", "M", "gloveshell2")
          is payload["cells"][1])
    check("mask_cell_missing", mask_cell(payload, "B", "M") is None)
    check("head_only_hats", slots_for_class("hats")[-1] == "Head"
          and "Head" not in slots_for_class("tops"))
    check("all_classes_have_four_slots",
          all(slots_for_class(c)[:4] == list(SLOT_ORDER)
              for c in ("tops", "jackets", "pants", "shoes", "gloves", "armour", "other")))

    print("HIDEMASK SELFTEST %d passed, %d failed" % (passed, failed))
    for d in details:
        print("  FAIL " + d)
    return passed, failed


# =================================================================================================
# CLI
# =================================================================================================
def _args():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else argv[1:]
    out = {"out": OUT_DEFAULT, "items": None, "limit": None, "mode": "measure",
           "gloveshell": None, "mask": None, "races": "MF", "variants": None,
           "res": PIXEL_RES, "sources": ("shipped",)}
    i = 0
    while i < len(args):
        a = args[i]
        if a == "--out" and i + 1 < len(args):
            out["out"] = args[i + 1]; i += 2
        elif a == "--items" and i + 1 < len(args):
            out["items"] = [x.strip() for x in args[i + 1].split(",") if x.strip()]; i += 2
        elif a == "--limit" and i + 1 < len(args):
            out["limit"] = int(args[i + 1]); i += 2
        elif a == "--gloveshell" and i + 1 < len(args):
            out["gloveshell"] = args[i + 1]; i += 2
        elif a == "--mask" and i + 1 < len(args):
            out["mask"] = args[i + 1]; i += 2
        elif a == "--races" and i + 1 < len(args):
            out["races"] = args[i + 1]; i += 2
        elif a == "--variants" and i + 1 < len(args):
            out["variants"] = tuple(args[i + 1].split(",")); i += 2
        elif a == "--res" and i + 1 < len(args):
            out["res"] = int(args[i + 1]); i += 2
        elif a == "--sources" and i + 1 < len(args):
            out["sources"] = tuple(args[i + 1].split(",")); i += 2
        elif a == "--render":
            out["mode"] = "render"; i += 1
        elif a == "--compose":
            out["mode"] = "compose"; i += 1
        elif a == "--selftest":
            out["mode"] = "selftest"; i += 1
        elif a == "--glove-masks":
            out["mode"] = "glove_masks"; i += 1
        elif a == "--pixel":
            out["mode"] = "pixel"; i += 1
        elif a == "--pixel-summary":
            out["mode"] = "pixel_summary"; i += 1
        elif a == "--template":
            out["mode"] = "template"; i += 1
        else:
            i += 1
    return out


def write_template(out_dir):
    """A tiny hand-written mask file, used by the scorecard selftest (no bpy needed)."""
    os.makedirs(out_dir, exist_ok=True)
    path = os.path.join(out_dir, "masks_template.json")
    payload = {"generated_by": "hidemask.py --template", "version": 2, "source": "shipped",
               "cells": [{"item": "Red_Joggers", "race": "M", "source": "shipped",
                          "class": "shoes", "wardrobe_slot": "Feet",
                          "hole_pixels": 0,
                          "slots": {"Feet": {"slot_name": "MaleFeet", "total": 768,
                                             "triangles": [0, 1], "hidden": 2,
                                             "hole_pixels": 0, "holes": 0}}}]}
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(payload, fh, indent=1)
    print("WROTE %s" % path)
    return path


def main():
    args = _args()
    if args["mode"] == "selftest":
        passed, failed = selftest()
        raise SystemExit(0 if failed == 0 else 1)
    if args["mode"] == "template":
        write_template(args["out"])
        return
    if args["mode"] == "compose":
        compose(args["out"], items=args["items"])
        return
    if args["mode"] == "pixel_summary":
        refresh_pixel_summary(args["out"])
        return
    import bpy
    if args["mode"] == "render":
        render_cells(args["out"], mask_path=args["mask"], items=args["items"],
                     races=args["races"], variants=args["variants"], res=args["res"],
                     limit=args["limit"])
        return
    if args["mode"] == "pixel":
        pixel_test(args["out"], mask_path=args["mask"], items=args["items"],
                   races=args["races"], res=args["res"], gloveshell=args["gloveshell"],
                   sources=args["sources"], limit=args["limit"])
        return
    if args["mode"] == "glove_masks":
        write_gloveshell(args["out"], args["gloveshell"], items=args["items"],
                         limit=args["limit"])
        return
    measure_source(args["out"], source="shipped", items=args["items"],
                   limit=args["limit"])


if __name__ == "__main__":
    main()
