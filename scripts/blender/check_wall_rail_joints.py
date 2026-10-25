"""
Section the brick + pointed-railing wall kit and report where it is HOLLOW.

Bounding boxes cannot answer "is there a gap here": the pier's widest X extent is
its CAP, which only exists between z=1.66 and z=1.80, so a box comparison happily
reports the pier as meeting the railing while the pier SHAFT underneath stops
45 mm short. That false negative is what this script exists to replace.

WHY PARITY IS DONE PER PRIMITIVE. The kit is a UNION of closed boxes and pyramids
that touch and overlap on purpose - the wall starts exactly on the pier's shaft
face, bar feet pass through the coping. A ray cast against the whole mesh is not a
valid inside test there: at a shared face two surfaces sit at the SAME distance,
a stepped ray steps past both and loses one, and parity flips. Measured, that
turned a correctly-butted joint into a reported hole.

So the mesh is split into face-connected components first. Every primitive in this
kit carries its own vertices and is never welded, so a component IS one closed
convex box; parity against a single convex closed box is exact. Membership in the
union is then the OR over components.

Writes <kit>/joints.txt and prints the same lines.

Run:
  blender --background --factory-startup --python check_wall_rail_joints.py -- --kit <dir>
"""

import bpy
import os
import sys
from mathutils import Vector
from mathutils.bvhtree import BVHTree

KIT_DEFAULT = r"A:\Zombera\artifacts\blender\wall-rail-kit"

# A hole narrower than this is a modelling seam, not something a player sees.
HOLE_MIN_M = 0.010

# Ray march step. Coincident faces are handled by splitting primitives, not by
# tuning this, so it only has to clear float noise.
RAY_EPS = 1e-6
RAY_MAX_HITS = 512


def load(kit, name):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=os.path.join(kit, name + ".fbx"))
    new = [o for o in bpy.data.objects if o not in before]
    meshes = [o for o in new if o.type == "MESH"]
    for extra in [o for o in new if o.type != "MESH"]:
        bpy.data.objects.remove(extra, do_unlink=True)
    return meshes


def primitive_trees(objs):
    """
    One BVH per closed primitive, in world space.

    Components are found by union-find over polygon vertices: the kit's Emitter
    gives every box and pyramid its own 8 or 5 vertices and nothing ever welds
    them, so a vertex-connected component is exactly one primitive.
    """
    trees = []
    for ob in objs:
        me = ob.data
        mw = ob.matrix_world
        parent = list(range(len(me.vertices)))

        def find(x):
            while parent[x] != x:
                parent[x] = parent[parent[x]]
                x = parent[x]
            return x

        def union(a, b):
            ra, rb = find(a), find(b)
            if ra != rb:
                parent[rb] = ra

        for poly in me.polygons:
            vs = list(poly.vertices)
            for v in vs[1:]:
                union(vs[0], v)

        groups = {}
        for poly in me.polygons:
            groups.setdefault(find(poly.vertices[0]), []).append(poly)

        for polys in groups.values():
            remap = {}
            verts = []
            faces = []
            for poly in polys:
                face = []
                for v in poly.vertices:
                    if v not in remap:
                        remap[v] = len(verts)
                        verts.append(mw @ me.vertices[v].co)
                    face.append(remap[v])
                faces.append(face)
            trees.append(BVHTree.FromPolygons(verts, faces, all_triangles=False))
    return trees


def is_solid(trees, world_pt, direction=Vector((1.0, 0.0, 0.0))):
    """Union membership: inside if INSIDE ANY single closed primitive."""
    d = direction.normalized()
    for bvh in trees:
        crossings = 0
        p = world_pt.copy()
        for _ in range(RAY_MAX_HITS):
            loc, _n, _i, _dist = bvh.ray_cast(p, d)
            if loc is None:
                break
            crossings += 1
            p = loc + d * RAY_EPS
        if crossings % 2 == 1:
            return True
    return False


def runs_of(values):
    """Contiguous True runs as (start, end_exclusive)."""
    out = []
    start = None
    for i, v in enumerate(values):
        if v and start is None:
            start = i
        elif not v and start is not None:
            out.append((start, i))
            start = None
    if start is not None:
        out.append((start, len(values)))
    return out


