"""Bind the authored object's packed maps to a delivered cell's material.

The delivered Police_Shirt / Police_Hat carry the AUTHORED UV set while their material points at a
retopo-bake atlas keyed to a different mesh. This script extracts the four packed maps that travel
with the authored object, writes them into the build's `textures/` folder, applies the normalpad 6.1
neutral fill outside `dilate(coverage, 16 px)`, and repoints that cell's material at the new images.

    blender -b <build>/steps/04-fit/fitted.blend --python bind_authored_atlas.py -- \
        --out <fitted.blend> --textures <fit>/textures --report <fit>/fit-detail-atlas.json \
        --cell "Police_Shirt_M|M|<authored.blend>|Police_Shirt" ...

Basecolor / roughness / metallic are written byte-for-byte. Only the normal map is re-encoded, and
only texels outside the delivered UV's coverage+16 px are touched. Geometry, UVs and weights are
never modified; the mesh SHA1 is asserted unchanged.
"""
import argparse
import hashlib
import json
import os
import struct
import sys
import zlib

import bpy
import numpy as np

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.join(REPO, "scripts", "complete-asset"))
import pipeline  # noqa: E402  (the pure neutral-fill helper lives with the stage that calls it)

RES = 2048
NEUTRAL = (128, 128, 255)
ROLES = ("basecolor", "normal", "roughness", "metallic")
COLORSPACE = {"basecolor": "sRGB", "normal": "Non-Color", "roughness": "Non-Color",
              "metallic": "Non-Color"}


def sha1(data):
    return hashlib.sha1(data).hexdigest()


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser(prog="bind_authored_atlas")
    ap.add_argument("--out", required=True)
    ap.add_argument("--textures", required=True)
    ap.add_argument("--report", required=True)
    ap.add_argument("--cell", action="append", default=[])
    opts = ap.parse_args(argv)
    opts.cells = []
    for text in opts.cell:
        parts = text.split("|")
        if len(parts) != 4:
            raise SystemExit("--cell must be object|tag|authored_blend|authored_object, got %r" % text)
        opts.cells.append({"object": parts[0], "tag": parts[1],
                           "source_blend": parts[2], "source_object": parts[3]})
    if not opts.cells:
        raise SystemExit("no --cell given")
    return opts


# --------------------------------------------------------------------------------------- PNG codec
def decode_png(path):
    with open(path, "rb") as fh:
        data = fh.read()
    if data[:8] != b"\x89PNG\r\n\x1a\n":
        raise ValueError("not a PNG: %s" % path)
    pos, idat, w, h, ctype = 8, [], None, None, None
    while pos < len(data):
        ln = struct.unpack(">I", data[pos:pos + 4])[0]
        typ = data[pos + 4:pos + 8]
        chunk = data[pos + 8:pos + 8 + ln]
        pos += 12 + ln
        if typ == b"IHDR":
            w, h, depth, ctype, comp, filt, inter = struct.unpack(">IIBBBBB", chunk)
            if depth != 8 or ctype not in (2, 6) or inter != 0:
                raise ValueError("unsupported PNG %s depth=%d ctype=%d inter=%d"
                                 % (path, depth, ctype, inter))
        elif typ == b"IDAT":
            idat.append(chunk)
        elif typ == b"IEND":
            break
    raw = zlib.decompress(b"".join(idat))
    ch = 3 if ctype == 2 else 4
    stride = w * ch
    out = np.empty((h, w, ch), dtype=np.uint8)
    prev = np.zeros(stride, dtype=np.int32)
    off = 0
    for y in range(h):
        f = raw[off]
        off += 1
        line = np.frombuffer(raw, dtype=np.uint8, count=stride, offset=off).astype(np.int32)
        off += stride
        if f == 0:
            cur = line
        elif f == 1:
            cur = line.copy()
            for x in range(ch, stride):
                cur[x] = (cur[x] + cur[x - ch]) & 0xFF
        elif f == 2:
            cur = (line + prev) & 0xFF
        elif f == 3:
            cur = line.copy()
            for x in range(stride):
                left = cur[x - ch] if x >= ch else 0
                cur[x] = (cur[x] + ((left + prev[x]) >> 1)) & 0xFF
        elif f == 4:
            cur = line.copy()
            for x in range(stride):
                a = cur[x - ch] if x >= ch else 0
                b = prev[x]
                c = prev[x - ch] if x >= ch else 0
                p = a + b - c
                pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
                pr = a if (pa <= pb and pa <= pc) else (b if pb <= pc else c)
                cur[x] = (cur[x] + pr) & 0xFF
        else:
            raise ValueError("bad PNG filter %d at row %d" % (f, y))
        out[y] = cur.astype(np.uint8).reshape(w, ch)
        prev = cur
    return out


