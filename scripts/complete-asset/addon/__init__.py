"""Complete Asset Pipeline - Blender front-end for scripts/complete-asset/pipeline.py.

WHY THIS IS A FRONT-END AND NOT THE PIPELINE. The driver must run OUTSIDE Blender, and that is not a
preference:

  * the retopo stage needs a LIVE GUI HOST and network - Quad Remesher reports `HostApp com failed` under
    `--background` and refuses without an HTTPS licence check;
  * the fit opens and saves a 335 MB blend, so as an in-session operator it would be rewriting the document
    under the user's cursor, and its pose test mutates the rigs mid-run;
  * all seven gates read a PROCESS log, which only exists because the work is a separate process.

So this addon owns the two things a CLI cannot: WHICH items, and WHAT HAPPENED. It shells out to the driver,
tails the log on a timer, and renders the gates. The registry in `items.py` supplies the item list, so the
panel cannot drift from what the pipeline will actually do.

Live editing: the addon folder is junctioned from Blender's addons directory to this repo folder, so an edit
here is picked up on the next `F3 > Reload Scripts` (or Blender restart). Nothing is copied, so there is no
second copy to forget.
"""

bl_info = {
    "name": "Complete Asset Pipeline",
    "author": "Zombera",
    "version": (1, 0, 0),
    "blender": (4, 2, 0),
    "location": "3D Viewport > Sidebar (N) > Complete Asset",
    "description": "Drop in an item, fit it to a UMA race, and prove it with seven gates",
    "category": "Pipeline",
}

import os
import sys

_MODULES = ("props", "runner", "operators", "ui")


def _register_modules():
    """Import the submodules in dependency order and return their classes."""
    classes = []
    package_dir = os.path.dirname(os.path.abspath(__file__))
    if package_dir not in sys.path:
        sys.path.insert(0, package_dir)
    for name in _MODULES:
        module = __import__("%s.%s" % (__name__, name), fromlist=["classes"])
        classes.extend(getattr(module, "classes", []))
        print("[complete-asset] loaded %s (%d classes)" % (name, len(getattr(module, "classes", []))), flush=True)
    return classes


_CLASSES = []


def register():
    global _CLASSES
    try:
        _CLASSES = _register_modules()
    except Exception as exc:  # noqa: BLE001 - an import error must name itself, not break Blender's startup
        import traceback
        traceback.print_exc()
        raise RuntimeError("[complete-asset] a submodule failed to import: %s" % exc) from exc

    for cls in _CLASSES:
        try:
            bpy.utils.register_class(cls)
        except ValueError:
            bpy.utils.unregister_class(cls)      # reload: register_class refuses an already-registered class
            bpy.utils.register_class(cls)

    bpy.types.WindowManager.complete_asset = bpy.props.PointerProperty(type=props.COMPLETEASSET_PG_settings)
    print("[complete-asset] registered %d classes" % len(_CLASSES), flush=True)


def unregister():
    if hasattr(bpy.types.WindowManager, "complete_asset"):
        del bpy.types.WindowManager.complete_asset
    for cls in reversed(_CLASSES):
        try:
            bpy.utils.unregister_class(cls)
        except (RuntimeError, ValueError):
            pass


# `bpy` and the submodules are imported here, after `bl_info`, so Blender can read bl_info without executing
# the rest if it only wants metadata. E402 is expected for an addon entry point.
import bpy            # noqa: E402
from . import props   # noqa: E402

if __name__ == "__main__":
    register()
