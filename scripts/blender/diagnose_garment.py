"""PAINT HOW WRONG EACH VERTEX IS, SO THE FAULT IS LOOKED AT INSTEAD OF INFERRED.

Every change to this fit so far has been aimed at a number - worst edge stretch, clearance, stand-off median -
and the numbers have twice pointed the wrong way: `wrap` was measured "improving" while it pulled the sleeve
INSIDE the arm, and enabling the conform family improved self-intersections 611 -> 191, sharp edges 360 -> 270
and stand-off 28.4 -> 15.5 mm while smoothing the chest panel inside the torso. A median cannot say WHERE a
garment is wrong, and the two faults that matter on this piece are both local: the armhole rim and the
shoulder.

So this measures the body against the cloth per vertex and paints the answer onto the mesh:

  CHANNEL fit   signed distance from the garment to the body surface, against the clearance it SHOULD have.
                Outside the body is positive. Magenta means INSIDE the skin; green means correctly fitted;
                yellow to red means floating away from the body.
  CHANNEL arm   for cloth near a limb, how far outside the ARM's own surface it sits. This is the armhole
                fault stated directly: a rim 3x the arm reads red all the way round.

It writes a report, a `diagnostic.blend` (open it and the colours are already there), and one render per view
per channel, using the same orthographic camera and 3-light rig as the pipeline's proof sheets.

Read-only with respect to the pipeline: it never writes into clothes-fit/build<N>.
"""

import argparse
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import bpy  # noqa: E402
from mathutils import Vector  # noqa: E402
from mathutils.bvhtree import BVHTree  # noqa: E402

import sleeve_landmark as SL  # noqa: E402

VIEWS = {"front": Vector((0.0, -1.0, 0.0)), "back": Vector((0.0, 1.0, 0.0)),
         "left": Vector((-1.0, 0.0, 0.0)), "right": Vector((1.0, 0.0, 0.0)),
         "three_quarter": Vector((-0.82, -0.82, 0.16)), "side": Vector((-1.0, 0.0, 0.06))}
# Metres from the ARM's own surface within which cloth counts as sleeve. The sleeve is a 1.85x looseness tube,
# so its cloth sits up to ~0.85 x 60 mm = 51 mm outside the arm; 0.10 m covers that and excludes the torso.
DEFAULT_ARM_MARGIN = 0.10
STATIONS = 9
# ABSOLUTE clearance bands, not "how far from a target". A plate carrier is ALLOWED a 120 mm stand-off (the
# item's own `median_allowed_m`), so calling everything over 40 mm broken was wrong: it reported 37% of this
# garment "floating" when 40 mm is well inside what the registry permits. The local measure below is the one
# that finds flaps.
CLEARANCE_STOPS = [(0.000, (0.10, 0.78, 0.20)),
                   (0.020, (0.95, 0.85, 0.10)),
                   (0.080, (0.90, 0.10, 0.10))]
# A vertex that sits far from its OWN neighbours is a flap or a fold, whatever the piece's overall stand-off
# is - which is the fault that actually reads as "collapsed" in the render.
SPIKE_STOPS = [(0.000, (0.10, 0.78, 0.20)),
               (0.020, (0.95, 0.85, 0.10)),
               (0.050, (0.90, 0.10, 0.10))]
ARM_STOPS = [(0.000, (0.10, 0.78, 0.20)),
             (0.050, (0.95, 0.85, 0.10)),
             (0.100, (0.90, 0.10, 0.10))]


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1:] if "--" in argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument("--garment", default="Swat Armour_M")
    ap.add_argument("--body", default="UMA_Human_Male")
    ap.add_argument("--armature", default="Hips")
    ap.add_argument("--out", default="clothes-fit/diagnostic")
    ap.add_argument("--views", default="front,three_quarter,back")
    ap.add_argument("--res", type=int, default=900)
    ap.add_argument("--arm-margin", type=float, default=DEFAULT_ARM_MARGIN,
                    help="metres from the arm's own surface within which cloth counts as sleeve")
    ap.add_argument("--no-render", action="store_true")
    ap.add_argument("--keep-others", action="store_true",
                    help="also render every other mesh in the file. Off by default because the master blend "
                         "carries the whole wardrobe and the props, and the painted garment is unreadable among "
                         "them - measured, the first run framed the armour behind a rocket launcher")
    return ap.parse_args(argv)


