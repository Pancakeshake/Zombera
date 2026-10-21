"""Properties: the addon's state, and the one place the repo path is resolved.

State lives on `WindowManager`, not `Scene`, so it survives opening a different .blend and never dirties the
file being saved. Nothing here is a stylable detail - see `ui.py` for that.
"""

import os
import sys

import bpy

# -----------------------------------------------------------------------------------------------------------
# The repo. The addon is junctioned INTO Blender's addons directory, so `__file__`'s ancestors are the addons
# folder, not the repo - a path guessed from it would be wrong, and a wrong repo path is a silently empty item
# list. So it is an explicit preference with a known default, and the panel says so when it is wrong.
# -----------------------------------------------------------------------------------------------------------
DEFAULT_REPO = r"A:\Zombera"


def _package():
    return __package__.rsplit(".", 1)[0] if "." in __package__ else __package__


def prefs():
    addon = bpy.context.preferences.addons.get(_package())
    return addon.preferences if addon else None


def repo_root():
    """The repository root: preference first, then this file's location, then the known default.

    The file-relative branch is four levels up - `addon/props.py` -> `addon` -> `complete-asset` -> `scripts`
    -> the repo - and it is what makes the addon work when run straight out of the repo with no junction,
    which is how the self-test runs it. Getting this one level wrong produced a repo root of `A:\\Zombera\\
    scripts` and an item list that was silently empty.
    """
    preference = prefs()
    if preference is not None and preference.repo_root:
        candidate = bpy.path.abspath(preference.repo_root)
        if os.path.isdir(os.path.join(candidate, "scripts", "complete-asset")):
            return candidate
    here = os.path.abspath(__file__)
    for _ in range(4):
        here = os.path.dirname(here)
    if os.path.isdir(os.path.join(here, "scripts", "complete-asset")):
        return here
    return DEFAULT_REPO


def repo_ok():
    return os.path.isfile(os.path.join(repo_root(), "scripts", "complete-asset", "pipeline.py"))


def repo_module(name):
    """Import a module out of the repo, RELOADED on every call.

    Reloaded rather than cached because the panel's step list and item list ARE these files, and the user edits
    them. A cached module shows a stale list until Blender restarts, which reads as "my new step is ignored".
    """
    folder = os.path.join(repo_root(), "scripts", "complete-asset")
    if folder not in sys.path:
        sys.path.insert(0, folder)
    if name in sys.modules:
        import importlib
        return importlib.reload(sys.modules[name])
    __import__(name)
    return sys.modules[name]


def step_items(self, context):
    """Dynamic enum for the step dropdown, read live from steps.py so the panel and the driver agree.

    An unbuilt step is listed, and its description IS the reason it cannot run - a dropdown that hides `cut`
    makes the panel look complete while the operation people will actually reach for is missing.
    """
    try:
        return [(step.id, step.label, (step.why_not or step.blurb or step.writes)[:240])
                for step in repo_module("steps").STEPS]
    except Exception as exc:  # noqa: BLE001 - a broken repo path must not break the panel's enum
        return [("fit", "steps unavailable", str(exc)[:240])]


class COMPLETEASSET_PG_preferences(bpy.types.AddonPreferences):
    bl_idname = _package()

    repo_root: bpy.props.StringProperty(
        name="Repository",
        subtype="DIR_PATH",
        default=DEFAULT_REPO,
        description="Folder containing scripts/complete-asset. The driver, the registry and the gates are read "
                    "from here, so a wrong value shows an empty item list rather than a wrong fit")
    python_exe: bpy.props.StringProperty(
        name="Python",
        subtype="FILE_PATH",
        default="",
        description="Interpreter that runs pipeline.py. Leave empty to auto-detect: PATH first, then the Python "
                    "bundled with this Blender install")
    limit_builds: bpy.props.IntProperty(
        name="Keep builds", default=0, min=0,
        description="Passed as --keep-builds. 0 leaves every published build alone. The build named as the base "
                    "is always protected, because it is the reference an incremental run is measured against")

    def draw(self, context):
        layout = self.layout
        layout.prop(self, "repo_root")
        found = repo_ok()
        layout.label(text="pipeline.py found" if found else "pipeline.py NOT found under that folder",
                     icon="CHECKMARK" if found else "ERROR")
        layout.prop(self, "python_exe")
        layout.prop(self, "limit_builds")


