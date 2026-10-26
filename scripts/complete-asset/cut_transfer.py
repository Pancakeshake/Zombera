"""DECIDE on the authored mesh, CUT on the retopo mesh.

WHY THE SPLIT. Both bases are better at one half of the job and neither is good at both:

  * the AUTHORED mesh still has the features - the boot's ankle disk is a flat plateau meeting the shaft at a real
    crease (roundness 0.942), and the armour's neck fill is its own piece so the collar can be told from the fill.
    Cut here and the boundary is a ragged intersection of the original triangles.
  * the RETOPO mesh is a uniform quad field - cut here and the boundary follows the mesh flow, which is what makes
    a garment edge look made rather than bitten. But the features are GONE: measured on the same five garments, the
    boot disks drop to 0.630/0.618 on the retopo, the glove circles to 0.787, the armour's neck fill stops being a
    separate piece, and the whole run removes 64 faces instead of 169.

So the decision is computed in the space where the geometry is truthful, and then TRANSPORTED onto the quad field:
every retopo face whose centroid projects onto a deleted source face is deleted too. The cut line is therefore
wherever the retopo's own quads fall inside the decided region - the quad grid produces the boundary.

    blender -b --factory-startup --python scripts/complete-asset/cut_transfer.py -- \
        --items "Swat Boots,Swat Gloves,Swat Helmet,Swat Pants,Swat Armour" \
        --out clothes-fit/cut-transferred.blend --render clothes-fit/cut-transferred.png
"""

import math
import os
import sys

import bmesh
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402

REPO = r"A:\Zombera"
ROOT = os.path.join(REPO, "clothes-fit", "swat-retopo")
PANEL_ASPECT = 1800 / 620.0   # the panel size set below; ortho_scale sizes the LONG axis
GAP_FACTOR = 0.28
LABEL_SCALE = 0.042

MIN_PIECE_ENCLOSED = 0.60
MIN_PIECE_SHARE = 0.010
WHOLE_PIECE_ENCLOSED = 0.90
# HOW A COLLAR PIECE IS REMOVED. "bore" cuts a measured cylinder; "axial" projects the piece's own dish faces
# instead, so the width of the collar around the hole is the mesh's own rather than a radius somebody chose.
FILL_MODE = "bore"
# THE INSET IS 3 CM, AND THE WINDOW IS ABOUT 2-4 CM. On the armour the collar and the dish are ONE piece (85 faces,
# r 0.033..0.149), so the bore's radius is what decides how much collar survives and the inset is the trade. Measured
# on that neck, three ways:
#   2 cm -> radius 0.0832, 17 quads, open, clear column to r 0.050, collar 0.037..0.117, but the rim crowds the
#           collar and crosses it at one azimuth
#   3 cm -> radius 0.0732, 14 quads, open, clear to r 0.044, collar 0.077..0.118, CONCENTRIC and crossing nowhere
#   5 cm -> radius 0.0532,  5 quads, SEALED: the bore's depth is taken from the layers inside its radius, so
#           shrinking the radius shrinks the depth and it stops short of the second layer (reach -0.007 against
#           -0.065 at 3 cm). Nothing above the axis passes.
# 3 cm is the middle of the window and the tightest gap to the collar that still opens the neck.
FILL_INSET = 0.030
# A retopo face is only cut if its centroid lands close to the source surface. Further than this the projection is
# guessing, and a wrong guess deletes a quad from the outside of the garment.
MAX_PROJECTION = 0.02
# INVENTED GEOMETRY: a retopo face with NO authored surface under it. Quad Remesher returns a closed surface, so where an
# authored shell is open it can stretch a membrane across the gap. Measured on the police cap (BVH distance from each
# retopo face to `Police_Hat_source`): 555 faces sit a median 2.5 mm off the authored surface and ONE connected patch of
# 85 faces sits a median 103 mm off it - a sheet across the inside of the band that cut every head it was put on, in
# every placement tried. Between them only 2 faces fall in 20-30 mm, so the limit is in a measured gap, not on a slope.
# A far face only counts as invented inside a connected patch of `INVENTED_MIN_FACES`: a lone far face is coarse
# authored geometry, not a membrane. Always REPORTED; only REMOVED for a row that sets `drop_invented`.
INVENTED_FAR_SHARE = 0.033
INVENTED_MIN_FACES = 8
DROP_INVENTED = False
# A SHELL THAT IS WORN CLOSED OPENS NOTHING. A helmet has no hem, cuff or neck: measured on build 219 the fire helmet's
# flat crown top read as a seal (1 seal + 1 fill, 48 quads), and deleting it left a 137 mm hole the scalp showed
# through. `--keep-closed` still runs and LOGS the decision, then removes none of it; `--drop-invented` still applies.
KEEP_CLOSED = False
# A SLEEVE'S INBOARD END IS NEVER CUT. A seal is meant to be an opening the body enters through - a hem, a neck, a
# boot shaft. A sleeve already IS a tube, so the only end of it that needs opening is the CUFF; cutting its shoulder
# end leaves half a sleeve and there is no cloth left to place. `--keep-sleeve-caps` (set from the item registry for
# any row that declares its own sleeve handling) refuses exactly that, and the two numbers below are measured on the
# two assets this project has:
#
#   authored armour, the two cuff seals   `where` 0.03 (bottom of the garment), 0.85 of the half-width outboard
#   rebuilt armour shell, a shoulder dome `where` 0.73 (at the shoulder),         0.45 outboard
#
# `where` is the patch's position along its own normal as a fraction of the garment's extent (0 = the low end), so
# a shoulder cap is high and inboard while a cuff is low and outboard - in both a T-pose and an A-pose.
SLEEVE_CAP_TOP = 0.60
SLEEVE_CAP_INBOARD = 0.55
SLEEVE_CAP_OUTBOARD = 0.55


