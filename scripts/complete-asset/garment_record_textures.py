"""Texture fingerprints for garment records: role resolution, hashing and record comparison.

Pure Python: `bpy` is never imported here, so `pipeline.py --check` and `selfcheck.py` can use
the role rule and the record compare without a Blender. `scripts/blender/fit_fingerprint.py`
imports this module inside Blender for the node-graph walk; `garment_record.py` and
`pipeline.py` import it for the records field and its `--verify` / `--verify-records` checks.

THE ROLE RULE. For one object, every material slot's node tree is walked from its
`OUTPUT_MATERIAL` node upstream to every Principled BSDF that reaches it. For each Principled
input socket, every Image Texture node upstream of that socket - through Normal Map, Separate
Color, Mix and any other pass-through node - is an image bound to that socket's ROLE:

    Base Color -> base_color      Normal    -> normal      Roughness -> roughness
    Metallic   -> metallic        Alpha     -> alpha       Emission (Color) -> emission
    any other Principled socket -> other:<socket>

A role with one image is keyed `role`; a role with several is keyed `role#1`, `role#2`, ... in
node-name order, so the keys are deterministic. The value is the SHA1 of the image BYTES: the
packed file data when the image is packed, else the file on disk resolved against the blend.
A broken path is recorded as the literal string `missing`.

`texture_dir` records where those bytes came from: the shared directory of the bound images'
`filepath`, made relative to the blend when it lives under it, so the same record describes the
same build on another checkout. It is "" when no image declares a path.

THE RECORD COMPARE is a sorted role-by-role dict compare. It names the item, body tag and role
on every mismatch (`TEXTURE_DIFF <item> <tag> <role> record=<...> local=<...>`), so a texture
change can never hide behind an unchanged mesh SHA1.
"""
import hashlib
import json
import os
import re
import subprocess

# The Principled BSDF socket -> record role. Additions stay lowercase; the key is the record.
ROLE_SOCKETS = {
    "base color": "base_color",
    "normal": "normal",
    "roughness": "roughness",
    "metallic": "metallic",
    "alpha": "alpha",
    "emission": "emission",
    "emission color": "emission",
    "emission strength": "other:emission_strength",
}

# The cache partition. Old mesh-only entries live under the plain path; texture entries live
# under this prefix, so a re-run can never reuse a mesh-only entry as if it had textures.
CACHE_PREFIX = "textures_v1:"

MISSING = "missing"


def role_name(socket_name):
    """The record role of a Principled BSDF socket name."""
    key = (socket_name or "").strip().lower()
    if key in ROLE_SOCKETS:
        return ROLE_SOCKETS[key]
    slug = re.sub(r"[^a-z0-9]+", "_", key).strip("_")
    return "other:" + (slug or "socket")


def _sockets(node, which):
    return list(getattr(node, which, []) or [])


def _linked_nodes(socket):
    for link in list(getattr(socket, "links", []) or []):
        node = getattr(link, "from_node", None)
        if node is not None:
            yield node


def _upstream_nodes(start_sockets):
    """Every node reachable upstream of these sockets, once (cycle-safe)."""
    seen = set()
    stack = list(start_sockets)
    while stack:
        socket = stack.pop()
        for node in _linked_nodes(socket):
            key = id(node)
            if key in seen:
                continue
            seen.add(key)
            yield node
            for sub in _sockets(node, "inputs"):
                stack.append(sub)


def _images_upstream(socket, seen):
    """Image Texture nodes feeding `socket`, through any pass-through nodes."""
    for node in _linked_nodes(socket):
        key = id(node)
        if key in seen:
            continue
        seen.add(key)
        if getattr(node, "type", "") == "TEX_IMAGE":
            if getattr(node, "image", None) is not None:
                yield node
            continue
        for sub in _sockets(node, "inputs"):
            for image in _images_upstream(sub, seen):
                yield image


def tree_roles(tree):
    """[(role, image_node)] for one node tree, via every Principled that reaches its output."""
    outputs = [node for node in list(getattr(tree, "nodes", []) or [])
               if getattr(node, "type", "") == "OUTPUT_MATERIAL"]
    roots = []
    for output in outputs:
        roots.extend(_sockets(output, "inputs"))
    rows = []
    for bsdf in _upstream_nodes(roots):
        if getattr(bsdf, "type", "") != "BSDF_PRINCIPLED":
            continue
        for socket in _sockets(bsdf, "inputs"):
            role = role_name(getattr(socket, "name", ""))
            for image in _images_upstream(socket, set()):
                rows.append((role, image))
    return rows


def object_roles(obj):
    """[(role, image_node, material_name)] across every material slot of `obj`."""
    rows = []
    for slot in list(getattr(obj, "material_slots", []) or []):
        material = getattr(slot, "material", None)
        tree = getattr(material, "node_tree", None) if material is not None else None
        if tree is None:
            continue
        material_name = getattr(material, "name", "")
        for role, node in tree_roles(tree):
            rows.append((role, node, material_name))
    return rows


def role_keys(rows):
    """[(key, image_node)] sorted by role, with `role#n` in node-name order when a role repeats.

    `rows` is `object_roles()` output. A node reached twice for the same role (two sockets that
    map to the same role, e.g. emission) is counted once.
    """
    by_role = {}
    for role, node, material in rows:
        key = (getattr(node, "name", ""), material)
        bucket = by_role.setdefault(role, {})
        bucket.setdefault(key, node)
    out = []
    for role in sorted(by_role):
        nodes = [by_role[role][key] for key in sorted(by_role[role])]
        if len(nodes) == 1:
            out.append((role, nodes[0]))
            continue
        for index, node in enumerate(nodes, 1):
            out.append(("%s#%d" % (role, index), node))
    return out


