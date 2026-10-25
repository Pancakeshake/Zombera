"""Cut report: enumerate the loops a mesh already has, and propose the ones it needs.

WHY THIS IS REPORT-ONLY. The settled design is "all candidates ranked, never auto-cut, `--apply <ids>` to act".
Auto-cutting would delete geometry on a guess, and this project has paid for guesses before: a permutation
sweep minimising a global distance shipped a garment backwards for a whole session, and a 64-ray sampler
resonated with 64-vertex rings so the verdict flipped on a half-step rotation. Nothing here removes a vertex.
It measures, ranks, draws the result on the asset and prints the command that would apply it.

TWO KINDS OF LOOP, BECAUSE THE MESH COMES IN TWO KINDS:

  * an OPEN mesh already HAS its openings - a shirt has a collar, a hem and two cuffs. They must be ORDERED
    before anything can be said about them: a cuff and a hem are both "a set of boundary vertices", and only
    the ordered ring gives a perimeter, a plane, an area and therefore a shape.
  * a CLOSED shell has none - `Swat Boots` and `Swat Gloves` measure 0 loops. For those a cut must be
    PROPOSED: slice the mesh with a plane and read back the ring the slice makes. That ring is drawn on the
    asset but the mesh is not modified, because `bmesh.ops.bisect_plane` here runs on a throwaway copy.

Every number printed is measured from the mesh. `class` is a guess and is labelled as one.

    blender -b build26.blend --python scripts/complete-asset/cut_report.py -- \
        --objects "White_Shirt,Swat Boots" --outdir clothes-fit/build26/steps/03-cut --render
"""

import math
import os
import sys
from collections import defaultdict

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
sep = argv.index("--") if "--" in argv else len(argv)
tail = argv[sep + 1:] if sep < len(argv) else []

# Defaults only. `main()` fills these; nothing here touches the filesystem, so importing this module for its
# geometry functions costs nothing and writes nothing.
outdir = ""
REPORT = ""
_lines = []
# Every knob `main()` parses also has a module default, because `cut_lineup.py` imports the render helpers and
# `setup_render` reads `resolution`. A function that works only when another module's main() has run is a
# NameError waiting for its first import - which is exactly how it failed.
objects = []
views = "front,three_quarter,back"
resolution = 900
do_render = False
body_name = ""
max_loops = 16
max_proposals = 5


def log(msg=""):
    print(msg, flush=True)
    _lines.append(str(msg))
    try:
        with open(REPORT, "w", encoding="utf-8") as handle:
            handle.write("\n".join(_lines) + "\n")
    except OSError:
        pass


# ---------------------------------------------------------------------------------------------- mesh access
def world_points(obj):
    matrix = obj.matrix_world
    return [matrix @ vertex.co for vertex in obj.data.vertices]


def faces(obj):
    """Every polygon's vertex loop, whatever its size.

    NOT triples. `White_Shirt` is a 438-QUAD mesh, and reading a fixed `(v0, v1, v2)` from each polygon invented
    an edge 2-0 that does not exist while missing 2-3 and 3-0 - measured, that turned a 4-loop garment into
    "32 loops" with a 26.6 m perimeter on a 0.95 m object. Both real and invented edges then looked shared or
    unshared more or less at random.
    """
    return [tuple(poly.vertices) for poly in obj.data.polygons]


def boundary_edges(polys):
    """Edges used by exactly one face.

    COUNTED, not assumed: an edge shared by three faces is not a boundary, and a mesh can carry both a real
    boundary and a non-manifold seam. Counting keeps the two apart.
    """
    counts = defaultdict(int)
    for poly in polys:
        n = len(poly)
        for k in range(n):
            a, b = poly[k], poly[(k + 1) % n]
            counts[(a, b) if a < b else (b, a)] += 1
    return [edge for edge, count in counts.items() if count == 1]


def ordered_loops(edges):
    """Chain boundary edges into rings by walking them, so a loop has an ORDER.

    THIS IS THE MISSING PIECE. `boundary_rings()` in EquipClothesOnUmaBody.py returns sorted vertex indices,
    which is enough to count loops and useless for measuring one: sorted indices cannot tell a cuff that has
    been stretched from a cuff that has been pinched, because perimeter needs the sequence.
    """
    adjacency = defaultdict(list)
    for a, b in edges:
        adjacency[a].append(b)
        adjacency[b].append(a)

    unused = set(edges)
    loops = []
    while unused:
        start_edge = next(iter(unused))
        unused.discard(start_edge)
        loop = [start_edge[0], start_edge[1]]
        while True:
            current = loop[-1]
            step = None
            for candidate in adjacency[current]:
                key = (current, candidate) if current < candidate else (candidate, current)
                if key in unused:
                    step = candidate
                    break
            if step is None:
                break
            key = (current, step) if current < step else (step, current)
            unused.discard(key)
            if step == loop[0]:
                break
            loop.append(step)
        loops.append(loop)
    return loops


def newell(points, loop):
    """Plane normal and area from the ordered ring. Newell, not a first-three-vertices cross product: the ring
    is not planar and three vertices only describe a triangle."""
    normal = Vector((0.0, 0.0, 0.0))
    count = len(loop)
    for index in range(count):
        current = points[loop[index]]
        following = points[loop[(index + 1) % count]]
        normal.x += (current.y - following.y) * (current.z + following.z)
        normal.y += (current.z - following.z) * (current.x + following.x)
        normal.z += (current.x - following.x) * (current.y + following.y)
    area = normal.length / 2.0
    return (normal.normalized() if normal.length > 1e-12 else Vector((0.0, 0.0, 1.0))), area


def measure(points, loop):
    ordered = [points[index] for index in loop]
    count = len(ordered)
    centre = sum(ordered, Vector((0.0, 0.0, 0.0))) / count
    perimeter = sum((ordered[(k + 1) % count] - ordered[k]).length for k in range(count))
    normal, area = newell(points, loop)

    # A cuff is round and flat; a torn seam is neither. Both numbers are ratios, so they do not depend on the
    # garment's scale - which matters because these meshes run from a 0.07 m glove hole to a 1.3 m hem.
    roundness = (4.0 * math.pi * area / (perimeter * perimeter)) if perimeter > 1e-9 else 0.0
    deviation = [(point - centre).dot(normal) for point in ordered]
    planar = math.sqrt(sum(d * d for d in deviation) / count)
    reach = max((point - centre).length for point in ordered) * 2.0
    # The ORDERED ring travels with its own metrics. Sorting the list by score below would otherwise separate
    # a measurement from the sequence it measures, and the marker would draw a different loop.
    return {"order": loop, "verts": count, "perimeter": perimeter, "area": area, "roundness": roundness,
            "planar": planar, "diameter": reach, "centre": centre, "normal": normal}


