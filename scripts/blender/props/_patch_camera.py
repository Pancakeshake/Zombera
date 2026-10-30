p = "pb_render.py"
s = open(p).read()
s = s.replace('''    ref = {}
    for name, (target, dist, yaw, pitch) in views.items():
        ref[name] = _shoot(scene, cam, name, target, dist, yaw, pitch, out_dir, "reference")

    _set_hidden(originals, True)
    _set_hidden(duplicates, True)
    _set_hidden([low, glass], False)
    baked = {}
    for name, (target, dist, yaw, pitch) in views.items():
        baked[name] = _shoot(scene, cam, name, target, dist, yaw, pitch, out_dir, "baked")
    return {"reference": ref, "baked": baked}''',
'''    ref = {}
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
    return {"reference": ref, "baked": baked, "camera_assert": cam_assert}''')
open(p, "w").write(s)
