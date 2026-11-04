"""Render artifacts\\shoefit\\<Item>.png: shipped vs new, M and F, five rows.

Rows: front / side / back / sole-up / cutaway through foot and shoe.
Columns: M shipped, M new, F shipped, F new.  600 px cells, textured, scorecard lighting.
The game-faithful rows hide the Feet slot for the cells whose new fit is HIDE-OK.

    blender -b artifacts\\shoefit\\score\\score.blend --python scripts\\blender\\render_shoe_sheets.py
Read-only.
"""
import os
import sys

import bpy
import bmesh
import numpy as np
from mathutils import Vector

ROOT = r"A:\Zombera"
OUT = os.path.join(ROOT, "artifacts", "shoefit")
TMP = os.path.join(OUT, "tiles")
sys.path.insert(0, os.path.join(ROOT, "scripts", "complete-asset"))
import scorecard_blender as SB  # noqa: E402

ITEMS = ["Red_Joggers", "Black_Canvas_Shoes", "Black_Dress_Shoes", "Camo_boots",
         "Swat Boots", "Brown_Cowboy_Boots", "Black_Thongs"]
HIDE_OK_NEW = {"Red_Joggers", "Black_Canvas_Shoes"}  # only the four cells that scored HIDE-OK
RES = 600
ROWS = ["front", "side", "back", "sole", "cut"]
COLS = [("M", "SHIP_%s_M", "M shipped"), ("M", "%s_M", "M new"),
        ("F", "SHIP_%s_F", "F shipped"), ("F", "%s_F", "F new")]


def hide_all(keep):
    for ob in bpy.data.objects:
        if ob.type == "MESH":
            ob.hide_render = ob.name not in keep
            try:
                ob.hide_viewport = False
            except Exception:
                pass


def mesh_object(name, verts, polys, color):
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(v) for v in verts], [], [tuple(p) for p in polys])
    me.update()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    me.materials.append(SB.emission_material(name + "_mat", color, 0.8))
    return ob


def cut_copy(ob, x, fill_color=None, keep_side=None):
    me = ob.data.copy()
    c = ob.copy()
    c.data = me
    bpy.context.scene.collection.objects.link(c)
    c.matrix_world = ob.matrix_world.copy()
    bm = bmesh.new()
    bm.from_mesh(me)
    inv = c.matrix_world.inverted()
    p0 = inv @ Vector((x, 0, 0))
    p1 = inv @ Vector((x + 1.0, 0, 0))
    bmesh.ops.bisect_plane(bm, geom=list(bm.verts) + list(bm.edges) + list(bm.faces),
                           plane_co=p0, plane_no=(p1 - p0).normalized(),
                           clear_outer=True, clear_inner=False)
    mw = c.matrix_world
    if keep_side is not None:
        cx, sgn = keep_side
        kill = [vv for vv in bm.verts if (mw @ vv.co).x * sgn < cx * sgn]
        if kill:
            bmesh.ops.delete(bm, geom=kill, context="VERTS")
    new_faces = []
    if fill_color is not None:
        cut_edges = []
        for e in bm.edges:
            if not e.is_boundary:
                continue
            mid = mw @ ((e.verts[0].co + e.verts[1].co) * 0.5)
            if abs(mid.x - x) < 0.0015:
                cut_edges.append(e)
        if cut_edges:
            try:
                new_faces = bmesh.ops.holes_fill(bm, edges=cut_edges, sides=0)["faces"]
            except Exception:
                new_faces = []
        if new_faces:
            me.materials.append(SB.emission_material(ob.name + "_cut", fill_color, 0.8))
            for f in new_faces:
                f.material_index = len(me.materials) - 1
    bm.to_mesh(me)
    bm.free()
    me.update()
    return c