def say(msg=""):
    print(msg, flush=True)


def slug(name):
    bare = name.strip()
    for prefix in ("Swat ", "Camo "):
        if bare.lower().startswith(prefix.lower()):
            bare = bare[len(prefix):]
            break
    return "".join(ch if ch.isalnum() else "-" for ch in bare.lower()).strip("-")


def padded_blend(name):
    """The blend holding BOTH the authored mesh and the retopo for this item.

    TWO LAYOUTS HOLD ONE, and the path rule only knows the first. The SWAT retopo wrote
    `swat-retopo/padded-<slug>/<Name>_padded.blend` with `<Name>` and `<Name>_source` side by side; the Quad
    Remesher chain writes `<root>/work/<Name>_<quads>_padded.blend` with the SAME two objects, under a build
    number, and the pipeline launches this script with that file already open. Measured on the redone glove:
    the rule reported `TRANSFER_SKIP Swat_Gloves no padded blend` while the file it was reading held
    `Swat_Gloves` (1,356 verts) and `Swat_Gloves_source` (596 verts). So the open file is consulted first, on
    the same principle `append_object` already uses.
    """
    current = bpy.data.filepath
    if current and bpy.data.objects.get(name) is not None \
            and bpy.data.objects.get(name + "_source") is not None:
        return current
    path = os.path.join(ROOT, "padded-%s" % slug(name), "%s_padded.blend" % name)
    return path if os.path.exists(path) else ""


def append_object(blend, object_name):
    """The object, appended from `blend` - unless `blend` is the file already open, where it cannot be appended.

    THE PIPELINE LAUNCHES THIS WITH THE PADDED BLEND AS THE CURRENT FILE (`blender --background <padded> --python
    ...`), and `bpy.data.libraries.load` refuses a path that is the current file with "Cannot load from the current
    blend file". Reading the open datablocks is the same thing without the round trip; the cut is saved to `--out`,
    so the padded blend is never written.
    """
    current = bpy.data.filepath
    if current and os.path.normcase(os.path.abspath(current)) == os.path.normcase(os.path.abspath(blend)):
        return bpy.data.objects.get(object_name)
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


def sleeve_cap(patch, points):
    """True for EITHER end of a sleeve: the low/outboard cuff, or the high/inboard shoulder cap.

    `sleeve_inboard_cap` protects only the shoulder end, which leaves the cuff cut open - the version that made a
    sleeve look chopped. `--keep-sleeves` protects both, so the sleeve is handed to the fit exactly as authored.
    """
    xs = [point.x for point in points]
    zs = [point.z for point in points]
    if not xs or not zs:
        return False
    half = 0.5 * (max(xs) - min(xs))
    centre_x = 0.5 * (max(xs) + min(xs))
    height = max(zs) - min(zs)
    where = (patch["centre"].z - min(zs)) / max(height, 1e-9)
    outboard = abs(patch["centre"].x - centre_x) / max(half, 1e-9)
    if where <= SLEEVE_CAP_TOP:
        return outboard >= SLEEVE_CAP_OUTBOARD          # the cuff end
    return outboard <= SLEEVE_CAP_INBOARD               # the shoulder end


def sleeve_inboard_cap(patch, points):
    """True when this seal is a sleeve's SHOULDER end rather than its cuff.

    Read from the garment's own bounding box, because the cut runs on the padded blend where there is no body and no
    rig to ask. A sleeve's cuff is at the far end of the arm: low along the garment and far out in |x|. Its shoulder
    end is the opposite - high, and no further out than the shoulder itself. Measured values and the reason this
    guard exists at all are at `SLEEVE_CAP_TOP`.
    """
    xs = [point.x for point in points]
    zs = [point.z for point in points]
    if not xs or not zs:
        return False
    half = 0.5 * (max(xs) - min(xs))
    centre_x = 0.5 * (max(xs) + min(xs))
    height = max(zs) - min(zs)
    where = (patch["centre"].z - min(zs)) / max(height, 1e-9)
    outboard = abs(patch["centre"].x - centre_x) / max(half, 1e-9)
    return where >= SLEEVE_CAP_TOP and outboard <= SLEEVE_CAP_INBOARD


