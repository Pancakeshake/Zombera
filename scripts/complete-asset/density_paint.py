"""PAINT THE REMESHER'S DENSITY MAP FROM MEASUREMENT, so the budget goes where the error is.

    blender -b <padded blend> --python scripts/complete-asset/density_paint.py -- \
        --item "Swat Armour" --out <painted source.blend> [--error-scale 0.010] [--floor 0.25]

WHY. A remesh target is one number for the whole mesh, so it is spent by area and a collar - 4% of the
surface - gets 4% of the quads however much it needs them. QuadRemesher can vary that locally from a
vertex-colour attribute, and its own tooltip documents the encoding exactly:

    red  -> multiply local density by up to 4      (small quads)
    cyan -> divide  local density by up to 4      (big quads)
    white -> unchanged

The add-on's slider maps a density v into a colour as
    v > 1 : n = (v - 1) / 3        r=1, g=b=1-n
    v < 1 : n = -((1/v) - 1) / 3   r=1+n, g=b=1
so n=+1 is pure red (4x), n=-1 is pure cyan (1/4), n=0 is white. This writes that colour per vertex from
the MEASURED distance between the authored surface and the retopo that already exists - so the map is a
statement about where the current result is wrong, and re-running it after a remesh re-aims the next one.

Two ends, both useful: areas at zero error go cyan and hand back three quarters of their quads, and the
areas that carry the error go red and take them. The total does not have to move at all.

--uniform-density paints one value everywhere, which is the control: it proves whether the engine is
reading the map before any curve is trusted.
"""

import json
import math
import os
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

LAYER = "QR_Density"


def say(message=""):
    print(message, flush=True)


def options(argv):
    box = {"item": "Swat Armour", "source": "", "retopo": "", "out": "",
           "error_scale": "0.010", "floor": "0.25", "ceiling": "4.0",
           "uniform": "", "piece": "", "piece_density": "", "report": "", "isolate": "",
           "normalize": "1", "threshold": ""}
    i = 0
    while i < len(argv):
        # A following "--flag" is a flag, not this option's value: taking it as one silently ate "--out"
        # and the run finished reporting success without writing a file.
        if argv[i].startswith("--") and i + 1 < len(argv) and not argv[i + 1].startswith("--"):
            box[argv[i][2:].replace("-", "_")] = argv[i + 1]
            i += 2
        elif argv[i].startswith("--"):
            box[argv[i][2:].replace("-", "_")] = "1"
            i += 1
        else:
            i += 1
    return box


def colour_for(density):
    """The add-on's own slider-to-colour mapping, inverted, so the engine reads what we meant."""
    density = max(0.25, min(4.0, density))
    if density > 1.0:
        n = (density - 1.0) / 3.0
        return (1.0, 1.0 - n, 1.0 - n, 1.0)
    if density < 1.0:
        n = -((1.0 / density) - 1.0) / 3.0
        return (1.0 + n, 1.0, 1.0, 1.0)
    return (1.0, 1.0, 1.0, 1.0)


def density_for(error, scale, floor, ceiling):
    """Error to density on a log axis: no error is the floor, `scale` metres of error is the ceiling.

    Log rather than linear because the two ends mean different things - half the error should buy back
    roughly half the density, and a linear ramp would spend almost everything on the worst vertex.
    """
    if scale <= 0.0:
        return ceiling if error > 0.0 else floor
    fraction = max(0.0, min(1.0, error / scale))
    exponent = math.log(floor, 4.0) + fraction * (math.log(ceiling, 4.0) - math.log(floor, 4.0))
    return max(floor, min(ceiling, 4.0 ** exponent))


