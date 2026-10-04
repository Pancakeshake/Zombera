"""Read binary FBX files WITHOUT an importer and list the ``Model`` node names.

Blender's FBX importer is lossy for this question -- it can merge or drop nodes
with no geometry and no weights -- so this parses the container directly and reports
exactly what is in the file. That makes it the ground truth for "how many bones does
this rig actually have", independent of any importer's opinion.

The child loop is bounded by the PARENT's end offset, not just by the null record.
In binary FBX only a node that has children carries a terminating null record, so a
leaf has none -- recursing unconditionally makes a leaf swallow its next SIBLING as a
child and silently desynchronises the whole parse (which presents as a hang).

Read-only. Run headless:
    blender.exe --background --factory-startup --python scripts/blender/ScanFbxNodes.py
"""

import json
import os
import struct

OUT_DIR = r"A:\Zombera\artifacts\uma-export"

TARGETS = [
    ("generated_male", os.path.join(OUT_DIR, "HumanMale.fbx")),
    ("generated_female", os.path.join(OUT_DIR, "HumanFemale.fbx")),
    ("source_male", os.path.join(OUT_DIR, "source", "Male_Unified_binary.fbx")),
    ("source_female", os.path.join(OUT_DIR, "source", "Female_Unified_binary.fbx")),
]

MAGIC = b"Kaydara FBX Binary  \x00"
NODE_CAP = 2_000_000


def read_prop(fh):
    """Consume exactly one FBX property record and return a summary of it."""
    kind = fh.read(1).decode("ascii", "replace")
    if kind == "Y":
        return struct.unpack("<h", fh.read(2))[0]
    if kind == "C":
        return bool(fh.read(1)[0])
    if kind == "I":
        return struct.unpack("<i", fh.read(4))[0]
    if kind == "F":
        return struct.unpack("<f", fh.read(4))[0]
    if kind == "D":
        return struct.unpack("<d", fh.read(8))[0]
    if kind == "L":
        return struct.unpack("<q", fh.read(8))[0]
    if kind in "fdlib":
        count, _encoding, compressed = struct.unpack("<III", fh.read(12))
        fh.seek(compressed, os.SEEK_CUR)
        return {"array": kind, "count": count}
    if kind in ("S", "R"):
        length = struct.unpack("<I", fh.read(4))[0]
        raw = fh.read(length)
        if kind == "S":
            return raw.decode("utf-8", "replace")
        return {"raw": length}
    raise ValueError("unknown FBX property type %r" % kind)


def read_level(fh, wide, end, depth, sink):
    """Read sibling records until ``end``, recursing only into real children."""
    header_size = 25 if wide else 13
    while fh.tell() < end:
        start = fh.tell()
        header = fh.read(header_size)
        if len(header) < header_size:
            return
        if wide:
            end_offset, num_props, _plen, name_len = struct.unpack("<QQQB", header)
        else:
            end_offset, num_props, _plen, name_len = struct.unpack("<IIIB", header)
        if end_offset == 0:  # null record: this level has no more records
            return
        if end_offset <= start or end_offset > end:
            raise ValueError(
                "desynchronised at byte %d: endOffset=%d outside (%d, %d]"
                % (start, end_offset, start, end)
            )

        name = fh.read(name_len).decode("utf-8", "replace")
        props = [read_prop(fh) for _ in range(num_props)]
        sink.append((depth, name, props))
        if len(sink) > NODE_CAP:
            raise ValueError("node cap %d exceeded" % NODE_CAP)

        read_level(fh, wide, end_offset, depth + 1, sink)
        fh.seek(end_offset)