def decide_source(obj, keep_sleeve_caps=False, keep_sleeves=False):
    """Decision in authored-mesh space: seals, plus a MEASURED CIRCLE for each fill piece.

    A fill piece's selection is not a face set to project - it is a circle: the collar's radius, its centre, and a
    vertical axis. The faces are returned too, but only for reporting; the application uses the circle, because
    projecting a dozen dished faces onto a quad field lands them as several separate patches and the neck opens as
    a scatter of angular holes instead of one round one (measured: 13 source faces landed as 92 quads in four
    disconnected groups).
    """
    points = cut_report.world_points(obj)
    polys = cut_report.faces(obj)
    areas = [cut_report.polygon_area(points, face) for face in polys]
    surface = sum(areas)
    doomed = set()
    seals = 0
    profiles = []
    for patch in cut_report.find_closing_patches(points, polys):
        if patch["verdict"] != "cut" or patch["roundness"] < cut_report.CUT_MIN_ROUNDNESS:
            continue
        # KEEPING A SEAL KEEPS ITS RING TOO. The ring is what `snap_to_profiles` pulls a cut rim onto, so a kept
        # sleeve cap that stayed in `profiles` would still drag a cuff-shaped loop onto the shoulder.
        if keep_sleeves and sleeve_cap(patch, points):
            say("SEAL_KEEP %s faces=%d ring=%d centre=(%.3f, %.3f, %.3f) - a sleeve end, kept whole"
                % (patch["id"], patch["face_count"], len(patch["ring"]),
                   patch["centre"].x, patch["centre"].y, patch["centre"].z))
            continue
        if keep_sleeve_caps and sleeve_inboard_cap(patch, points):
            say("SEAL_KEEP %s faces=%d ring=%d centre=(%.3f, %.3f, %.3f) - a sleeve's shoulder end, not an opening"
                % (patch["id"], patch["face_count"], len(patch["ring"]),
                   patch["centre"].x, patch["centre"].y, patch["centre"].z))
            continue
        doomed.update(patch["faces"])
        seals += 1
        # EACH SEAL'S OWN RING IS THE OUTLINE ITS CUT SHOULD LEAVE. The arm ends are round; the hem is an oval
        # 0.44 x 0.32, and a circle there would cut a shape the garment does not have.
        profiles.append([points[index] for index in patch["ring"]])
    enclosed = cut_report.enclosed_faces(points, polys)
    fills, bores, ray_details = 0, [], []
    plug_faces = set()
    dish_faces = set()
    for component in cut_report.surface_components(polys):
        share = sum(1 for face in component if enclosed[face]) / float(len(component))
        if share < MIN_PIECE_ENCLOSED or sum(areas[f] for f in component) < MIN_PIECE_SHARE * surface:
            continue
        fills += 1
        if share >= cut_report.WHOLE_PIECE_ENCLOSED:
            # A PLUG IS REMOVED, NOT BORED. Boring from its nearest opening took the helmet's own neck with it,
            # because the loop nearest the plate is the neck rim and the cylinder was its radius. The plate is the
            # thing that should go, so its faces are projected like a seal's - and the two slots that appeared are
            # disconnected FRAGMENTS of that projection, pruned below rather than worked around.
            plug_faces.update(component)
            continue
        # A COLLAR PIECE IS REMOVED BY ITS CIRCLE, NOT BY A FACE SET. Doing both double-cuts: the circle lands as one
        # contiguous opening and the dozen projected faces land as extra patches round it, which is the scatter of
        # angular holes the first two attempts produced. So here the circle REPLACES the face selection.
        _bore, detail = cut_report.bore_faces(points, polys, component, enclosed, inset=FILL_INSET)
        if detail.get("radius"):
            if FILL_MODE == "axial":
                # THE COLLAR'S OWN DISH, BY ORIENTATION RATHER THAN BY RADIUS. The piece is collar + dish welded
                # together, so a cylinder can only trade one against the other. Its AXIAL faces are the dish and its
                # wall faces are the collar, so projecting the axial half removes the dish and leaves the collar by
                # construction. The projection scatters into disconnected patches - the reason the cylinder was
                # preferred - so it goes through the same fragment pruning a plug does.
                dish = [index for index in component
                        if abs(cut_report.face_normal(points, polys[index]).dot(detail["axis"]))
                        >= cut_report.AXIAL_FILL]
                dish_faces.update(dish)
                ray_details.append(detail)
                say("FILL_AXIAL dish=%d of %d written faces, radius would have been %.4f"
                    % (len(dish), len(component), detail["radius"]))
                continue
            bores.append(detail)
            continue
        chosen, _rule, _share = cut_report.fill_faces(points, polys, component, enclosed)
        doomed.update(chosen)
    return (points, polys, doomed, seals, fills, sum(areas[f] for f in doomed), bores, profiles,
            plug_faces, dish_faces, ray_details)


def rays_until_clear(obj, detail, passes=8, reach_share=0.80):
    """Delete what a ray cast actually hits, one layer at a time, until a column down the axis is empty.

    THE AXIAL SELECTION ON ITS OWN DOES NOT OPEN THE ARMOUR'S NECK. Measured: projecting the collar piece's 18 axial
    written faces removed 19 quads and left the neck sealed, 0 of 121 rays clear, because the passage is blocked by a
    SECOND layer that belongs to the main shell and is not part of the piece at all - no orientation selection made
    on one piece can reach it. Widening the selection to the retopo's own normals instead shreds the collar into 16
    openings.

    So the selection is replaced by a MEASUREMENT: cast rays down the neck, take the faces they hit, and delete only
    the ones that are inside the hole and look along it. Repeat until the rays pass. Each pass removes exactly what
    is in the way and nothing else, which is what makes it safe to repeat - and the loop stops on a property of the
    mesh instead of on a count.

    The column probed is 80% of the hole's radius, so the rim wall - which legitimately blocks a ray at the very
    edge - cannot hold the loop open forever.
    """
    axis, centre = detail["axis"], detail["centre"]
    radius = detail["radius"]
    start = centre + axis * (detail["high"] + 0.15)
    across = axis.cross(Vector((0.0, 0.0, 1.0)) if abs(axis.z) < 0.9 else Vector((1.0, 0.0, 0.0)))
    across.normalize()
    other = axis.cross(across)
    removed = 0
    for number in range(1, passes + 1):
        points = cut_report.world_points(obj)
        polys = cut_report.faces(obj)
        tree = BVHTree.FromPolygons(points, polys, all_triangles=False)
        blocked, probes = set(), 0
        for ring in range(5):
            reach = radius * reach_share * ring / 4.0
            count = max(1, 8 * ring)
            for k in range(count):
                angle = 2.0 * math.pi * k / count
                origin = start + across * (reach * math.cos(angle)) + other * (reach * math.sin(angle))
                location, _normal, index, _distance = tree.ray_cast(origin, -axis)
                probes += 1
                if location is not None:
                    blocked.add(index)
        if not blocked:
            say("RAYS_CLEAR pass=%d probes=%d removed_total=%d" % (number, probes, removed))
            return removed, number, True
        victims = []
        for index in blocked:
            centroid = cut_report.face_centroid(points, polys[index])
            offset = centroid - centre
            along = offset.dot(axis)
            if not (detail["low"] <= along <= detail["high"] + 0.15):
                continue
            if (offset - axis * along).length > radius:
                continue
            if abs(cut_report.face_normal(points, polys[index]).dot(axis)) < cut_report.AXIAL_FILL:
                continue
            victims.append(index)
        if not victims:
            # WHAT IS LEFT BLOCKING IT COUNTS. A wall at the hole's own radius is the collar and must stay; a wall
            # well inside it is the dish's slope and is the same thing the collar is made of, so no orientation can
            # separate them - which is the honest reason this loop cannot finish on the armour.
            reach, tilt = [], []
            for index in blocked:
                offset = cut_report.face_centroid(points, polys[index]) - centre
                along = offset.dot(axis)
                reach.append((offset - axis * along).length)
                tilt.append(abs(cut_report.face_normal(points, polys[index]).dot(axis)))
            say("RAYS_STUCK pass=%d blocked=%d none looks along the axis: r=%.4f..%.4f (hole %.4f), tilt=%.2f..%.2f"
                % (number, len(blocked), min(reach), max(reach), radius, min(tilt), max(tilt)))
            return removed, number, False
        gone = delete_faces(obj, victims)
        removed += gone
        say("RAYS_PASS pass=%d probes=%d blocked=%d removed=%d" % (number, probes, len(blocked), gone))
    return removed, passes, False


