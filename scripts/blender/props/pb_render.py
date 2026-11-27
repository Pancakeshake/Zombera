"""Reference and baked EEVEE renders in the same Blender run."""
import math
import os
import time

import bmesh
import bpy
import numpy as np
from bpy_extras.object_utils import world_to_camera_view
from mathutils import Vector

from pb_common import log

RES_X, RES_Y = 900, 675
GAME_X, GAME_Y = 960, 540
GAME_LENS = 24.0
GAME_FRAC = 0.25


def _set_hidden(objs, hidden):
    for ob in objs:
        if ob is None:
            continue
        ob.hide_render = hidden
        ob.hide_set(hidden)
        ob.hide_viewport = hidden


def setup(scene):
    world = bpy.data.worlds.new("prop_world")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs[0].default_value = (0.55, 0.57, 0.6, 1)
    bg.inputs[1].default_value = 0.8
    sun_data = bpy.data.lights.new("prop_sun", 'SUN')
    sun_data.energy = 3.0
    sun = bpy.data.objects.new("prop_sun", sun_data)
    scene.collection.objects.link(sun)
    sun.rotation_euler = (math.radians(50), 0, math.radians(30))
    cam_data = bpy.data.cameras.new("prop_cam")
    cam_data.lens = 50
    cam = bpy.data.objects.new("prop_cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    scene.render.engine = 'BLENDER_EEVEE'
    scene.render.resolution_x = RES_X
    scene.render.resolution_y = RES_Y
    scene.render.resolution_percentage = 100
    scene.render.film_transparent = True
    scene.render.image_settings.color_mode = 'RGBA'
    scene.render.image_settings.file_format = 'PNG'
    scene.render.use_file_extension = True
    return cam


def _shoot(scene, cam, name, target, dist, yaw, pitch, out_dir, prefix):
    d = Vector((math.sin(math.radians(yaw)) * math.cos(math.radians(pitch)),
                -math.cos(math.radians(yaw)) * math.cos(math.radians(pitch)),
                math.sin(math.radians(pitch))))
    cam.location = target + d * dist
    cam.rotation_euler = (target - cam.location).to_track_quat('-Z', 'Y').to_euler()
    path = os.path.join(out_dir, "%s-%s.png" % (prefix, name))
    scene.render.filepath = path
    t0 = time.time()
    bpy.ops.render.render(write_still=True)
    log("RENDER %s %.1fs %s" % (prefix, time.time() - t0, os.path.basename(path)))
    return path


def _views(box):
    lo = Vector(box["min"])
    hi = Vector(box["max"])
    center = (lo + hi) / 2.0
    radius = (hi - lo).length / 2.0
    return {
        "whole": (center, radius * 2.6, 30, 18),
        "back": (center, radius * 2.6, 210, 18),
        "closeup": (center, radius * 1.1, 30, 35),
    }


def paired_luminance(ref_path, baked_path):
    """Median |dL*| between two same-camera renders (texture-retry trigger)."""
    try:
        ref = bpy.data.images.load(ref_path, check_existing=False)
        bak = bpy.data.images.load(baked_path, check_existing=False)
        w, h = ref.size
        ra = np.empty(w * h * 4, dtype=np.float32)
        ba = np.empty(w * h * 4, dtype=np.float32)
        ref.pixels.foreach_get(ra)
        bak.pixels.foreach_get(ba)
        ra = ra.reshape(h, w, 4)
        ba = ba.reshape(h, w, 4)
        m = (ra[:, :, 3] > 0.1) | (ba[:, :, 3] > 0.1)
        if not m.any():
            return None

        def lum(a):
            return 0.2126 * a[:, :, 0] + 0.7152 * a[:, :, 1] + 0.0722 * a[:, :, 2]

        def lstar(y):
            return np.where(y > 0.008856, 116.0 * np.cbrt(np.maximum(y, 0)) - 16.0,
                            903.3 * np.maximum(y, 0))

        d = np.abs(lstar(lum(ra)) - lstar(lum(ba)))[m]
        return float(np.median(d))
    except Exception as exc:
        log("LUMINANCE warning %s: %s" % (type(exc).__name__, exc))
        return None
    finally:
        for im in (locals().get("ref"), locals().get("bak")):
            if im is not None:
                bpy.data.images.remove(im)


def render_pair(scene, cam, originals, bake_sources, low, glass, box, out_dir):
    views = _views(box)
    originals = list(originals)
    duplicates = [ob for ob in bake_sources if ob not in originals]
    log("RENDERPAIR originals=%d duplicates=%d low=%s glass=%s" % (
        len(originals), len(duplicates),
        low.name if low is not None else None,
        glass.name if glass is not None else None))
    log("RENDERPAIR orig=%s" % [(ob.name, bool(ob.hide_render), bool(ob.hide_get()))
                                for ob in originals][:12])
    log("RENDERPAIR dup=%s" % [ob.name for ob in duplicates][:12])
    _set_hidden(originals, False)
    _set_hidden(duplicates, True)
    _set_hidden([low, glass], True)
    log("RENDERPAIR after-hide orig=%s low=%s" % (
        [(ob.name, bool(ob.hide_render)) for ob in originals][:12],
        [(ob.name, bool(ob.hide_render)) for ob in [low, glass] if ob is not None]))
    log("RENDERPAIR visible=%s" % [ob.name for ob in originals if not ob.visible_get()][:12])
    ref = {}
    ref_cam = {}
    for name, (target, dist, yaw, pitch) in views.items():
        ref[name] = _shoot(scene, cam, name, target, dist, yaw, pitch, out_dir, "reference")
        ref_cam[name] = [round(v, 6) for row in cam.matrix_world for v in row]

    _set_hidden(originals, True)
    _set_hidden(duplicates, True)
    _set_hidden([low, glass], False)
    baked = {}
    cam_assert = {}
    for name, (target, dist, yaw, pitch) in views.items():
        baked[name] = _shoot(scene, cam, name, target, dist, yaw, pitch, out_dir, "baked")
        now = [round(v, 6) for row in cam.matrix_world for v in row]
        cam_assert[name] = bool(now == ref_cam[name])
    log("CAMERA_ASSERT %s" % cam_assert)
    return {"reference": ref, "baked": baked, "camera_assert": cam_assert}


def _game_target_direction(box, yaw, pitch):
    lo = Vector(box["min"])
    hi = Vector(box["max"])
    target = (lo + hi) / 2.0
    direction = Vector((math.sin(math.radians(yaw)) * math.cos(math.radians(pitch)),
                        -math.cos(math.radians(yaw)) * math.cos(math.radians(pitch)),
                        math.sin(math.radians(pitch))))
    return target, direction


def _game_camera(scene, cam, box, yaw=30.0, pitch=50.0, frac=GAME_FRAC,
                 res=(GAME_X, GAME_Y), lens=GAME_LENS):
    """Place the camera so the bbox height fills `frac` of the frame."""
    lo = Vector(box["min"])
    hi = Vector(box["max"])
    target, direction = _game_target_direction(box, yaw, pitch)
    cam.data.lens = lens
    old_x, old_y = scene.render.resolution_x, scene.render.resolution_y
    scene.render.resolution_x, scene.render.resolution_y = res
    corners = [Vector((x, y, z)) for x in (lo.x, hi.x) for y in (lo.y, hi.y)
               for z in (lo.z, hi.z)]

    def fraction(dist):
        cam.location = target + direction * dist
        cam.rotation_euler = (target - cam.location).to_track_quat('-Z', 'Y').to_euler()
        bpy.context.view_layer.update()
        ys = [world_to_camera_view(scene, cam, c).y for c in corners]
        return max(ys) - min(ys)

    lo_d, hi_d = 0.5, 400.0
    for _ in range(32):
        mid = (lo_d + hi_d) * 0.5
        if fraction(mid) > frac:
            lo_d = mid
        else:
            hi_d = mid
    dist = (lo_d + hi_d) * 0.5
    frac_actual = fraction(dist)
    scene.render.resolution_x, scene.render.resolution_y = old_x, old_y
    log("GAME_CAM dist=%.3f m fill=%.4f yaw=%.0f pitch=%.0f lens=%.0fmm" % (
        dist, frac_actual, yaw, pitch, lens))
    return target, dist, yaw, pitch


def _shoot_game(scene, cam, target, dist, yaw, pitch, out_dir, prefix):
    direction = Vector((math.sin(math.radians(yaw)) * math.cos(math.radians(pitch)),
                        -math.cos(math.radians(yaw)) * math.cos(math.radians(pitch)),
                        math.sin(math.radians(pitch))))
    cam.location = target + direction * dist
    cam.rotation_euler = (target - cam.location).to_track_quat('-Z', 'Y').to_euler()
    scene.render.resolution_x, scene.render.resolution_y = GAME_X, GAME_Y
    path = os.path.join(out_dir, "%s-game.png" % prefix)
    scene.render.filepath = path
    t0 = time.time()
    bpy.ops.render.render(write_still=True)
    log("RENDER %s game %.1fs %s" % (prefix, time.time() - t0, os.path.basename(path)))
    return path


def _alpha_height(path):
    """Measured height of the rendered alpha silhouette, as a frame fraction."""
    img = bpy.data.images.load(path, check_existing=False)
    w, h = img.size
    pixels = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(pixels)
    alpha = pixels.reshape(-1, 4)[:, 3].reshape(h, w)
    rows = np.nonzero((alpha > 0.5).any(axis=1))[0]
    frac = (float(rows.max() - rows.min() + 1) / h) if len(rows) else 0.0
    bpy.data.images.remove(img)
    return frac


def solve_game_distance(scene, cam, box, out_dir, yaw=30.0, pitch=50.0):
    """Render + measure the reference alpha until it is 0.22-0.28 of the frame."""
    target, dist, yaw, pitch = _game_camera(scene, cam, box, yaw, pitch)
    path, frac = "", 0.0
    for attempt in range(4):
        path = _shoot_game(scene, cam, target, dist, yaw, pitch, out_dir, "reference")
        frac = _alpha_height(path)
        log("GAME_SOLVE attempt=%d dist=%.3f alpha_fill=%.4f" % (
            attempt + 1, dist, frac))
        if 0.22 <= frac <= 0.28:
            break
        dist *= max(0.2, frac / GAME_FRAC)
    return dist, frac, path


def render_game(scene, cam, box, out_dir, prefix, yaw=30.0, pitch=50.0,
                distance=None):
    if distance is None:
        target, dist, yaw, pitch = _game_camera(scene, cam, box, yaw, pitch)
    else:
        target, _direction = _game_target_direction(box, yaw, pitch)
        cam.data.lens = GAME_LENS
        dist = float(distance)
    return _shoot_game(scene, cam, target, dist, yaw, pitch, out_dir, prefix)


def _wire_copy(ob, thickness):
    dup = ob.copy()
    dup.data = ob.data.copy()
    dup.name = ob.name + "_wire"
    bpy.context.scene.collection.objects.link(dup)
    mat = bpy.data.materials.new(dup.name + "_mat")
    mat.use_nodes = True
    nt = mat.node_tree
    p = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    p.inputs["Base Color"].default_value = (0.02, 0.02, 0.025, 1.0)
    p.inputs["Roughness"].default_value = 1.0
    p.inputs["Metallic"].default_value = 0.0
    dup.data.materials.clear()
    dup.data.materials.append(mat)
    # Long straight "spikes" in the wire render are the WIREFRAME modifier's
    # even-offset division on zero-area/loose geometry (max_distance only
    # samples vertices, so it cannot see them).  Remove loose/degenerate
    # geometry and use the non-even offset.
    bm = bmesh.new()
    bm.from_mesh(dup.data)
    bm.verts.ensure_lookup_table()
    loose = [v for v in bm.verts if not v.link_faces]
    if loose:
        bmesh.ops.delete(bm, geom=loose, context='VERTS')
    tiny = [f for f in bm.faces if f.calc_area() < 1e-10]
    if tiny:
        bmesh.ops.delete(bm, geom=tiny, context='FACES')
    bm.to_mesh(dup.data)
    bm.free()
    log("WIRE clean loose=%d tiny=%d" % (len(loose), len(tiny)))
    m = dup.modifiers.new("wire", 'WIREFRAME')
    m.thickness = thickness
    m.use_replace = True
    m.use_even_offset = False
    return dup


def render_wire(scene, cam, low, glass, box, out_dir):
    """Whole/back wireframe of the proxy, large and dark on light grey."""
    wires = [_wire_copy(low, 0.0040)]
    if glass is not None:
        wires.append(_wire_copy(glass, 0.0018))
    world = scene.world
    bg = world.node_tree.nodes["Background"]
    old_bg = tuple(bg.inputs[0].default_value)
    old_strength = float(bg.inputs[1].default_value)
    old_film = bool(scene.render.film_transparent)
    old_x, old_y = scene.render.resolution_x, scene.render.resolution_y
    _set_hidden([low, glass], True)
    for ob in wires:
        ob.hide_render = False
        ob.hide_set(False)
        ob.hide_viewport = False
    bg.inputs[0].default_value = (0.86, 0.87, 0.89, 1.0)
    bg.inputs[1].default_value = 0.8
    scene.render.film_transparent = False
    scene.render.resolution_x, scene.render.resolution_y = 1600, 1200
    out = {}
    for name, yaw in (("whole", 30.0), ("back", 210.0)):
        target, dist, _yaw, pitch = _game_camera(
            scene, cam, box, yaw=yaw, pitch=18.0, frac=0.84,
            res=(1600, 1200), lens=50.0)
        scene.render.resolution_x, scene.render.resolution_y = 1600, 1200
        out[name] = _shoot(scene, cam, name, target, dist, yaw, pitch,
                           out_dir, "wire")
    for ob in wires:
        data = ob.data
        bpy.data.objects.remove(ob, do_unlink=True)
        bpy.data.meshes.remove(data)
    bg.inputs[0].default_value = old_bg
    bg.inputs[1].default_value = old_strength
    scene.render.film_transparent = old_film
    scene.render.resolution_x, scene.render.resolution_y = old_x, old_y
    _set_hidden([low, glass], False)
    return out


def render_detail(scene, cam, originals, bake_sources, low, glass, box,
                  out_dir, spec):
    """Bake's reference/baked at the gate's detail camera, before normals are
    unlinked.  The visible gate reuses these files (render_beauty=False)."""
    duplicates = [ob for ob in bake_sources if ob not in originals]
    _set_hidden(originals, False)
    _set_hidden(duplicates, True)
    _set_hidden([low, glass], True)
    ref = _shoot(scene, cam, "detail", spec[0], spec[1], spec[2], spec[3],
                 out_dir, "reference")
    _set_hidden(originals, True)
    _set_hidden([low, glass], False)
    baked = _shoot(scene, cam, "detail", spec[0], spec[1], spec[2], spec[3],
                   out_dir, "baked")
    return ref, baked


def render_nohit(scene, cam, low, glass, box, mask_path, out_dir, view="whole"):
    """Render the no-hit mask on the low poly (white = bake ray missed)."""
    img = bpy.data.images.load(mask_path, check_existing=False)
    img.colorspace_settings.name = 'Non-Color'
    mat = bpy.data.materials.new("nohit_view")
    mat.use_nodes = True
    nt = mat.node_tree
    for n in list(nt.nodes):
        if n.type != 'OUTPUT_MATERIAL':
            nt.nodes.remove(n)
    out = next(n for n in nt.nodes if n.type == 'OUTPUT_MATERIAL')
    tex = nt.nodes.new('ShaderNodeTexImage')
    tex.image = img
    uvn = nt.nodes.new('ShaderNodeUVMap')
    uvn.uv_map = "UVMap"
    em = nt.nodes.new('ShaderNodeEmission')
    em.inputs["Strength"].default_value = 2.0
    nt.links.new(uvn.outputs["UV"], tex.inputs["Vector"])
    nt.links.new(tex.outputs["Color"], em.inputs["Color"])
    nt.links.new(em.outputs["Emission"], out.inputs["Surface"])
    dup = low.copy()
    dup.data = low.data.copy()
    dup.name = "nohit_low"
    scene.collection.objects.link(dup)
    dup.data.materials.clear()
    dup.data.materials.append(mat)
    for p in dup.data.polygons:
        p.material_index = 0
    meshes = [o for o in bpy.data.objects if o.type == 'MESH']
    for ob in meshes:
        ob.hide_render = True
        ob.hide_set(True)
        ob.hide_viewport = True
    dup.hide_render = False
    dup.hide_set(False)
    dup.hide_viewport = False
    target, dist, yaw, pitch = _views(box)[view]
    path = _shoot(scene, cam, "model", target, dist, yaw, pitch, out_dir, "nohit")
    for ob in meshes:
        ob.hide_render = True
        ob.hide_set(True)
        ob.hide_viewport = True
    for ob in (low, glass):
        if ob is not None:
            ob.hide_render = False
            ob.hide_set(False)
            ob.hide_viewport = False
    data = dup.data
    bpy.data.objects.remove(dup, do_unlink=True)
    bpy.data.meshes.remove(data)
    bpy.data.materials.remove(mat)
    bpy.data.images.remove(img)
    bpy.context.view_layer.update()
    return path


def render_pair_proxy(scene, cam, originals, bake_sources, low, glass, box, out_dir,
                      game_box):
    """Whole/back/closeup plus the game camera, reference and baked, then wire."""
    renders = render_pair(scene, cam, originals, bake_sources, low, glass, box, out_dir)
    originals = list(originals)
    duplicates = [ob for ob in bake_sources if ob not in originals]
    _set_hidden(originals, False)
    _set_hidden(duplicates, True)
    _set_hidden([low, glass], True)
    dist, fill, path = solve_game_distance(scene, cam, game_box, out_dir)
    renders["reference"]["game"] = path
    renders["game_distance_m"] = round(dist, 4)
    renders["game_reference_fill"] = round(fill, 5)
    _set_hidden(originals, True)
    _set_hidden([low, glass], False)
    renders["baked"]["game"] = render_game(
        scene, cam, game_box, out_dir, "baked", distance=dist)
    renders["wire"] = render_wire(scene, cam, low, glass, game_box, out_dir)
    return renders
