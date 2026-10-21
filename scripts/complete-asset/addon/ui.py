"""The interface. Everything a reviewer would want to restyle is in STYLE and in the named draw_* methods.

Draw order is deliberate, newest information last: the status is at the top because a run is minutes long and
the panel is the only place its progress exists; the log is a separate collapsible panel so the run controls
keep still while text scrolls underneath them.
"""

import bpy

from . import operators, props, runner

# -----------------------------------------------------------------------------------------------------------
# STYLING LIVES HERE. Nothing below this block hard-codes a label, an icon or a row count.
#
# The one rule the layout follows: a panel that reports on a background job must never move. So the controls
# are a fixed order of rows, and the only thing that changes height is the log panel, which is collapsible.
# -----------------------------------------------------------------------------------------------------------
STYLE = {
    "tab": "Complete Asset",           # sidebar tab
    "panel_run": "Pipeline",           # main panel heading
    "panel_log": "Run Log",            # second panel heading, collapsed by default
    "icon_idle": "SORTTIME",
    "icon_running": "TIME",
    "icon_pass": "CHECKMARK",
    "icon_fail": "ERROR",
    "icon_cancel": "CANCEL",
    "icon_partial": "INFO",            # steps passed but nothing published - not a pass, not a failure
    "icon_step": "PLAY",
    "icon_slot": "MOD_CLOTH",          # a garment slot reads as cloth
    "icon_in_file": "OBJECT_DATA",     # dot only when the source object exists in the open file
    "rows_items": 7,                   # visible item rows before scrolling
    "log_lines": 16,                   # lines shown in the log panel
    "step_lines": 10,                  # lines of the selected step's log
    "step_columns": 2,                 # step-evidence buttons per row
    "split": 0.38,                     # left column fraction for label/value rows
    "alert_fail": True,                # tint a failing row red
}


def _valid_icon(name):
    """Blender RAISES on an icon name it does not know, which would take the whole panel down for a styling
    detail. So every icon in STYLE is checked against the enum once, and falls back to NONE."""
    try:
        icons = bpy.types.UILayout.bl_rna.functions["label"].parameters["icon"].enum_items
        return name if name in icons else "NONE"
    except Exception:  # noqa: BLE001 - a version with a different RNA shape must not break drawing
        return "NONE"


for _key in [k for k in STYLE if k.startswith("icon_")]:
    STYLE[_key] = _valid_icon(STYLE[_key])


def status_icon(settings):
    if settings.running:
        return STYLE["icon_running"]
    return {"PASS": STYLE["icon_pass"], "FAIL": STYLE["icon_fail"],
            "PARTIAL": STYLE["icon_partial"], "CANCELLED": STYLE["icon_cancel"],
            "REFUSED": STYLE["icon_fail"]}.get(settings.verdict, STYLE["icon_idle"])


def _wrap(context, text):
    """Split a refusal into lines that fit the SIDEBAR, not a guessed width.

    Blender does not wrap `label`, it clips - and the unbuilt-step reason is the whole message, so a fixed
    width produced "Report-fl... -loop enumerator:" in a narrow sidebar. `context.region.width` is the real
    figure, at roughly 7 px per character in this font.
    """
    width = 88
    try:
        region = getattr(context, "region", None)
        if region is not None and region.width:
            width = max(22, int(region.width / 7.0))
    except Exception:  # noqa: BLE001 - a missing region must not break drawing
        pass
    words, lines, current = (text or "").split(), [], ""
    for word in words:
        if len(current) + len(word) + 1 > width:
            if current:
                lines.append(current)
            current = word
        else:
            current = (current + " " + word).strip()
    if current:
        lines.append(current)
    return lines[:10]


class COMPLETEASSET_UL_items(bpy.types.UIList):
    """One row per registry item: tick, name, slot."""

    def draw_item(self, context, layout, data, item, icon, active_data, active_propname, index):
        if item.error:
            layout.label(text=item.name, icon=STYLE["icon_fail"])
            return
        row = layout.row(align=True)
        row.prop(item, "enabled", text="")
        label = row.row(align=True)
        label.label(text=item.name, icon=STYLE["icon_in_file"] if item.in_file else "NONE")
        right = row.row()
        right.alignment = "RIGHT"
        right.label(text=item.slot)


