#!/usr/bin/env python3
"""Generate one Full body-hide mask from a garment FBX, for the UMA content pipeline.

This is the Full rule moved out of artifacts/garmentswap-hide/masks3/make_variants.py. The rule is
unchanged:

    a body triangle is hidden when all three of its vertices AND its centroid have cloth within
    R_OUT (0.12 m) outward or R_IN (0.03 m) inward.

There is no erosion ring, no poke rule and no "mostly" rule here: Full is the only rule shipped.

Usage (everything after -- is this script's):

    blender --background --factory-startup --python generate_body_hide_masks.py -- \
        <export.fbx> <M|F> <output.json>

  <export.fbx>   the garment's exported FBX, e.g. artifacts/garmentswap-batch/export/<Cell>/<Cell>.fbx
  <M|F>          the race the mask is measured against
  <output.json>  where to write the mask; <Cell> is taken from the FBX file name

The output schema is the existing one, unchanged:

    {cell, race, params: {r_out, r_in, rule: "full"},
     slots: {<bodySlot>: {triangleCount, hiddenCount, hidden: [...]}}}

Only slots that hide at least one triangle are written. Most of this file is the old script's
garment/BVH code, kept verbatim so a re-run reproduces the same masks set-for-set.
"""
import json
import os
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

R_OUT, R_IN = 0.12, 0.03
BODY = {
    "M": r"A:\Zombera\master-shirt-export\uma-body.json",
    "F": r"A:\Zombera\master-shirt-export\uma-body-female.json",
}
SLOTS = {"M": ("MaleTorso", "MaleLegs"), "F": ("FemaleTorso", "FemaleLegs")}


def fail(message):
    print("BODYHIDE ERROR: " + message, file=sys.stderr, flush=True)
    raise SystemExit(2)


def parse_arguments(argv):
    if "--" not in argv:
        fail("expected -- <export.fbx> <M|F> <output.json>")
    args = argv[argv.index("--") + 1:]
    if len(args) != 3:
        fail("expected exactly 3 arguments after --, got %d: %r" % (len(args), args))
    export_path, race, output_path = args
    race = race.upper()
    if race not in BODY:
        fail("race must be M or F, got %r" % race)
    if not os.path.isfile(export_path):
        fail("export not found: " + export_path)
    return export_path, race, output_path


def load_garment(export_path):
    bpy.ops.wm.read_homefile(use_empty=True)
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=export_path)
    meshes = [o for o in set(bpy.data.objects) - before if o.type == "MESH"]
    if not meshes:
        fail("the export imported no mesh: " + export_path)
    garment = max(meshes, key=lambda o: len(o.data.vertices))

    # The old script's transform handling, kept verbatim: detach, then use identity world coordinates.
    garment.parent = None
    garment.matrix_world = garment.matrix_world.Identity(4)
    garment.data.update()

    verts = [v.co.copy() for v in garment.data.vertices]
    tris = []
    for polygon in garment.data.polygons:
        for i in range(1, len(polygon.vertices) - 1):
            tris.append((polygon.vertices[0], polygon.vertices[i], polygon.vertices[i + 1]))
    if not tris:
        fail("the exported mesh has no triangles: " + export_path)
    return BVHTree.FromPolygons(verts, tris)


def covered(bvh, verts, tri):
    a, b, c = [Vector(verts[i]) for i in tri]
    normal = (b - a).cross(c - a)
    if normal.length == 0:
        return [False] * 4
    normal.normalize()

    result = []
    for sample in (a, b, c, (a + b + c) / 3):
        outward = bvh.ray_cast(sample + normal * 1e-4, normal, R_OUT)[0] is not None
        inward = bvh.ray_cast(sample + normal * 1e-4, -normal, R_IN)[0] is not None
        result.append(outward or inward)
    return result


def build_slots(bvh, race):
    body = json.load(open(BODY[race], encoding="utf-8"))
    slots = {}
    for slot in body["slots"]:
        if slot["name"] not in SLOTS[race]:
            continue

        verts = slot["vertices"]
        raw = slot["triangles"]
        tris = [(raw[i], raw[i + 1], raw[i + 2]) for i in range(0, len(raw) - 2, 3)]
        hidden = sorted(i for i, tri in enumerate(tris) if all(covered(bvh, verts, tri)))
        if not hidden:
            continue

        slots[slot["name"]] = {
            "triangleCount": len(tris),
            "hiddenCount": len(hidden),
            "hidden": hidden,
        }
    return slots


def main(argv):
    export_path, race, output_path = parse_arguments(argv)
    cell = os.path.splitext(os.path.basename(export_path))[0]
    bvh = load_garment(export_path)
    slots = build_slots(bvh, race)

    folder = os.path.dirname(os.path.abspath(output_path))
    os.makedirs(folder, exist_ok=True)
    payload = {
        "cell": cell,
        "race": race,
        "params": {"r_out": R_OUT, "r_in": R_IN, "rule": "full"},
        "slots": slots,
    }
    with open(output_path, "w", encoding="utf-8") as handle:
        json.dump(payload, handle)

    counts = ", ".join("%s=%d/%d" % (name, data["hiddenCount"], data["triangleCount"])
                       for name, data in slots.items())
    print("BODYHIDE FULL %s race=%s slots=%d %s -> %s"
          % (cell, race, len(slots), counts, output_path), flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
