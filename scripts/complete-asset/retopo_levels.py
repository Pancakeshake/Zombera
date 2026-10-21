"""EVERY LEVEL OF THE RETOPO AND ITS UV SIDE BY SIDE, one column per configuration.

    blender -b --factory-startup --python scripts/complete-asset/retopo_levels.py -- \
        --level "authored=<blend>|<object>" [--level ...] --out clothes-fit/uv-check/levels.png

WHY A LADDER AND NOT A PAIR. Each change in this chain - the remesh target, the protected loose pieces, the
painted density - moves the face count, the quad fraction, the UV island structure and the texel density at
once, and a two-image before/after hides which of them moved. A column per configuration, with the counts
burned into the frame, makes the trade visible in one look: top row is the geometry (clay + wires, so the
quad flow is the subject), bottom row is the same mesh's UV layout in UV space at the same scale.

A level with no UV layer gets the pipeline's own unwrap (smart_project, 1.15 rad, 0.004 margin) before it is
measured, because that is exactly what the bake stage would do to it - the layout is not a property of the
remesh, it is produced later, and pretending otherwise would compare a mesh that has UVs against one that
has not been unwrapped yet.
"""

import os
import sys

import bpy
import numpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402

CELL_W, CELL_H = 520, 660
SAMPLES = 24
CLAY_RGB = (0.62, 0.60, 0.57)
WIRE_RGB = (0.05, 0.05, 0.05)
UV_FILL_RGB = (0.22, 0.30, 0.36)
UV_WIRE_RGB = (0.55, 0.85, 1.0)
FRAME_RGB = (0.9, 0.5, 0.15)


def say(message=""):
    print(message, flush=True)


def options(argv):
    box = {"out": "clothes-fit/uv-check/levels.png", "levels": [], "textured": ""}
    i = 0
    while i < len(argv):
        if argv[i] == "--level" and i + 1 < len(argv):
            box["levels"].append(argv[i + 1])
            i += 2
        elif argv[i] == "--out" and i + 1 < len(argv):
            box["out"] = argv[i + 1]
            i += 2
        elif argv[i] == "--textured":
            # Render the object's OWN materials instead of clay + wires. A baked blend carries its atlas, so a
            # textured row is the only way to judge whether the bake landed - the wire row cannot see colour.
            box["textured"] = "1"
            i += 1
        else:
            i += 1
    return box


def append_object(blend, object_name, unique):
    """Append one object and RETURN THE ONE THAT WAS JUST CREATED.

    `bpy.data.objects.get(name)` is the wrong way to finish this: appending a second object with a name that
    is already in the scene makes Blender rename the newcomer to `.001`, so the lookup hands back the PREVIOUS
    level's object. Measured, that is exactly what happened - levels 3..6 all reported level 2's 1,016 faces,
    five cells rendered empty because the reused object had already been hidden, and the UV row drew every
    level on top of every other. The new object is the one whose name was not there before.
    """
    before = {obj.name for obj in bpy.data.objects}
    with bpy.data.libraries.load(blend, link=False) as (source, target):
        if object_name not in source.objects:
            return None
        target.objects = [object_name]
    fresh = [obj for obj in bpy.data.objects if obj.name not in before and obj.type == "MESH"]
    if not fresh:
        return None
    obj = fresh[0]
    obj.name = unique
    obj.hide_render = False
    if not obj.users_collection:
        bpy.context.scene.collection.objects.link(obj)
    return obj


def emissive(name, rgb, strength=1.4):
    return cut_report.marker_material_colour(name, rgb, strength)


def uv_polygons(obj):
    layer = obj.data.uv_layers.active
    if layer is None:
        return []
    data = layer.data
    return [[(data[loop].uv[0], data[loop].uv[1]) for loop in poly.loop_indices]
            for poly in obj.data.polygons]