class COMPLETEASSET_PT_main(bpy.types.Panel):
    bl_label = STYLE["panel_run"]
    bl_idname = "COMPLETEASSET_PT_main"
    bl_space_type = "VIEW_3D"
    bl_region_type = "UI"
    bl_category = STYLE["tab"]

    def draw(self, context):
        layout = self.layout
        settings = context.window_manager.complete_asset
        if not settings.items:
            operators.populate(settings)

        self.draw_status(layout, settings)
        if not props.repo_ok():
            box = layout.box()
            box.alert = True
            box.label(text="Repository not found", icon=STYLE["icon_fail"])
            box.label(text=props.repo_root())
            box.label(text="Set it in Preferences > Add-ons")
            return

        self.draw_request(layout, settings)
        self.draw_steps(layout, settings)
        self.draw_items(layout, settings)
        self.draw_run(layout, settings)
        self.draw_gates(layout, settings)
        self.draw_evidence(layout, settings)

    # ------------------------------------------------------------------ status
    def draw_status(self, layout, settings):
        box = layout.box()
        row = box.row(align=True)
        row.label(text=settings.status or "idle", icon=status_icon(settings))
        if settings.verdict == "FAIL" and STYLE["alert_fail"]:
            row.alert = True
        if settings.gates:
            right = row.row()
            right.alignment = "RIGHT"
            right.label(text=settings.gates)

    # ------------------------------------------------------------------ what to run
    def draw_request(self, layout, settings):
        column = layout.column(align=True)
        column.label(text="Race")
        column.row(align=True).prop(settings, "race", expand=True)
        column.separator()
        column.label(text="Mode")
        column.row(align=True).prop(settings, "mode", expand=True)

        if settings.mode == "incremental":
            builds = runner.published_builds()
            box = column.box()
            row = box.row(align=True)
            if settings.from_build:
                row.prop(settings, "from_build")
            else:
                row.label(text="From newest: %s" % ("build %d" % builds[-1] if builds else "none published"),
                          icon=STYLE["icon_idle"])
            if builds:
                row.label(text="%d published" % len(builds))

        row = column.row(align=True)
        row.prop(settings, "auto_build", text="")
        sub = row.row(align=True)
        sub.enabled = not settings.auto_build
        sub.prop(settings, "build")

        row = column.row(align=True)
        row.prop(settings, "render")
        row.prop(settings, "export")
        column.prop(settings, "dry_run")

    # ------------------------------------------------------------------ which steps
    def draw_steps(self, layout, settings):
        """The step dropdown. Its entries come from steps.py, so an unbuilt step is visible WITH its reason
        rather than absent - the dropdown is the honest picture of what the pipeline can do."""
        box = layout.box()
        box.label(text="Steps", icon=STYLE["icon_step"])
        box.prop(settings, "step", text="")
        try:
            step = props.repo_module("steps").by_id(settings.step)
        except Exception as exc:  # noqa: BLE001
            box.alert = True
            box.label(text=str(exc)[:90], icon=STYLE["icon_fail"])
            return
        if not step.implemented:
            column = box.column(align=True)
            column.alert = True
            column.label(text="not built", icon=STYLE["icon_fail"])
            for line in _wrap(context, step.why_not):
                column.label(text=line)

    # ------------------------------------------------------------------ which items
    def draw_items(self, layout, settings):
        box = layout.box()
        header = box.row(align=True)
        ticked = sum(1 for row in settings.items if row.enabled)
        header.label(text="Items  %d/%d" % (ticked, len(settings.items)), icon=STYLE["icon_slot"])
        header.operator("completeasset.refresh", text="", icon="FILE_REFRESH")
        header.operator("completeasset.edit_registry", text="", icon="TEXT")
        box.template_list("COMPLETEASSET_UL_items", "", settings, "items", settings, "index",
                          rows=STYLE["rows_items"])
        row = box.row(align=True)
        row.operator("completeasset.tick_all", text="All").value = True
        row.operator("completeasset.tick_all", text="None").value = False
        if 0 <= settings.index < len(settings.items):
            current = settings.items[settings.index]
            detail = box.column(align=True)
            if current.error:
                detail.alert = True
                detail.label(text=current.error, icon=STYLE["icon_fail"])
            else:
                split = detail.split(factor=STYLE["split"], align=True)
                split.label(text="placer")
                split.label(text=current.placer)
                split = detail.split(factor=STYLE["split"], align=True)
                split.label(text="stand-off")
                split.label(text="%.3f m" % current.standoff)
                split = detail.split(factor=STYLE["split"], align=True)
                split.label(text="budget")
                split.label(text="%d quads" % current.budget)
                # `-` is what the registry prints for "no flags". Showing it is noise on nine rows out of ten.
                if current.flags and current.flags != "-":
                    detail.label(text=current.flags, icon="NONE")

    # ------------------------------------------------------------------ go
    def draw_run(self, layout, settings):
        """Three buttons, because they are three different requests and a mode radio plus one button makes the
        user assemble the request themselves."""
        row = layout.row(align=True)
        row.scale_y = 1.25
        whole = row.row(align=True)
        whole.enabled = not settings.running
        whole.operator("completeasset.run", text="Run Pipeline", icon=STYLE["icon_running"]).mode = "all"
        cancel = row.row(align=True)
        cancel.enabled = settings.running
        cancel.operator("completeasset.cancel", text="Cancel", icon=STYLE["icon_cancel"])

        row = layout.row(align=True)
        until = row.row(align=True)
        until.enabled = not settings.running
        until.operator("completeasset.run", text="To Step", icon="FF").mode = "until"
        only = row.row(align=True)
        only.enabled = not settings.running
        only.operator("completeasset.run", text="Just This Step", icon=STYLE["icon_step"]).mode = "only"
        layout.operator("completeasset.copy", text="Copy Command", icon="COPYDOWN")

    # ------------------------------------------------------------------ per-step evidence
    def draw_evidence(self, layout, settings):
        """What each step actually left behind, read from DISK.

        It lives in the main panel rather than behind the collapsed log, because it belongs next to the step
        dropdown: the loop this exists for is "pick a step, run it, look at what it wrote", and a folder is
        proof a step ran while a log line is only proof it printed something.
        """
        folders = runner.step_folders()
        if not folders:
            return
        box = layout.box()
        header = box.row(align=True)
        header.label(text="Step evidence  build %d" % runner.evidence_build(), icon=STYLE["icon_step"])
        if settings.evidence_step:
            header.operator("completeasset.open_folder", text="", icon="FILE_FOLDER").step = \
                settings.evidence_step
        grid = box.grid_flow(row_major=True, columns=STYLE["step_columns"], align=True, even_columns=True)
        for step_id, _path in folders:
            row = grid.row(align=True)
            row.operator("completeasset.step_log", text=step_id, icon=STYLE["icon_step"]).step = step_id
            row.operator("completeasset.open_folder", text="", icon="FILE_FOLDER").step = step_id
        if settings.step_tail:
            column = box.column(align=True)
            for line in settings.step_tail.splitlines()[-STYLE["step_lines"]:]:
                column.label(text=line[:110] or " ")
        else:
            box.label(text="pick a step above to see its log")

    # ------------------------------------------------------------------ what happened
    def draw_gates(self, layout, settings):
        gates = runner.parse_gates_detail(settings.gates_detail)
        if not gates:
            return
        box = layout.box()
        header = box.row(align=True)
        passed = sum(1 for _, ok, _ in gates if ok)
        header.label(text="Gates  %d/%d" % (passed, len(gates)),
                     icon=STYLE["icon_pass"] if passed == len(gates) else STYLE["icon_fail"])
        header.operator("completeasset.show_log", text="", icon="TEXT")
        for name, ok, detail in gates:
            row = box.row(align=True)
            if not ok and STYLE["alert_fail"]:
                row.alert = True
            row.label(text=name, icon=STYLE["icon_pass"] if ok else STYLE["icon_fail"])
            right = row.row()
            right.alignment = "RIGHT"
            right.label(text=detail)


class COMPLETEASSET_PT_log(bpy.types.Panel):
    bl_label = STYLE["panel_log"]
    bl_idname = "COMPLETEASSET_PT_log"
    bl_space_type = "VIEW_3D"
    bl_region_type = "UI"
    bl_category = STYLE["tab"]
    bl_options = {"DEFAULT_CLOSED"}

    def draw(self, context):
        layout = self.layout
        settings = context.window_manager.complete_asset
        column = layout.column(align=True)
        if settings.log_tail:
            for line in settings.log_tail.splitlines()[-STYLE["log_lines"]:]:
                column.label(text=line[:110] or " ")
        else:
            column.label(text="no run yet")
        layout.operator("completeasset.show_log", text="Open Run Log", icon="TEXT")


classes = (COMPLETEASSET_UL_items, COMPLETEASSET_PT_main, COMPLETEASSET_PT_log)