def image_sha1(image, resolve):
    """(sha1-or-'missing', resolved path or '') for one Image Texture image.

    `resolve(image)` is supplied by the caller (Blender's `bpy.path.abspath`); this module cannot
    import bpy. Packed bytes win over the file, because that is what the material actually binds.
    """
    packed = getattr(image, "packed_file", None)
    if packed is not None and getattr(packed, "size", 0):
        return hashlib.sha1(bytes(packed.data)).hexdigest(), ""
    filepath = getattr(image, "filepath", "") or ""
    path = resolve(image) if filepath else ""
    if not path or not os.path.isfile(path):
        return MISSING, path
    try:
        with open(path, "rb") as handle:
            return hashlib.sha1(handle.read()).hexdigest(), path
    except OSError:
        return MISSING, path


def texture_dir(paths, blend_path):
    """The shared directory the bound image files live in, blend-relative where possible."""
    dirs = sorted({os.path.dirname(path) for path in paths if path})
    if not dirs:
        return ""
    if len(dirs) > 1:
        return ";".join(dir.replace("\\", "/") for dir in dirs)
    directory = dirs[0]
    try:
        relative = os.path.relpath(directory, os.path.dirname(os.path.abspath(blend_path)))
    except ValueError:
        return directory.replace("\\", "/")
    if relative.startswith(".."):
        return directory.replace("\\", "/")
    return relative.replace("\\", "/") or "."


def cache_key(blend):
    return CACHE_PREFIX + os.path.abspath(blend)


def file_signature(path):
    stat = os.stat(path)
    return {"size": stat.st_size, "mtime_ns": stat.st_mtime_ns}


def _last_json(text):
    for line in reversed((text or "").splitlines()):
        line = line.strip()
        if line.startswith("{") and '"objects"' in line:
            try:
                return json.loads(line)
            except ValueError:
                continue
    return None


def fingerprint(blend, objects, cache, blender, script, timeout=900):
    """`{label: {object, verts, ..., textures, texture_dir}}` for `objects`, cached separately.

    Mesh-only entries live under the plain blend path; this partition never reuses them. The
    Blender run is the ordinary `fit_fingerprint.py` with `--textures` added, so both the mesh
    and texture answers come from one open of the same file.
    """
    objects = [name for name in objects if name]
    key = cache_key(blend)
    signature = file_signature(blend)
    entry = (cache.get("files") or {}).get(key) or {}
    if entry.get("signature") == signature and all(
            name in (entry.get("objects") or {}) for name in objects):
        return entry["objects"]

    cmd = [blender, "--background", blend, "--python", script, "--",
           "--objects", ",".join(objects), "--textures"]
    proc = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=timeout)
    text = proc.stdout.decode("utf-8", errors="replace")
    parsed = _last_json(text)
    found = (parsed or {}).get("objects")
    if not isinstance(found, dict):
        found = {name: {"error": "no JSON from fit_fingerprint.py", "tail": text[-600:]}
                 for name in objects}
    cache.setdefault("files", {})[key] = {"signature": signature, "objects": found,
                                          "textures": True}
    return found


def compare(record_textures, local_textures):
    """[(role, record value, local value)] over the union of both sides, sorted by role."""
    record_textures = record_textures or {}
    local_textures = local_textures or {}
    rows = []
    for role in sorted(set(record_textures) | set(local_textures)):
        rows.append((role, record_textures.get(role), local_textures.get(role)))
    return rows


def exact(record_textures, local_textures):
    """True only when the record HAS textures and every role matches the local value."""
    if not record_textures:
        return False
    return dict(record_textures) == dict(local_textures or {})


def diffs(item, tag, record_textures, local_textures):
    """`TEXTURE_DIFF <item> <tag> <role> ...` lines, one per mismatched role."""
    lines = []
    for role, want, got in compare(record_textures, local_textures):
        if want == got:
            continue
        lines.append("TEXTURE_DIFF %s %s %s record=%s local=%s"
                     % (item, tag, role, want or "-", got or "-"))
    return lines


def brief(textures, limit=8):
    """One short line per cell: `role=first8hex ...` - the `.md` column."""
    if not textures:
        return "-"
    roles = sorted(textures)
    text = " ".join("%s=%s" % (role, str(textures[role])[:limit]) for role in roles)
    return text or "-"


def record_diffs(committed_payload, regenerated_payload):
    """`TEXTURE_DIFF ...` lines between two whole `garment_records.json` payloads, item by item.

    A role present on one side and absent on the other is a mismatch and is named. Two rows that
    both carry no textures produce nothing: those are the `--no-fingerprint` cells, reported by
    the ordinary JSON diff instead.
    """
    def index(payload):
        rows = payload.get("items") if isinstance(payload, dict) else payload
        out = {}
        for rec in rows or []:
            if isinstance(rec, dict) and rec.get("item"):
                out[rec["item"]] = rec
        return out

    old, new = index(committed_payload), index(regenerated_payload)
    lines = []
    for item in sorted(set(old) | set(new)):
        for tag in ("M", "F"):
            record = ((old.get(item) or {}).get("fingerprints") or {}).get(tag) or {}
            local = ((new.get(item) or {}).get("fingerprints") or {}).get(tag) or {}
            lines.extend(diffs(item, tag, record.get("textures") or {},
                               local.get("textures") or {}))
    return lines