# ---------------------------------------------------------------------------------------------- classification
def classify(loops):
    """Label each ring from the shape of the whole set, and rank it for a human to read.

    A GUESS, and the output says so. Every rule below is about relationships BETWEEN loops, not absolute
    thresholds, because absolute thresholds do not transfer: a glove's wrist hole and a shirt's hem differ by an
    order of magnitude and both are legitimate openings.

    `id` is assigned BEFORE any sorting and never changes; `rank` is the display order. Sorting the list and
    re-labelling afterwards silently re-points every id at a different loop between runs.
    """
    for index, loop in enumerate(loops):
        loop["id"] = index + 1
        loop["rank"] = index + 1
    if not loops:
        return loops

    by_verts = sorted(range(len(loops)), key=lambda k: loops[k]["verts"], reverse=True)
    for index in by_verts[1:]:
        loops[index]["class"] = "opening"
    loops[by_verts[0]]["class"] = "main opening"

    # A mirrored pair of similar rings is a pair of sleeves, almost regardless of size.
    for first in range(len(loops)):
        for second in range(first + 1, len(loops)):
            one, two = loops[first], loops[second]
            if abs(one["perimeter"] - two["perimeter"]) > 0.18 * max(one["perimeter"], two["perimeter"]):
                continue
            if one["centre"].x * two["centre"].x >= 0.0:
                continue
            if abs(abs(one["centre"].x) - abs(two["centre"].x)) > 0.05:
                continue
            one["class"] = "cuff (mirrored pair)"
            two["class"] = "cuff (mirrored pair)"
            one["pair"] = two["id"]
            two["pair"] = one["id"]

    # COLLAR AND HEM ARE SHAPE CLAIMS, not position claims. Only a round, flat ring can be one; the helmet's
    # rear skirt is the highest and largest ring on that mesh and it is neither, so position alone labelled a
    # ragged 3.1 m flap "collar". Roundness below PAIR_ROUND is reported as `ragged opening` instead.
    def round_enough(loop):
        return loop["roundness"] >= 0.60

    free = [index for index, loop in enumerate(loops) if "pair" not in loop and round_enough(loop)]
    if free:
        highest = max(free, key=lambda k: loops[k]["centre"].z)
        lowest = min(free, key=lambda k: loops[k]["centre"].z)
        loops[highest]["class"] = "collar"
        if lowest != highest:
            loops[lowest]["class"] = "hem"
    for loop in loops:
        if "pair" not in loop and loop["class"] in ("opening", "main opening"):
            loop["class"] = "ragged opening" if loop["roundness"] < 0.40 else "opening"

    for loop in loops:
        # Cut plausibility: a ring worth cutting is round, flat and one continuous piece. The score ORDERS the
        # list for a human; it is never a threshold that acts.
        flat = 1.0 / (1.0 + loop["planar"] / max(loop["diameter"], 1e-6) * 12.0)
        loop["score"] = max(0.0, min(1.0, loop["roundness"] * 0.7 + flat * 0.3))
    loops.sort(key=lambda loop: loop["score"], reverse=True)
    for rank, loop in enumerate(loops, start=1):
        loop["rank"] = rank
    return loops


# ---------------------------------------------------------------------------------------------- proposals
def plane_ring(points, polys, plane_co, plane_no, eps=1e-9):
    """The ring a plane would cut, built from the faces it crosses. Returns (loops, ring_points).

    NOT `bmesh.ops.bisect_plane`. That creates the ring, but it reports it mixed in with the fragments of every
    edge it split, and the ring it does make passes through vertices where several cut edges meet - measured,
    the greedy chain walk shredded a single wrist ring into 58 pieces of seven vertices each, and the "best"
    candidate became a 7-vertex stub. Crossing the edges directly is exact, has no ambiguous vertex case, and
    needs no mesh copy, so nothing can be modified by accident.

    A face crossed by a plane has exactly two crossed edges, and those two crossings are one segment of the
    ring. Chaining the segments gives the loops, and their order falls out of the walk.
    """
    distance = [(point - plane_co).dot(plane_no) for point in points]

    def side(value):
        return 1 if value > eps else (-1 if value < -eps else 0)

    crossings = {}          # undirected edge key -> ring point
    for poly in polys:
        count = len(poly)
        for k in range(count):
            a, b = poly[k], poly[(k + 1) % count]
            key = (a, b) if a < b else (b, a)
            if key in crossings:
                continue
            da, db = distance[a], distance[b]
            if side(da) == 0 or side(db) == 0 or side(da) == side(db):
                continue
            t = da / (da - db)
            crossings[key] = points[a].lerp(points[b], t)
    if not crossings:
        return [], []

    ring_points = list(crossings.values())
    index_of = {key: position for position, key in enumerate(crossings)}
    links = defaultdict(list)
    for poly in polys:
        count = len(poly)
        keys = []
        for k in range(count):
            a, b = poly[k], poly[(k + 1) % count]
            key = (a, b) if a < b else (b, a)
            if key in crossings:
                keys.append(key)
        if len(keys) == 2:
            one, two = index_of[keys[0]], index_of[keys[1]]
            links[one].append(two)
            links[two].append(one)

    unused = {(one, two) for one in links for two in links[one] if one < two}
    loops = []
    while unused:
        first = next(iter(unused))
        unused.discard(first)
        chain = [first[0], first[1]]
        while True:
            current = chain[-1]
            step = None
            for candidate in links[current]:
                key = (current, candidate) if current < candidate else (candidate, current)
                if key in unused:
                    step = candidate
                    break
            if step is None:
                break
            key = (current, step) if current < step else (step, current)
            unused.discard(key)
            if step == chain[0]:
                break
            chain.append(step)
        loops.append(chain)
    loops.sort(key=len, reverse=True)
    return loops, ring_points


def principal_axes(points):
    """The object's own axes, longest variance first. Returns ([(axis Vector, extent float)], centre).

    WORLD AXES ARE NOT ENOUGH. A glove pair reaches diagonally down the arms, so an x/y/z sweep only ever grazes
    it: measured, all twelve world-axis planes scored 0.42 roundness on `Swat Gloves` and none of them was the
    wrist opening. The wrist is perpendicular to the hand's own long axis, whichever way that points.
    """
    import numpy
    array = numpy.array([[point.x, point.y, point.z] for point in points], dtype="f8")
    centre = Vector(array.mean(axis=0))
    centred = array - numpy.array(centre)
    values, vectors = numpy.linalg.eigh(numpy.cov(centred, rowvar=False))
    axes = []
    for position in numpy.argsort(values)[::-1]:              # eigh returns ascending eigenvalues
        axis = Vector(vectors[:, position]).normalized()
        projection = centred @ numpy.array(axis)
        axes.append((axis, float(projection.max() - projection.min())))
    return axes, centre


def island_count(polys):
    """How many separate pieces the mesh is in, counted by union-find over shared vertices.

    NEEDED TO JUDGE RING COUNTS. A pair of boots cut by one horizontal plane makes several contour rings, and
    scoring `rings == 1` as a bonus treats that correct cut as a worse answer than a single wrong one. The
    expected number of rings scales with the number of pieces, so the count has to be normalised by it.
    """
    parent = {}

    def find(x):
        while parent[x] != x:
            parent[x] = parent[parent[x]]
            x = parent[x]
        return x

    def union(a, b):
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[rb] = ra

    for poly in polys:
        for vertex in poly:
            parent.setdefault(vertex, vertex)
        for k in range(1, len(poly)):
            union(poly[0], poly[k])
    return len({find(vertex) for vertex in parent})


