r"""Report the body meshes that exist in the master blend, so they can be compared with UMA's race body.

THE QUESTION THIS ANSWERS. The shirt fits the body in Master_with_UMA.blend perfectly. Does that body
have anything to do with the mesh Unity actually wears? A garment can be perfect in the blend and still
be wrong in game, and the only way to tell the two apart is to compare the reference bodies themselves
rather than the garment.

Prints, for every mesh object: vertex count, triangle count, world bounds and dimensions in metres.
Compare those against the race body slots (MaleTorso etc.) measured on the Unity side.

Run:
    blender --background --factory-startup <master.blend> --python AgentScripts\body_probe.py
"""

import json
import sys

import bpy


def bounds(obj):
    matrix = obj.matrix_world
    points = [matrix @ vertex.co for vertex in obj.data.vertices]
    if not points:
        return None
    low = [round(min(p[i] for p in points), 4) for i in range(3)]
    high = [round(max(p[i] for p in points), 4) for i in range(3)]
    return {
        "min": low,
        "max": high,
        "size_m": [round(high[i] - low[i], 4) for i in range(3)],
    }


def main():
    report = {"meshes": []}
    for obj in bpy.data.objects:
        if obj.type != "MESH":
            continue
        data = obj.data
        entry = {
            "name": obj.name,
            "vertices": len(data.vertices),
            "polygons": len(data.polygons),
            "triangles": sum(max(1, len(p.vertices) - 2) for p in data.polygons),
            "modifiers": [m.type for m in obj.modifiers],
            "parent": obj.parent.name if obj.parent else None,
            "bounds": bounds(obj),
        }
        report["meshes"].append(entry)

    report["meshes"].sort(key=lambda e: -e["vertices"])
    for entry in report["meshes"]:
        size = entry["bounds"]["size_m"] if entry["bounds"] else None
        print("[bodyprobe] %-42s verts=%-6d tris=%-6d size_m=%s"
              % (entry["name"], entry["vertices"], entry["triangles"], size))

    armatures = [obj.name for obj in bpy.data.objects if obj.type == "ARMATURE"]
    report["armatures"] = armatures
    print("[bodyprobe] armatures: %s" % ", ".join(armatures))
    print("[bodyprobe] JSON " + json.dumps(report))


main()
