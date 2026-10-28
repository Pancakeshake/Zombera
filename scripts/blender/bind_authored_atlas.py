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
import tempfile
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
    # OPT-IN, EXPLICIT MAP SET. A row with `atlas_source` names its own blend/object and one image
    # (plus optional channel) per role, so a generic FBX import such as Image_0/1/2 can be bound and
    # a packed glTF metallic-roughness map can be split G=roughness / B=metallic. The spec is a file
    # (not an inline JSON arg: PowerShell strips the quotes before a native exe sees them). Absent on
    # every other path, which therefore keeps the original `--cell` behaviour byte-for-byte.
    ap.add_argument("--cell-spec", default="")
    opts = ap.parse_args(argv)
    opts.cells = []
    for text in opts.cell:
        parts = text.split("|")
        if len(parts) != 4:
            raise SystemExit("--cell must be object|tag|authored_blend|authored_object, got %r" % text)
        opts.cells.append({"object": parts[0], "tag": parts[1],
                           "source_blend": parts[2], "source_object": parts[3]})
    if opts.cell_spec:
        with open(opts.cell_spec, encoding="utf-8-sig") as fh:
            data = json.load(fh)
        specs = data.get("cells") if isinstance(data, dict) else data
        for cell in specs or []:
            opts.cells.append(_validated_spec(cell, opts.cell_spec))
    if not opts.cells:
        raise SystemExit("no --cell given")
    return opts


def _validated_spec(cell, where):
    """One explicit map-set cell, refused here rather than halfway through a bake."""
    if not isinstance(cell, dict):
        raise SystemExit("%s: a cell spec must be an object, got %r" % (where, cell))
    missing = [k for k in ("object", "tag", "source_blend", "source_object", "maps")
               if not cell.get(k)]
    if missing:
        raise SystemExit("%s: cell spec missing %s" % (where, ", ".join(missing)))
    if set(cell["maps"]) != set(ROLES):
        raise SystemExit("%s: maps must be exactly %s, got %s"
                         % (where, ", ".join(ROLES), ", ".join(sorted(cell["maps"]))))
    for role, spec in cell["maps"].items():
        image, _, channel = str(spec).partition(":")
        if not image.strip() or (channel and channel.lower() not in "rgba"):
            raise SystemExit("%s: map %r is %r; must be Image or Image:r|g|b|a"
                             % (where, role, spec))
    return cell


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


def collect_named_maps(blend, object_name, spec):
    """Explicit map set: one named image (optionally one channel) per role, read from one blend.

    No role inference is used, so generic FBX names (Image_0/1/2) and a packed glTF
    metallic-roughness map are both expressible without guessing from the node graph.
    """
    bpy.ops.wm.open_mainfile(filepath=blend, load_ui=False)
    obj = bpy.data.objects.get(object_name)
    if obj is None or obj.type != "MESH":
        raise SystemExit("atlas-source blend %r has no mesh %r" % (blend, object_name))
    maps = {}
    for role in ROLES:
        image_name, _, channel = str(spec[role]).partition(":")
        image = bpy.data.images.get(image_name)
        if image is None:
            raise SystemExit("atlas-source object %r has no image %r for %s"
                             % (object_name, image_name, role))
        data = read_bytes(image)
        maps[role] = {"bytes": data, "colorspace": image.colorspace_settings.name,
                      "name": image.name, "sha1": sha1(data),
                      "channel": channel.lower()}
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


def _image_suffix(data):
    if data[:8] == b"\x89PNG\r\n\x1a\n":
        return ".png"
    if data[:2] == b"\xff\xd8":
        return ".jpg"
    return ".bin"