def islands_of(mesh, uvs):
    """Face-level islands, the definition a rasteriser obeys: two faces join when a shared edge matches."""
    loop_of = [{mesh.loops[li].vertex_index: li for li in poly.loop_indices} for poly in mesh.polygons]
    faces_of_edge = {}
    for poly in mesh.polygons:
        vertices = list(poly.vertices)
        for i in range(len(vertices)):
            key = (min(vertices[i], vertices[(i + 1) % len(vertices)]),
                   max(vertices[i], vertices[(i + 1) % len(vertices)]))
            faces_of_edge.setdefault(key, []).append(poly.index)
    parent = list(range(len(mesh.polygons)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    layer = mesh.uv_layers.active.data
    for (_v0, _v1), faces in faces_of_edge.items():
        if len(faces) < 2:
            continue
        a, b = faces[0], faces[1]
        ua = [layer[li].uv for li in mesh.polygons[a].loop_indices]
        ub = [layer[li].uv for li in mesh.polygons[b].loop_indices]
        shared = 0
        for left in ua:
            for right in ub:
                if abs(left[0] - right[0]) < 1e-6 and abs(left[1] - right[1]) < 1e-6:
                    shared += 1
        if shared >= 2:
            ra, rb = find(a), find(b)
            if ra != rb:
                parent[rb] = ra
    return len({find(i) for i in range(len(mesh.polygons))})


def density_spread(mesh, uvs, tex=2048):
    """Texels per metre per face, in the mesh's OWN space.

    Not world space: these files do not share a transform. Appending an object drops whatever it was parented
    to, so one file's copy arrives at scale 0.13 while another arrives at 1.0 - measured, the same garment
    reported 7,965 tex/m from world coordinates in one file and 1,032 in another. The local space is the same
    in both, and it is the space the pipeline's bake uses (its CENTRE_DELTA check is what guarantees the two
    meshes agree there).
    """
    values = []
    for index, poly in enumerate(mesh.polygons):
        corners = [mesh.vertices[v].co for v in poly.vertices]
        area = 0.0
        for slot in range(1, len(corners) - 1):
            area += (corners[slot] - corners[0]).cross(corners[slot + 1] - corners[0]).length * 0.5
        uv_area = 0.0
        loop = uvs[index]
        for slot in range(len(loop)):
            u1, v1 = loop[slot]
            u2, v2 = loop[(slot + 1) % len(loop)]
            uv_area += u1 * v2 - u2 * v1
        # The abs goes on the SUM, once per polygon. Taking it per term counts a quad's opposing edges as
        # agreeing instead of cancelling - measured, that reported 31.92 of UV area for a layout that really
        # covers 0.5895, and inflated every texel density in this file by about 7.4x.
        uv_area = abs(uv_area) * 0.5
        if area > 1e-12 and uv_area > 1e-12:
            values.append((uv_area / area) ** 0.5 * tex)
    if not values:
        return 0.0, 0.0
    values.sort()
    low = values[int(len(values) * 0.05)]
    high = values[min(len(values) - 1, int(len(values) * 0.95))]
    return values[len(values) // 2], (high / low if low else 0.0)


def studio():
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = SAMPLES
    scene.cycles.use_denoising = False
    scene.render.resolution_x = CELL_W
    scene.render.resolution_y = CELL_H
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    world = bpy.data.worlds.new("levels_world")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.17, 0.19, 1.0)
    scene.world = world
    import math
    for name, energy, rotation in (("levels_key", 3.2, (58.0, 0.0, 38.0)),
                                   ("levels_fill", 1.6, (72.0, 0.0, -118.0)),
                                   ("levels_rim", 2.0, (108.0, 0.0, 200.0))):
        data = bpy.data.lights.new(name, type="SUN")
        data.energy = energy
        data.angle = 0.14
        light = bpy.data.objects.new(name, data)
        light.rotation_euler = tuple(math.radians(v) for v in rotation)
        bpy.context.scene.collection.objects.link(light)


def uv_is_packed(uvs):
    """Is this a packed 0-1 atlas, or whatever an FBX import happened to carry?

    The meshes straight out of the remesh engine arrive with a UV layer that is NOT the pipeline's layout -
    measured on the collar levels, its scale put the texel density at 73,653 tex/m, about seventy times a
    real atlas. Showing that beside four real layouts would compare unlike things, so a level whose UVs
    leave the unit square is unwrapped the way the bake stage would unwrap it.
    """
    for poly in uvs:
        for u, v in poly:
            if u < -0.002 or u > 1.002 or v < -0.002 or v > 1.002:
                return False
    return True


def camera_for(centre, size, direction, up="Y"):
    """An ortho camera whose framing is square-correct.

    `ortho_scale` spans the LONGER image dimension, so on a portrait cell a scale of `size` shows only
    size*CELL_W/CELL_H across - which clipped both rows: the garment's sleeves ran off the left and right
    edges, and every UV square was cropped into its neighbours so six separate layouts read as one smear.
    """
    fit = max(1.0, CELL_H / float(CELL_W))
    data = bpy.data.cameras.new("levels_camera")
    data.type = "ORTHO"
    data.ortho_scale = size * fit
    camera = bpy.data.objects.new("levels_camera", data)
    bpy.context.scene.collection.objects.link(camera)
    bpy.context.scene.camera = camera
    camera.location = centre + direction * (size * 3.0 + 1.0)
    camera.rotation_euler = (centre - camera.location).to_track_quat("-Z", up).to_euler()
    return camera


def text_label(text, centre, size, facing):
    """Burn the counts into the cell, because a resized or re-cropped sheet loses column order.

    `facing` is the view's own: "front" for the camera on -Y, "up" for the camera looking down +Z. A label
    rotated for one reads as a line in the other, so it is passed in rather than guessed.
    """
    if facing == "front":
        return cut_report.make_label(text, "LEVEL_text_%d" % len(bpy.data.objects),
                                     centre.x, centre.y - size * 2.0, centre.z + size * 0.56,
                                     size * 0.038, facing="front")
    return cut_report.make_label(text, "LEVEL_text_%d" % len(bpy.data.objects),
                                 centre.x, centre.y + size * 0.62, centre.z + 0.01,
                                 size * 0.036, facing="up")


def uv_mesh(uvs, name):
    vertices, faces = [], []
    for poly in uvs:
        base = len(vertices)
        for u, v in poly:
            vertices.append((u, v, 0.0))
        faces.append(tuple(range(base, base + len(poly))))
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    return obj


def frame_square(name):
    curve = bpy.data.curves.new(name, type="CURVE")
    curve.dimensions = "3D"
    curve.bevel_depth = 0.0016
    spline = curve.splines.new(type="POLY")
    spline.points.add(3)
    for index, (u, v) in enumerate(((0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0))):
        spline.points[index].co = (u, v, 0.0, 1.0)
    spline.use_cyclic_u = True
    obj = bpy.data.objects.new(name, curve)
    bpy.context.scene.collection.objects.link(obj)
    obj.data.materials.append(emissive("levels_frame", FRAME_RGB, 2.0))
    return obj


def wire_copy(source, name):
    copy = source.copy()
    copy.data = source.data.copy()
    copy.name = name
    bpy.context.scene.collection.objects.link(copy)
    copy.data.materials.clear()
    copy.data.materials.append(emissive("levels_clay", CLAY_RGB, 1.0))
    copy.data.materials.append(emissive("levels_wire", WIRE_RGB, 1.0))
    modifier = copy.modifiers.new("wire", "WIREFRAME")
    modifier.thickness = 0.0011
    modifier.use_replace = False
    modifier.use_even_offset = True
    modifier.material_offset = 1
    return copy


def render_cell(path):
    bpy.context.view_layer.update()
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    return path


def read(path):
    image = bpy.data.images.load(path, check_existing=False)
    width, height = image.size
    buffer = numpy.empty(len(image.pixels), dtype=numpy.float32)
    image.pixels.foreach_get(buffer)
    bpy.data.images.remove(image)
    return buffer.reshape(height, width, 4)


def main(argv):
    box = options(argv)
    if not box["levels"]:
        say("LEVELS_FAIL pass --level \"label=blend|object\"")
        return
    for stale in list(bpy.data.objects):
        bpy.data.objects.remove(stale, do_unlink=True)

    studio()
    out_dir = os.path.dirname(os.path.abspath(box["out"])) or "."
    os.makedirs(out_dir, exist_ok=True)
    cells = {"geometry": [], "uv": []}
    previous = None
    for number, spec in enumerate(box["levels"]):
        label_text, rest = spec.split("=", 1)
        blend, object_name = rest.split("|", 1)
        force_unwrap = object_name.endswith("@unwrap")
        if force_unwrap:
            object_name = object_name[:-len("@unwrap")]
        obj = append_object(os.path.abspath(blend), object_name, "LEVEL_obj_%d" % number)
        if obj is None:
            say("LEVELS_SKIP %s - %r not in %s" % (label_text, object_name, blend))
            continue

        uvs = uv_polygons(obj)
        unwrapped = "as stored"
        if force_unwrap or not uvs or not uv_is_packed(uvs):
            bpy.ops.object.select_all(action="DESELECT")
            obj.select_set(True)
            bpy.context.view_layer.objects.active = obj
            bpy.ops.object.mode_set(mode="EDIT")
            bpy.ops.mesh.select_all(action="SELECT")
            bpy.ops.uv.smart_project(angle_limit=1.15, island_margin=0.004)
            bpy.ops.object.mode_set(mode="OBJECT")
            unwrapped = "pipeline unwrap" if uvs else "pipeline unwrap (had none)"
            uvs = uv_polygons(obj)
        mesh = obj.data
        points = cut_report.world_points(obj)
        quads = sum(1 for poly in mesh.polygons if len(poly.vertices) == 4)
        median, spread = density_spread(mesh, uvs)
        islands = islands_of(mesh, uvs)
        low = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
        high = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
        say("LEVEL %-14s verts=%-5d faces=%-5d quads=%-5d quad_pct=%5.1f%% islands=%-4d "
            "density_p50=%-5.0f spread=%4.1fx uv=%s"
            % (label_text, len(mesh.vertices), len(mesh.polygons), quads,
               100.0 * quads / max(1, len(mesh.polygons)), islands, median, spread, unwrapped))

        # One shared frame for every column, so a column is never flattered by a tighter crop.
        if previous is None:
            previous = [low.copy(), high.copy()]
        for axis in range(3):
            previous[0][axis] = min(previous[0][axis], low[axis])
            previous[1][axis] = max(previous[1][axis], high[axis])

        # ---- geometry cell: clay with wires, front view
        centre = (low + high) * 0.5
        size = max(high.x - low.x, high.z - low.z) * 1.14
        caption_text = ("%s\n%d faces  %d quads  %d islands"
                        % (label_text, len(mesh.polygons), quads, islands))
        if box["textured"]:
            obj.hide_render = False
            camera_for(centre, size, Vector((0.0, -1.0, 0.0)))
            caption = text_label(caption_text, centre, size, facing="front")
            shot = render_cell(os.path.join(out_dir, "_level_geo_%d.png" % number))
            cells["geometry"].append((label_text, shot))
            bpy.data.objects.remove(caption, do_unlink=True)
            obj.hide_render = True
        else:
            wires = wire_copy(obj, "LEVEL_wire_%d" % number)
            obj.hide_render = True
            camera_for(centre, size, Vector((0.0, -1.0, 0.0)))
            caption = text_label(caption_text, centre, size, facing="front")
            shot = render_cell(os.path.join(out_dir, "_level_geo_%d.png" % number))
            cells["geometry"].append((label_text, shot))
            bpy.data.objects.remove(caption, do_unlink=True)
            bpy.data.objects.remove(wires, do_unlink=True)

        # ---- UV cell: the layout in UV space with its own 0-1 square
        uv_area = 0.0
        for loop in uvs:
            signed = 0.0
            for slot in range(len(loop)):
                u1, v1 = loop[slot]
                u2, v2 = loop[(slot + 1) % len(loop)]
                signed += u1 * v2 - u2 * v1
            uv_area += abs(signed) * 0.5
        uv_obj = uv_mesh(uvs, "LEVEL_uv_%d" % number)
        uv_obj.data.materials.append(emissive("levels_uv_fill", UV_FILL_RGB, 1.2))
        edges = uv_obj.copy()
        edges.data = uv_obj.data.copy()
        edges.name = "LEVEL_uvwire_%d" % number
        bpy.context.scene.collection.objects.link(edges)
        edges.data.materials.clear()
        edges.data.materials.append(emissive("levels_uv_wire", UV_WIRE_RGB, 2.2))
        modifier = edges.modifiers.new("uvwire", "WIREFRAME")
        modifier.thickness = 0.0011
        modifier.use_replace = False
        modifier.use_even_offset = True
        frame = frame_square("LEVEL_frame_%d" % number)
        camera_for(Vector((0.5, 0.5, 0.0)), 1.10, Vector((0.0, 0.0, 1.0)), up="Y")
        caption = text_label("UV: %s\narea %.3f  %.0f tex/m  %.1fx spread"
                            % (unwrapped, uv_area, median, spread),
                            Vector((0.5, 0.5, 0.0)), 1.10, facing="up")
        shot = render_cell(os.path.join(out_dir, "_level_uv_%d.png" % number))
        cells["uv"].append((label_text, shot))
        bpy.data.objects.remove(caption, do_unlink=True)
        bpy.data.objects.remove(frame, do_unlink=True)
        for stale in (uv_obj, edges):
            data = stale.data
            bpy.data.objects.remove(stale, do_unlink=True)
            if data.users == 0:
                bpy.data.meshes.remove(data)
        # Everything this level brought in goes away, or the next cell is rendered on top of it.
        level_mesh = obj.data
        bpy.data.objects.remove(obj, do_unlink=True)
        if level_mesh.users == 0:
            bpy.data.meshes.remove(level_mesh)

    columns = len(cells["geometry"])
    if not columns:
        say("LEVELS_FAIL no levels rendered")
        return
    grid_rows = []
    for key in ("geometry", "uv"):
        images = [read(path) for _text, path in cells[key]]
        grid_rows.append(numpy.concatenate(images, axis=1))
    grid = numpy.concatenate(list(reversed(grid_rows)), axis=0)
    height = grid_rows[0].shape[0]
    out = bpy.data.images.new("levels", grid.shape[1], grid.shape[0], alpha=True)
    out.pixels.foreach_set(grid.ravel())
    out.filepath_raw = os.path.abspath(box["out"])
    out.file_format = "PNG"
    out.save()
    say("LEVELS_SHEET %s  %dx%d  columns=%d" % (box["out"], grid.shape[1], grid.shape[0], columns))
    say("LEVELS_DONE")


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
