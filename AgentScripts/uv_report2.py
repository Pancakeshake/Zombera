import bpy
for label, path in (
    ("RETOPO only   ", r"A:\Zombera\artifacts\pipeline\Nurse_1000.blend"),
    ("BAKED (uv fix)", r"A:\Zombera\artifacts\pipeline\Nurse_baked.blend"),
    ("RIGGED now    ", r"A:\Zombera\artifacts\pipeline\Zombie_rigged.blend"),
):
    bpy.ops.wm.open_mainfile(filepath=path)
    m = bpy.data.objects.get("Nurse")
    if m is None:
        print("%s : no 'Nurse' object" % label); continue
    uvs = [u.name for u in m.data.uv_layers]
    active = m.data.uv_layers.active
    polys = len(m.data.polygons)
    quads = sum(1 for p in m.data.polygons if len(p.vertices) == 4)
    line = "%s verts=%-5d polys=%-5d quads=%5.1f%%  uv_layers=%s" % (
        label, len(m.data.vertices), polys, 100.0*quads/max(1,polys), uvs)
    if active is not None and len(active.data):
        us = [l.uv[0] for l in active.data]; vs = [l.uv[1] for l in active.data]
        line += "  U %.3f..%.3f V %.3f..%.3f" % (min(us), max(us), min(vs), max(vs))
    print(line)
    print("               materials=%s images=%s armature_mod=%s" % (
        [x.name if x else None for x in m.data.materials],
        [i.name for i in bpy.data.images if i.users],
        [mo.object.name for mo in m.modifiers if mo.type=="ARMATURE"]))