def _chunk(typ, payload):
    return (struct.pack(">I", len(payload)) + typ + payload
            + struct.pack(">I", zlib.crc32(typ + payload) & 0xFFFFFFFF))


def write_png(path, arr):
    arr = np.ascontiguousarray(arr, dtype=np.uint8)
    h, w, ch = arr.shape
    raw = bytearray()
    for y in range(h):
        raw.append(0)
        raw += arr[y].tobytes()
    body = (b"\x89PNG\r\n\x1a\n"
            + _chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2 if ch == 3 else 6, 0, 0, 0))
            + _chunk(b"IDAT", zlib.compress(bytes(raw), 6))
            + _chunk(b"IEND", b""))
    with open(path, "wb") as fh:
        fh.write(body)


# ----------------------------------------------------------------------------------- UV coverage
def uv_triangles(obj, res=RES):
    me = obj.data
    layer = me.uv_layers.get("UVMap") or me.uv_layers.active
    if layer is None:
        raise SystemExit("%r has no UV layer" % obj.name)
    data = layer.data
    tris = []
    for poly in me.polygons:
        points = [(data[i].uv[0] * res, (1.0 - data[i].uv[1]) * res)
                  for i in poly.loop_indices]
        for i in range(1, len(points) - 1):
            tris.append((points[0], points[i], points[i + 1]))
    return np.asarray(tris, np.float64), layer.name


def raster(tris, res=RES):
    mask = np.zeros((res, res), dtype=bool)
    xs = np.arange(res, dtype=np.float64) + 0.5
    ys = np.arange(res, dtype=np.float64) + 0.5
    for tri in tris:
        ax, ay = tri[0]
        bx, by = tri[1]
        cx, cy = tri[2]
        tminx = max(0, int(np.floor(min(ax, bx, cx))))
        tmaxx = min(res - 1, int(np.ceil(max(ax, bx, cx))))
        tminy = max(0, int(np.floor(min(ay, by, cy))))
        tmaxy = min(res - 1, int(np.ceil(max(ay, by, cy))))
        if tmaxx < tminx or tmaxy < tminy:
            continue
        X = xs[tminx:tmaxx + 1][None, :]
        Y = ys[tminy:tmaxy + 1][:, None]
        den = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
        if abs(den) < 1e-12:
            continue
        wa = ((by - cy) * (X - cx) + (cx - bx) * (Y - cy)) / den
        wb = ((cy - ay) * (X - cx) + (ax - cx) * (Y - cy)) / den
        wc = 1.0 - wa - wb
        inside = (wa >= -1e-9) & (wb >= -1e-9) & (wc >= -1e-9)
        mask[tminy:tmaxy + 1, tminx:tmaxx + 1] |= inside
    return mask


def dilate(mask, radius):
    m = mask
    v = np.zeros_like(m)
    for d in range(-radius, radius + 1):
        if d < 0:
            v[:d] |= m[-d:]
        elif d > 0:
            v[d:] |= m[:-d]
        else:
            v |= m
    out = np.zeros_like(m)
    for d in range(-radius, radius + 1):
        if d < 0:
            out[:, :d] |= v[:, -d:]
        elif d > 0:
            out[:, d:] |= v[:, :-d]
        else:
            out |= v
    return out


