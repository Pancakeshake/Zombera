"""Read the SAVED selection state out of a .blend, to answer Quad Remesher's check.

Run headlessly:

    blender --background --factory-startup --python qr_read_saved_selection.py -- <file.blend> [target]

Selection is stored per scene and per view layer, so opening the file restores it and this can report
exactly what `bpy.context.selected_objects` would contain in the live session - which is the list Quad
Remesher tests with `len(sel_objects) != 1`.

Read-only: never saves.
"""
import os
import sys

import bpy

OUT_DIR = r"A:\Zombera\artifacts\arp-rig"


def main():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    if not args:
        print("NO_FILE_ARG")
        return
    blend = args[0]
    target = args[1] if len(args) > 1 else None

    lines = []

    def say(text=""):
        lines.append(text)
        print(text, flush=True)

    say("=" * 74)
    say("SAVED SELECTION STATE")
    say("file: %s" % blend)
    say("=" * 74)

    bpy.ops.wm.open_mainfile(filepath=blend)
    say("opened ok; objects=%d  scenes=%d  collections=%d"
        % (len(bpy.data.objects), len(bpy.data.scenes), len(bpy.data.collections)))

    # What the live context exposes. Blender restores the active view layer's selection on open, so
    # this is the same call Quad Remesher makes.
    sel = list(bpy.context.selected_objects)
    say()
    say("bpy.context.selected_objects -> %d" % len(sel))
    for i, obj in enumerate(sel, 1):
        say("   %d. %-32r type=%-9s" % (i, obj.name, obj.type))
    if not sel:
        say("   (none)")
    active = bpy.context.active_object
    say("active_object -> %r" % (active.name if active else None))
    say("current view layer -> %r / scene %r"
        % (bpy.context.view_layer.name, bpy.context.scene.name))

    # Every layer, since selection is per layer.
    say()
    say("PER VIEW LAYER")
    for scene in bpy.data.scenes:
        for vl in scene.view_layers:
            names = [o.name for o in vl.objects if o.select_get()]
            act = vl.objects.active.name if vl.objects.active else None
            mark = "   <-- current" if (scene == bpy.context.scene and vl == bpy.context.view_layer) else ""
            say("   scene=%-18r layer=%-18r selected=%-3d active=%r%s"
                % (scene.name, vl.name, len(names), act, mark))
            for n in names:
                say("        %r" % n)

    # The type breakdown matters: Quad Remesher wants exactly one MESH.
    meshes = [o for o in sel if o.type == "MESH"]
    say()
    say("SELECTED MESHES: %d  %s" % (len(meshes), [o.name for o in meshes]))

    # Hidden-but-selected should be impossible; confirm rather than assume.
    hidden_selected = [o.name for o in bpy.data.objects
                       if o.select_get() and (o.hide_viewport or o.hide_get())]
    say("hidden AND selected: %d %s" % (len(hidden_selected), hidden_selected))

    if target:
        obj = bpy.data.objects.get(target)
        if obj:
            say()
            say("target %r: selected=%s type=%s verts=%s polys=%s"
                % (target, obj.select_get(), obj.type,
                   len(obj.data.vertices) if obj.type == "MESH" else "-",
                   len(obj.data.polygons) if obj.type == "MESH" else "-"))
        else:
            say("target %r NOT FOUND" % target)

    # Verdict, phrased to match the addon's own condition.
    say()
    say("VERDICT")
    if len(sel) == 1 and sel[0].type == "MESH":
        say("  VALID for Quad Remesher (exactly one MESH selected).")
    elif len(sel) == 1:
        say("  one object selected but type is %r, not MESH" % sel[0].type)
    else:
        say("  INVALID: %d selected, Quad Remesher requires exactly 1." % len(sel))
        say("  culprits: %s" % [o.name for o in sel])

    names = [o.name for o in bpy.data.objects]
    say()
    say("TOTAL OBJECTS %d" % len(names))
    for n in sorted(names):
        o = bpy.data.objects[n]
        say("   %-10s %-34r selected=%-5s hide_viewport=%-5s hide_select=%-5s colls=%s"
            % (o.type, o.name, o.select_get(), o.hide_viewport, o.hide_select,
               [c.name for c in o.users_collection]))

    os.makedirs(OUT_DIR, exist_ok=True)
    out = os.path.join(OUT_DIR, "saved-selection.txt")
    with open(out, "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines))
    say()
    say("-> %s" % out)
    say("DONE_SELECTION")


main()