def section(trees, title, x0, x1, z0, z1, dx, dz, note):
    """
    Horizontal sweep: for each Z row, walk X and mark solid/empty. A section is
    the right instrument because a gap in a wall is a vertical slot, and only a
    per-row view shows whether it runs the full height or closes partway.
    """
    lines = ["", title, "  " + note, ""]
    nx = int(round((x1 - x0) / dx)) + 1
    nz = int(round((z1 - z0) / dz)) + 1
    lines.append("         x=%.2f -> %.2f, %d mm step" % (x0, x1, dx * 1000))

    holes = []
    for k in range(nz - 1, -1, -1):
        z = z0 + k * dz
        row = [is_solid(trees, Vector((x0 + i * dx, 0.0, z))) for i in range(nx)]
        lines.append("  z=%.2f %s" % (z, "".join("#" if v else "." for v in row)))

        # Interior holes only: empty runs with solid on BOTH sides. A run at
        # either end of the section is just the edge of the sweep.
        solid_idx = [i for i, v in enumerate(row) if v]
        if len(solid_idx) >= 2:
            lo, hi = solid_idx[0], solid_idx[-1]
            for a, b in runs_of([not v for v in row[lo:hi + 1]]):
                width = (b - a) * dx
                if width >= HOLE_MIN_M:
                    holes.append((z, x0 + (lo + a) * dx,
                                  x0 + (lo + b) * dx, width))
    return lines, holes


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    kit = KIT_DEFAULT
    if "--kit" in argv:
        kit = argv[argv.index("--kit") + 1]

    bpy.ops.wm.read_factory_settings(use_empty=True)
    out = []
    skipped = []
    checked = 0
    total_holes = 0

    # ------------------------------------------------------------ pier joint
    name = "Wall_BrickRail_Pier_3m"
    if os.path.exists(os.path.join(kit, name + ".fbx")):
        checked += 1
        trees = primitive_trees(load(kit, name))
        lines, holes = section(
            trees, "%s - horizontal section across the pier joint" % name,
            -0.38, -0.08, 0.05, 1.85, 0.005, 0.10,
            "y=0 centreline. '#'=solid, '.'=open. The pier is CENTRED in the piece,\n"
            "  so this section crosses its left shaft face at x=-0.225.\n"
            "  5 mm step: a 20 mm step strides straight over the 16 mm bars and\n"
            "  reports a sound railing as hollow.")
        out += lines
        out.append("")
        # The railing is OPEN between its bars by design, so only holes that span
        # the brickwork band (z < 0.45) are joint faults. Above that, an opening
        # between two bars is the railing doing its job.
        brick_holes = [h for h in holes if h[0] < 0.45]
        total_holes += len(brick_holes)
        out.append("  primitives=%d" % len(trees))
        if brick_holes:
            out.append("  >>> HOLES IN THE JOINT BRICKWORK (%d):" % len(brick_holes))
            for z, a, b, w in brick_holes:
                out.append("      z=%.2f  x=[%+.3f, %+.3f]  width=%5.1f mm"
                           % (z, a, b, w * 1000.0))
        else:
            out.append("  JOINT BRICKWORK: solid, no hole >= %.0f mm from z=0.05 "
                       "to z=0.45." % (HOLE_MIN_M * 1000))
    else:
        skipped.append("pier joint")
        out.append("  SKIPPED: %s missing - pier joint section not run."
                   % os.path.join(kit, name + ".fbx"))
        out.append("")

    # ------------------------------------------------- assembled piece-to-piece
    # Sectioning ONE piece is not enough, and that is how a remaining gap was
    # missed: fixing the pier->wall relationship inside the piece says nothing
    # about the wall->pier relationship ACROSS a piece boundary. A run is what
    # the player sees, so a run is what gets sectioned.
    seq = ["Wall_BrickRail_Pier_3m", "Wall_BrickRail_Pier_3m"]
    missing = [n for n in dict.fromkeys(seq) if not os.path.exists(os.path.join(kit, n + ".fbx"))]
    if not missing:
        checked += 1
        cursor = 0.0
        allobjs = []
        boundary = None
        for i, nm in enumerate(seq):
            objs = load(kit, nm)
            lo = min((ob.matrix_world @ Vector(c)).x for ob in objs for c in ob.bound_box)
            hi = max((ob.matrix_world @ Vector(c)).x for ob in objs for c in ob.bound_box)
            w = hi - lo
            if i == 1:
                boundary = cursor                      # the shared pitch boundary
            for ob in objs:
                ob.location.x += cursor - lo
            allobjs += objs
            cursor += w

        # MANDATORY before reading matrix_world. Setting ob.location does not
        # refresh matrix_world; it is only recomputed on a depsgraph evaluation.
        # Without this the LAST piece placed is still measured at the origin and
        # the section reports its pier as missing - which reads as a real gap and
        # is not one. (The import op inside load() happens to evaluate the
        # depsgraph, so every piece except the last appears to have moved.)
        bpy.context.view_layer.update()

        trees = primitive_trees(allobjs)
        lines, holes = section(
            trees, "assembled run [%s] - section ACROSS the piece boundary"
            % " + ".join(seq),
            boundary - 0.15, boundary + 0.15, 0.05, 1.85, 0.005, 0.10,
            "y=0. The boundary is the centre column. Left piece's wall ends here;\n"
            "  the right piece's pier starts here. 5 mm step.")
        out += lines
        out.append("")
        brick_holes = [h for h in holes if h[0] < 0.45]
        total_holes += len(brick_holes)
        if brick_holes:
            out.append("  >>> HOLES ACROSS THE PIECE BOUNDARY (%d):" % len(brick_holes))
            for z, a, b, w in brick_holes:
                out.append("      z=%.2f  x=[%+.3f, %+.3f]  width=%5.1f mm"
                           % (z, a, b, w * 1000.0))
        else:
            out.append("  PIECE BOUNDARY: solid, no hole >= %.0f mm in the brickwork."
                       % (HOLE_MIN_M * 1000))
    else:
        skipped.append("assembled run")
        for n in missing:
            out.append("  SKIPPED: %s missing - assembled-run section not run."
                       % os.path.join(kit, n + ".fbx"))
        out.append("")

    # ------------------------------------------------------------ brick -> rail
    name = "Wall_BrickRail_3m"
    if os.path.exists(os.path.join(kit, name + ".fbx")):
        checked += 1
        trees = primitive_trees(load(kit, name))
        # Sampled only up to the TOP OF THE BOTTOM RAIL. Above that the railing
        # is deliberately open between its bars, and an earlier version of this
        # section reported those openings as 105 mm "holes between brickwork and
        # railing" - crying wolf about the feature working correctly. The band
        # that must be unbroken is brick shaft -> coping -> bottom rail.
        lines, holes = section(
            trees, "%s - brick/coping band against the railing foot" % name,
            -0.12, 0.12, 0.34, 0.48, 0.005, 0.02,
            "5 mm step, sampled strictly INSIDE the bottom rail (z=0.44-0.49).\n"
            "  Above 0.49 the railing is OPEN between bars by design.")
        out += lines
        out.append("")
        total_holes += len(holes)
        if holes:
            out.append("  >>> HOLES BETWEEN BRICKWORK AND RAILING (%d):" % len(holes))
            for z, a, b, w in holes:
                out.append("      z=%.2f  x=[%+.3f, %+.3f]  width=%5.1f mm"
                           % (z, a, b, w * 1000.0))
        else:
            out.append("  BRICK -> RAILING: no hole >= %.0f mm. Brick shaft, coping "
                       "and bottom rail form one unbroken stack."
                       % (HOLE_MIN_M * 1000))
    else:
        skipped.append("brick/rail band")
        out.append("  SKIPPED: %s missing - brick/rail band section not run."
                   % os.path.join(kit, name + ".fbx"))
        out.append("")

    out.append("")
    out.append("  JOINTS: %d of 3 section(s) checked, %d skipped, %d hole(s) >= %.0f mm"
               % (checked, len(skipped), total_holes, HOLE_MIN_M * 1000))

    text = "\n".join(out)
    print(text)
    with open(os.path.join(kit, "joints.txt"), "w") as fh:
        fh.write(text + "\n")
    if skipped:
        print("JOINTS_INCOMPLETE: %d of 3 section(s) not run: %s, joints.txt is not a clean run"
              % (len(skipped), ", ".join(skipped)))
        sys.exit(1)
    print("JOINTS_DONE")


main()
