"""Dump an FBX's Model-node transforms and hierarchy, to find a rotation that flips the character.

WHY. `fbx-geometry-axis.py` shows Nurse_Retopo.fbx is self-consistent - Y-up declared, Y-up geometry, raw
Y range 0.000..1.700 with the head at +Y - so by the file's own convention Unity should read it upright.
Yet it renders upside down. That means the flip is not in the declared axis or in the vertex data, so the
remaining candidates are the NODE-level transforms:

  * a Model node (Armature / mesh) carrying an Lcl Rotation of 180 deg about X
  * a skin Deformer whose bind matrices invert the skeleton relative to the mesh
  * a GeometricRotation, which applies on top of Lcl Rotation

This prints every Model node's Lcl Translation / Lcl Rotation / GeometricRotation and its parents, so the
offending node is identified by name rather than inferred.

Usage: python fbx-node-transforms.py <file.fbx> [more.fbx ...]
"""
import os
import struct
import sys
import zlib


class Reader:
    def __init__(self, data):
        self.d = data

    def prop(self, pos):
        code = chr(self.d[pos])
        pos += 1
        if code == "Y":
            return struct.unpack_from("<h", self.d, pos)[0], pos + 2
        if code == "C":
            return self.d[pos], pos + 1
        if code == "I":
            return struct.unpack_from("<i", self.d, pos)[0], pos + 4
        if code == "F":
            return struct.unpack_from("<f", self.d, pos)[0], pos + 4
        if code == "D":
            return struct.unpack_from("<d", self.d, pos)[0], pos + 8
        if code == "L":
            return struct.unpack_from("<q", self.d, pos)[0], pos + 8
        if code in "fdlib":
            alen, enc, clen = struct.unpack_from("<III", self.d, pos)
            pos += 12
            payload = self.d[pos:pos + clen]
            pos += clen
            if enc == 1:
                try:
                    payload = zlib.decompress(payload)
                except Exception:  # noqa: BLE001
                    return None, pos
            fmt = {"f": "<%df", "d": "<%dd", "l": "<%dq", "i": "<%di", "b": "<%db"}[code]
            try:
                return struct.unpack_from(fmt % alen, payload, 0), pos
            except struct.error:
                return None, pos
        if code in "SR":
            slen = struct.unpack_from("<I", self.d, pos)[0]
            pos += 4
            raw = self.d[pos:pos + slen]
            pos += slen
            return (raw.decode("utf-8", "replace") if code == "S" else None), pos
        raise ValueError("bad code %r" % code)


def fmt_val(v):
    """A property can arrive as a scalar or a tuple; print either without crashing."""
    if isinstance(v, tuple):
        return "(%s)" % ", ".join("%.4f" % x for x in v)
    if isinstance(v, float):
        return "%.4f" % v
    return str(v)


def scan(path):
    with open(path, "rb") as fh:
        data = fh.read()
    if not data.startswith(b"Kaydara FBX Binary"):
        print("=== %s : not binary FBX" % os.path.basename(path))
        return
    r = Reader(data)
    models = []      # (uid, name, {prop: values})
    parents = {}     # child uid -> parent uid

    def walk(pos, end, depth=0, current_model=None):
        while pos < end:
            if pos + 13 > len(data):
                return end
            end_offset, num_props, _plen = struct.unpack_from("<III", data, pos)
            if end_offset == 0:
                return pos + 13
            name_len = data[pos + 12]
            node = data[pos + 13:pos + 13 + name_len].decode("utf-8", "replace")
            p = pos + 13 + name_len
            props = []
            for _ in range(num_props):
                try:
                    v, p = r.prop(p)
                except Exception:  # noqa: BLE001
                    break
                props.append(v)

            ctx = current_model
            if node == "Model":
                uid = props[0] if props else None
                nm = props[1] if len(props) > 1 else "?"
                mtype = props[2] if len(props) > 2 else "?"
                models.append([uid, nm, mtype, {}, None])
                ctx = len(models) - 1
            elif node == "P" and ctx is not None and len(props) >= 5:
                if props[0] in ("Lcl Translation", "Lcl Rotation", "Lcl Scaling",
                                "GeometricRotation", "GeometricTranslation", "RotationOrder"):
                    models[ctx][3][props[0]] = props[4]
            elif node == "C" and props and props[0] == "OO" and len(props) >= 3:
                parents[props[2]] = props[1]

            if end_offset > p:
                walk(p, end_offset, depth + 1, ctx)
            pos = end_offset
        return pos

    walk(27, len(data))

    print("=== %s" % os.path.basename(path))
    by_uid = {m[0]: m for m in models}
    for m in models:
        uid, nm, mtype, tf, _ = m
        par = parents.get(uid)
        par_name = by_uid[par][1] if par in by_uid else ("(root)" if par is None else str(par))
        print("    MODEL %-36s type=%-8s parent=%s" % (str(nm)[:36], mtype, par_name))
        for k in ("Lcl Translation", "Lcl Rotation", "Lcl Scaling",
                  "GeometricRotation", "GeometricTranslation"):
            if k in tf:
                print("        %-20s = %s" % (k, fmt_val(tf[k])))
        # A 180 about X, or a +/-90 about X, is what flips or lays a character down.
        rot = tf.get("Lcl Rotation")
        vals = rot if isinstance(rot, tuple) else (rot,)
        if rot is not None and max(abs(v) for v in vals) > 1.0:
            print("        ** NON-TRIVIAL ROTATION: %s" % (fmt_val(rot),))
    if not models:
        print("    no Model nodes found")


for a in sys.argv[1:]:
    if os.path.isfile(a):
        scan(a)
    else:
        print("MISSING %s" % a)
