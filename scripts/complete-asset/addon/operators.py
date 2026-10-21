"""Operators: refresh the item list, run, cancel, and the two "show me" buttons.

No operator here decides whether a build is good - that is the driver's gates. These only start, stop and
display.
"""

import importlib
import os
import sys

import bpy

from . import props, runner

_POPULATED = {"done": False}
STEP_TAIL_LINES = 14


def registry_module():
    """Import `items.py` fresh from the repo.

    RELOADED every call, not imported once: the panel's list is the registry, the user edits the registry, and
    a cached module would show a stale list until Blender restarted - which reads as "my new row is ignored".
    """
    folder = os.path.join(props.repo_root(), "scripts", "complete-asset")
    if folder not in sys.path:
        sys.path.insert(0, folder)
    if "items" in sys.modules:
        return importlib.reload(sys.modules["items"])
    import items  # noqa: F401 - imported for its side effect of landing in sys.modules
    return sys.modules["items"]


def ensure_step(settings, prefer="fit"):
    """Give the step dropdown a VALID value.

    Needed because a dynamic-enum property cannot carry a string default (Blender only accepts an integer index
    into a function-provided list), so `settings.step` starts empty. Quietly falling back to a step at Run time
    would be worse than refusing: `--only <whatever was left over>` is how a step nobody asked for runs.
    """
    try:
        available = [step.id for step in props.repo_module("steps").STEPS if step.implemented]
    except Exception:  # noqa: BLE001 - a broken registry must leave the field alone, not crash a draw
        return
    if settings.step in available:
        return
    settings.step = prefer if prefer in available else (available[0] if available else "")


def populate(settings, force=False):
    """Rebuild the panel's list from the registry, keeping ticks for rows that still exist."""
    if _POPULATED["done"] and not force:
        return 0
    _POPULATED["done"] = True
    ensure_step(settings)
    try:
        registry = registry_module()
    except Exception as exc:  # noqa: BLE001 - a bad registry must show as a message, not an empty list
        settings.status = "registry failed: %s" % exc
        return 0

    keep = {row.name: row.enabled for row in settings.items}
    settings.items.clear()
    for name in sorted(registry.ITEMS):
        try:
            resolved = registry.resolve(name)
        except registry.ItemError as exc:
            row = settings.items.add()
            row.name = name
            row.error = str(exc)
            continue
        row = settings.items.add()
        row.name = name
        row.slot = resolved["slot"]
        row.placer = resolved["placer"]
        row.acceptance = resolved["acceptance"]
        row.standoff = resolved["median_allowed_m"]
        row.budget = resolved["poly_budget"]
        row.flags = " ".join(k for k in ("conform", "shell-clear", "rotate-z", "route-sleeves", "shaped",
                                        "pants") if resolved.get(k)) or "-"
        row.enabled = keep.get(name, False)
        # A HINT, not a gate: the driver opens its own base blend, so presence here says nothing about the run.
        row.in_file = bpy.data.objects.get(name) is not None
    return len(settings.items)


class COMPLETEASSET_OT_refresh(bpy.types.Operator):
    bl_idname = "completeasset.refresh"
    bl_label = "Refresh Items"
    bl_description = "Re-read the item registry. Ticks are kept for items that still exist"

    def execute(self, context):
        count = populate(context.window_manager.complete_asset, force=True)
        self.report({"INFO"}, "%d registry row(s)" % count)
        return {"FINISHED"}


class COMPLETEASSET_OT_tick_all(bpy.types.Operator):
    bl_idname = "completeasset.tick_all"
    bl_label = "Tick All"
    bl_description = "Tick every item in the list"
    value: bpy.props.BoolProperty(default=True)

    def execute(self, context):
        for row in context.window_manager.complete_asset.items:
            row.enabled = self.value and not row.error
        return {"FINISHED"}


class COMPLETEASSET_OT_run(bpy.types.Operator):
    bl_idname = "completeasset.run"
    bl_label = "Run Pipeline"
    bl_description = "Run the driver. It works on a copy, so the file open here is never modified"

    # Set by whichever button was pressed: All / To Step / Just Step. Kept on the operator rather than read from
    # the settings so one click means one unambiguous request.
    mode: bpy.props.EnumProperty(
        items=[("all", "All", "Every step"), ("until", "To Step", "Through the selected step"),
               ("only", "Just Step", "The selected step only")],
        default="all")

    def execute(self, context):
        settings = context.window_manager.complete_asset
        settings.run_mode = self.mode
        try:
            argv = runner.start(settings)
        except runner.CommandError as exc:
            self.report({"ERROR"}, str(exc))
            settings.status = str(exc)
            settings.verdict = "REFUSED"
            return {"CANCELLED"}
        except Exception as exc:  # noqa: BLE001 - a failed spawn must not take the UI down
            self.report({"ERROR"}, "could not start: %s" % exc)
            settings.status = "could not start: %s" % exc
            return {"CANCELLED"}
        self.report({"INFO"}, "started: %s" % runner.quote(argv))
        return {"FINISHED"}


