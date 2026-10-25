"""Configure the GUI to show one outfit on BOTH characters, hide everything else, and frame them.

Run by scripts/Open-Build.ps1 as `blender <blend> --python show_outfit_on_open.py -- <set>`, so every
build opens on the thing being reviewed instead of on whatever layers the last step happened to leave.

WHAT IT DOES
  1. Shows the outfit's two collections (`Swat_M` AND `Swat_F`) plus the body collection, and hides every
     other content collection. Both sexes stay on screen - a build carries both, and reviewing one while
     hiding the other is how a broken female set went unnoticed.
  2. `Clothes Source` stays off: those are the authored, UNFITTED source meshes, and showing them makes a
     correct build look broken and a broken one look fixed.
  3. Selects both bodies and both garment sets and frames the 3D view on them, Material Preview, front view.
  4. Appends what it did to artifacts/open-build.log, because a GUI change cannot be asserted headlessly.

A headless Blender has no windows, so this exits quietly there.
"""
import os
import sys

import bpy

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
LOG = os.path.join(REPO, "artifacts", "open-build.log")

KEEP_ALWAYS = {"UMA"}
HIDE_ALWAYS = {"Clothes Source", "Zombies", "Guns", "Melee", "Bows", "Explosives", "Vehicles"}
BODIES = ("UMA_Human_Male", "UMA_Human_Female")


def outfit_set():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    outfit = args[0] if args else "Swat"
    save = any(a.lower() == "save" for a in args[1:])
    return outfit, save


def log(line):
    os.makedirs(os.path.dirname(LOG), exist_ok=True)
    with open(LOG, "a", encoding="utf-8") as handle:
        handle.write(line + "\n")
    print("OPEN " + line)


def show_only(outfit):
    """Show the outfit's two collections, hide every other content collection.

    TWO FLAGS, NOT ONE. The layer-collection `exclude`/`hide_viewport` are what the Outliner checkbox and
    the eye control, but the COLLECTION OBJECT's own `hide_viewport` (the monitor icon) hides its contents
    just as completely and is not touched by the layer state. Measured on build 181: `Swat_M` and its parent
    `Weighted_Optimised_Clothes_Male` both carried `hide_viewport=True` while every layer flag read visible,
    so the male set was invisible with the Outliner showing it enabled. Both are cleared here, and the
    ancestors too - a hidden parent hides the child whatever the child says.
    """
    wanted = KEEP_ALWAYS | {outfit + "_M", outfit + "_F"}
    view_layer = bpy.context.view_layer
    shown, hidden = [], []

    def walk(layer_collection):
        name = layer_collection.name
        if name in HIDE_ALWAYS:
            layer_collection.exclude = True
            hidden.append(name)
        elif name in wanted:
            layer_collection.exclude = False
            layer_collection.hide_viewport = False
            shown.append(name)
        elif name.endswith(("_M", "_F")):
            # Other outfits (Camo_M, General_F, ...) are real garments, just not the ones on review.
            layer_collection.exclude = True
            hidden.append(name)
        for child in layer_collection.children:
            walk(child)

    walk(view_layer.layer_collection)

    parents = {}
    for collection in bpy.data.collections:
        for child in collection.children:
            parents[child.name] = collection
    unmonitored = []
    for name in sorted(wanted):
        collection = bpy.data.collections.get(name)
        while collection is not None:
            if collection.hide_viewport:
                collection.hide_viewport = False
                unmonitored.append(collection.name)
            collection = parents.get(collection.name)
    return shown, hidden, unmonitored


def frame(targets):
    for obj in bpy.context.selected_objects:
        obj.select_set(False)
    for obj in targets:
        obj.select_set(True)
    if targets:
        bpy.context.view_layer.objects.active = targets[0]

    windows = list(bpy.context.window_manager.windows)
    if not windows:
        return False
    framed = False
    for window in windows:
        for area in window.screen.areas:
            if area.type != "VIEW_3D":
                continue
            space = area.spaces.active
            try:
                space.shading.type = "MATERIAL"
                space.overlay.show_floor = False
            except Exception:
                pass
            region = next((r for r in area.regions if r.type == "WINDOW"), None)
            if region is None:
                continue
            try:
                with bpy.context.temp_override(window=window, area=area, region=region):
                    bpy.ops.view3d.view_axis(type="FRONT")
                    # Both characters are framed, so `view_selected` has to come after the axis snap or the
                    # axis call re-frames to the whole scene.
                    bpy.ops.view3d.view_selected()
            except Exception as exc:            # a view that will not frame must not break the open
                log("frame failed: %s" % exc)
            framed = True
    return framed


def main():
    outfit, save = outfit_set()
    bodies = [bpy.data.objects[name] for name in BODIES if name in bpy.data.objects]
    if not bodies:
        log("no UMA body in this file - nothing framed")
        return

    shown, hidden, unmonitored = show_only(outfit)
    log("outfit=%s shown=%s hidden=%d unmonitored=%s"
        % (outfit, ",".join(sorted(shown)) or "-", len(hidden), ",".join(unmonitored) or "-"))

    garments = [o for o in bpy.data.objects
                if o.type == "MESH" and o.name.startswith(outfit)
                and o.name.endswith(("_M", "_F")) and not o.hide_get()]
    log("garments=%s" % (", ".join(sorted(o.name for o in garments)) or "-"))
    log("frames=%d framed=%s" % (len(bodies), frame(bodies + garments)))

    # SAVE THE VIEW INTO THE BUILD. Changing visibility and selection marks the file dirty, so without this
    # every reopen raises Blender's save prompt and the next Open-Build has to force-kill it. Saving also
    # means the build carries its own review state: opening it any way shows the outfit.
    if save:
        try:
            bpy.ops.wm.save_mainfile()
            log("saved view into the build")
        except Exception as exc:
            log("save failed: %s" % exc)


main()