class COMPLETEASSET_PG_item(bpy.types.PropertyGroup):
    """One registry row as shown in the list. `name` is the SOURCE OBJECT name - the key every lookup uses."""

    name: bpy.props.StringProperty()
    slot: bpy.props.StringProperty()
    placer: bpy.props.StringProperty()
    acceptance: bpy.props.StringProperty()
    standoff: bpy.props.FloatProperty(default=0.0, precision=3)
    budget: bpy.props.IntProperty(default=0)
    flags: bpy.props.StringProperty()
    enabled: bpy.props.BoolProperty(default=False)
    in_file: bpy.props.BoolProperty(default=False)
    error: bpy.props.StringProperty()


class COMPLETEASSET_PG_settings(bpy.types.PropertyGroup):
    items: bpy.props.CollectionProperty(type=COMPLETEASSET_PG_item)
    index: bpy.props.IntProperty(default=0, min=0)

    race: bpy.props.EnumProperty(
        name="Race",
        items=[("both", "Both", "Fit both bodies into the same build file"),
               ("male", "Male", "Fit UMA_Human_Male on rig Hips"),
               ("female", "Female", "Fit UMA_Human_Female on rig Hips_Female")],
        default="both")
    mode: bpy.props.EnumProperty(
        name="Mode",
        items=[("incremental", "Incremental", "Fit onto an already-published build and prove the existing "
                                             "items did not move"),
               ("new", "New build", "Assemble from the master, then fit")],
        default="incremental")

    # ---- which steps to run. `step` is the dropdown; the buttons set `run_mode` and launch.
    # NO `default=` HERE, and that is Blender's rule rather than a choice: for an EnumProperty whose `items` is
    # a FUNCTION, the only permitted default is an integer index, and an index into a list that `steps.py` owns
    # would silently point at a different step the moment a step is inserted. The value is therefore set to a
    # valid id by `operators.populate()` instead.
    step: bpy.props.EnumProperty(name="Step", items=step_items)
    run_mode: bpy.props.EnumProperty(
        name="Steps",
        items=[("all", "All", "Every step, and publish if they all pass"),
               ("until", "To Step", "From the first step through the selected one, then stop"),
               ("only", "Just Step", "Only the selected step, against what is already on disk - the iteration "
                                    "loop")],
        default="all")
    step_tail: bpy.props.StringProperty(default="")
    evidence_step: bpy.props.StringProperty(default="")
    from_build: bpy.props.IntProperty(
        name="From build", default=0, min=0,
        description="Published build to fit onto. 0 = the newest one, resolved when Run is pressed")
    auto_build: bpy.props.BoolProperty(name="Next number", default=True)
    build: bpy.props.IntProperty(name="Build", default=0, min=0)
    render: bpy.props.BoolProperty(name="Render proofs", default=True)
    export: bpy.props.BoolProperty(name="Unity manifest", default=False)
    dry_run: bpy.props.BoolProperty(
        name="Dry run", default=False,
        description="Resolve and print the plan without writing anything")

    running: bpy.props.BoolProperty(default=False)
    status: bpy.props.StringProperty(default="idle")
    verdict: bpy.props.StringProperty(default="")
    gates: bpy.props.StringProperty(default="")
    # The gate table, flattened: fields split by \x1f, rows by \x1e. Cached at poll time so the panel never
    # re-reads a multi-hundred-KB log on a redraw.
    gates_detail: bpy.props.StringProperty(default="")
    last_line: bpy.props.StringProperty(default="")
    log_tail: bpy.props.StringProperty(default="")
    log_path: bpy.props.StringProperty(default="")
    command: bpy.props.StringProperty(default="")
    # Elapsed SECONDS, not a timestamp: a FloatProperty is a 32-bit float, and a Unix timestamp near 1.7e9 has
    # a resolution of about 128 s in float32 - measured, a 0.1 s dry run reported "finished in 0:22".
    elapsed: bpy.props.FloatProperty(default=0.0)


classes = (COMPLETEASSET_PG_preferences, COMPLETEASSET_PG_item, COMPLETEASSET_PG_settings)