def propose(obj, points, polys, limit=5):
    """Sweep a plane along the WORLD axes and the object's own axes, and rank by how round the ring is.

    WORLD AXES BELONG IN THIS LIST. They were dropped for principal axes on the grounds that a diagonal object
    is only grazed by an x/y/z sweep, which is true - and it cost the single most important cut in the set. A
    boot is worn with its shaft opening HORIZONTAL, so its shaft is a world-Z plane; the boot's own principal
    axis is slanted because the boot leans, so a cut along it slices the top at an angle and makes an oval on the
    upper-front face instead of an opening. Measured against a hand edit: the correct cut removes 13 vertices
    spanning 0.008 m in Z and 0.653 m in X - a level ring at z=0.163 - and no principal-axis candidate was
    within 0.1 of it.

    `limit` is a parameter rather than a module global: this function is imported by `cut_lineup.py`, and a
    library call that silently depends on a value set inside another module's `main()` failed with a NameError
    the first time it was used that way.

    Deliberately not anatomical. Naming a boot's shaft without a foot marker is how this project put finger
    bones on the feet; the plane search reports what it measured and lets the render say whether it is right.
    """
    pieces = island_count(polys)
    axes = [(("world", name), axis, None)
            for name, axis in (("x", Vector((1, 0, 0))), ("y", Vector((0, 1, 0))), ("z", Vector((0, 0, 1))))]
    own, centre = principal_axes(points)
    axes += [(("principal", index + 1), axis, extent) for index, (axis, extent) in enumerate(own)]

    span = max([extent for _axis, extent in own if extent] or [1.0])
    proposals = []
    for (kind, label), axis, own_extent in axes:
        extent = own_extent or max(span, 1.0)
        for fraction in (0.08, 0.15, 0.25, 0.75, 0.80, 0.85, 0.92):
            # World planes are positioned from the object's bounding box along that axis; principal planes from
            # the centroid plus an offset, because the centroid already lies on the principal axis.
            if kind == "world":
                low = min(getattr(point, label) for point in points)
                high = max(getattr(point, label) for point in points)
                offset = low + (high - low) * fraction - getattr(centre, label)
                plane_co = centre + axis * offset
            else:
                offset = (fraction - 0.5) * extent
                plane_co = centre + axis * offset
            loops, ring_points = plane_ring(points, polys, plane_co, axis)
            if not loops or len(loops[0]) < 8:
                continue
            metres = measure(ring_points, loops[0])
            # A REAL OPENING IS ROUND AND SMALL RELATIVE TO THE OBJECT. Scoring "exactly one ring" as a bonus
            # ranked a slab cut lengthwise through a boot top - one ring, 3.0 m perimeter, 0.39 roundness - above
            # the boot's actual shaft opening at 0.97 roundness. A slice through the whole object produces exactly
            # the same shape of evidence as an opening, so the bound has to be geometric.
            if metres["perimeter"] > 1.6 * span:
                continue
            rings = len(loops)
            # Expect up to two contours per piece; a pair of boots legitimately makes four.
            ring_factor = 1.0 if rings <= 2 * pieces else (0.5 if rings <= 4 * pieces else 0.2)
            score = metres["roundness"] * ring_factor
            if score < 0.35:
                continue
            proposals.append({"axis": axis_index_of(kind, label, own),
                              "kind": kind, "label": label,
                              "axis_vector": axis, "fraction": fraction,
                              "plane": plane_co, "normal": axis.copy(), "loops": rings,
                              "verts": metres["verts"], "perimeter": metres["perimeter"],
                              "roundness": metres["roundness"], "score": score,
                              "points": ring_points, "loop": loops[0], "all_loops": loops,
                              "at": getattr(plane_co, label) if kind == "world" else offset,
                              "extent": extent})
    proposals.sort(key=lambda item: item["score"], reverse=True)
    return proposals[:limit]


def axis_index_of(kind, label, own):
    """A stable integer for the axis, so a candidate has an identifier that does not move between runs."""
    if kind == "world":
        return {"x": 0, "y": 1, "z": 2}[label]
    return 3 + int(label) - 1


def face_normal(points, face):
    a, b, c = points[face[0]], points[face[1]], points[face[2]]
    normal = (b - a).cross(c - a)
    return normal.normalized() if normal.length > 1e-12 else Vector((0.0, 0.0, 0.0))


def connected_patches(polys, mask):
    """Group face indices into patches that touch, restricted to the masked faces."""
    edge_faces = defaultdict(list)
    for index, face in enumerate(polys):
        if not mask[index]:
            continue
        count = len(face)
        for k in range(count):
            a, b = face[k], face[(k + 1) % count]
            edge_faces[(a, b) if a < b else (b, a)].append(index)

    parent = {index: index for index in range(len(polys)) if mask[index]}

    def find(x):
        while parent[x] != x:
            parent[x] = parent[parent[x]]
            x = parent[x]
        return x

    for holders in edge_faces.values():
        for other in holders[1:]:
            ra, rb = find(holders[0]), find(other)
            if ra != rb:
                parent[rb] = ra

    groups = defaultdict(list)
    for index in parent:
        groups[find(index)].append(index)
    return list(groups.values())


def surface_components(polys):
    """Face groups joined by shared edges: one per modelled PIECE.

    This is the unit a hand edit works in. A plug of body volume inside a garment is its own piece - it is not
    welded to the shell - so deleting the piece is "hollow this", while deleting the faces inside a swept column
    is "cut a slice through whatever the column crosses", which is how half a helmet's mask came off.
    """
    return connected_patches(polys, [True] * len(polys))


def polygon_area(points, face):
    """Area of one face, whatever its size. `newell` already does this for any ordered loop."""
    _normal, area = newell(points, face)
    return area


def face_centroid(points, face):
    total = Vector((0.0, 0.0, 0.0))
    for index in face:
        total += points[index]
    return total / float(len(face))


def plane_basis(normal):
    """Two unit vectors spanning the ring's plane. Any perpendicular will do, as long as both sides use it."""
    seed = Vector((0.0, 0.0, 1.0)) if abs(normal.z) < 0.9 else Vector((1.0, 0.0, 0.0))
    u = normal.cross(seed).normalized()
    return u, normal.cross(u).normalized()


def point_in_ring(ring_2d, point_2d):
    """Even-odd crossing test in the ring's own plane."""
    x, y = point_2d
    crossings = 0
    count = len(ring_2d)
    for k in range(count):
        ax, ay = ring_2d[k]
        bx, by = ring_2d[(k + 1) % count]
        if (ay > y) != (by > y):
            t = (y - ay) / (by - ay)
            if ax + t * (bx - ax) > x:
                crossings += 1
    return crossings % 2 == 1


def enclosed_faces(points, polys, tolerance=0.1):
    """Which faces are BURIED: a ray along the face's own outward normal hits a wall facing back at it.

    Alone this is far too broad - measured 23% of every garment, because folded cloth and thickness rims make
    concave pockets everywhere. Its job is only to say, inside a swept column, which faces are interior geometry
    rather than the object's own outside surface passing through.
    """
    size = [max(p[k] for p in points) - min(p[k] for p in points) for k in range(3)]
    diagonal = max(Vector(size).length, 1e-9)
    tree = BVHTree.FromPolygons(points, polys, all_triangles=False)
    step = diagonal * 1e-4
    flags = []
    for index, face in enumerate(polys):
        normal = face_normal(points, face)
        if normal.length < 0.5:
            flags.append(False)
            continue
        location, hit_normal, hit_index, _distance = tree.ray_cast(
            face_centroid(points, face) + normal * step, normal, diagonal * 1.5)
        flags.append(location is not None and hit_index is not None and hit_index != index
                     and hit_normal.dot(normal) < -tolerance)
    return flags


# A COLLAR LOOKS ACROSS THE NECK AND A FILL LOOKS ALONG IT.
#
# This is the difference two earlier rules could not express. Whole-piece removal took the collar with the fill.
# Interiority (a ray along the face's normal hitting a wall facing back) kept the ring but took the collar's INNER
# wall too, opening a hole centred at z +0.355 and spanning 0.242 x 0.268 m where the hand edit that showed where
# the hole belongs removed 0.0477 m2 at (0.000, -0.004, +0.300) spanning 0.207 x 0.159.
#
# Orientation separates them because the two surfaces face different ways: the collar is a ring you look across, so
# its normals are radial, and the fill is a disk you look through, so its normals are axial. One dot product, and
# the boundary between the two groups IS the rim - measured, at 0.70 the axial set is 14 faces totalling 0.0463 m2
# centred (0.000, +0.009, +0.307) whose border is a SINGLE loop of 12 vertices, against a hand edit of 0.0477 m2 at
# (0.000, -0.004, +0.300). At 0.50 the border frays into seven loops; at 0.85 the fill is undershot to 0.0240 m2.
AXIAL_FILL = 0.70
# How far a bore may reach ABOVE the ring that measured it, in metres. The ring is the dish's rim; the layers that
# block a neck sit on either side of it, and the collar rises past it. Nothing above this belongs to the hole.
BORE_ABOVE_RIM = 0.030
# Above this share of enclosed faces the piece is a plug and there is no ring to protect - the helmet's interior
# plate is 92.9% and taking it whole is correct.
WHOLE_PIECE_ENCLOSED = 0.90