def world_points(obj):
    matrix = obj.matrix_world
    return [matrix @ v.co for v in obj.data.vertices]


def body_surface(body):
    """The evaluated body in world space - the thing the cloth is supposed to lie on."""
    depsgraph = bpy.context.evaluated_depsgraph_get()
    evaluated = body.evaluated_get(depsgraph)
    mesh = evaluated.to_mesh()
    matrix = body.matrix_world
    verts = [matrix @ v.co for v in mesh.vertices]
    polys = [tuple(poly.vertices) for poly in mesh.polygons]
    evaluated.to_mesh_clear()
    return BVHTree.FromPolygons(verts, polys, all_triangles=False), polys


def arm_weight_report(garment_points, body, bvh, polys, sleeve, say):
    """How much of the garment the BODY's own skin weights call 'arm'.

    This is the question that decides whether a skinning bug exists: at rest the weights deform nothing, so they
    cannot cause a static fit fault, but if the finished garment's SLEEVE is weighted to the torso it will not
    follow the arm when posed. Measured per vertex by the nearest body vertex's own groups, and counted for both
    bone families, because UMA skins limb surfaces to the `*Adjust` DNA bones (`LeftArmAdjust`) rather than the
    plain names.
    """
    if not polys or not body.vertex_groups:
        say("")
        say("WEIGHTS: the body carries no vertex groups, so nothing to report")
        return None
    weights = [{g.group: g.weight for g in v.groups if g.weight > 0.0} for v in body.data.vertices]
    names = {vg.index: vg.name for vg in body.vertex_groups}

    def arm_share_of(row):
        plain = sum(w for gi, w in row.items() if names.get(gi) and "Adjust" not in names[gi]
                    and ("Arm" in names[gi] or "Hand" in names[gi]))
        adjust = sum(w for gi, w in row.items() if names.get(gi) and "Adjust" in names[gi]
                     and ("Arm" in names[gi] or "Hand" in names[gi]))
        return plain, adjust

    shares = []
    for point in garment_points:
        found = bvh.find_nearest(point, 1.0)
        if found[0] is None or found[2] is None:
            shares.append((0.0, 0.0))
            continue
        best, best_distance = None, float("inf")
        for corner in polys[found[2]]:
            vertex = body.matrix_world @ body.data.vertices[corner].co
            distance = (point - vertex).length
            if distance < best_distance:
                best_distance, best = distance, corner
        shares.append(arm_share_of(weights[best]) if best is not None else (0.0, 0.0))
    plain = [row[0] for row in shares]
    adjust = [row[1] for row in shares]
    total = [(row[0] + row[1]) for row in shares]
    say("")
    say("WEIGHTS as the BODY sees them (nearest body vertex's own groups):")
    say("  arm share    plain-name bones   *Adjust bones   together")
    for label, test in (("majority arm (>0.5)", lambda v: v > 0.5), ("some arm (0.1-0.5)", lambda v: 0.1 < v <= 0.5),
                        ("torso (<0.1)", lambda v: v <= 0.1)):
        say("  %-20s %12d %15d %10d"
            % (label, sum(1 for v in plain if test(v)), sum(1 for v in adjust if test(v)),
               sum(1 for v in total if test(v))))
    sleeve_majority = sum(1 for i, v in enumerate(total) if v > 0.5 and sleeve[i])
    sleeve_total = sum(1 for flag in sleeve if flag)
    say("  of the %d vertices the ARM-channel calls sleeve, %d are majority arm bone (%.0f%%)"
        % (sleeve_total, sleeve_majority, 100.0 * sleeve_majority / max(1, sleeve_total)))
    return total