def main():
    SB.rest_pose()
    SB.force_visible()
    allv = {t: SB.evaluated_mesh(bpy.data.objects["UMA_Human_Male" if t == "M"
                                                    else "UMA_Human_Female"])[0] for t in "MF"}
    frames = SB.build_slot_frames(allv)
    bodies = {t: bpy.data.objects["UMA_Human_Male" if t == "M" else "UMA_Human_Female"]
              for t in "MF"}
    os.makedirs(TMP, exist_ok=True)
    SB.ensure_lighting()
    SB.textured_setup()
    cam = SB.make_camera()
    scene = bpy.context.scene
    scene.render.resolution_x = scene.render.resolution_y = RES
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    facing = -1.0  # blend body toes -Y
    made = []
    for item in ITEMS:
        tiles = {}
        for tag, pattern, label in COLS:
            name = pattern % item
            ob = bpy.data.objects.get(name)
            if ob is None:
                continue
            is_new = not name.startswith("SHIP_")
            hide_foot = is_new and item in HIDE_OK_NEW
            body = bodies[tag]
            slot = frames[tag]["Feet"]
            body_use = body
            body_copy = None
            if hide_foot:
                body_copy = SB.body_with_slot_removed(body, slot, radius=0.012)
                body_copy.name = "SHEET_body_%s_%s" % (item, tag)
                body.hide_render = True
                body_use = body_copy
            else:
                body.hide_render = False
            hide_all({name, body_use.name})
            # framing box: shoe + body
            v, _p, _e = SB.evaluated_mesh(ob)
            lo, hi = v.min(0), v.max(0)
            bv = SB.evaluated_mesh(body_use)[0]
            lo = np.minimum(lo, bv.min(0))
            hi = np.maximum(hi, bv.max(0))
            # for the non-cutaway views restrict to the lower legs to keep 600 px useful
            c = (lo + hi) / 2.0
            ext = hi - lo
            # frame on the shoe only for a tight, comparable image
            slo, shi = v.min(0), v.max(0)
            centre = Vector(((slo + shi) / 2.0).tolist())
            for row in ROWS:
                path = os.path.join(TMP, "%s_%s_%s_%s.png" % (
                    item, tag, "ship" if name.startswith("SHIP_") else "new", row))
                if row == "cut":
                    if body_copy is not None:
                        bpy.data.objects.remove(body_copy, do_unlink=True)
                        body_copy = None
                    body.hide_render = True
                    sv = np.asarray(slot["verts"])
                    fp = [tuple(int(i) for i in p) for p in slot["polys"]]
                    foot_ob = mesh_object("SHEET_foot_%s_%s" % (item, tag), sv, fp,
                                          (0.88, 0.52, 0.50, 1.0))
                    made.append(foot_ob)
                    foot_side = sv[np.sign(sv[:, 0] - 0.5 * (allv[tag][:, 0].min()
                                                             + allv[tag][:, 0].max())) == 1.0]
                    x = float(foot_side[:, 0].mean())
                    bcx = 0.5 * (allv[tag][:, 0].min() + allv[tag][:, 0].max())
                    sc = cut_copy(ob, x, None, (bcx, 1.0))
                    fc = cut_copy(foot_ob, x + 0.0015, (0.88, 0.52, 0.50, 1.0), (bcx, 1.0))
                    made += [sc, fc]
                    hide_all({sc.name, fc.name})
                    vv = SB.evaluated_mesh(sc)[0]
                    fv = SB.evaluated_mesh(fc)[0]
                    clo = np.minimum(vv.min(0), fv.min(0))
                    chi = np.maximum(vv.max(0), fv.max(0))
                    cc = SB.frame_box(cam, clo, chi, "side", margin=1.15)
                    SB.aim(cam, cc, (1.0, 0.0, 0.0), 4.0)
                else:
                    view = {"front": "front", "back": "back", "side": "side",
                            "sole": "bottom"}[row]
                    cc = SB.frame_box(cam, slo, shi, "side" if row == "side" else
                                      ("front" if row in ("front", "back") else "bottom"),
                                      margin=1.35)
                    if row == "front":
                        SB.aim(cam, cc, (0.0, facing, 0.0), 4.0)
                    elif row == "back":
                        SB.aim(cam, cc, (0.0, -facing, 0.0), 4.0)
                    elif row == "side":
                        SB.aim(cam, cc, (1.0, 0.0, 0.0), 4.0)
                    else:
                        SB.aim(cam, cc, (0.0, -0.001, -1.0), 4.0)
                    hide_all({name, body_use.name})
                scene.render.filepath = path
                bpy.ops.render.render(write_still=True)
                tiles[(label, row)] = path
            if body_copy is not None:
                bpy.data.objects.remove(body_copy, do_unlink=True)
            body.hide_render = False
        # compose
        try:
            from PIL import Image, ImageDraw, ImageFont
        except Exception:
            print("TILES_ONLY", item, flush=True)
            continue
        try:
            font = ImageFont.truetype(r"C:\Windows\Fonts\arial.ttf", 22)
            small = ImageFont.truetype(r"C:\Windows\Fonts\arial.ttf", 16)
        except Exception:
            font = small = ImageFont.load_default()
        cols = [c[2] for c in COLS if (c[2], "front") in tiles]
        lw, head = 110, 38
        sheet = Image.new("RGB", (lw + RES * len(cols), head + RES * len(ROWS)),
                          (18, 18, 22))
        d = ImageDraw.Draw(sheet)
        for ci, label in enumerate(cols):
            d.text((lw + ci * RES + 10, 10), label, fill=(225, 225, 230), font=font)
        for ri, row in enumerate(ROWS):
            y = head + ri * RES
            d.text((8, y + 10), row, fill=(225, 225, 230), font=small)
            for ci, label in enumerate(cols):
                p = tiles.get((label, row))
                if p and os.path.exists(p):
                    sheet.paste(Image.open(p).convert("RGB"), (lw + ci * RES, y))
        path = os.path.join(OUT, "%s.png" % item)
        sheet.save(path)
        print("SHEET", path, sheet.size, flush=True)
    print("DONE")


main()