# ------------------------------------------------------------------------------------- source maps
def read_bytes(im):
    if im.packed_file is not None:
        return bytes(im.packed_file.data)
    with open(bpy.path.abspath(im.filepath), "rb") as fh:
        return fh.read()


def role_of(text):
    low = (text or "").lower()
    for role in ROLES:
        if role in low:
            return role
    return ""


def collect_maps(blend, object_name):
    bpy.ops.wm.open_mainfile(filepath=blend, load_ui=False)
    obj = bpy.data.objects.get(object_name)
    if obj is None or obj.type != "MESH":
        raise SystemExit("authored blend %r has no mesh %r" % (blend, object_name))
    maps = {}
    for slot in obj.material_slots:
        mat = slot.material
        if mat is None or not mat.use_nodes:
            continue
        for node in mat.node_tree.nodes:
            if node.type != "TEX_IMAGE" or node.image is None:
                continue
            role = role_of(node.image.name + " " + node.name + " " + node.label)
            if role and role not in maps:
                data = read_bytes(node.image)
                maps[role] = {"bytes": data, "colorspace": node.image.colorspace_settings.name,
                              "name": node.image.name, "sha1": sha1(data)}
    missing = [role for role in ROLES if role not in maps]
    if missing:
        raise SystemExit("authored object %r has no packed map(s): %s"
                         % (object_name, ", ".join(missing)))
    return maps


# --------------------------------------------------------------------------------------- mesh SHA
def mesh_sha(obj):
    me = obj.data
    d = hashlib.sha1()
    for v in me.vertices:
        d.update(("%.9f %.9f %.9f\n" % tuple(v.co)).encode("ascii"))
    for p in me.polygons:
        d.update(("P %s\n" % " ".join(str(i) for i in p.vertices)).encode("ascii"))
    for lay in me.uv_layers:
        d.update(("UV %s\n" % lay.name).encode("ascii"))
        for x in lay.data:
            d.update(("%.9f %.9f\n" % tuple(x.uv)).encode("ascii"))
    for v in me.vertices:
        for g in v.groups:
            d.update(("W %d %s %.9f\n" % (v.index, obj.vertex_groups[g.group].name, g.weight))
                     .encode("ascii"))
    return d.hexdigest()


def load_image(path, name, colorspace):
    im = bpy.data.images.load(path, check_existing=False)
    im.name = name
    im.colorspace_settings.name = colorspace
    im.pack()
    return im


def bind_material(obj, images):
    if len(obj.material_slots) != 1:
        raise SystemExit("%r has %d material slots; this stage binds exactly one"
                         % (obj.name, len(obj.material_slots)))
    old = obj.material_slots[0].material
    if old is None or not old.use_nodes:
        raise SystemExit("%r has no node material to rebind" % obj.name)
    mat = old.copy()
    mat.name = "%s_authored_atlas" % obj.name
    obj.material_slots[0].material = mat
    bound = set()
    for node in mat.node_tree.nodes:
        if node.type != "TEX_IMAGE":
            continue
        role = role_of((node.image.name if node.image else "") + " " + node.name + " " + node.label)
        if role in images:
            node.image = images[role]
            bound.add(role)
    if bound != set(ROLES):
        raise SystemExit("%r material bound only %s" % (obj.name, sorted(bound)))
    return mat.name