def arm_chains(armature):
    """(shoulder, elbow, wrist) per side, plus a radius profile sampled along each chain."""
    bones = armature.data.bones
    matrix = armature.matrix_world
    chains = {}
    for side, prefix in (("left", "Left"), ("right", "Right")):
        points = []
        for name in (prefix + "Arm", prefix + "ForeArm", prefix + "Hand"):
            bone = bones.get(name)
            if bone is None:
                break
            points.append(matrix @ bone.head_local)
        if len(points) == 3:
            chains[side] = points
    return chains


def radius_profile(bvh, chain, rays=48):
    """Arm radius at `STATIONS` points along shoulder->elbow->wrist, where the measurement is trustworthy."""
    total = (chain[1] - chain[0]).length + (chain[2] - chain[1]).length
    samples = []
    for step in range(STATIONS):
        f = step / float(STATIONS - 1)
        if f <= 0.5:
            origin = chain[0].lerp(chain[1], f / 0.5)
            axis = (chain[1] - chain[0]).normalized()
        else:
            origin = chain[1].lerp(chain[2], (f - 0.5) / 0.5)
            axis = (chain[2] - chain[1]).normalized()
        _mean, _high, info = SL.arm_section(bvh, origin, axis, rays=rays, detail=True)
        good = info["hits"] == rays and info["max"] is not None and info["max"] <= SL.SECTION_SPREAD * info["median"]
        samples.append((f * total, info["median"] if good else None))
    # fill any untrusted station from its trusted neighbours, so the profile is continuous
    known = [(arc, radius) for arc, radius in samples if radius is not None]
    if not known:
        return []
    filled = []
    for arc, radius in samples:
        if radius is None:
            radius = min(known, key=lambda row: abs(row[0] - arc))[1]
        filled.append((arc, radius))
    return filled


def arm_probe(point, chain, profile):
    """Distance outside the ARM's own surface: (perpendicular distance - local radius, t along the chain)."""
    best = (float("inf"), 0.0, 0.0)
    total = (chain[1] - chain[0]).length + (chain[2] - chain[1]).length
    for index in range(2):
        a, b = chain[index], chain[index + 1]
        ab = b - a
        length_sq = ab.dot(ab)
        if length_sq < 1e-12:
            continue
        t = max(0.0, min(1.0, (point - a).dot(ab) / length_sq))
        distance = (point - (a + ab * t)).length
        arc = ((chain[1] - chain[0]).length if index else 0.0) + (b - a).length * t
        if distance < best[0]:
            if profile:
                radius = min(profile, key=lambda row: abs(row[0] - arc))[1]
            else:
                radius = 0.0
            best = (distance, distance - radius, arc / max(total, 1e-6))
    return best


def lerp_colour(stops, value):
    """Piecewise colour lookup over [(position, (r, g, b)), ...] with positions ascending."""
    if value <= stops[0][0]:
        return stops[0][1]
    for i in range(len(stops) - 1):
        p0, c0 = stops[i]
        p1, c1 = stops[i + 1]
        if value <= p1:
            u = (value - p0) / max(p1 - p0, 1e-9)
            return tuple(c0[k] + (c1[k] - c0[k]) * u for k in range(3))
    return stops[-1][1]


def paint(obj, name, colours):
    """Write a POINT colour attribute, and return the layer name so the material can read it."""
    mesh = obj.data
    existing = mesh.color_attributes.get(name)
    if existing is not None:
        mesh.color_attributes.remove(existing)
    attribute = mesh.color_attributes.new(name=name, type="FLOAT_COLOR", domain="POINT")
    for i, colour in enumerate(colours):
        attribute.data[i].color = (colour[0], colour[1], colour[2], 1.0)
    return name


