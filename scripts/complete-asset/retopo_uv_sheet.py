"""THE RETOPOLOGY AND ITS UVs, BEFORE ANY CUT — two sheets, five garments.

    blender -b --factory-startup --python scripts/complete-asset/retopo_uv_sheet.py -- \
        --items "Swat Armour,Swat Boots,Swat Gloves,Swat Helmet,Swat Pants" \
        --outdir clothes-fit/retopo-before --stem retopo-before

One sheet is the QUAD FLOW (clay + wires, framed on the row) because that is what a cut boundary has to live in:
a rim that follows quads looks made, a rim that cuts across them looks bitten. The other sheet is the UV LAYOUT,
drawn in UV space with the 0-1 atlas square beside each garment, because the retopo is coarser than the authored
mesh it was baked from and the padding stage exists only because of how much of that square it actually fills.

Both come from the PADDED retopo, which is the mesh the cut reads - not from the authored source, which is only used
to decide where a cut goes.
"""

import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402

REPO = r"A:\Zombera"
ROOT = os.path.join(REPO, "clothes-fit", "swat-retopo")
RESOLUTION = 900
WIDE = (1800, 620)          # the row sheets are wide strips; a square frame wastes two thirds of itself on air
SAMPLES = 24
CLAY_RGB = (0.62, 0.60, 0.57)
WIRE_RGB = (0.05, 0.05, 0.07)
UV_FILL_RGB = (0.35, 0.52, 0.80)
UV_WIRE_RGB = (0.90, 0.97, 1.0)
FRAME_RGB = (1.0, 0.82, 0.20)
GAP = 0.12
UV_GAP = 0.08


def say(message=""):
    print(message, flush=True)


def slug(name):
    bare = name.strip()
    for prefix in ("Swat ", "Camo "):
        if bare.lower().startswith(prefix.lower()):
            bare = bare[len(prefix):]
            break
    return "".join(ch if ch.isalnum() else "-" for ch in bare.lower()).strip("-")


def padded_blend(name):
    path = os.path.join(ROOT, "padded-%s" % slug(name), "%s_padded.blend" % name)
    return path if os.path.exists(path) else ""


def append_object(blend, object_name):
    with bpy.data.libraries.load(blend, link=False) as (source, target):
        if object_name not in source.objects:
            return None
        target.objects = [object_name]
    obj = bpy.data.objects.get(object_name)
    if obj is None:
        return None
    if not obj.users_collection:
        bpy.context.scene.collection.objects.link(obj)
    return obj


def emissive(name, rgb, strength=1.6):
    return cut_report.marker_material_colour(name, rgb, strength)


def wire_copy(source, thickness, name):
    """A copy with flat clay faces and its edges drawn on top, so the quad flow is visible in a render."""
    copy = source.copy()
    copy.data = source.data.copy()
    copy.name = name
    bpy.context.scene.collection.objects.link(copy)
    copy.data.materials.clear()
    copy.data.materials.append(emissive("sheet_clay", CLAY_RGB, 1.0))
    copy.data.materials.append(emissive("sheet_wire", WIRE_RGB, 1.0))
    modifier = copy.modifiers.new("wire", "WIREFRAME")
    modifier.thickness = thickness
    modifier.use_replace = False
    modifier.use_even_offset = True
    modifier.material_offset = 1
    return copy


def uv_islands(uvs):
    """Count UV islands: union the polygons that share a UV coordinate. Quantised, because two loops on the same
    island edge hold the same value to float precision and rounding is what makes that comparable.

    The first version counted each polygon as its own island - 1016 islands for 1016 faces - because it unioned the
    rounded KEYS and then counted the polygon INDICES, which were never joined to them. Keys belong to polygons, so
    the union has to be over polygons.
    """
    parent = list(range(len(uvs)))
    owner = {}

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    def union(a, b):
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[rb] = ra

    for index, poly in enumerate(uvs):
        for slot in range(len(poly)):
            key = poly_key(poly, slot)
            if key in owner:
                union(owner[key], index)
            else:
                owner[key] = index
    return len({find(index) for index in range(len(uvs))})


def poly_key(poly, slot):
    u, v = poly[slot]
    return (round(u, 5), round(v, 5))


def uv_polygons(obj):
    """The mesh's UVs as polygons of (u, v), one per face."""
    mesh = obj.data
    layer = mesh.uv_layers.active
    if layer is None:
        return []
    data = layer.data
    out = []
    for poly in mesh.polygons:
        out.append([(data[loop].uv[0], data[loop].uv[1]) for loop in poly.loop_indices])
    return out


def uv_area(uvs):
    total = 0.0
    for poly in uvs:
        area = 0.0
        for slot in range(len(poly)):
            u1, v1 = poly[slot]
            u2, v2 = poly[(slot + 1) % len(poly)]
            area += u1 * v2 - u2 * v1
        total += abs(area) * 0.5
    return total