def fill_faces(points, polys, component, enclosed, axial=AXIAL_FILL, whole_share=WHOLE_PIECE_ENCLOSED):
    """Which faces of a fill piece to remove, and by which rule. Returns (faces, rule, enclosed_share).

    THREE RULES, in this order, because each answers a case the previous one gets wrong:
      whole - the piece is a plug (>= 90% enclosed): no ring exists to preserve. The helmet's interior plate.
      bore  - the piece is a COLLAR with a fill in it: measure the collar's ring, then delete everything inside a
              vertical cylinder of that radius. A volume test, so it removes the SECOND LAYER as well - picking
              faces by orientation removes one surface and leaves the layer behind it, which is the one that
              blocks the garment being placed.
      enclosed - no ring to measure: fall back to the interiority set rather than returning nothing.
    """
    inside = [index for index in component if enclosed[index]]
    share = len(inside) / float(len(component))
    if share >= whole_share:
        return list(component), "whole", share
    bore, detail = bore_faces(points, polys, component, enclosed, axial=axial)
    if bore:
        # `bore_faces` also returns a non-empty AXIAL SET with no ring (line "no ring round the fill"), and that
        # detail has no `radius`. Formatting it crashed the whole cut on Hi_Vis_Jacket (build 236): KeyError
        # 'radius'. The face set is still the right answer - there is simply no measured radius to quote.
        if "radius" in detail:
            rule = "bore r=%.4f m" % detail["radius"]
        else:
            rule = "bore (%s)" % detail.get("reason", "no radius")
        return bore, rule, share
    if inside:
        return inside, "enclosed", share
    return [], "nothing", share


def seed_bore_from_loops(points, polys, component, margin=0.03):
    """Bore from the OPENING a plug blocks, instead of from the plug's own footprint.

    A closed plug has no ring of its own, and cutting to its silhouette carried the jaw's outer surface with it -
    two stray slots and the back of the collar. The opening is the honest seed: it already exists in the mesh, its
    radius is the radius the hole should be, and a cylinder through it removes whatever is in the way, which is the
    plug. The loop whose rim lies nearest the piece is the one the piece is blocking.

    Vertical is preferred for the same reason as `bore_faces`: a ring's Newell normal is a poor fit and boring along
    a tilted one dug through a garment's back panel.
    """
    loops = [ring for ring in ordered_loops(boundary_edges(polys)) if len(ring) >= 4]
    if not loops:
        return None
    vertices = {index for face in component for index in polys[face]}
    centre_of_piece = sum((points[index] for index in vertices), Vector((0.0, 0.0, 0.0))) / len(vertices)
    nearest, ring = min(((sum((points[i] - centre_of_piece).length for i in ring) / len(ring)), ring)
                        for ring in loops)
    centre = sum((points[index] for index in ring), Vector((0.0, 0.0, 0.0))) / len(ring)
    normal, _area = newell(points, ring)
    if abs(normal.z) < 0.5:
        normal = -normal if normal.dot(centre_of_piece - centre) >= 0.0 else normal
    else:
        normal = Vector((0.0, 0.0, 1.0))
    radial = [((points[index] - centre) - normal * (points[index] - centre).dot(normal)).length
              for index in ring]
    radius = sum(radial) / len(radial)
    along = [(points[index] - centre).dot(normal) for index in vertices]
    return {"axis": normal, "centre": centre, "radius": radius, "ring": len(ring),
            "low": min(along) - margin, "high": max(along) + margin, "seeded_from": "loop %.3f m away" % nearest}
    """Andrew's monotone chain. Returns the hull's points anticlockwise, so it can be used as a profile ring."""
    ordered = sorted(points_2d)
    if len(ordered) < 3:
        return ordered

    def cross(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])

    lower = []
    for point in ordered:
        while len(lower) >= 2 and cross(lower[-2], lower[-1], point) <= 0:
            lower.pop()
        lower.append(point)
    upper = []
    for point in reversed(ordered):
        while len(upper) >= 2 and cross(upper[-2], upper[-1], point) <= 0:
            upper.pop()
        upper.append(point)
    return lower[:-1] + upper[:-1]


def convex_hull(points_2d):
    """Andrew's monotone chain. Returns the hull's points anticlockwise, so it can be used as a profile ring."""
    ordered = sorted(points_2d)
    if len(ordered) < 3:
        return ordered

    def cross(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])

    lower = []
    for point in ordered:
        while len(lower) >= 2 and cross(lower[-2], lower[-1], point) <= 0:
            lower.pop()
        lower.append(point)
    upper = []
    for point in reversed(ordered):
        while len(upper) >= 2 and cross(upper[-2], upper[-1], point) <= 0:
            upper.pop()
        upper.append(point)
    return lower[:-1] + upper[:-1]


def silhouette_ring(points, polys, component):
    """The outline a PLUG occupies, as a ring in the plane it lies in. Returns (ring, axis, centre, low, high).

    A PLUG HAS NO BOUNDARY RING TO MEASURE. It is a closed piece (the helmet's interior plate is 92.9% enclosed),
    so there is no rim to snap a cut to, and the first attempt simply deleted every quad the piece projected onto -
    which produced one big opening PLUS two stray slots where the piece reached past the jaw, and took the back of
    the collar with it. The silhouette is the outline of the piece itself: project its vertices into its own best
    plane, take the convex hull, and cut to that. One ring, one hole, and the size is the piece's size rather than
    whatever its projection happens to cover.
    """
    axis = Vector((0.0, 0.0, 0.0))
    for face in component:
        axis += face_normal(points, polys[face])
    if axis.length < 1e-9:
        axis = Vector((0.0, 0.0, 1.0))
    axis = axis.normalized()
    vertices = {index for face in component for index in polys[face]}
    centre = sum((points[index] for index in vertices), Vector((0.0, 0.0, 0.0))) / len(vertices)
    u, v = plane_basis(axis)
    flat = [((points[index] - centre).dot(u), (points[index] - centre).dot(v)) for index in vertices]
    hull = convex_hull(flat)
    ring = [centre + u * x + v * y for (x, y) in hull]
    along = [(points[index] - centre).dot(axis) for index in vertices]
    return ring, axis, centre, min(along) - 0.02, max(along) + 0.02


def inside_profile(ring, axis, centre, low, high, point, tolerance=1.0):
    """Is `point` inside the prism a profile ring sweeps along its axis?"""
    offset = point - centre
    reach = offset.dot(axis)
    if reach < low or reach > high:
        return False
    u, v = plane_basis(axis)
    ring_2d = [((corner - centre).dot(u), (corner - centre).dot(v)) for corner in ring]
    return point_in_ring(ring_2d, (offset.dot(u), offset.dot(v)))