def pieces_of(mesh):
    import bmesh

    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.faces.ensure_lookup_table()
    seen, pieces = set(), []
    for face in bm.faces:
        if face.index in seen:
            continue
        stack, piece = [face], []
        seen.add(face.index)
        while stack:
            current = stack.pop()
            piece.append(current.index)
            for edge in current.edges:
                for other in edge.link_faces:
                    if other.index not in seen:
                        seen.add(other.index)
                        stack.append(other)
        pieces.append({"faces": piece, "area": sum(bm.faces[i].calc_area() for i in piece)})
    vertices = []
    for piece in pieces:
        verts = set()
        for index in piece["faces"]:
            verts.update(v.index for v in bm.faces[index].verts)
        piece["verts"] = verts
        vertices.append(piece)
    bm.free()
    # Numbered the way piece_report.py numbers them - largest piece first - so "piece 1" means the collar
    # here and the collar there. It did not, and a control run painted nine vertices of a strap.
    return sorted(vertices, key=lambda piece: piece["area"], reverse=True)


def normalize(density, weights, floor, ceiling):
    """Scale the map so the AREA-weighted mean of density SQUARED is 1.0, by bisection.

    Measured on the SWAT armour at a 900-quad request, the engine's quad count goes as density SQUARED,
    not density - three uniform maps of one source blend:

        uniform 0.25 (cyan)  ->   102 quads   (0.11x)
        uniform 1.00 (white) ->   958 quads   (1.00x, control)
        uniform 4.00 (red)   -> 14,446 quads  (15.1x ~ 16 = 4^2)

    so the add-on's "divide density by 4" is a linear SIZE scale, and a linear count scale is its square.
    Normalising the plain mean therefore does not hold the budget: the first version did exactly that, and
    a 900-quad request came back at 430 faces because most of the surface sat at the 0.25 floor where d^2
    is 0.0625. Normalising on d^2 makes the map redistribute the SAME total instead of quietly cutting it.
    """
    total = sum(weights)
    if total <= 0.0:
        return density

    def average(scale):
        return sum(max(floor, min(ceiling, d * scale)) ** 2 * w
                   for d, w in zip(density, weights)) / total

    low, high = 0.01, 100.0
    for _step in range(40):
        middle = (low + high) * 0.5
        if average(middle) < 1.0:
            low = middle
        else:
            high = middle
    scale = (low + high) * 0.5
    scaled = [max(floor, min(ceiling, d * scale)) for d in density]
    say("PAINT scale=%.3f  mean_d2=%.3f (1.0 keeps the requested count)"
        % (scale, average(scale)))
    return scaled


def vertex_weights(mesh):
    """Per-vertex area share, as the mean area of the faces that meet there."""
    sums = [0.0] * len(mesh.vertices)
    counts = [0] * len(mesh.vertices)
    for poly in mesh.polygons:
        points = [mesh.vertices[v].co for v in poly.vertices]
        area = 0.0
        for slot in range(1, len(points) - 1):
            area += (points[slot] - points[0]).cross(points[slot + 1] - points[0]).length * 0.5
        for vertex in poly.vertices:
            sums[vertex] += area
            counts[vertex] += 1
    return [sums[i] / counts[i] if counts[i] else 0.0 for i in range(len(mesh.vertices))]


def distance_to(retopo):
    points = [retopo.matrix_world @ v.co for v in retopo.data.vertices]
    faces = [list(poly.vertices) for poly in retopo.data.polygons]
    tree = BVHTree.FromPolygons(points, faces, all_triangles=False)
    return lambda point: (tree.find_nearest(point)[3] or 0.0)


