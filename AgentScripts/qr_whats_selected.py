"""One-shot answer: what does Quad Remesher see as selected, right now?

RUN INSIDE YOUR OPEN BLENDER: Text Editor -> Open -> this file -> Run Script.
Reads nothing but the selection. Changes nothing at all - it does not select, deselect or hide.

Set TARGET_NAME below to the mesh you want remeshed ("Nurse"), and the script will also tell you
whether that specific object is the one that ends up selected.
"""
import bpy

TARGET_NAME = "Nurse"


def main():
    sel = list(bpy.context.selected_objects)

    print("")
    print("=" * 70)
    print("SELECTED OBJECTS: %d   (Quad Remesher needs exactly 1)" % len(sel))
    print("=" * 70)
    for i, obj in enumerate(sel, 1):
        print("  %d. %-30r type=%s" % (i, obj.name, obj.type))
    if not sel:
        print("  (nothing selected)")

    active = bpy.context.active_object
    print("")
    print("active object : %r" % (active.name if active else None))
    print("mode          : %s" % bpy.context.mode)

    # Every view layer, because selection is stored per layer. An object selected in a layer you are
    # not looking at is invisible here but still counted by the addon if that layer is the context.
    print("")
    print("per view layer:")
    for scene in bpy.data.scenes:
        for vl in scene.view_layers:
            names = [o.name for o in vl.objects if o.select_get()]
            is_ctx = scene == bpy.context.scene and vl == bpy.context.view_layer
            print("  scene=%-16r layer=%-16r selected=%d %s%s"
                  % (scene.name, vl.name, len(names), names, "   <-- current" if is_ctx else ""))

    target = bpy.data.objects.get(TARGET_NAME)
    print("")
    if target is None:
        print("target %r not found in this file" % TARGET_NAME)
    else:
        print("target %r: selected=%s type=%s"
              % (TARGET_NAME, target.select_get(), target.type))

    print("")
    if len(sel) == 1 and sel[0].type == "MESH":
        print("RESULT: selection is VALID for Quad Remesher.")
        print("        If it still refuses, the problem is not the selection.")
    elif len(sel) == 1:
        print("RESULT: exactly 1 selected, but it is a %s, not a MESH." % sel[0].type)
    else:
        print("RESULT: %d selected -> this is the error." % len(sel))
        print("        Name(s) above are the culprits. To reset cleanly, run:")
        print("")
        print("            import bpy")
        print("            for vl in [bpy.context.view_layer]:")
        print("                for o in vl.objects:")
        print("                    o.select_set(False)")
        print("            bpy.data.objects[%r].select_set(True)" % TARGET_NAME)
        print("            bpy.context.view_layer.objects.active = bpy.data.objects[%r]" % TARGET_NAME)
    print("=" * 70)


main()
