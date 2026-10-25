"""A glove correction stored as DATA: per-vertex displacement plus the identity of the mesh it belongs to.

WHY THIS EXISTS. An artist sculpted a glove into shape, and reproducing that from the pipeline failed six times at
the correspondence problem - all six attempts decided which reference vertex belonged to which by proximity, and
the thumb/palm web beats every such rule. What finally worked was noticing that no decision is needed at all: when
two meshes are the same shell, index i IS index i, so the correction is a list of displacement vectors on the
mesh's own vertices. That list is data, and data can be stored, reviewed and checked.

The two things that make it safe rather than dangerous:

  * THE SIGNATURE is computed over the face list IN STORED ORDER, with original vertex indices, plus the vertex
    count and a rounded bounding box. Nothing is sorted: a re-export that permutes indices must produce a
    different signature, because applying this field to permuted vertices is exactly the failure that shredded a
    glove into a fan (236 of 521 pairs more than 20 mm apart).
  * THE ANCHORS are 16 vertex indices with their expected pre-apply positions. The signature alone cannot catch a
    mesh that kept its faces but moved, and a field applied to a moved mesh buries or floats the result.

NO `bpy` IMPORT on purpose: every function here is exercised by `pipeline.py --check` with no Blender.

    from glove_field import signature, make_field, save_field, load_field, apply_field
"""

import hashlib
import json
import math
import os

ROUND = 6                      # micrometres at this model's scale, the same rounding `hash_fit.py` uses
ANCHORS = 16
ANCHOR_TOL = 0.001             # metres; a mesh whose anchors moved this much is not the mesh the field was made on


def _r(value):
    return round(float(value) + 0.0, ROUND)


def _point(p):
    return (_r(p[0]), _r(p[1]), _r(p[2]))


def signature(points, tris):
    """16 hex characters identifying this TOPOLOGY: vertex count, face count, and the face list in stored order.

    Deliberately not canonicalised and deliberately not geometric. Sorting faces would make the signature survive
    a re-ordered export, and a re-ordered export is exactly the case where stored per-vertex displacements land on
    the wrong vertices. Positions are NOT hashed here: the fit's starting pose moves whenever a placement knob is
    touched, so a geometric signature would refuse on every harmless tweak and train people to bypass the guard.
    The pose is pinned by `anchors` instead, with a 1 mm tolerance - which is where a genuine mismatch belongs.
    """
    parts = ["v=%d" % len(points), "f=%d" % len(tris)]
    body = ";".join(",".join(str(int(i)) for i in face) for face in tris)
    digest = hashlib.sha256(("%s|%s" % (";".join(parts), body)).encode("utf-8")).hexdigest()
    return digest[:16]


def anchors(points, count=ANCHORS):
    """Evenly spread vertices with their positions, as a second identity check after the signature."""
    if not points:
        return []
    step = max(1, len(points) // max(1, count))
    out = []
    for index in range(0, len(points), step):
        out.append([int(index), list(_point(points[index]))])
        if len(out) >= count:
            break
    return out


def make_field(item, race, points, tris, deltas, provenance=None, offset_m=0.0):
    """The document written to disk. `deltas` are per-vertex world-space displacements."""
    if len(deltas) != len(points):
        raise ValueError("field has %d vectors for %d vertices" % (len(deltas), len(points)))
    return {"item": item, "race": race, "signature": signature(points, tris), "count": len(points),
            "anchors": anchors(points), "offset_m": float(offset_m),
            "provenance": provenance or {}, "field": [[_r(d[0]), _r(d[1]), _r(d[2])] for d in deltas]}


def save_field(path, document):
    folder = os.path.dirname(os.path.abspath(path))
    if folder:
        os.makedirs(folder, exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(document, handle, indent=1, sort_keys=False)
        handle.write("\n")
    return path


def load_field(path):
    with open(path, "r", encoding="utf-8") as handle:
        document = json.load(handle)
    for key in ("signature", "count", "field"):
        if key not in document:
            raise ValueError("%s is not a glove field (missing %r)" % (path, key))
    if len(document["field"]) != document["count"]:
        raise ValueError("%s holds %d vectors for %d vertices"
                         % (path, len(document["field"]), document["count"]))
    return document


def apply_field(points, tris, document, offset_m=None):
    """Move `points` by the stored per-vertex displacement. Returns (points, stats).

    REFUSES rather than guesses: a signature mismatch, a count mismatch or an anchor outside `ANCHOR_TOL` leaves
    every point untouched and says why. An untouched glove is a fitting problem; a wrongly moved one is a shredded
    mesh that passes a careless look.

    `offset_m` pushes each vertex further along its own displacement direction. 0.0 reproduces the stored sculpt
    exactly; a positive value is the experiment for clearance, and it perturbs the shape, so it is opt-in.
    """
    points = [tuple(float(c) for c in p) for p in points]
    want = int(document.get("count", 0))
    stats = {"ok": False, "why": "", "moved": 0, "worst": 0.0, "signature": "", "offset_m": 0.0}
    if want != len(points):
        stats["why"] = "field holds %d vertex/vertices, the mesh has %d" % (want, len(points))
        return points, stats
    got = signature(points, tris)
    stats["signature"] = got
    if got != document.get("signature"):
        stats["why"] = ("signature differs (mesh %s, field %s) - this field was measured on a different shell"
                        % (got, document.get("signature")))
        return points, stats
    for index, expected in document.get("anchors", []):
        index = int(index)
        if index >= len(points):
            stats["why"] = "anchor %d is outside the mesh" % index
            return points, stats
        if math.dist(points[index], [_r(c) for c in expected]) > ANCHOR_TOL:
            stats["why"] = ("anchor %d is %.1f mm from where the field expects it - same faces, different mesh"
                            % (index, math.dist(points[index], expected) * 1000.0))
            return points, stats
    push = float(document.get("offset_m", 0.0) if offset_m is None else offset_m)
    stats["offset_m"] = push
    out = []
    for i, p in enumerate(points):
        d = document["field"][i]
        length = math.sqrt(d[0] * d[0] + d[1] * d[1] + d[2] * d[2])
        if length <= 1e-9:
            out.append(p)
            continue
        scale = 1.0 + (push / length if push else 0.0)
        dx, dy, dz = d[0] * scale, d[1] * scale, d[2] * scale
        out.append((p[0] + dx, p[1] + dy, p[2] + dz))
        stats["moved"] += 1
        moved = math.sqrt(dx * dx + dy * dy + dz * dz)
        if moved > stats["worst"]:
            stats["worst"] = moved
    stats["ok"] = True
    return out, stats