def in_bore(centroid, bores, normal=None):
    """Is this point inside any measured bore? The circle test, applied where the quads are.

    `normal` lets a face that LOOKS ALONG the bore reach above the cap. The cap exists to keep the collar's wall,
    which a raised cylinder would eat - but the top of the FILL is not that wall, and it is what re-seals the hole
    when the retopo's collar is a centimetre taller than the source's ring. Measured on the armour's 1500-quad
    retopo: four faces of the collar's back top sat at +0.041..+0.054 above the ring, inside the circle, facing up
    at |n_z| 0.76..0.82, against a cap of +0.030 - they survived, and the top view showed the neck plugged.
    """
    for detail in bores:
        axis, centre, radius = detail["axis"], detail["centre"], detail["radius"]
        offset = centroid - centre
        reach = offset.dot(axis)
        high = detail["high"]
        if normal is not None and reach > high:
            if abs(normal.dot(axis)) >= detail.get("axial_floor", 0.70):
                high = max(high, detail.get("high_layer", high))
        if reach < detail["low"] or reach > high:
            continue
        if (offset - axis * reach).length <= radius:
            return True
    return False


def nearest_on_ring(ring, point):
    """Closest point on an ordered 3D ring's polyline, and its distance."""
    best = (None, 1e9)
    for k in range(len(ring)):
        a = ring[k]
        ab = ring[(k + 1) % len(ring)] - a
        length = ab.length_squared
        t = 0.0 if length < 1e-12 else max(0.0, min(1.0, (point - a).dot(ab) / length))
        candidate = a + ab * t
        distance = (point - candidate).length
        if distance < best[1]:
            best = (candidate, distance)
    return best


def snap_to_profiles(obj, profiles, seam, tolerance=0.045):
    """Pull each cut rim onto the SEAL's OWN measured ring, so a cuff or a hem gets a smooth loop too.

    THE BORE SNAPS TO A CIRCLE BECAUSE A COLLAR IS ONE. The other cuts are seals: the two arm ends are round disks
    about 6 cm across, and the hem is an oval 0.44 x 0.32. Snapping all of them to a circle would bend the hem into
    a shape it does not have, so each is snapped to the ring it was measured from - the same operation with the
    outline supplied by the seal rather than by a radius.

    `tolerance` is generous on purpose: the retopo sits up to 1.8 cm off the authored surface, and a rim further
    than that from its own ring is a different loop and is left alone. On its own it was not enough - the hem's oval
    is 0.44 m across and reaches loops it does not own - so the seam test decides which loops are candidates and
    the tolerance only decides whether the snap is worth doing.
    """
    points = cut_report.world_points(obj)
    polys = cut_report.faces(obj)
    inverse = obj.matrix_world.inverted()
    loops = cut_report.ordered_loops(cut_report.boundary_edges(polys))
    moved = 0
    for profile in profiles:
        if len(profile) < 3:
            continue
        for number, loop in enumerate(loops):
            if not on_seam(loop, points, seam):
                continue
            distances = [nearest_on_ring(profile, points[index])[1] for index in loop]
            if (sum(distances) / len(distances)) > tolerance:
                say("SNAP_PROFILE_KEEP loop=%d verts=%d ON SEAM but mean_dist=%.4f > %.4f"
                    % (number, len(loop), sum(distances) / len(distances), tolerance))
                continue
            say("SNAP_PROFILE_MOVED loop=%d verts=%d profile=%d mean_dist=%.4f (max %.4f)"
                % (number, len(loop), len(profile), sum(distances) / len(distances), max(distances)))
            for index in loop:
                target, _distance = nearest_on_ring(profile, points[index])
                if target is None:
                    continue
                obj.data.vertices[index].co = inverse @ target
                moved += 1
    obj.data.update()
    return moved


def seam_vertices(points, polys, doomed):
    """World positions of the vertices the deletion leaves on its OWN new boundary.

    Until this existed, "which loop is the rim" was answered by radius and reach tolerances, and it was wrong: on
    the armour four loops matched the bore's window, and the worst was a 20-vertex shoulder loop at mean radius
    0.2251 that got pulled onto a 0.1032 m circle - a 12 cm drag on every vertex, which flattened the collar into a
    flap. The guard that should have rejected it was `radius * 2.2` = 0.2270, so it passed by 1.9 mm. A threshold
    cannot answer this question; the topology can.

    The rim of a deletion is the set of edges between a DELETED face and a KEPT one, and its endpoints are the
    vertices that carry the new loop. Positions, not indices, because `delete_faces` renumbers vertices.
    """
    doomed = set(doomed)
    sides = {}
    for index, face in enumerate(polys):
        killed = index in doomed
        for slot in range(len(face)):
            first, second = face[slot], face[(slot + 1) % len(face)]
            sides.setdefault((min(first, second), max(first, second)), []).append(killed)
    seam = set()
    for (first, second), used in sides.items():
        if len(used) == 1 and used[0]:
            seam.update((first, second))       # already an open edge: the cut merely joins it
        elif len(used) == 2 and used[0] != used[1]:
            seam.update((first, second))       # deleted next to kept: this edge becomes the rim
    return [points[index] for index in seam]


