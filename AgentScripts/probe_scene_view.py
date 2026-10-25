import bpy
print("FILE %s" % bpy.data.filepath)
print("COLLECTIONS")
def walk(lc, depth=0):
    tag = "hidden" if lc.hide_viewport or lc.exclude else "shown "
    if lc.name in ("Swat_M", "Swat_F", "Camo_M", "Camo_F", "General_M", "General_F", "Collection", "Scene Collection") or depth < 3:
        print("  %s %s%s" % (tag, "  " * depth, lc.name))
    for child in lc.children:
        walk(child, depth + 1)
walk(bpy.context.view_layer.layer_collection)
print("SWAT objects")
for ob in bpy.data.objects:
    if ob.name.startswith("Swat"):
        print("  %-22s type=%-6s hide_render=%s hide_viewport=%s in_view_layer=%s" %
              (ob.name, ob.type, ob.hide_render, ob.hide_viewport,
               ob.name in bpy.context.view_layer.objects))