def load_u8_bytes(data, label):
    """Decode packed image bytes to a raw 8-bit HxWx4 array (no colour transform).

    Blender's own decoder is used so a JPEG source (the original FBX import) and a PNG source go
    through one path. `Non-Color` makes `pixels` the stored bytes, not a linearised value; the 1/255
    quantisation is the same one the policetex keyedness probe uses.
    """
    fd, path = tempfile.mkstemp(suffix=_image_suffix(data))
    try:
        with os.fdopen(fd, "wb") as fh:
            fh.write(data)
        image = bpy.data.images.load(path, check_existing=False)
        try:
            image.colorspace_settings.name = "Non-Color"
            w, h = image.size
            buf = np.empty(w * h * 4, dtype=np.float32)
            image.pixels.foreach_get(buf)
            arr = np.clip(np.rint(buf.reshape(h, w, 4) * 255.0), 0, 255).astype(np.uint8)
            # Blender's pixel buffer is bottom-up; every mask and PNG writer here is top-down.
            return arr[::-1]
        finally:
            bpy.data.images.remove(image)
    except Exception as exc:  # noqa: BLE001
        raise SystemExit("cannot decode source image %r: %s" % (label, exc))
    finally:
        try:
            os.remove(path)
        except OSError:
            pass


def write_explicit_maps(cell, maps, textures, keep):
    """Write the four roles from an explicit `atlas_source` map set and load them into the blend.

    Colour-channel roles are written exactly as decoded (RGB), channel roles are a replicated
    single channel, and only the normal is neutral-filled outside the delivered UV coverage+16 px.
    """
    written, images = {}, {}
    for role in ROLES:
        src = maps[role]
        arr4 = load_u8_bytes(src["bytes"], src["name"])
        if arr4.shape[:2] != (RES, RES):
            raise SystemExit("atlas-source %s image %r is %s, not 2048x2048"
                             % (role, src["name"], arr4.shape[:2]))
        channel = src.get("channel") or ""
        if channel:
            idx = "rgba".index(channel)
            arr = np.repeat(arr4[..., idx:idx + 1], 3, axis=2)
        else:
            arr = arr4[..., :3].copy()
        dest = os.path.join(textures, "%s_%s_2048.png" % (cell["object"], role))
        rec = {"source_name": src["name"], "source_sha1": src["sha1"],
               "source_bytes": len(src["bytes"]), "source_channel": channel or "rgb",
               "out": dest, "changed_px": 0}
        if role == "normal":
            before_arr = arr.copy()
            changed = pipeline.neutral_fill_normal(arr, keep)
            kept = int((arr[keep].astype(np.int16) - before_arr[keep].astype(np.int16)).any(1).sum())
            rec.update({"changed_px": changed, "kept_changed_px": kept,
                        "neutral_outside_keep": changed, "roundtrip": "filter0"})
        write_png(dest, arr)
        data = open(dest, "rb").read()
        rec.update({"size": [RES, RES], "out_sha1": sha1(data), "out_bytes": len(data)})
        images[role] = load_image(dest, "%s_%s_2048" % (cell["object"], role),
                                  COLORSPACE[role])
        written[role] = rec
    return written, images


def process_cell(cell, maps, opts):
    obj = bpy.data.objects.get(cell["object"])
    if obj is None or obj.type != "MESH":
        raise SystemExit("fitted blend has no mesh %r" % cell["object"])
    before = mesh_sha(obj)
    tris, uv_name = uv_triangles(obj)
    coverage = raster(tris)
    keep = dilate(coverage, 16)
    os.makedirs(opts.textures, exist_ok=True)
    if cell.get("maps"):
        written, images = write_explicit_maps(cell, maps, opts.textures, keep)
    else:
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
    if cell.get("maps"):
        row["atlas_source_maps"] = dict(cell["maps"])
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
        key = (os.path.abspath(cell["source_blend"]), cell["source_object"],
               bool(cell.get("maps")))
        if key not in cache:
            if cell.get("maps"):
                cache[key] = collect_named_maps(cell["source_blend"], cell["source_object"],
                                                cell["maps"])
            else:
                cache[key] = collect_maps(cell["source_blend"], cell["source_object"])
    bpy.ops.wm.open_mainfile(filepath=opts.out, load_ui=False)
    rows = []
    for cell in opts.cells:
        key = (os.path.abspath(cell["source_blend"]), cell["source_object"],
               bool(cell.get("maps")))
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