def object_identity(props):
    """Return (name, subtype) for an FBX object record.

    Objects written by the FBX SDK carry the identifier as ``Name\\x00\\x01Type`` in one
    string property, preceded by a UID -- so the name is NOT property 0. The subtype
    (``LimbNode`` / ``Null`` / ``Mesh`` ...) follows it.
    """
    name = None
    subtype = None
    for prop in props:
        if not isinstance(prop, str):
            continue
        if "\x00\x01" in prop:
            name = prop.split("\x00\x01", 1)[0]
        elif name is not None and subtype is None:
            subtype = prop
    return name, subtype


def scan(path):
    size = os.path.getsize(path)
    with open(path, "rb") as fh:
        if fh.read(21) != MAGIC:
            return {"error": "not a binary FBX (ASCII or unrecognised)"}
        fh.read(2)
        version = struct.unpack("<I", fh.read(4))[0]
        sink = []
        read_level(fh, version >= 7500, size, 0, sink)

    models = []
    for _d, n, p in sink:
        if n != "Model":
            continue
        name, subtype = object_identity(p)
        if name:
            models.append((name, subtype or "?"))

    deformers = [p[0] for _d, n, p in sink if n == "Deformer" and p and isinstance(p[0], str)]
    kinds = {}
    for _name, subtype in models:
        kinds[subtype] = kinds.get(subtype, 0) + 1

    return {
        "version": version,
        "bytes": size,
        "nodes": len(sink),
        "models": len(models),
        "model_names": [m[0] for m in models],
        "model_kinds": kinds,
        "deformers": len(deformers),
        "top_level": sorted({n for d, n, _p in sink if d == 0}),
        "depth_kinds": {
            str(d): sorted({n for dd, n, _p in sink if dd == d}) for d in range(0, 6)
        },
    }


lines = ["BINARY FBX NODE SCAN (no importer involved)", "=" * 72, ""]
data = {}

for label, path in TARGETS:
    if not os.path.exists(path):
        data[label] = {"error": "missing", "path": path}
        lines.append("%-17s MISSING %s" % (label, path))
        continue
    try:
        result = scan(path)
    except Exception as exc:  # noqa: BLE001 - report, never raise
        data[label] = {"error": repr(exc), "path": path}
        lines.append("%-17s ERROR %s" % (label, exc))
        continue

    data[label] = result
    names = result.get("model_names", [])
    unique = sorted(set(names))
    dupes = sorted({n for n in names if names.count(n) > 1})
    lines.append(
        "%-17s fbxVersion=%d bytes=%-8d nodes=%-6d Model=%-4d unique=%-4d dupes=%d"
        % (label, result["version"], result["bytes"], result["nodes"],
           len(names), len(unique), len(dupes))
    )
    if dupes:
        lines.append("    DUPLICATE Model names: %s" % ", ".join(dupes))
    lines.append("    top-level types: %s" % ", ".join(result["top_level"]))
    lines.append("    subtypes: %s" % ", ".join(
        "%s=%d" % (k, v) for k, v in sorted(result["model_kinds"].items())))
    lines.append("")

for sex in ("male", "female"):
    src_label, gen_label = "source_" + sex, "generated_" + sex
    src = set(data.get(src_label, {}).get("model_names", []))
    gen = set(data.get(gen_label, {}).get("model_names", []))
    if not src or not gen:
        continue
    lines.append("%s: source vs generated (Model node names)" % sex)
    lines.append("  source=%d generated=%d shared=%d" % (len(src), len(gen), len(src & gen)))
    lines.append("  in source only   : %s" % (", ".join(sorted(src - gen)) or "(none)"))
    lines.append("  in generated only: %s" % (", ".join(sorted(gen - src)) or "(none)"))
    lines.append("")

text = "\n".join(lines)
with open(os.path.join(OUT_DIR, "fbx-node-scan.txt"), "w", encoding="utf-8") as fh:
    fh.write(text)
with open(os.path.join(OUT_DIR, "fbx-node-scan.json"), "w", encoding="utf-8") as fh:
    json.dump(data, fh, indent=1)

print(text)
print("WROTE fbx-node-scan.txt / fbx-node-scan.json")