def bore_faces(points, polys, component, enclosed, axial=AXIAL_FILL, margin=0.015, vertical=True,
               layers_only=True, inset=0.0):
    """Bore a measured cylinder through a collar and delete everything inside it. Returns (faces, detail).

    `inset` pulls the circle IN from the measured ring by that much. The armour's piece is the collar and the dish
    as ONE piece (85 faces, r 0.033..0.149), so the radius is what decides how much collar survives, and an inset is
    the direct trade: a smaller hole, a wider collar. It moves neither the centre nor the axis.

    WHY A CYLINDER AND NOT A FACE SELECTION. Selecting faces by which way they look removes exactly one SURFACE -
    the one that looks along the neck - and leaves the second layer behind, which is the layer that actually stops
    the garment being placed on the body. Measured on the armour: two layers sit in the neck, so an orientation cut
    opens the hole and still blocks it. A cylinder is a VOLUME test, so it removes whatever is in the way whatever
    it faces, and the collar - which is outside the radius - is untouched by construction.

    THE CIRCLE IS MEASURED, NOT CHOSEN:
      1. the collar piece's enclosed faces give the axis they agree on;
      2. the faces looking along that axis are the fill, and their boundary is the neck opening;
      3. that ring's plane gives the cylinder's axis, its centroid the centre, and its mean radius the radius.

    `margin` widens the cylinder along its axis so a second layer slightly in front of or behind the ring is still
    inside it, and does NOT widen the radius - the radius is the collar's own measurement.
    """
    inside = [index for index in component if enclosed[index]]
    axis = Vector((0.0, 0.0, 0.0))
    for index in inside:
        axis += face_normal(points, polys[index])
    if axis.length < 1e-9:
        return [], {"reason": "no axis"}
    axis = axis.normalized()

    face_axis = [index for index in component
                 if abs(face_normal(points, polys[index]).dot(axis)) >= axial]
    if not face_axis:
        return [], {"reason": "nothing faces along the axis"}

    # The ring that bounds the fill: the largest boundary loop of the axial set.
    counts = defaultdict(int)
    for index in face_axis:
        face = polys[index]
        n = len(face)
        for k in range(n):
            a, b = face[k], face[(k + 1) % n]
            counts[(a, b) if a < b else (b, a)] += 1
    loops = ordered_loops([edge for edge, used in counts.items() if used == 1])
    if not loops:
        return face_axis, {"reason": "no ring round the fill", "axis": axis, "faces": len(face_axis)}
    ring = max(loops, key=len)
    # THE BORE IS VERTICAL, AND THAT IS A MEASUREMENT. The ring's own plane normal comes out (-0.02, +0.58, -0.81)
    # - 36 degrees off vertical - because a twelve-sided ring round a dished fill is a poor plane fit, and boring
    # along it dug through the back panel. The two layers the bore has to pass are stacked along +z (centres
    # z +0.335 and z +0.275, 6 cm apart in z and within 1 cm in x and y), so the hole is vertical and the ring is
    # used only for what it measures well: its CENTRE and its RADIUS.
    ring_normal, _area = newell(points, ring)
    if vertical:
        ring_normal = Vector((0.0, 0.0, 1.0))
    elif ring_normal.dot(axis) < 0.0:
        ring_normal = -ring_normal
    centre = sum((points[index] for index in ring), Vector((0.0, 0.0, 0.0))) / len(ring)

    radial = []
    for index in ring:
        offset = points[index] - centre
        radial.append((offset - ring_normal * offset.dot(ring_normal)).length)
    radius = sum(radial) / len(radial)
    if inset:
        radius = max(radius - inset, 0.02)

    # DEPTH IS THE EXTENT OF THE LAYERS THAT BLOCK THE HOLE - NOT THE PIECE'S OWN EXTENT.
    #
    # Two earlier depths were both wrong, in opposite directions. Measured over every vertex of the mesh, the
    # cylinder ran the whole height of the garment and - with the ring's plane tilted 36 degrees off vertical - bored
    # out the back panel, 4 regions and 0.2266 m2 instead of a neck hole. Measured over the PIECE instead, which is
    # what this did next, the armour's bore was 24 cm tall (z 0.221..0.460) because the piece it was boring is the
    # collar and the collar is 24 cm tall. That is a volume test doing what it was told, and it removed 44 quads and
    # 0.10536 m2 where the two layers the neck actually has are 0.0669 m2 together: the collar's upper wall went with
    # the lid, and the garment that came out had a collar lying flat instead of standing. The user's own hand cut of
    # the same neck is 0.0477 m2.
    #
    # A bore has to reach through what BLOCKS it, which is the axial faces inside the circle - the layers - and no
    # further. Their extent along the axis plus `margin` is that depth, and the collar's wall above them is simply
    # outside the cylinder.
    layers = []
    for index in face_axis:
        offset = face_centroid(points, polys[index]) - centre
        if (offset - ring_normal * offset.dot(ring_normal)).length <= radius:
            layers.append(index)
    depth = layers if layers else face_axis
    along = [(face_centroid(points, polys[index]) - centre).dot(ring_normal) for index in depth]
    low, high = min(along) - margin, max(along) + margin
    # The uncapped top travels with the bore so the retopo side can still take a LAYER that sits above the cap
    # without taking the collar's wall: see `in_bore` in cut_transfer.py and the note below.
    high_layer = high
    # THE TOP IS CAPPED AT THE RING, NOT AT THE LAYERS' TOP. Measured on the armour, the piece being bored is the
    # COLLAR AND THE DISH AS ONE PIECE - 85 faces, r 0.033..0.149, z 0.242..0.436 - so the only thing keeping a
    # collar is the cylinder's radius, and everything the bore reaches above the ring is collar it does not get to
    # keep. With the top at the layers' extent (z +0.385) the rim's own silhouette rose to z 0.394, and a height-per-
    # angle sweep round the neck found the rim above the collar's top edge over three of twelve sectors - 90 degrees
    # at the front-left with no collar at all, and 0.015..0.042 m everywhere else. BORE_ABOVE_RIM is how far over the
    # ring the bore may reach: enough for the layers, which sit 6 cm apart either side of it, and not the collar.
    high = min(high, BORE_ABOVE_RIM)
    bore = []
    for index, face in enumerate(polys):
        offset = face_centroid(points, face) - centre
        reach = offset.dot(ring_normal)
        if reach < low:
            continue
        if (offset - ring_normal * reach).length > radius:
            continue
        along = abs(face_normal(points, polys[index]).dot(ring_normal))
        # ABOVE THE CAP ONLY A LAYER IS TAKEN. The cap protects the collar's wall, which is what a raised bore
        # would otherwise eat - but a face that looks ALONG the axis above the cap is not that wall, it is the
        # top of the fill, and leaving it there re-seals the hole. Measured on the armour's 1500-quad retopo:
        # the bore's window stopped at +0.030 above the ring while four faces of the collar's BACK top sat at
        # +0.041..+0.054, inside the circle, facing up (|n_z| 0.76..0.82) - they survived and plugged the neck,
        # which is exactly what the top-view render showed and what the collar's own wall does not do.
        if reach > high and along < axial:
            continue
        # LAYERS ONLY. The cylinder also contains the collar's own VERTICAL wall - faces that look radially, at a
        # radius inside the bore - and removing those shreds the collar into loose rims (measured: 0.1272 m2 for a
        # 0.1032 m bore whose two disks are only 0.067 m2 together). "Delete the inside of the circles" is about
        # the LAYERS that block the hole, so what goes is the faces looking ALONG the bore; the wall stays.
        if layers_only and along < axial:
            continue
        bore.append(index)
    detail = {"axis": ring_normal, "centre": centre, "radius": radius, "ring": len(ring),
              "faces": len(bore), "axial": len(face_axis), "low": low, "high": high,
              "high_layer": high_layer, "axial_floor": axial}
    return bore, detail


def swept_faces(points, polys, ring, body_centre, start_margin=0.0015, length_margin=1.15):
    """Faces inside the prism a ring sweeps as it travels INTO the object. Returns (faces, axis, centre).

    THE DIRECTION IS NOT A PARAMETER. A collar's inward normal points down into the torso and a helmet's opening
    at the bottom points up into the crown, because "toward where the rest of the mesh is" is what decides it -
    which is exactly the two directions a hand edit asks for.
    """
    normal, _area = newell(points, ring)
    origin = sum((points[index] for index in ring), Vector((0.0, 0.0, 0.0))) / len(ring)
    if normal.dot(body_centre - origin) < 0.0:
        normal = -normal
    u, v = plane_basis(normal)
    ring_2d = [((points[index] - origin).dot(u), (points[index] - origin).dot(v)) for index in ring]
    along = [(p - origin).dot(normal) for p in points]
    far = (max(along) - min(along)) * length_margin
    swept = []
    for index, face in enumerate(polys):
        offset = face_centroid(points, face) - origin
        reach = offset.dot(normal)
        if reach < start_margin or reach > far:
            continue
        if point_in_ring(ring_2d, (offset.dot(u), offset.dot(v))):
            swept.append(index)
    return swept, normal, origin


# A way in has to be big enough to be one. Measured as a share of the garment's own surface: the helmet's two
# openings are 3.5% and 6.1%, the armour's largest is 1.6%, and nothing on the pants reaches 0.9% - so 1.2%
# keeps every real opening and leaves the pants to the disk rule, which already gets them right.
MIN_OPENING_SHARE = 0.012