class COMPLETEASSET_OT_cancel(bpy.types.Operator):
    bl_idname = "completeasset.cancel"
    bl_label = "Cancel"
    bl_description = "Kill the run and its Blender children"

    def execute(self, context):
        killed = runner.cancel(context.window_manager.complete_asset)
        self.report({"INFO"} if killed else {"WARNING"}, "cancelled" if killed else "nothing was running")
        return {"FINISHED"}


class COMPLETEASSET_OT_copy(bpy.types.Operator):
    bl_idname = "completeasset.copy"
    bl_label = "Copy Command"
    bl_description = "Copy the exact command to the clipboard, so the same run can be repeated in a terminal"

    def execute(self, context):
        command = context.window_manager.complete_asset.command
        if not command:
            self.report({"WARNING"}, "no command yet - press Run once")
            return {"CANCELLED"}
        context.window_manager.clipboard = command
        self.report({"INFO"}, "copied %d characters" % len(command))
        return {"FINISHED"}


def _show(block):
    """Put a datablock in the first Text Editor, if there is one. Returns whether it landed."""
    screen = getattr(bpy.context, "screen", None)
    for area in getattr(screen, "areas", []) or []:
        if area.type == "TEXT_EDITOR":
            area.spaces.active.text = block
            return True
    return False


class COMPLETEASSET_OT_show_log(bpy.types.Operator):
    bl_idname = "completeasset.show_log"
    bl_label = "Open Log"
    bl_description = "Load the run log into a Text datablock and show it in a Text Editor"

    def execute(self, context):
        block = runner.load_text_block()
        if not _show(block):
            self.report({"INFO"}, "loaded as the text 'complete-asset.log' - open a Text Editor to read it")
        return {"FINISHED"}


class COMPLETEASSET_OT_edit_registry(bpy.types.Operator):
    bl_idname = "completeasset.edit_registry"
    bl_label = "Edit Registry"
    bl_description = "Open items.py - the one file a new item needs a row in"

    def execute(self, context):
        path = os.path.join(props.repo_root(), "scripts", "complete-asset", "items.py")
        if not os.path.isfile(path):
            self.report({"ERROR"}, "not found: %s" % path)
            return {"CANCELLED"}
        block = bpy.data.texts.get("items.py") or bpy.data.texts.new("items.py")
        block.clear()
        with open(path, "r", encoding="utf-8") as handle:
            block.write(handle.read())
        block.filepath = path
        if not _show(block):
            self.report({"INFO"}, "loaded as the text 'items.py' - open a Text Editor to read it")
        return {"FINISHED"}


class COMPLETEASSET_OT_step_log(bpy.types.Operator):
    bl_idname = "completeasset.step_log"
    bl_label = "Step Log"
    bl_description = "Show this step's own log and the files it produced"

    step: bpy.props.StringProperty(default="")

    def execute(self, context):
        settings = context.window_manager.complete_asset
        folders = {sid: path for sid, path in runner.step_folders()}
        path = folders.get(self.step)
        if path is None:
            self.report({"WARNING"}, "no folder for step %r yet" % self.step)
            return {"CANCELLED"}
        text = runner.read_step_log(path)
        evidence = runner.step_evidence(path)
        settings.evidence_step = self.step
        settings.step_tail = "\n".join(text.rstrip().splitlines()[-STEP_TAIL_LINES:]) if text else ""
        name = "step-%s.log" % self.step
        block = bpy.data.texts.get(name) or bpy.data.texts.new(name)
        block.clear()
        block.write("STEP %s\n%s\n\nPRODUCED\n%s\n\n---- log ----\n%s"
                    % (self.step, path, "\n".join(evidence) or "(nothing recorded)", text or "(empty)"))
        if not _show(block):
            self.report({"INFO"}, "loaded as the text %r" % name)
        return {"FINISHED"}


class COMPLETEASSET_OT_open_folder(bpy.types.Operator):
    bl_idname = "completeasset.open_folder"
    bl_label = "Open Folder"
    bl_description = "Open this step's folder in the file manager - its log, its report and its images"

    step: bpy.props.StringProperty(default="")

    def execute(self, context):
        folders = {sid: path for sid, path in runner.step_folders()}
        path = folders.get(self.step)
        if path is None:
            self.report({"WARNING"}, "no folder for step %r yet" % self.step)
            return {"CANCELLED"}
        try:
            if sys.platform == "win32":
                os.startfile(path)                       # noqa: S606 - the documented Windows route
            elif sys.platform == "darwin":
                import subprocess
                subprocess.run(["open", path], check=False)
            else:
                import subprocess
                subprocess.run(["xdg-open", path], check=False)
        except Exception as exc:  # noqa: BLE001 - a file manager that will not open must not raise
            self.report({"ERROR"}, "could not open %s: %s" % (path, exc))
            return {"CANCELLED"}
        self.report({"INFO"}, path)
        return {"FINISHED"}


classes = (COMPLETEASSET_OT_refresh, COMPLETEASSET_OT_tick_all, COMPLETEASSET_OT_run,
           COMPLETEASSET_OT_cancel, COMPLETEASSET_OT_copy, COMPLETEASSET_OT_show_log,
           COMPLETEASSET_OT_edit_registry, COMPLETEASSET_OT_step_log, COMPLETEASSET_OT_open_folder)
