"""Dump a material's node tree: nodes, their sockets, and every link.

Read-only. Written because two attempts to find the base-colour node "by name" both silently picked the
wrong image, and a wrong pick renders something plausible rather than failing.

Run:
  blender --background <file.blend> --python <this> [-- --object NAME]
"""

import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
want = None
if "--object" in args:
    want = args[args.index("--object") + 1]

objs = [bpy.data.objects.get(want)] if want else [o for o in bpy.data.objects if o.type == "MESH"]
for obj in objs:
    if obj is None:
        continue
    print("=" * 90)
    print(f"OBJECT {obj.name!r}  mesh={obj.data.name!r} materials={len(obj.material_slots)}")
    print("=" * 90)
    for si, slot in enumerate(obj.material_slots):
        m = slot.material
        print(f"  slot {si}: material={m.name if m else None}")
        if m is None or not m.use_nodes:
            continue
        for n in m.node_tree.nodes:
            extra = ""
            if n.type == "TEX_IMAGE":
                img = n.image
                extra = f" image={img.name if img else None} size={tuple(img.size) if img else None}"
            print(f"    node {n.name!r} type={n.type}{extra}")
            # Which outputs are wired where.
            for out in n.outputs:
                for link in out.links:
                    print(f"       OUT {out.name!r} (id={out.identifier!r}) -> "
                          f"{link.to_node.name!r}.{link.to_socket.name!r} "
                          f"(id={link.to_socket.identifier!r})")
        print(f"    -- {len(m.node_tree.links)} links total --")