def hollow_from_loops(points, polys, min_share=MIN_OPENING_SHARE):
    """Every opening big enough to be a way in, swept into the object. Returns (faces, rows, surface_area).

    A sweep alone is far too greedy - unqualified it takes 17-34% of any looped mesh, including the outside
    surface passing through the column. Intersected with `enclosed_faces` it becomes the hollowing: the interior
    geometry in the path of that opening, and nothing else.
    """
    surface = sum(polygon_area(points, face) for face in polys)
    body = sum(points, Vector((0.0, 0.0, 0.0))) / float(len(points))
    enclosed = enclosed_faces(points, polys)
    reachable, rows = set(), []
    for ring in sorted(ordered_loops(boundary_edges(polys)), key=len, reverse=True):
        if len(ring) < 4:
            continue
        _normal, opening = newell(points, ring)
        if opening < min_share * surface:
            continue
        swept, axis, _origin = swept_faces(points, polys, ring, body)
        inner = [index for index in swept if enclosed[index]]
        reachable.update(inner)
        rows.append({"ring": ring, "opening": opening, "share": opening / max(surface, 1e-12),
                     "swept": len(swept), "axis": axis, "faces": inner,
                     "area": sum(polygon_area(points, polys[i]) for i in inner)})
    return reachable, rows, surface


def find_closing_patches(points, polys, axis=None, tolerance=0.85, end_margin=0.15):
    """Flat patches whose normal faces along `axis` - the disks that CLOSE a tube.

    THIS IS THE CUT A BOOT NEEDS, and no plane sweep finds it. A boot is modelled as a closed shell whose shaft is
    hollow and whose ankle is sealed by a small horizontal disk; the opening a leg needs is that disk, and
    deleting it turns the shell into a tube. Measured against a hand edit: the disk is 13 vertices and 26 faces at
    z=0.163, and deleting it leaves the mesh connected (islands 2 -> 2) with one new boundary loop per boot.

    A plane sweep cannot express this. Slicing the boot at z=0.163 removes 234 vertices - the whole upper shaft -
    because the plane has no idea that the surface it should remove is INSIDE. That difference is the bug a
    lineup caught and the numbers did not.

    `end_margin` drops patches that sit at an EXTREME of the object along their own normal. A sole is a flat
    horizontal patch too, of larger area than the ankle disk, and "largest first" picked the sole twice - an
    opening you enter is not at the very end of the thing.
    """
    axis = axis or Vector((0.0, 0.0, 1.0))
    mask = [abs(face_normal(points, face).dot(axis)) >= tolerance for face in polys]
    caps = []
    for patch in connected_patches(polys, mask):
        faces = [polys[index] for index in patch]
        vertices = {vertex for face in faces for vertex in face}
        if len(vertices) < 4:
            continue
        # Boundary of the patch: an edge used by exactly one face OF THE PATCH.
        counts = defaultdict(int)
        for face in faces:
            count = len(face)
            for k in range(count):
                a, b = face[k], face[(k + 1) % count]
                counts[(a, b) if a < b else (b, a)] += 1
        border = [edge for edge, used in counts.items() if used == 1]
        loops = ordered_loops(border)
        if not loops:
            continue
        ring = max(loops, key=len)
        metres = measure(points, ring)
        along = [point.dot(axis) for point in points]
        low, high = min(along), max(along)
        where = (metres["centre"].dot(axis) - low) / max(high - low, 1e-9)
        caps.append({"faces": patch, "verts": len(vertices), "face_count": len(faces),
                     "loops": len(loops), "ring": ring, "verts_on_ring": len(ring),
                     "centre": metres["centre"], "normal": metres["normal"],
                     "area": metres["area"], "perimeter": metres["perimeter"],
                     "roundness": metres["roundness"], "planar": metres["planar"],
                     "along": where})
    # Rank by area among the INTERIOR patches; a patch at either end is reported but outranked, because the
    # sole of a boot is a flat disk too and it is not an opening.
    caps.sort(key=lambda cap: (end_margin <= cap["along"] <= 1.0 - end_margin, cap["area"]), reverse=True)
    for rank, cap in enumerate(caps, start=1):
        cap["id"] = "C%d" % rank
        cap["interior"] = end_margin <= cap["along"] <= 1.0 - end_margin
        cap["verdict"], cap["why"] = patch_verdict(cap)
    return caps


# ---------------------------------------------------------------------------------------------- drawing
#
# THE DECORATIVE PALETTE MUST NOT CONTAIN A VERDICT COLOUR. It used to: `(0.35, 1.0, 0.35)` sat at index 2,
# and `cut_survey` walks `1 + index % 7` for the rings an asset ALREADY has - so the second boundary loop of
# every mesh was painted the same green as "cut this open". Measured on the survey sheet: the SWAT armour has 8
# openings, its loop 2 was green and read as a collar somebody had told the pipeline to cut, and the SWAT Pants'
# waist was green for the same reason, which is why the pants looked correct by luck while nothing in the rule
# had selected the waist. Two meanings, one colour, and the picture was believed over the code.
#
# So the palette now lives only in hues a verdict cannot occupy: blues, violets, magentas, ambers, white. Green
# and red are reserved. `_assert_palette_is_safe()` makes that a property of importing this module rather than a
# comment somebody can edit past.
PALETTE = [(0.15, 0.60, 1.00),    # azure
           (0.35, 0.35, 1.00),    # blue-violet
           (0.75, 0.35, 1.00),    # violet
           (1.00, 0.35, 0.90),    # magenta
           (1.00, 1.00, 1.00),    # white
           (1.00, 0.75, 0.20),    # amber
           (1.00, 0.95, 0.55)]    # pale yellow

VERDICT_CUT_RGB = (0.15, 1.0, 0.25)
VERDICT_KEEP_RGB = (1.0, 0.12, 0.08)
MIN_VERDICT_SEPARATION = 0.50


def colour_distance(a, b):
    return sum((x - y) ** 2 for x, y in zip(a, b)) ** 0.5


def palette_conflicts(tolerance=MIN_VERDICT_SEPARATION):
    """Decorative colours close enough to a verdict colour to be mistaken for one. Empty is the only good answer."""
    return [(index, rgb, name, colour_distance(rgb, verdict))
            for index, rgb in enumerate(PALETTE)
            for name, verdict in (("cut", VERDICT_CUT_RGB), ("keep", VERDICT_KEEP_RGB))
            if colour_distance(rgb, verdict) < tolerance]


def _assert_palette_is_safe():
    conflicts = palette_conflicts()
    if not conflicts:
        return
    detail = "; ".join("PALETTE[%d]=%s is %.2f from the %s colour" % (index, rgb, distance, name)
                       for index, rgb, name, distance in conflicts)
    raise RuntimeError("the decorative palette collides with a verdict colour (%s). Green means CUT and red "
                       "means KEEP; every other colour must be far from both, or a ring that is merely an "
                       "opening reads as a decision. Separation must be at least %.2f."
                       % (detail, MIN_VERDICT_SEPARATION))


_assert_palette_is_safe()


def marker_material_colour(name, rgb, strength=2.4):

    """An emissive material of an exact colour. Used for VERDICTS - green/red mean a decision, and a decision
    must not share a colour with the decorative palette that marks "here is a ring"."""
    material = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    material.use_nodes = True
    tree = material.node_tree
    tree.nodes.clear()
    emission = tree.nodes.new("ShaderNodeEmission")
    emission.inputs["Color"].default_value = (*rgb, 1.0)
    emission.inputs["Strength"].default_value = strength
    output = tree.nodes.new("ShaderNodeOutputMaterial")
    tree.links.new(emission.outputs["Emission"], output.inputs["Surface"])
    return material


def marker_material(index):
    name = "cut_marker_%02d" % index
    material = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    material.use_nodes = True
    tree = material.node_tree
    tree.nodes.clear()
    emission = tree.nodes.new("ShaderNodeEmission")
    emission.inputs["Color"].default_value = (*PALETTE[index % len(PALETTE)], 1.0)
    emission.inputs["Strength"].default_value = 2.2
    output = tree.nodes.new("ShaderNodeOutputMaterial")
    tree.links.new(emission.outputs["Emission"], output.inputs["Surface"])
    return material


