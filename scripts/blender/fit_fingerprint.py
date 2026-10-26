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
"""
import argparse
import hashlib
import json
import os
import re
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="fit_fingerprint")
p.add_argument("--item", default="", help="resolve <item>_M / <item>_F by suffix")
p.add_argument("--objects", default="", help="explicit object names (comma separated)")
p.add_argument("--labels", default="", help="labels for --objects (default: object name)")
p.add_argument("--suffixes", default="M,F", help="labels for --item (default M,F)")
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


def fingerprint(obj):
    h = hashlib.sha1()
    for v in obj.data.vertices:
        h.update(("%.9f %.9f %.9f\n" % (v.co.x, v.co.y, v.co.z)).encode("ascii"))
    return {
        "object": obj.name,
        "verts": len(obj.data.vertices),
        "polys": len(obj.data.polygons),
        "sha1": h.hexdigest(),
        "bounds": bounds(obj),
    }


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
    out["objects"][label] = fingerprint(obj)

print(json.dumps(out, sort_keys=True))
sys.stdout.flush()