def main(argv):
    box = options(argv)
    source = bpy.data.objects.get(box["source"] or box["item"] + "_source")
    retopo = bpy.data.objects.get(box["retopo"] or box["item"])
    if source is None:
        say("PAINT_FAIL no source object (%r / %r)" % (box["source"], box["item"] + "_source"))
        return
    mesh = source.data
    matrix = source.matrix_world

    scale = float(box["error_scale"])
    floor = float(box["floor"])
    ceiling = float(box["ceiling"])
    uniform = float(box["uniform"]) if box["uniform"] else 0.0

    distances = None
    if retopo is not None and not uniform:
        nearest = distance_to(retopo)
        distances = [nearest(matrix @ v.co) for v in mesh.vertices]

    density = [uniform or 1.0] * len(mesh.vertices)
    threshold = float(box["threshold"]) if box["threshold"] else 0.0
    if distances is not None and threshold > 0.0:
        # SPARSE mode, and it has to be sparse. Measured: the engine's count response to the map is steep,
        # asymmetric, and keys on red-vs-cyan rather than on brightness - uniform 0.25 (cyan) delivered 0.11x
        # the quads, uniform 4.0 (red) delivered 15.1x, white 1.0x. So a smooth gradient across the whole
        # garment paints most of its AREA coarse and the total collapses: a 1500-quad request came back with
        # 452 faces. Leaving everything white and saturating only the spots above the threshold moves the
        # budget without capsizing the count.
        density = [ceiling if d >= threshold else 1.0 for d in distances]
        say("PAINT sparse: %d of %d verts above the %.1f mm threshold at %.2fx"
            % (sum(1 for d in distances if d >= threshold), len(distances), threshold * 1000.0, ceiling))
    elif distances is not None:
        density = [density_for(d, scale, floor, ceiling) for d in distances]
    if distances is not None and box["normalize"] != "0":
        density = normalize(density, vertex_weights(mesh), floor, ceiling)

    # Explicit per-piece overrides, for a control run: paint one piece dense and everything else sparse.
    if box["piece"]:
        wanted = [int(part) for part in box["piece"].split(",") if part.strip()]
        values = [float(part) for part in box["piece_density"].split(",") if part.strip()]
        pieces = pieces_of(mesh)
        for number, index in enumerate(wanted):
            value = values[number] if number < len(values) else values[-1]
            if index >= len(pieces):
                say("PAINT_SKIP piece %d out of range (%d pieces)" % (index, len(pieces)))
                continue
            for vertex in pieces[index]["verts"]:
                density[vertex] = value
            say("PAINT_PIECE %d verts=%d density=%.2f" % (index, len(pieces[index]["verts"]), value))

    attribute = mesh.color_attributes.get(LAYER)
    if attribute is None:
        attribute = mesh.color_attributes.new(name=LAYER, type="FLOAT_COLOR", domain="POINT")
    for index, value in enumerate(density):
        attribute.data[index].color = colour_for(value)
    mesh.color_attributes.active_color = attribute
    mesh.color_attributes.render_color_index = list(mesh.color_attributes).index(attribute)

    ordered = sorted(density)
    say("PAINT item=%s verts=%d layer=%s domain=%s" % (box["item"], len(density), LAYER,
                                                       attribute.domain))
    say("PAINT density p05=%.3f p50=%.3f p95=%.3f min=%.3f max=%.3f"
        % (ordered[int(len(ordered) * 0.05)], ordered[len(ordered) // 2],
           ordered[int(len(ordered) * 0.95)], ordered[0], ordered[-1]))
    if distances is not None:
        errors = sorted(distances)
        say("PAINT error_m p50=%.4f p95=%.4f max=%.4f scale=%.4f floor=%.2f ceiling=%.2f"
            % (errors[len(errors) // 2], errors[int(len(errors) * 0.95)], errors[-1],
               scale, floor, ceiling))
        hot = sum(1 for d in density if d > 1.5)
        cold = sum(1 for d in density if d < 0.75)
        say("PAINT split hotter_than_1.5x=%d (%.1f%%) cooler_than_0.75x=%d (%.1f%%)"
            % (hot, 100.0 * hot / len(density), cold, 100.0 * cold / len(density)))

    if box["out"]:
        if box["isolate"]:
            # The remesh stage reads a file that holds one garment, not the whole working scene.
            keep = source.name
            for other in list(bpy.data.objects):
                if other.name != keep:
                    bpy.data.objects.remove(other, do_unlink=True)
            say("PAINT_ISOLATED only %r remains" % keep)
        bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(box["out"]))
        say("PAINT_SAVED %s" % box["out"])
    if box["report"]:
        with open(box["report"], "w", encoding="utf-8") as handle:
            json.dump({"item": box["item"], "density": density, "error": distances}, handle, indent=2)
        say("PAINT_REPORT %s" % box["report"])
    say("PAINT_DONE")


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