def marker_curve(name, points, loop, radius=0.004, lift=0.0025, normal=None):
    """A tube through the ring, lifted off the surface along its own plane normal.

    A TUBE, not selected vertices: a vertex selection does not exist in a render, and a sphere at every vertex
    hides the ring it is meant to show. The lift is along the plane normal because the ring lies ON the surface
    and would otherwise z-fight into dashes.
    """
    curve = bpy.data.curves.new(name, type="CURVE")
    curve.dimensions = "3D"
    curve.bevel_depth = radius
    curve.bevel_resolution = 2
    spline = curve.splines.new(type="POLY")
    spline.points.add(len(loop) - 1)
    offset = (normal or Vector((0, 0, 1))) * lift
    for index, vertex in enumerate(loop):
        position = points[vertex] + offset
        spline.points[index].co = (position.x, position.y, position.z, 1.0)
    spline.use_cyclic_u = True
    obj = bpy.data.objects.new(name, curve)
    bpy.context.scene.collection.objects.link(obj)
    return obj


def clear_markers():
    for obj in [item for item in bpy.data.objects if item.name.startswith("cut_marker_")]:
        data = obj.data
        bpy.data.objects.remove(obj, do_unlink=True)
        if isinstance(data, bpy.types.Curve) and data.users == 0:
            bpy.data.curves.remove(data)


MARKER_PREFIXES = ("cut_marker_", "MARKER_", "LABEL_")


def make_label(text, name, x, y, z, size, colour=(1.0, 1.0, 1.0), facing="front"):
    """A text object that faces the camera for the view it belongs to.

    Blender's default text lies in the XY plane with its normal on +Z. A camera on the -Y side therefore sees it
    edge-on, which reads as a line, so the object is rotated to point its normal at the camera:
        front  +90 about X  -> normal -Y   (a side or three-quarter view)
        up       0          -> normal +Z   (looking down from above)
        down   180 about X  -> normal -Z   (looking up from below)
    A survey that renders both a top and a bottom panel needs BOTH sets, because one label cannot face both ways
    at once.
    """
    curve = bpy.data.curves.new(name, type="FONT")
    curve.body = text
    curve.align_x = "CENTER"
    curve.align_y = "TOP"
    curve.size = size
    obj = bpy.data.objects.new(name, curve)
    obj.location = (x, y, z)
    obj.rotation_euler = {"front": (math.radians(90.0), 0.0, 0.0),
                          "up": (0.0, 0.0, 0.0),
                          "down": (math.radians(180.0), 0.0, 0.0)}[facing]
    bpy.context.scene.collection.objects.link(obj)
    material = bpy.data.materials.get("lineup_label") or bpy.data.materials.new("lineup_label")
    material.use_nodes = True
    tree = material.node_tree
    tree.nodes.clear()
    emission = tree.nodes.new("ShaderNodeEmission")
    emission.inputs["Color"].default_value = (*colour, 1.0)
    emission.inputs["Strength"].default_value = 2.4
    output = tree.nodes.new("ShaderNodeOutputMaterial")
    tree.links.new(emission.outputs["Emission"], output.inputs["Surface"])
    curve.materials.append(material)
    return obj


# -----------------------------------------------------------------------------------------------------------
# WHICH PATCHES GET CUT. A patch that seals a tube is a candidate; the rule below decides which candidates are
# openings and which are just flat faces on a surface. It is a DECISION RULE, not a measurement, so it lives in
# named thresholds that can be argued with - and it is applied in one place so the report, the survey and any
# future `--apply` cannot disagree about which patch is which.
#
# Every threshold is a shape claim, and each one excludes a specific way a flat face can look like an opening:
#   one ring    two rings means the patch is not a disk - it is a face with a hole in it, or two patches that
#               happen to share a normal
#   roundness   AN OPENING YOU PASS THROUGH IS ROUND. This is the load-bearing test, and 0.90 is where a set of
#               hand corrections pinned it: the boot's ankle disks measure 0.94, the trouser's waist and both
#               cuffs 0.91, the glove's wrist caps 0.91 - while the boot's sole measures 0.70, its upper 0.72 and
#               the panels between them 0.89. At 0.90 those three items reproduce a human's cuts exactly, from
#               geometry alone.
#   area        slivers from the retopo are not openings, and the gloves' biggest interior patch was 8 cm2
#   ring verts  a 4-vertex ring cannot describe an opening's edge
#
# THE `interior` TEST IS OFF. It was added to stop a sole being read as a passage, and it also rejected every
# waist, cuff and shaft opening, because those sit at the extremes of their own normal - which is exactly where a
# garment's opening belongs. Roundness separates a sole from an opening on its own, so the test was doing harm for
# one case it helped. Measured both ways: with it the trousers gave 2 greens and all of them were the wrong two;
# without it, 3 greens that match the hand correction.
CUT_MIN_ROUNDNESS = 0.90
CUT_MIN_AREA = 0.0015
CUT_MIN_RING_VERTS = 6
CUT_REQUIRE_INTERIOR = False


def patch_verdict(patch):
    """('cut' | 'keep', why). The reason names the first test that failed, so a wrong call is arguable."""
    if CUT_REQUIRE_INTERIOR and not patch.get("interior"):
        return "keep", "at an extreme along its normal (a sole or a lid, not a passage)"
    if patch["loops"] != 1:
        return "keep", "%d rings, so not a disk" % patch["loops"]
    if patch["roundness"] < CUT_MIN_ROUNDNESS:
        return "keep", "roundness %.2f < %.2f" % (patch["roundness"], CUT_MIN_ROUNDNESS)
    if patch["area"] < CUT_MIN_AREA:
        return "keep", "area %.4f < %.4f m2" % (patch["area"], CUT_MIN_AREA)
    if patch["verts_on_ring"] < CUT_MIN_RING_VERTS:
        return "keep", "%d ring verts < %d" % (patch["verts_on_ring"], CUT_MIN_RING_VERTS)
    return "cut", "interior disk, roundness %.2f, %.4f m2" % (patch["roundness"], patch["area"])


def isolate(target_name):
    """Hide every other mesh and curve from the render, and return the previous state.

    WITHOUT THIS THE IMAGE IS THE SCENE. Measured: the first attempt rendered the master's boots, trousers and
    legs straight through the shirt, so the frame showed everything except the rings it was taken for. Same
    reason `render_object_sheet.py` takes a `--keep` list.
    """
    previous = {}
    for obj in bpy.data.objects:
        if obj.type not in {"MESH", "CURVE", "ARMATURE"}:
            continue
        if obj.name == target_name or obj.name.startswith(MARKER_PREFIXES):
            continue
        previous[obj.name] = obj.hide_render
        obj.hide_render = True
    return previous


def restore_isolation(previous):
    for name, hidden in previous.items():
        obj = bpy.data.objects.get(name)
        if obj is not None:
            obj.hide_render = hidden


def setup_render(points):
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"          # this project renders Cycles/CPU, never the GPU
    scene.cycles.device = "CPU"
    scene.cycles.samples = 24
    scene.cycles.use_denoising = False
    scene.render.resolution_x = resolution
    scene.render.resolution_y = resolution
    scene.render.film_transparent = False
    scene.render.image_settings.file_format = "PNG"

    world = bpy.data.worlds.get("cut_studio") or bpy.data.worlds.new("cut_studio")
    world.use_nodes = True
    background = world.node_tree.nodes.get("Background")
    if background:
        background.inputs[0].default_value = (0.05, 0.05, 0.06, 1.0)
        background.inputs[1].default_value = 1.0
    scene.world = world

    for name in ("cut_camera", "cut_key", "cut_fill"):
        existing = bpy.data.objects.get(name)
        if existing:
            bpy.data.objects.remove(existing, do_unlink=True)

    camera_data = bpy.data.cameras.new("cut_camera")
    camera_data.type = "ORTHO"
    low = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
    high = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
    centre = (low + high) / 2.0
    camera_data.ortho_scale = max((high - low).length * 1.05, 0.1)
    camera = bpy.data.objects.new("cut_camera", camera_data)
    bpy.context.scene.collection.objects.link(camera)
    scene.camera = camera

    for name, energy, rotation in (("cut_key", 900.0, (math.radians(55), 0.0, math.radians(35))),
                                   ("cut_fill", 300.0, (math.radians(65), 0.0, math.radians(-130)))):
        light_data = bpy.data.lights.new(name, type="SUN")
        light_data.energy = energy / 400.0
        light = bpy.data.objects.new(name, light_data)
        light.rotation_euler = rotation
        bpy.context.scene.collection.objects.link(light)
    return camera, centre, (high - low).length