def process_cell(cell, maps, opts):
    obj = bpy.data.objects.get(cell["object"])
    if obj is None or obj.type != "MESH":
        raise SystemExit("fitted blend has no mesh %r" % cell["object"])
    before = mesh_sha(obj)
    tris, uv_name = uv_triangles(obj)
    coverage = raster(tris)
    keep = dilate(coverage, 16)
    os.makedirs(opts.textures, exist_ok=True)
    written, images = {}, {}
    for role in ROLES:
        src = maps[role]
        dest = os.path.join(opts.textures, "%s_%s_2048.png" % (cell["object"], role))
        rec = {"source_name": src["name"], "source_sha1": src["sha1"],
               "source_bytes": len(src["bytes"]), "out": dest}
        if role == "normal":
            arr = decode_png_bytes(src["bytes"])
            if arr.shape[:2] != (RES, RES):
                raise SystemExit("normal map %r is %s, not 2048x2048" % (src["name"], arr.shape))
            before_arr = arr.copy()
            changed = pipeline.neutral_fill_normal(arr, keep)
            kept = int((arr[keep].astype(np.int16) - before_arr[keep].astype(np.int16)).any(1).sum())
            write_png(dest, arr)
            rec.update({"changed_px": changed, "kept_changed_px": kept,
                        "neutral_outside_keep": changed, "roundtrip": "filter0"})
        else:
            with open(dest, "wb") as fh:
                fh.write(src["bytes"])
            back = open(dest, "rb").read()
            rec.update({"changed_px": 0 if back == src["bytes"] else -1,
                        "bytes_identical": back == src["bytes"]})
        data = open(dest, "rb").read()
        rec.update({"size": [RES, RES], "out_sha1": sha1(data), "out_bytes": len(data)})
        if rec.get("changed_px", 0) < 0:
            raise SystemExit("%s %s was not written byte-identically" % (cell["object"], role))
        images[role] = load_image(dest, "%s_%s_2048" % (cell["object"], role),
                                  COLORSPACE[role])
        written[role] = rec
    material = bind_material(obj, images)
    after = mesh_sha(obj)
    if after != before:
        raise SystemExit("%r mesh SHA changed: %s -> %s" % (obj.name, before, after))
    for im in images.values():
        if list(im.size) != [RES, RES]:
            raise SystemExit("image %r is %s" % (im.name, list(im.size)))
    row = {"object": cell["object"], "tag": cell["tag"],
           "source_blend": cell["source_blend"], "source_object": cell["source_object"],
           "mesh_sha_before": before, "mesh_sha_after": after,
           "mesh_sha_unchanged": after == before,
           "material": material, "material_slots": len(obj.material_slots),
           "uv_layer": uv_name, "coverage_pct": round(100.0 * float(coverage.mean()), 4),
           "keep_pct": round(100.0 * float(keep.mean()), 4),
           "uv_on_padding_pct": 0.0, "maps": written, "images_2048": True}
    return row


def decode_png_bytes(data):
    import tempfile
    fd, path = tempfile.mkstemp(suffix=".png")
    try:
        with os.fdopen(fd, "wb") as fh:
            fh.write(data)
        return decode_png(path)
    finally:
        try:
            os.remove(path)
        except OSError:
            pass


def main():
    opts = parse_args()
    cache = {}
    for cell in opts.cells:
        key = (os.path.abspath(cell["source_blend"]), cell["source_object"])
        if key not in cache:
            cache[key] = collect_maps(cell["source_blend"], cell["source_object"])
    bpy.ops.wm.open_mainfile(filepath=opts.out, load_ui=False)
    rows = []
    for cell in opts.cells:
        key = (os.path.abspath(cell["source_blend"]), cell["source_object"])
        row = process_cell(cell, cache[key], opts)
        rows.append(row)
        print("ATLAS|%s|%s|coverage=%.4f|keep=%.4f|mesh=%s"
              % (row["object"], row["tag"], row["coverage_pct"], row["keep_pct"],
                 row["mesh_sha_after"]), flush=True)
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=opts.out)
    with open(opts.report, "w", encoding="utf-8") as fh:
        json.dump({"blend": opts.out, "textures": opts.textures, "cells": rows},
                  fh, indent=1, sort_keys=True)
    print("ATLAS_DONE", opts.report, len(rows), flush=True)


if __name__ == "__main__":
    main()