def on_seam(loop, points, seam, tolerance=0.004):
    """True when EVERY vertex of the loop sits on the cut's own seam. All-or-nothing on purpose: a loop that is half
    rim and half pre-existing opening would drag the pre-existing half when snapped."""
    if not seam:
        return False
    for index in loop:
        point = points[index]
        if min((point - other).length for other in seam) > tolerance:
            return False
    return True


def snap_bore_rim(obj, bores, seam):
    """Pull the rim a bore left behind onto the exact circle, so the opening is ROUND rather than stair-stepped.

    THIS IS THE "PERFECT EDGE LOOP" HALF. Deleting the quads inside the circle leaves a boundary that follows the
    quad grid - four strides across a 0.2 m hole, which reads as broken. The boundary is already a closed ring
    though, so moving its vertices onto `radius` about the axis makes it a real circle: same vertices, same
    topology, rim exactly where the measured collar says it is.

    WHOLE LOOPS ARE SNAPPED, NOT INDIVIDUAL VERTICES. Filtering vertex by vertex leaves the ones just outside the
    tolerance band untouched, and their neighbours on the circle make the ring wobble - measured roundness 0.886 on
    an 18-vertex rim, against 0.99 for the same vertices spaced irregularly but all ON the circle.

    WHICH LOOP IS THE RIM IS A TOPOLOGY QUESTION, NOT A DISTANCE ONE. It used to be answered by reach and radius
    tolerances and got the armour wrong: four loops matched, and the worst was a 20-vertex shoulder loop at mean
    radius 0.2251 dragged onto a 0.1032 m circle - a 12 cm pull on every vertex that flattened the collar into a
    flap. The radius guard was 0.2270, so it passed by 1.9 mm. Now only a loop whose vertices ALL lie on the cut's
    own seam is a candidate; the tolerances below survive as sanity checks, not as the decision.

    A boolean against a cylinder does this properly - it SPLITS quads on the circle - but the retopo is an open
    shell and Blender's exact solver answered a difference by removing 743 of 1016 faces. Written out rather than
    left as a mystery: that is why this is a snap.
    """
    points = cut_report.world_points(obj)
    polys = cut_report.faces(obj)
    inverse = obj.matrix_world.inverted()
    loops = cut_report.ordered_loops(cut_report.boundary_edges(polys))
    moved = 0
    for detail in bores:
        axis, centre, radius = detail["axis"], detail["centre"], detail["radius"]
        low, high = detail["low"], detail["high"]
        say("SNAP_BORE circle centre=(%+.4f,%+.4f,%+.4f) radius=%.4f reach=%.4f..%.4f loops_on_mesh=%d seam_verts=%d"
            % (centre.x, centre.y, centre.z, radius, low, high, len(loops), len(seam)))
        for number, loop in enumerate(loops):
            offsets = [points[index] - centre for index in loop]
            reach = [offset.dot(axis) for offset in offsets]
            flat = [(offset - axis * value).length for offset, value in zip(offsets, reach)]
            mean = sum(flat) / len(flat)
            if not on_seam(loop, points, seam):
                say("SNAP_BORE_KEEP loop=%d verts=%d mean_radius=%.4f - %s"
                    % (number, len(loop), mean,
                       "nothing was deleted beside it" if seam else "the cut left no seam"))
                continue
            # THE SEAM SAYS "THIS LOOP IS THE CUT'S"; THIS SAYS "AND IT IS THIS BORE'S RIM". Capping the bore's top
            # left a 10-vertex fragment on the seam whose mean radius was 0.0811 - it is genuinely new boundary, so
            # the seam test admits it, but it is not the circle, and snapping it pulled every one of its vertices
            # 2.2 cm outward and opened a pinhole (14 loops where 13 were expected). The guard is tight on purpose:
            # a quad grid cuts INSIDE the circle, so the real rim measures 0.95x the radius before snapping.
            if not (radius * 0.90 <= mean <= radius * 1.15):
                say("SNAP_BORE_KEEP loop=%d verts=%d ON SEAM but mean_radius=%.4f is outside %.4f..%.4f of the circle"
                    % (number, len(loop), mean, radius * 0.90, radius * 1.15))
                continue
            if not all(low - 0.05 <= value <= high + 0.05 for value in reach):
                say("SNAP_BORE_KEEP loop=%d verts=%d ON SEAM but reach=%.4f..%.4f is outside %.4f..%.4f"
                    % (number, len(loop), min(reach), max(reach), low - 0.05, high + 0.05))
                continue
            say("SNAP_BORE_MOVED loop=%d verts=%d mean_radius=%.4f (min %.4f max %.4f) reach=%.4f..%.4f -> %.4f"
                % (number, len(loop), mean, min(flat), max(flat), min(reach), max(reach), radius))
            for index, offset, value in zip(loop, offsets, reach):
                side = offset - axis * value
                if side.length < 1e-9:
                    continue
                obj.data.vertices[index].co = inverse @ (centre + axis * value + side.normalized() * radius)
                moved += 1
    obj.data.update()
    return moved