def heat_material(name, layer):
    """A material that shows the painted attribute, kept simple so the colour is what you read."""
    material = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    material.use_nodes = True
    tree = material.node_tree
    tree.nodes.clear()
    output = tree.nodes.new("ShaderNodeOutputMaterial")
    shader = tree.nodes.new("ShaderNodeBsdfPrincipled")
    shader.inputs["Roughness"].default_value = 0.55
    attribute = tree.nodes.new("ShaderNodeVertexColor")
    attribute.layer_name = layer
    tree.links.new(attribute.outputs["Color"], shader.inputs["Base Color"])
    tree.links.new(shader.outputs["BSDF"], output.inputs["Surface"])
    output.location = (300, 0)
    shader.location = (0, 0)
    attribute.location = (-320, -60)
    return material


def style_scene(scene, res):
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 32
    scene.cycles.use_denoising = True
    scene.render.resolution_x = res
    scene.render.resolution_y = res
    scene.render.film_transparent = False
    world = bpy.data.worlds.get("diag_world") or bpy.data.worlds.new("diag_world")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.30, 0.31, 0.33, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 0.85
    scene.world = world
    for name, rot, energy in (("diag_key", (0.85, 0.12, -0.55), 3.0),
                              ("diag_fill", (1.30, -0.85, 2.30), 1.4),
                              ("diag_rim", (1.35, 0.20, 3.30), 1.1)):
        if bpy.data.objects.get(name) is None:
            light = bpy.data.lights.new(name, type="SUN")
            light.energy = energy
            light.angle = 0.25
            ob = bpy.data.objects.new(name, light)
            ob.rotation_euler = rot
            scene.collection.objects.link(ob)


def render_views(scene, frame_objects, out_dir, views, tag):
    points = []
    for obj in frame_objects:
        points.extend(world_points(obj))
    xs = [p.x for p in points]
    ys = [p.y for p in points]
    zs = [p.z for p in points]
    centre = Vector(((min(xs) + max(xs)) * 0.5, (min(ys) + max(ys)) * 0.5, (min(zs) + max(zs)) * 0.5))
    camera = bpy.data.objects.get("diag_cam")
    if camera is None:
        cam_data = bpy.data.cameras.new("diag_cam")
        cam_data.type = "ORTHO"
        camera = bpy.data.objects.new("diag_cam", cam_data)
        scene.collection.objects.link(camera)
    scene.camera = camera
    paths = []
    for view in views:
        direction = VIEWS.get(view, VIEWS["front"]).normalized()
        right = direction.cross(Vector((0.0, 0.0, 1.0)))
        if right.length < 1e-6:
            right = Vector((1.0, 0.0, 0.0))
        right.normalize()
        up = right.cross(direction).normalized()
        corners = [Vector((x, y, z)) for x in (min(xs), max(xs))
                   for y in (min(ys), max(ys)) for z in (min(zs), max(zs))]
        half_w = max(abs((c - centre).dot(right)) for c in corners)
        half_h = max(abs((c - centre).dot(up)) for c in corners)
        camera.data.ortho_scale = 2.0 * max(half_w, half_h) * 1.08
        camera.location = centre + direction * 6.0
        camera.rotation_euler = (centre - camera.location).to_track_quat("-Z", "Y").to_euler()
        path = "%s/%s-%s.png" % (out_dir, tag, view)
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        paths.append(path)
        print("RENDERED %s" % path)
    return paths