def uv_mesh(uvs, offset, name, height):
    """A flat mesh of the UVs, nudged to the row's height band so five layouts sit side by side."""
    vertices, faces = [], []
    for poly in uvs:
        base = len(vertices)
        for u, v in poly:
            vertices.append((u + offset, v, height))
        faces.append(tuple(range(base, base + len(poly))))
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    return obj


def atlas_frame(offset, name):
    """The 0-1 square, drawn so coverage is visible rather than a number to trust."""
    curve = bpy.data.curves.new(name, type="CURVE")
    curve.dimensions = "3D"
    curve.bevel_depth = 0.0018
    spline = curve.splines.new(type="POLY")
    spline.points.add(3)
    for index, (u, v) in enumerate(((0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0))):
        spline.points[index].co = (u + offset, v, 0.0, 1.0)
    spline.use_cyclic_u = True
    obj = bpy.data.objects.new(name, curve)
    bpy.context.scene.collection.objects.link(obj)
    obj.data.materials.append(emissive("sheet_frame", FRAME_RGB, 2.0))
    return obj


def studio(background=(0.16, 0.17, 0.19)):
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = SAMPLES
    scene.cycles.use_denoising = False
    scene.render.resolution_x = RESOLUTION
    scene.render.resolution_y = RESOLUTION
    scene.render.image_settings.file_format = "PNG"
    world = bpy.data.worlds.get("sheet_studio") or bpy.data.worlds.new("sheet_studio")
    world.use_nodes = True
    back = world.node_tree.nodes.get("Background")
    if back:
        back.inputs[0].default_value = (*background, 1.0)
        back.inputs[1].default_value = 1.0
    scene.world = world
    for name, energy, rotation in (("sheet_key", 3.2, (58.0, 0.0, 38.0)),
                                   ("sheet_fill", 1.6, (72.0, 0.0, -118.0)),
                                   ("sheet_rim", 2.0, (108.0, 0.0, 200.0))):
        data = bpy.data.lights.new(name, type="SUN")
        data.energy = energy
        data.angle = 0.14
        light = bpy.data.objects.new(name, data)
        light.rotation_euler = tuple(__import__("math").radians(v) for v in rotation)
        bpy.context.scene.collection.objects.link(light)


def ortho_camera(centre, size, direction, up="Y"):
    """An ortho camera looking along `direction` at `centre`.

    THE UP AXIS IS "Y", NOT "Z". `to_track_quat("-Z", "Z")` aligns the object's up axis with the very axis it is
    already tracking along, which is degenerate: the first flow sheet rendered a perfectly uniform grey field because
    the camera ended up facing nowhere. "Y" is the idiom every other renderer here uses.
    """
    data = bpy.data.cameras.new("sheet_camera")
    data.type = "ORTHO"
    data.ortho_scale = size
    camera = bpy.data.objects.new("sheet_camera", data)
    bpy.context.scene.collection.objects.link(camera)
    bpy.context.scene.camera = camera
    camera.location = centre + direction * (size * 3.0 + 1.0)
    camera.rotation_euler = (centre - camera.location).to_track_quat("-Z", up).to_euler()
    return camera


def bounds(points):
    low = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
    high = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
    return low, high