def cylinder_cutter(name, detail):
    """A closed cylinder matching a measured bore, built as a real object so a boolean can split against it.

    The cylinder is the cutter, so its wall is where the new rim lands. 64 segments on a 0.10 m radius is a rim
    within half a millimetre of round - far finer than the quads it is cutting.
    """
    radius, centre = detail["radius"], detail["centre"]
    low, high = detail["low"], detail["high"]
    segments = CYLINDER_SEGMENTS
    vertices, faces = [], []
    for level in (low, high):
        for k in range(segments):
            angle = 2.0 * math.pi * k / segments
            vertices.append((radius * math.cos(angle), radius * math.sin(angle), level))
    for k in range(segments):
        following = (k + 1) % segments
        faces.append((k, following, segments + following, segments + k))
    faces.append(tuple(range(segments - 1, -1, -1)))
    faces.append(tuple(range(segments, 2 * segments)))

    mesh = bpy.data.meshes.new(name + "_cutter")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    cutter = bpy.data.objects.new(name + "_cutter", mesh)
    bpy.context.scene.collection.objects.link(cutter)
    # The cylinder is modelled with +Z as its axis, so the object's rotation turns that onto the measured axis.
    cutter.rotation_euler = detail["axis"].to_track_quat("Z", "Y").to_euler()
    cutter.location = centre
    return cutter


def apply_boolean(obj, cutters):
    """Difference the cutters out of `obj` and keep the result, without ops (background-safe).

    `bpy.ops.object.modifier_apply` needs a full context that a `--background` run does not have; evaluating the
    depsgraph and taking the result mesh is the same answer with no operator.
    """
    added = []
    for cutter in cutters:
        modifier = obj.modifiers.new("bore_" + cutter.name, "BOOLEAN")
        modifier.operation = "DIFFERENCE"
        modifier.solver = "EXACT"
        modifier.object = cutter
        added.append(modifier)
    depsgraph = bpy.context.evaluated_depsgraph_get()
    evaluated = obj.evaluated_get(depsgraph)
    baked = bpy.data.meshes.new_from_object(evaluated)
    for modifier in added:
        obj.modifiers.remove(modifier)
    previous = obj.data
    obj.data = baked
    baked.name = obj.name + "_cut"
    if previous.users == 0:
        bpy.data.meshes.remove(previous)


def delete_faces(obj, doomed):
    if not doomed:
        return 0
    mesh = obj.data
    before = len(mesh.polygons)
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.faces.ensure_lookup_table()
    victims = [bm.faces[index] for index in sorted(doomed) if index < len(bm.faces)]
    bmesh.ops.delete(bm, geom=victims, context="FACES")
    bm.to_mesh(mesh)
    bm.free()
    mesh.update()
    return before - len(mesh.polygons)


argv = sys.argv
sep = argv.index("--") if "--" in argv else len(argv)
tail = argv[sep + 1:] if sep < len(argv) else []

items, out_blend, out_png = [], "", ""
views = "front,top,bottom"
keep_sleeve_caps = False
keep_sleeves = False

i = 0
while i < len(tail):
    key = tail[i]
    if key == "--items" and i + 1 < len(tail):
        items = [n.strip() for n in tail[i + 1].split(",") if n.strip()]
        i += 2
    elif key == "--out" and i + 1 < len(tail):
        out_blend = tail[i + 1]
        i += 2
    elif key == "--render" and i + 1 < len(tail):
        out_png = tail[i + 1]
        i += 2
    elif key == "--keep-sleeve-caps":
        keep_sleeve_caps = True
        i += 1
    elif key == "--keep-sleeves":
        keep_sleeves = True
        i += 1
    elif key == "--drop-invented":
        DROP_INVENTED = True
        i += 1
    elif key == "--keep-closed":
        KEEP_CLOSED = True
        i += 1
    elif key == "--view" and i + 1 < len(tail):
        views = tail[i + 1]
        i += 2
    elif key == "--fill" and i + 1 < len(tail):
        FILL_MODE = tail[i + 1].strip().lower()
        i += 2
    elif key == "--bore-inset" and i + 1 < len(tail):
        FILL_INSET = float(tail[i + 1])
        i += 2
    else:
        i += 1

say("=" * 104)
say("CUT TRANSFERRED  decision on the authored mesh, boundary on the retopo quad field")
say("=" * 104)