def main():
    opts = parse_args()
    garment = bpy.data.objects.get(opts.garment)
    body = bpy.data.objects.get(opts.body)
    armature = bpy.data.objects.get(opts.armature)
    if garment is None or body is None or armature is None:
        raise SystemExit("need --garment %r, --body %r, --armature %r; this file has %s"
                         % (opts.garment, opts.body, opts.armature,
                            ", ".join(sorted(o.name for o in bpy.data.objects if o.type in {"MESH", "ARMATURE"}))))
    out_dir = os.path.abspath(opts.out)
    os.makedirs(out_dir, exist_ok=True)
    points = world_points(garment)
    bvh, body_polys = body_surface(body)
    chains = arm_chains(armature)
    profiles = {side: radius_profile(bvh, chain) for side, chain in chains.items()}
    lines = []
    say = lines.append
    say("garment %s: %d verts   body %s   armature %s" % (garment.name, len(points), body.name, armature.name))
    for side, chain in chains.items():
        say("%s arm chain: shoulder (%.4f, %.4f, %.4f) wrist (%.4f, %.4f, %.4f); radius profile %s"
            % (side, chain[0].x, chain[0].y, chain[0].z, chain[2].x, chain[2].y, chain[2].z,
               " ".join("%.0fmm" % (1000.0 * r) for _arc, r in profiles[side])))

    signed = []
    sleeve = []
    arm_out = []
    arm_t = []
    # Adjacency, for the local measure. A flap is a vertex far from its OWN neighbours; that separates "designed
    # loose" from "broken", which absolute clearance cannot do on a piece allowed 120 mm of stand-off.
    adjacency = [set() for _ in range(len(points))]
    for polygon in garment.data.polygons:
        members = list(polygon.vertices)
        for slot in range(len(members)):
            a, b = members[slot], members[(slot + 1) % len(members)]
            adjacency[a].add(b)
            adjacency[b].add(a)
    for p in points:
        found = bvh.find_nearest(p, 2.0)
        if found[0] is None:
            signed.append(0.0)
            arm_out.append(None)
            arm_t.append(None)
            sleeve.append(False)
            continue
        location, normal, _index, distance = found
        signed.append(distance if (p - location).dot(normal) >= 0.0 else -distance)
        best = (float("inf"), None, None)
        for side, chain in chains.items():
            probe = arm_probe(p, chain, profiles[side])
            if probe[0] < best[0]:
                best = (probe[0], probe[1], probe[2])
        if best[1] is None:
            arm_out.append(None)
            arm_t.append(None)
            sleeve.append(False)
        else:
            arm_out.append(best[1])
            arm_t.append(best[2])
            sleeve.append(best[1] <= opts.arm_margin)
    spike = []
    for i, value in enumerate(signed):
        if not adjacency[i]:
            spike.append(0.0)
            continue
        neighbours = sorted(signed[j] for j in adjacency[i])
        spike.append(abs(value - neighbours[len(neighbours) // 2]))

    # ---- the report, which is the part that survives as evidence -----------------------------------
    bands = (("inside the skin", lambda v: v < -0.002),
             ("on body 0-20 mm", lambda v: -0.002 <= v < 0.020),
             ("loose 20-50 mm", lambda v: 0.020 <= v < 0.050),
             ("far >50 mm", lambda v: v >= 0.050))
    say("")
    say("WHERE THE CLOTH IS, against the body: %d verts" % len(points))
    say("  band                all     body    sleeve")
    for label, test in bands:
        say("  %-18s %5d %8d %9d"
            % (label, sum(1 for v in signed if test(v)),
               sum(1 for i, v in enumerate(signed) if test(v) and not sleeve[i]),
               sum(1 for i, v in enumerate(signed) if test(v) and sleeve[i])))
    ordered = sorted(range(len(spike)), key=lambda i: -spike[i])
    say("")
    say("worst %d vertices by LOCAL SPIKE (distance from the neighbours' median):"
        % min(20, len(ordered)))
    say("     spike   clearance  where      position")
    for i in ordered[:20]:
        say("   %6.1fmm  %+8.1fmm  %-9s (%.4f, %.4f, %.4f)"
            % (1000.0 * spike[i], 1000.0 * signed[i], "sleeve" if sleeve[i] else "body",
               points[i].x, points[i].y, points[i].z))
    probed = [(arm_out[i], i) for i in range(len(points)) if arm_out[i] is not None and sleeve[i]]
    if probed:
        probed.sort(reverse=True)
        values = sorted(v for v, _i in probed)
        say("")
        say("ARM channel, SLEEVE vertices only (%d of %d): distance OUTSIDE the arm's own surface "
            "median %+.1f mm, p90 %+.1f mm, max %+.1f mm"
            % (len(probed), len(points), 1000.0 * values[len(values) // 2],
               1000.0 * values[int(len(values) * 0.9)], 1000.0 * values[-1]))
        say("  worst 8:")
        for value, i in probed[:8]:
            say("   %+7.1fmm at t %.2f along the arm (%.4f, %.4f, %.4f)"
                % (1000.0 * value, arm_t[i] or 0.0, points[i].x, points[i].y, points[i].z))
    arm_weight_report(points, body, bvh, body_polys, sleeve, say)
    text = "\n".join(lines)
    print(text)
    report = os.path.join(out_dir, "diagnostic.txt")
    with open(report, "w", encoding="utf-8") as handle:
        handle.write(text + "\n")
    print("REPORT %s" % report)

    # ---- paint it ---------------------------------------------------------------------------------
    clearance_colours = []
    for value in signed:
        if value < -0.002:
            clearance_colours.append((1.0, 0.0, 1.0))    # INSIDE the skin
        else:
            clearance_colours.append(lerp_colour(CLEARANCE_STOPS, min(value, 0.080)))
    spike_colours = [lerp_colour(SPIKE_STOPS, min(value, 0.050)) for value in spike]
    arm_colours = []
    for i, value in enumerate(arm_out):
        if value is None or not sleeve[i]:
            arm_colours.append((0.55, 0.55, 0.55))       # not sleeve cloth
        elif value < -0.010:
            arm_colours.append((1.0, 0.0, 1.0))          # INSIDE the arm
        else:
            arm_colours.append(lerp_colour(ARM_STOPS, min(max(value, 0.0), 0.100)))
    layers = (("clearance", paint(garment, "clearance_error", clearance_colours)),
              ("spike", paint(garment, "spike_error", spike_colours)),
              ("arm", paint(garment, "arm_error", arm_colours)))
    say("")
    say("LEGEND clearance: magenta = inside the skin, green 0-20 mm, yellow ~50 mm, red 80 mm+")
    say("LEGEND spike:     distances from the NEIGHBOURS' median - green <= 5 mm, red >= 50 mm")
    say("LEGEND arm:       grey = not sleeve, magenta = inside the arm, green -> red = outside the arm")

    scene = bpy.context.scene
    style_scene(scene, opts.res)
    # Isolate. The master blend carries the whole wardrobe plus props, so a heatmap of ONE garment is unreadable
    # unless the rest is hidden - the first render framed the armour behind a rocket launcher and a motorbike.
    if not opts.keep_others:
        for obj in bpy.data.objects:
            if obj.type in {"MESH", "ARMATURE"} and obj not in (garment, body):
                obj.hide_render = True
    original = [slot.material for slot in garment.material_slots]
    views = [v.strip() for v in opts.views.split(",") if v.strip()]
    if not opts.no_render:
        for tag, layer in layers:
            material = heat_material("diagnostic_" + tag, layer)
            garment.data.materials.clear()
            garment.data.materials.append(material)
            render_views(scene, [garment, body], out_dir, views, tag)
        garment.data.materials.clear()
        for material in original:
            garment.data.materials.append(material)

    # ---- the .blend, with every attribute kept so it can be orbited by hand ------------------------
    blend = os.path.join(out_dir, "diagnostic.blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend)
    print("SAVED %s" % blend)
    print("DONE_DIAGNOSTIC verts=%d inside=%d far=%d sleeve=%d worst_spike=%.1fmm"
          % (len(points), sum(1 for v in signed if v < -0.002),
             sum(1 for v in signed if v >= 0.050), sum(1 for flag in sleeve if flag),
             1000.0 * max(spike)))


main()