def main(argv):
    items, outdir, stem = [], "clothes-fit/retopo-before", "retopo-before"
    i = 0
    while i < len(argv):
        if argv[i] == "--items" and i + 1 < len(argv):
            items = [n.strip() for n in argv[i + 1].split(",") if n.strip()]
            i += 2
        elif argv[i] == "--outdir" and i + 1 < len(argv):
            outdir = argv[i + 1]
            i += 2
        elif argv[i] == "--stem" and i + 1 < len(argv):
            stem = argv[i + 1]
            i += 2
        else:
            i += 1
    if not items:
        say("RETOPO_UV_FAIL nothing to do")
        return

    # FACTORY-STARTUP HAS A 2 m CUBE AT THE ORIGIN, and the first flow sheet was a perfectly uniform grey field
    # because of it: the garments had been moved along X but `matrix_world` had not been re-evaluated, so the frame
    # was computed around the pre-move positions near the origin - inside the cube - and the camera photographed the
    # cube's front face filling the frame. It costs nothing to clear the scene and say what the camera is.
    for stale in list(bpy.data.objects):
        bpy.data.objects.remove(stale, do_unlink=True)

    studio()
    rows, cursor, widest = [], 0.0, 0.0
    for name in items:
        blend = padded_blend(name)
        if not blend:
            say("RETOPO_UV_SKIP %s - no padded blend" % name)
            continue
        obj = append_object(blend, name)
        if obj is None:
            say("RETOPO_UV_SKIP %s - not in its padded blend" % name)
            continue
        points = cut_report.world_points(obj)
        uvs = uv_polygons(obj)
        islands = uv_islands(uvs) if uvs else 0
        area = uv_area(uvs) if uvs else 0.0
        low, high = bounds(points)
        width = max(high.x - low.x, 1e-3)
        obj.location.x += cursor - low.x
        # THE VIEW LAYER HAS TO BE UPDATED, or `matrix_world` still reports the pre-move position and the frame is
        # computed around the origin instead of around the row.
        bpy.context.view_layer.update()
        rows.append({"name": name, "object": obj, "uvs": uvs, "width": width,
                     "centre_x": cursor + width / 2.0, "low": low, "high": high})
        say("RETOPO_UV %-13s verts=%4d faces=%4d loops=%3d islands=%2d uv_area=%.3f "
            "atlas=%.0f%% size=%.3fx%.3fx%.3f"
            % (name, len(obj.data.vertices), len(obj.data.polygons),
               len(cut_report.ordered_loops(cut_report.boundary_edges(cut_report.faces(obj)))) if points else 0,
               islands, area, area * 100.0, high.x - low.x, high.y - low.y, high.z - low.z))
        widest = max(widest, width)
        cursor += width + width * GAP

    if not rows:
        say("RETOPO_UV_FAIL no objects appended")
        return

    os.makedirs(outdir, exist_ok=True)
    scene = bpy.context.scene

    # ---- sheet 1: the quad flow. Clay + wires, framed on the whole row.
    bricks = []
    for number, row in enumerate(rows):
        bricks.append(wire_copy(row["object"], thickness=0.0012, name="WIRE_%d" % number))
        row["object"].hide_render = True
    points = [p for row in rows for p in cut_report.world_points(row["object"])]
    low, high = bounds(points)
    centre = (low + high) / 2.0
    scene.render.resolution_x, scene.render.resolution_y = WIDE
    aspect = WIDE[0] / float(WIDE[1])
    size = max((high.x - low.x) * 1.04, (high.z - low.z) * aspect * 1.04)
    ortho_camera(centre, size, Vector((0.0, -1.0, 0.0)))
    say("RETOPO_UV_FLOW_FRAME centre=(%+.3f,%+.3f,%+.3f) ortho=%.3f"
        % (centre.x, centre.y, centre.z, size))
    path = os.path.join(outdir, "%s-flow.png" % stem)
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    say("RETOPO_UV_FLOW %s" % path)
    for brick in bricks:
        data = brick.data
        bpy.data.objects.remove(brick, do_unlink=True)
        if data.users == 0:
            bpy.data.meshes.remove(data)
    for row in rows:
        row["object"].hide_render = True

    # ---- sheet 2: the UV layouts, in UV space, each with its own 0-1 square beside it.
    offset, uv_low, uv_high = 0.0, None, None
    for number, row in enumerate(rows):
        obj = uv_mesh(row["uvs"], offset, "UV_%d" % number, height=0.0)
        obj.data.materials.append(emissive("sheet_uv_fill", UV_FILL_RGB, 1.2))
        edges = obj.copy()
        edges.data = obj.data.copy()
        edges.name = "UVWIRE_%d" % number
        bpy.context.scene.collection.objects.link(edges)
        edges.data.materials.clear()
        edges.data.materials.append(emissive("sheet_uv_wire", UV_WIRE_RGB, 2.2))
        modifier = edges.modifiers.new("wire", "WIREFRAME")
        modifier.thickness = 0.0012
        modifier.use_replace = False
        modifier.use_even_offset = True
        modifier.material_offset = 0
        atlas_frame(offset, "FRAME_%d" % number)
        say("RETOPO_UV_ATLAS %-13s atlas origin at u=%.3f" % (row["name"], offset))
        offset += 1.0 + UV_GAP

    uv_points = []
    for name in ("UV_", "FRAME_"):
        for obj in bpy.data.objects:
            if obj.name.startswith(name):
                if obj.type == "MESH":
                    uv_points.extend(obj.matrix_world @ v.co for v in obj.data.vertices)
                elif obj.type == "CURVE":
                    for spline in obj.data.splines:
                        uv_points.extend(Vector(point.co[:3]) for point in spline.points)
    if uv_points:
        low, high = bounds(uv_points)
        centre = (low + high) / 2.0
        scene.render.resolution_x, scene.render.resolution_y = WIDE
        aspect = WIDE[0] / float(WIDE[1])
        size = max((high.x - low.x) * 1.03, (high.y - low.y) * aspect * 1.03)
        ortho_camera(centre, size, Vector((0.0, 0.0, 1.0)), up="Y")
        path = os.path.join(outdir, "%s-uv.png" % stem)
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        say("RETOPO_UV_LAYOUT %s" % path)

    say("RETOPO_UV_DONE items=%d" % len(rows))


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