rows = []
for name in items:
    blend = padded_blend(name)
    if not blend:
        say("TRANSFER_SKIP %-13s no padded blend" % name)
        continue
    source = append_object(blend, name + "_source")
    retopo = append_object(blend, name)
    if source is None or retopo is None:
        say("TRANSFER_SKIP %-13s source=%s retopo=%s" % (name, bool(source), bool(retopo)))
        continue
    source.name = name + "_decision"
    retopo.name = name
    retopo.data.name = name + "_transferred"

    points, polys, doomed, seals, fills, removal, bores, profiles, plug_faces, dish_faces, ray_details = \
        decide_source(source, keep_sleeve_caps, keep_sleeves)
    if KEEP_CLOSED:
        say("KEEP_CLOSED %-13s decided %d seal(s) + %d fill(s) + %d bore(s) + %d plug/dish face(s) - none removed"
            % (name, seals, fills, len(bores), len(plug_faces | dish_faces)))
        doomed, seals, fills, removal, bores, profiles = set(), 0, 0, 0.0, [], []
        plug_faces, dish_faces, ray_details = set(), set(), []
    selection = plug_faces | dish_faces
    tree = BVHTree.FromPolygons(points, polys, all_triangles=False)

    # ---- THE CIRCLES ARE APPLIED AS A CIRCLE TEST PLUS A RIM SNAP.
    #
    # Deleting every quad whose centroid falls inside the circle is the obvious test and it produces a stair-step:
    # the rim follows the quad grid, four strides across, which reads as broken. The rim is then PULLED ONTO the
    # circle (`snap_bore_rim`), which is what makes it a real edge loop. Every face inside the cylinder goes, in
    # both layers, because the test is a volume and not an orientation.
    before = len(cut_report.faces(retopo))

    target_points = cut_report.world_points(retopo)
    target_polys = cut_report.faces(retopo)
    target_areas = [cut_report.polygon_area(target_points, face) for face in target_polys]
    target_enclosed = []
    chosen, distances, bored, plugged = [], [], 0, 0
    plug_choice = []
    far_limit = INVENTED_FAR_SHARE * max(max(p[k] for p in points) - min(p[k] for p in points) for k in range(3))
    far_mask = [False] * len(target_polys)
    for index, face in enumerate(target_polys):
        centroid = cut_report.face_centroid(target_points, face)
        location, _normal, hit, distance = tree.find_nearest(centroid)
        far_mask[index] = location is None or distance is None or distance > far_limit
        if bores and in_bore(centroid, bores, cut_report.face_normal(target_points, face)):
            chosen.append(index)
            bored += 1
            continue
        if location is None or distance is None or distance > MAX_PROJECTION:
            continue
        distances.append(distance)
        if selection and hit in selection:
            plug_choice.append(index)
        elif hit in doomed:
            chosen.append(index)

    # A PLUG'S REMOVAL IS PRUNED TO ITS PATCHES THAT MATTER. Projecting the helmet's plate onto the retopo picks up
    # a couple of small disconnected patches wherever the plate reaches past the mask, and each one is a stray slot
    # in the finished helmet. A plug is ONE piece, so anything under a fifth of the largest patch is projection
    # noise and is dropped. Seals are NOT pruned: two boots are two separate patches, and dropping the smaller
    # would delete one boot's opening.
    dropped = 0
    if plug_choice:
        mask = [False] * len(target_polys)
        for index in plug_choice:
            mask[index] = True
        groups = sorted(cut_report.connected_patches(target_polys, mask), key=len, reverse=True)
        keep = [group for group in groups if len(group) >= 0.2 * len(groups[0])]
        keep_ids = {index for group in keep for index in group}
        dropped = len(plug_choice) - len(keep_ids)
        chosen.extend(sorted(keep_ids))
        # `plugs` is what the GATE reads to allow a cut that opens nothing, so a dish must not be counted as one: a
        # dish is the inner half of a collar and it always leaves an opening. Kept separate for exactly that reason.
        plugged = len(keep_ids) if plug_faces else 0

    invented = [sorted(group) for group in cut_report.connected_patches(target_polys, far_mask)
                if len(group) >= INVENTED_MIN_FACES]
    invented_faces = sorted({index for group in invented for index in group} - set(chosen))
    say("INVENTED %-13s %d patch(es), %d face(s) more than %.4f from any authored face (largest %d) - %s"
        % (name, len(invented), len(invented_faces), far_limit, max((len(g) for g in invented), default=0),
           "REMOVED" if DROP_INVENTED and invented_faces else "reported only"))
    if DROP_INVENTED:
        chosen.extend(invented_faces)

    area = sum(target_areas[index] for index in chosen)
    openings_before = len(cut_report.ordered_loops(cut_report.boundary_edges(target_polys)))
    # THE SEAM IS COMPUTED FROM THE FACES ABOUT TO DIE, BEFORE THEY DIE. It is a set of POSITIONS because the
    # deletion renumbers vertices, and it is the only thing either snap is allowed to use to decide what a rim is.
    seam = seam_vertices(target_points, target_polys, chosen)
    sealed = delete_faces(retopo, chosen)
    # AXIAL MODE IS FINISHED BY RAYS, NOT BY THE SELECTION. The projected dish opens only the layer that belongs to
    # the piece; whatever else stands in the column is found by casting down it and removed face by face.
    rays_removed, rays_passes, rays_clear = 0, 0, True
    if FILL_MODE == "axial":
        for detail in ray_details:
            gone, used, clear = rays_until_clear(retopo, detail)
            rays_removed += gone
            rays_passes = max(rays_passes, used)
            rays_clear = rays_clear and clear
        say("RAYS_RESULT passes=%d removed=%d clear=%s" % (rays_passes, rays_removed, rays_clear))
    snapped = snap_bore_rim(retopo, bores, seam) if bores else 0
    snapped += snap_to_profiles(retopo, profiles, seam) if profiles else 0
    after_points = cut_report.world_points(retopo)
    after_polys = cut_report.faces(retopo)
    openings_after = len(cut_report.ordered_loops(cut_report.boundary_edges(after_polys)))
    worst = max(distances) if distances else 0.0

    say("")
    say("TRANSFER %-13s decision: %d seal(s) + %d fill(s) = %d of %d authored faces, %.4f m2"
        % (name, seals, fills, len(doomed), len(polys), removal))
    say("         retopo  : %d -> %d faces  (%d by %d bore(s), %d sealed)  rim snap moved %d vert(s)  "
        "openings %d -> %d  worst accepted projection %.4f m"
        % (before, len(after_polys), bored + plugged, len(bores), sealed, snapped, openings_before, openings_after, worst))
    # Slug-keyed and single-line, because the pipeline's gate has to match it and object names contain spaces.
    # `plugs` tells the gate that this cut hollowed a closed shell, which is the one case that leaves the opening
    # count unchanged - see `gates.gate_transfer`.
    say("CUT_INVENTED slug=%s faces=%d removed=%d" % (slug(name), len(invented_faces),
                                                      len(invented_faces) if DROP_INVENTED else 0))
    say("CUT_RESULT slug=%s seals=%d fills=%d plugs=%d quads=%d openings_before=%d openings_after=%d"
        % (slug(name), seals, fills, 1 if plugged else 0,
           before - len(after_polys), openings_before, openings_after))

    low = Vector((min(p.x for p in after_points), min(p.y for p in after_points),
                  min(p.z for p in after_points)))
    high = Vector((max(p.x for p in after_points), max(p.y for p in after_points),
                   max(p.z for p in after_points)))
    rows.append({"name": name, "object": retopo, "points": after_points, "polys": after_polys,
                 "low": low, "high": high, "removed": before - len(after_polys),
                 "seals": seals, "fills": fills, "bored": bored, "snapped": snapped})