VIEW_ANGLES = {"front": (0.0, 0.0), "three_quarter": (-35.0, 0.0), "side": (-90.0, 0.0),
               "back": (-180.0, 0.0), "top": (0.0, 80.0), "bottom": (0.0, -80.0)}


def render_views(camera, centre, size, stem):
    made = []
    for view in [v.strip() for v in views.split(",") if v.strip()]:
        yaw, pitch = VIEW_ANGLES.get(view, (0.0, 0.0))
        distance = size * 3.0 + 1.0
        yaw_r, pitch_r = math.radians(yaw), math.radians(pitch)
        direction = Vector((math.sin(yaw_r) * math.cos(pitch_r),
                            -math.cos(yaw_r) * math.cos(pitch_r),
                            math.sin(pitch_r)))
        camera.location = centre + direction * distance
        camera.rotation_euler = (centre - camera.location).to_track_quat("-Z", "Y").to_euler()
        path = os.path.join(outdir, "%s_%s.png" % (stem, view))
        bpy.context.scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        if os.path.exists(path):
            made.append(path)
            log("CUT_IMAGE %s" % path)
    return made


# ---------------------------------------------------------------------------------------------- entry
def main(argv):
    """Parse argv and run the report. Only called when this file is executed, so importing it for
    `ordered_loops` / `plane_ring` / `propose` runs nothing."""
    global objects, outdir, views, resolution, do_render, body_name, max_loops, max_proposals
    global REPORT
    objects, outdir, views, resolution = [], "", "front,three_quarter,back", 900
    do_render, body_name, max_loops, max_proposals = False, "", 16, 3
    i = 0
    while i < len(tail):
        key = tail[i]
        if key == "--objects" and i + 1 < len(tail):
            objects = [n.strip() for n in tail[i + 1].split(",") if n.strip()]
            i += 2
        elif key == "--outdir" and i + 1 < len(tail):
            outdir = tail[i + 1]
            i += 2
        elif key == "--views" and i + 1 < len(tail):
            views = tail[i + 1]
            i += 2
        elif key == "--res" and i + 1 < len(tail):
            resolution = int(tail[i + 1])
            i += 2
        elif key == "--body" and i + 1 < len(tail):
            body_name = tail[i + 1]
            i += 2
        elif key == "--render":
            do_render = True
            i += 1
        else:
            i += 1
    outdir = os.path.abspath(outdir or os.path.join(os.getcwd(), "cut-report"))
    os.makedirs(outdir, exist_ok=True)
    REPORT = os.path.join(outdir, "cut-report.txt")

    log("=" * 96)
    log("CUT REPORT  (report only - nothing is removed)")
    log("=" * 96)
    log("file    : %s" % bpy.data.filepath)
    log("objects : %s" % ", ".join(objects))
    log("outdir  : %s" % outdir)

    if not objects:
        log("CUT_FAIL no --objects given")
        log("DONE_CUT verdict=FAIL")
        raise SystemExit(1)

    found = 0
    for name in objects:
        obj = bpy.data.objects.get(name)
        if obj is None or obj.type != "MESH":
            log("CUT_SKIP %s - not a mesh object in this file" % name)
            continue
        found += 1
        points = world_points(obj)
        polys = faces(obj)
        edges = boundary_edges(polys)
        loops_raw = ordered_loops(edges)
        loops = [measure(points, loop) for loop in loops_raw]
        for index, loop in enumerate(loops):
            loop["label"] = index + 1
        classify(loops)

        log()
        log("-" * 96)
        log("%s   %d v  %d f  %d boundary edge(s) -> %d loop(s)"
            % (obj.name, len(points), len(polys), len(edges), len(loops)))
        if not loops:
            log("  CLOSED: this shell has no opening. A cut must be PROPOSED, not measured.")
        for loop in loops:
            log("CUT_LOOP %-22s id=%-2d rank=%-2d verts=%-4d perim=%.4f area=%.5f dia=%.4f round=%.3f "
                "planar=%.5f centre=(%.3f,%.3f,%.3f) normal=(%.2f,%.2f,%.2f)%s class=%s score=%.3f"
                % (obj.name, loop["id"], loop["rank"], loop["verts"], loop["perimeter"], loop["area"],
                   loop["diameter"], loop["roundness"], loop["planar"],
                   loop["centre"].x, loop["centre"].y, loop["centre"].z,
                   loop["normal"].x, loop["normal"].y, loop["normal"].z,
                   (" pair=%d" % loop["pair"]) if "pair" in loop else "",
                   loop["class"], loop["score"]))
        log("CUT_SUMMARY %s loops=%d closed=%s" % (obj.name, len(loops), "yes" if not loops else "no"))

        proposals = []
        caps = []
        if not loops:
            # A CLOSED SHELL HAS TWO KINDS OF CANDIDATE and they are not interchangeable. A CAP is a flat patch
            # closing a tube - deleting it opens the tube without touching a wall vertex, and for a boot that is
            # the cut a leg needs. A PLANE is a slice, which removes everything on one side; on the boots the
            # same height removes 234 vertices instead of 13. The caps are listed first because they are the
            # ones that preserve the asset.
            caps = find_closing_patches(points, polys)
            for cap in caps:
                log("CUT_PATCH %-14s id=%-3s faces=%-3d verts=%-3d ring=%-3d area=%.5f perim=%.4f round=%.3f "
                    "interior=%-5s verdict=%-4s centre=(%+.3f,%+.3f,%+.3f)"
                    % (obj.name, cap["id"], cap["face_count"], cap["verts"], cap["verts_on_ring"],
                       cap["area"], cap["perimeter"], cap["roundness"],
                       "yes" if cap["interior"] else "no", cap["verdict"].upper(),
                       cap["centre"].x, cap["centre"].y, cap["centre"].z))
        if not loops:
            proposals = propose(obj, points, polys, limit=max_proposals)
            for rank, proposal in enumerate(proposals, start=1):
                log("CUT_PROPOSED %-14s id=P%d axis=%s-%s(%.2f,%.2f,%.2f) at=%+.4f fraction=%.2f "
                    "rings=%d verts=%d perim=%.4f round=%.3f score=%.3f"
                    % (obj.name, rank, proposal["kind"], proposal["label"],
                       proposal["axis_vector"].x, proposal["axis_vector"].y, proposal["axis_vector"].z,
                       proposal["at"], proposal["fraction"], proposal["loops"], proposal["verts"],
                       proposal["perimeter"], proposal["roundness"], proposal["score"]))

        if do_render:
            clear_markers()
            markers = []
            for loop in loops:
                markers.append(marker_curve("cut_marker_L%02d_%s" % (loop["id"], obj.name.replace(" ", "")),
                                            points, loop["order"], normal=loop["normal"]))
            for rank, proposal in enumerate(proposals, start=1):
                markers.append(marker_curve("cut_marker_P%d_%s" % (rank, obj.name.replace(" ", "")),
                                            proposal["points"], proposal["loop"],
                                            normal=proposal["normal"], radius=0.005))
            for index, marker in enumerate(markers):
                marker.data.materials.append(marker_material(index))
            hidden = isolate(obj.name)
            try:
                camera, centre, size = setup_render(points)
                render_views(camera, centre, size, obj.name.replace(" ", "_"))
            finally:
                restore_isolation(hidden)
                clear_markers()

    log()
    log("CUT_REPORT %s" % REPORT)
    log("CUT_NOTE nothing was removed. Applying a candidate is not implemented; when it is, it takes the ids "
        "printed above and --apply <ids>.")
    if not found:
        log("DONE_CUT verdict=FAIL")
        raise SystemExit(1)
    log("DONE_CUT verdict=PASS")

if __name__ == "__main__":
    main(sys.argv)
