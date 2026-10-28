"""Fingerprint fitted garment objects in a fitted.blend, for refit comparisons.

Read-only: opens the blend Blender was given and never saves it.

The SHA1 contract is the one earlier verification used
(`artifacts/long-female/sha_verts.py`), reused verbatim:

    sha1(for v in data.vertices: "%.9f %.9f %.9f\\n" % local co)

Usage:
    blender --background <fitted.blend> --python scripts/blender/fit_fingerprint.py -- \
        --item Brown_Leather_Gloves
    blender --background <fitted.blend> --python scripts/blender/fit_fingerprint.py -- \
        --objects "Swat Gloves_M,Swat Gloves_M" --suffixes M,F

Prints exactly ONE JSON line (other Blender noise may precede it):
    {"blend": "...", "objects": {"M": {"object": "...", "verts": 1021, ...}, ...}}

`--textures` is OPT-IN and adds `textures` + `texture_dir` to each object: the SHA1 of the image
bytes every material actually binds, keyed by the Principled BSDF role that image feeds. Without
the flag the output is byte-identical to the mesh-only contract above. See
`scripts/complete-asset/garment_record_textures.py` for the role rule and the compare.
"""
import argparse
import hashlib
import json
import os
import re
import sys

import bpy

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))),
                                "complete-asset"))
import garment_record_textures as texture_fp  # noqa: E402  (pure role rule, no bpy)

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="fit_fingerprint")
p.add_argument("--item", default="", help="resolve <item>_M / <item>_F by suffix")
p.add_argument("--objects", default="", help="explicit object names (comma separated)")
p.add_argument("--labels", default="", help="labels for --objects (default: object name)")
p.add_argument("--suffixes", default="M,F", help="labels for --item (default M,F)")
p.add_argument("--textures", action="store_true",
               help="also SHA1 the image bytes each material binds, by Principled role")
opts = p.parse_args(args)


def norm(name):
    return re.sub(r"[^a-z0-9]", "", name.lower())


def find_object(item, tag):
    want = norm(item) + tag.lower()
    exact = bpy.data.objects.get("%s_%s" % (item, tag))
    if exact is not None and exact.type == "MESH":
        return exact
    hits = [o for o in bpy.data.objects
            if o.type == "MESH" and norm(o.name) == want]
    if len(hits) > 1:
        # Prefer the fitted object over a same-named source object.
        hits.sort(key=lambda o: (o.name.endswith(tag), len(o.name)))
    return hits[0] if hits else None


def bounds(obj):
    co = [v.co for v in obj.data.vertices]
    if not co:
        return None
    return {
        "min": [round(min(v[i] for v in co), 6) for i in range(3)],
        "max": [round(max(v[i] for v in co), 6) for i in range(3)],
    }


def resolve_image(image):
    """The image's file on disk, resolved against the blend (Blender's own path rule)."""
    try:
        return bpy.path.abspath(image.filepath) if image.filepath else ""
    except (AttributeError, RuntimeError, TypeError):
        return image.filepath or ""


def textures_of(obj):
    """{role: sha1} the object's materials bind, plus the directory those bytes came from."""
    hashes, paths = {}, []
    for key, node in texture_fp.role_keys(texture_fp.object_roles(obj)):
        image = getattr(node, "image", None)
        if image is None:
            continue
        sha1, path = texture_fp.image_sha1(image, resolve_image)
        hashes[key] = sha1
        if path:
            paths.append(path)
    return {"textures": hashes,
            "texture_dir": texture_fp.texture_dir(paths, bpy.data.filepath)}


def fingerprint(obj, textures=False):
    h = hashlib.sha1()
    for v in obj.data.vertices:
        h.update(("%.9f %.9f %.9f\n" % (v.co.x, v.co.y, v.co.z)).encode("ascii"))
    result = {
        "object": obj.name,
        "verts": len(obj.data.vertices),
        "polys": len(obj.data.polygons),
        "sha1": h.hexdigest(),
        "bounds": bounds(obj),
    }
    if textures:
        result.update(textures_of(obj))
    return result


targets = []
if opts.item:
    for tag in [t.strip().upper() for t in opts.suffixes.split(",") if t.strip()]:
        obj = find_object(opts.item, tag)
        targets.append((tag, obj, "%s_%s" % (opts.item, tag)))
if opts.objects:
    names = [n.strip() for n in opts.objects.split(",") if n.strip()]
    labels = [n.strip() for n in opts.labels.split(",") if n.strip()]
    for i, name in enumerate(names):
        obj = bpy.data.objects.get(name)
        targets.append((labels[i] if i < len(labels) else name, obj, name))

out = {"blend": bpy.data.filepath, "objects": {}}
for label, obj, requested in targets:
    if obj is None:
        out["objects"][label] = {"object": None, "requested": requested,
                                 "error": "object not found in blend"}
        continue
    out["objects"][label] = fingerprint(obj, opts.textures)

print(json.dumps(out, sort_keys=True))
sys.stdout.flush()