if not rows:
    say("TRANSFER_FAIL nothing appended")
    raise SystemExit(1)

cursor = 0.0
widest = 0.0
for row in rows:
    width = max(row["high"].x - row["low"].x, 1e-3)
    widest = max(widest, width)
    shift = cursor - row["low"].x
    row["object"].location.x += shift
    row["shift"] = shift
    row["centre_x"] = cursor + width / 2.0
    cursor += width + width * GAP_FACTOR
say("layout : %d item(s), %.3f m across" % (len(rows), cursor))

marker = cut_report.marker_material(0)
for row in rows:
    for index, ring in enumerate(cut_report.ordered_loops(cut_report.boundary_edges(row["polys"])), start=1):
        if len(ring) < 3:
            continue
        curve = cut_report.marker_curve("MARKER_open_%s_%d" % (row["name"].replace(" ", ""), index),
                                        row["points"], ring, radius=0.0035)
        curve.location.x += row["shift"]
        curve.data.materials.append(marker)

FACING = {"top": "up", "bottom": "down", "front": "front", "three_quarter": "front", "side": "front",
          "back": "front"}
labels = {}
for row in rows:
    size = max(widest * LABEL_SCALE, 0.02)
    text = "%s - %d seal(s) + %d fill, %d quads" % (row["name"].replace("Swat ", ""), row["seals"],
                                                    row["fills"], row["removed"])
    labels[row["name"]] = {}
    for facing in ("up", "down", "front"):
        labels[row["name"]][facing] = cut_report.make_label(
            text, "LABEL_%s_%d" % (facing, rows.index(row)), row["centre_x"],
            row["low"].y - 0.02, row["high"].z + size * 3.0, size, facing=facing)

keep = {row["object"].name for row in rows}
for obj in bpy.data.objects:
    if obj.type in {"MESH", "ARMATURE"}:
        obj.hide_render = obj.name not in keep

shifted = [(p + Vector((row["shift"], 0.0, 0.0))) for row in rows for p in row["points"]]
low = Vector((min(p.x for p in shifted), min(p.y for p in shifted), min(p.z for p in shifted)))
high = Vector((max(p.x for p in shifted), max(p.y for p in shifted), max(p.z for p in shifted)))
centre = (low + high) / 2.0

camera, _centre, _size = cut_report.setup_render(shifted)
# THE ORTHO SCALE MUST COVER BOTH AXES. It used to be `max(width * 1.06, height * 1.9)`, which reads as a 2x margin
# and is not: ortho_scale sizes the LARGER image axis, so the vertical extent a 1800x620 panel can show is
# `ortho_scale / 2.9`. With five items the row was wide enough to hide that; with two the frame cut the top off the
# armour, which is exactly where the neck it was checked against sits.
camera.data.ortho_scale = max((high.x - low.x) * 1.06, (high.z - low.z) * PANEL_ASPECT * 1.06)
scene = bpy.context.scene
scene.render.resolution_x, scene.render.resolution_y = 1800, 620
scene.cycles.samples = 40
distance = camera.data.ortho_scale * 2.0 + 1.0


def render_panel(view_name, path):
    yaw, pitch = cut_report.VIEW_ANGLES.get(view_name, (0.0, 0.0))
    yaw_r, pitch_r = math.radians(yaw), math.radians(pitch)
    direction = Vector((math.sin(yaw_r) * math.cos(pitch_r),
                        -math.cos(yaw_r) * math.cos(pitch_r),
                        math.sin(pitch_r)))
    camera.location = centre + direction * distance
    camera.rotation_euler = (centre - camera.location).to_track_quat("-Z", "Y").to_euler()
    wanted = FACING.get(view_name, "front")
    for row in rows:
        for facing, label in labels[row["name"]].items():
            label.hide_render = facing != wanted
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    say("TRANSFER_PANEL %-7s %s" % (view_name, path))
    return path


def stack(panel_paths, out_path):
    import numpy

    images = [bpy.data.images.load(path) for path in panel_paths]
    width, height = images[0].size
    blocks = []
    for image in images:
        buffer = numpy.empty(len(image.pixels), dtype=numpy.float32)
        image.pixels.foreach_get(buffer)
        blocks.append(buffer.reshape(height, width, 4))
    combined = numpy.concatenate(list(reversed(blocks)), axis=0)
    sheet = bpy.data.images.new("cut_transferred_sheet", width=width, height=height * len(blocks), alpha=True)
    sheet.pixels.foreach_set(combined.ravel())
    sheet.filepath_raw = out_path
    sheet.file_format = "PNG"
    sheet.save()
    return out_path


if out_png:
    os.makedirs(os.path.dirname(os.path.abspath(out_png)) or ".", exist_ok=True)
    stem = os.path.abspath(out_png).rsplit(".", 1)[0]
    panels = [render_panel(view, "%s-%s.png" % (stem, view))
              for view in [v.strip() for v in views.split(",") if v.strip()]]
    say("TRANSFER_SHEET %s" % (stack(panels, os.path.abspath(out_png)) if len(panels) > 1 else panels[0]))

if out_blend:
    os.makedirs(os.path.dirname(os.path.abspath(out_blend)) or ".", exist_ok=True)
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(out_blend))
    say("TRANSFER_BLEND %s" % os.path.abspath(out_blend))

say("TRANSFER_DONE items=%d" % len(rows))
