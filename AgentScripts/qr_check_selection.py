"""Why does Quad Remesher say "You must select one and only one object."?

RUN THIS INSIDE YOUR OPEN BLENDER (Text Editor -> Open -> this file -> Run Script).
It changes nothing. It prints the answer to the System Console and writes a report you can open.

Quad Remesher's check is literally:

    sel_objects = context.selected_objects
    if len(sel_objects) != 1:
        report ERROR "You must select one and only one object."

So the only questions are (a) how many objects Blender thinks are selected, and (b) WHERE they are
selected, because selection is stored per SCENE and per VIEW LAYER. An object selected in another
view layer, or one that is hidden / in an excluded collection, is still counted - which is exactly why
this looks impossible in the viewport.

Reads the scene only. Saves nothing, selects nothing, hides nothing.
"""
import json
import os

import bpy

REPORT_PATH = os.path.join(os.path.expanduser("~"), "qr_selection_report.txt")

lines = []


def say(text=""):
    lines.append(text)
    print(text)


def main():
    say("=" * 74)
    say("QUAD REMESHER SELECTION DIAGNOSTIC")
    say("Blender %s   file: %s" % (bpy.app.version_string, bpy.data.filepath or "(unsaved)"))
    say("=" * 74)

    # ---- 1. What Quad Remesher actually reads -----------------------------------------------
    sel = list(bpy.context.selected_objects)
    say()
    say("1. bpy.context.selected_objects  ->  %d object(s)" % len(sel))
    for obj in sel:
        say("     - %-28r type=%-9s" % (obj.name, obj.type))
    say()
    say("   Quad Remesher requires EXACTLY 1.  You have %d.  %s"
        % (len(sel), "<= THIS IS THE ERROR" if len(sel) != 1 else "(count is fine)"))

    active = bpy.context.active_object
    say("   active object: %r   mode: %s"
        % (active.name if active else None, bpy.context.mode))
    if active is None:
        say("   NOTE: no active object. Selection without an active object still trips the check.")

    # ---- 2. Selection per scene / view layer ------------------------------------------------
    say()
    say("2. SELECTION PER SCENE + VIEW LAYER (selection is stored here, not globally)")
    for scene in bpy.data.scenes:
        for vl in scene.view_layers:
            names = [o.name for o in vl.objects if o.select_get()]
            act = vl.objects.active.name if vl.objects.active else None
            flag = "   <-- this layer is the one feeding context" if scene == bpy.context.scene and vl == bpy.context.view_layer else ""
            say("   scene=%-18r layer=%-18r selected=%-3d active=%r%s"
                % (scene.name, vl.name, len(names), act, flag))
            for n in names:
                say("        %r" % n)

    # ---- 3. Every object, with the flags that hide it from view but not from selection -------
    say()
    say("3. ALL OBJECTS (hidden / unselectable objects still count as selected)")
    for obj in sorted(bpy.data.objects, key=lambda o: o.name):
        try:
            sel_get = obj.select_get()
        except RuntimeError:
            sel_get = "n/a (not in this view layer)"
        say("   %-10s %-30r selected=%-18s hide_viewport=%-5s hide_select=%-5s collections=%s"
            % (obj.type, obj.name, sel_get, obj.hide_viewport, obj.hide_select,
               [c.name for c in obj.users_collection]))

    # ---- 4. Excluded / hidden collections, a common source of phantom selection -------------
    say()
    say("4. COLLECTION VISIBILITY (an object in an excluded collection is counted but not drawn)")
    for coll in bpy.data.collections:
        layer_coll = None
        try:
            layer_coll = bpy.context.view_layer.layer_collection.children.get(coll.name)
        except Exception:
            pass
        say("   %-30r hide_viewport=%-5s hide_select=%-5s exclude=%s"
            % (coll.name, coll.hide_viewport, coll.hide_select,
               layer_coll.exclude if layer_coll else "n/a"))

    # ---- 5. The verdict, plus the exact fix -------------------------------------------------
    say()
    say("=" * 74)
    say("VERDICT")
    say("=" * 74)
    if len(sel) == 1:
        obj = sel[0]
        say("Exactly one object is selected: %r" % obj.name)
        if obj.type != "MESH":
            say("BUT its type is %r - Quad Remesher also needs a MESH." % obj.type)
            say("FIX: select the mesh you want remeshed.")
        else:
            say("and it is a MESH. The selection check should pass.")
            say("If Quad Remesher still complains, the objections are elsewhere - check that the")
            say("mesh has faces, and that the Quad Remesher licence/addon initialised.")
    else:
        say("Blender reports %d selected objects. Quad Remesher needs exactly 1." % len(sel))
        say()
        say("FIX - paste these two lines into Blender's Text Editor and Run, with the")
        say("      nurse mesh hovered in the viewport (not clicked - hover then run):")
        say()
        say("    bpy.ops.object.select_all(action='DESELECT')")
        say("    for o in bpy.context.view_layer.objects: o.select_set(False)")
        say()
        say("Then click the nurse ONCE so it alone is selected, and run Quad Remesher.")
        say()
        say("If the count is >1 but the viewport shows one outline, the extras are selected in")
        say("ANOTHER VIEW LAYER or are hidden - see section 2 and 3 above for their names.")

    with open(REPORT_PATH, "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines))
    say()
    say("Full report written to: %s" % REPORT_PATH)


main()
