import bpy
for name in ("Swat Armour_M", "UMA_Human_Male"):
    o = bpy.data.objects.get(name)
    print(name, "hide_viewport", o.hide_viewport, "hide_render", o.hide_render,
          "collections", [c.name for c in o.users_collection])
    lc = bpy.context.view_layer.layer_collection
    def find(layer, target):
        if layer.collection == o.users_collection[0]:
            return layer
        for child in layer.children:
            got = find(child, target)
            if got is not None:
                return got
        return None
    got = find(lc, o)
    print("   layer_collection", got.name if got else None, "excluded", got.exclude if got else None,
          "hide_viewport", got.hide_viewport if got else None)
print("obj count", len([o for o in bpy.data.objects if o.type=="MESH"]))
