"""Smoke test for the addon, run INSIDE Blender against the installed copy.

    blender -b --python-expr "import addon_utils; addon_utils.enable('complete_asset_pipeline'); import complete_asset_pipeline.selftest as t; t.main()"

It exercises the whole path the panel uses - registry -> item list -> argv -> subprocess -> log -> gates - and
ends with a real DRY run, which is the only variant that writes nothing. Run it after any change to the addon,
because a panel that draws is not the same as a run that works: `draw()` and `execute()` share no code.
"""

import time

import bpy

from . import operators, props, runner

TIMEOUT = 240


def main():
    settings = bpy.context.window_manager.complete_asset
    results = []

    def check(name, ok, detail=""):
        results.append((name, bool(ok)))
        print("  %-46s %-4s  %s" % (name, "OK" if ok else "FAIL", detail), flush=True)

    print("=" * 90, flush=True)
    print("COMPLETE ASSET ADDON - self-test", flush=True)
    print("=" * 90, flush=True)

    check("repository resolves", props.repo_ok(), props.repo_root())
    check("interpreter found", bool(runner.resolve_python()), runner.resolve_python())
    builds = runner.published_builds()
    check("published builds found", bool(builds), "%d: %s..%s" % (len(builds), builds[0], builds[-1])
          if builds else "none")

    count = operators.populate(settings, force=True)
    check("registry populated the list", count == 10, "%d rows" % count)
    named = {row.name: row for row in settings.items}
    check("a row carries its registry facts",
          named.get("Swat Helmet") is not None and named["Swat Helmet"].slot == "Helmet",
          "%s / %s" % (named["Swat Helmet"].slot, named["Swat Helmet"].placer)
          if "Swat Helmet" in named else "missing")

    # ---- the command the panel would launch, without launching it.
    for row in settings.items:
        row.enabled = row.name == "White_Shirt"
    settings.mode = "incremental"
    settings.from_build = builds[-1] if builds else 0
    settings.render = True
    settings.dry_run = False
    argv, names = runner.build_command(settings)
    check("argv names exactly the ticked item", names == ["White_Shirt"], str(names))
    check("argv fits onto the newest build", "--from" in argv, " ".join(argv[-6:]))
    check("argv ends in pipeline.py", argv[1].endswith("pipeline.py"), argv[1])

    # ---- nothing ticked must refuse BEFORE a process starts.
    for row in settings.items:
        row.enabled = False
    refused = ""
    try:
        runner.build_command(settings)
    except runner.CommandError as exc:
        refused = str(exc)
    check("an empty selection refuses", "tick at least one item" in refused, refused)

    # ---- the step catalogue: the dropdown, the argv it builds, and the refusals.
    # Ticked BEFORE the step checks, because build_command validates the item selection first and would
    # otherwise refuse for a reason that has nothing to do with steps.
    for row in settings.items:
        row.enabled = row.name == "White_Shirt"
    try:
        steplib = props.repo_module("steps")
        ids = steplib.ids()
        check("step catalogue loads", "cut" in ids and "fit" in ids, "%d steps: %s" % (len(ids), ", ".join(ids)))
        check("an unbuilt step is LISTED with its reason",
              steplib.by_id("export").implemented is False and len(steplib.by_id("export").why_not) > 60,
              steplib.by_id("export").why_not[:56] + "...")

        settings.run_mode = "only"
        settings.step = "fit"
        argv, _ = runner.build_command(settings)
        check("Just This Step puts --only in the argv", "--only" in argv, " ".join(argv[-3:]))
        settings.run_mode = "until"
        settings.step = "render"
        argv, _ = runner.build_command(settings)
        check("To Step puts --until in the argv", "--until" in argv, " ".join(argv[-3:]))

        settings.run_mode = "only"
        settings.step = "export"
        refused = ""
        try:
            runner.build_command(settings)
        except runner.CommandError as exc:
            refused = str(exc)
        check("Just This Step REFUSES an unbuilt step", "not built" in refused, refused[:56])

        settings.step = "cut"
        argv, _ = runner.build_command(settings)
        check("Just This Step accepts the now-built cut", "--only" in argv, " ".join(argv[-3:]))

        settings.step = "publish"
        refused = ""
        try:
            runner.build_command(settings)
        except runner.CommandError as exc:
            refused = str(exc)
        check("Just This Step refuses publish", "end of a full run" in refused, refused[:56])
        settings.step = "fit"
        settings.run_mode = "all"
    except Exception as exc:  # noqa: BLE001 - a failing step block must not hide the run test below
        check("step catalogue loads", False, "%s: %s" % (type(exc).__name__, exc))

    # ---- step evidence, read off the disk of the newest build that has any.
    folders = dict(runner.step_folders())
    check("step evidence folders are found on disk", bool(folders),
          "build %d: %s" % (runner.evidence_build(), ", ".join(sorted(folders)) or "none"))
    sample = folders.get("fit") or (sorted(folders.values())[0] if folders else "")
    check("a step's own log is readable", bool(runner.read_step_log(sample)),
          (runner.read_step_log(sample).strip().splitlines() or ["empty"])[-1][:60])
    check("a step records what it produced", bool(runner.step_evidence(sample)),
          "%d path(s)" % len(runner.step_evidence(sample)))

    # ---- the real thing: a dry run, all the way through the driver and back.
    settings.dry_run = True
    settings.run_mode = "all"
    for row in settings.items:
        row.enabled = row.name == "White_Shirt"
    bpy.ops.completeasset.run()
    deadline = time.time() + TIMEOUT
    while settings.running and time.time() < deadline:
        runner.poll(settings)          # background mode has no event loop, so the timer cannot fire
        time.sleep(0.5)
    check("the run finished", not settings.running, settings.status)
    check("verdict came from the driver", settings.verdict == "DRY", settings.verdict)
    check("log was tailed into the panel", bool(settings.log_tail),
          settings.log_tail.splitlines()[-1][:70] if settings.log_tail else "empty")
    text = runner.read_log()
    check("no traceback in the log", "Traceback" not in text, "clean" if "Traceback" not in text else "FAILED")
    check("the copy-command buffer is filled", settings.command.endswith("--dry-run"), settings.command[-40:])
    block = runner.load_text_block()
    check("the log loads as a Text datablock", len(block.as_string()) > 0, block.name)

    failed = [n for n, ok in results if not ok]
    print(flush=True)
    print("  %d / %d checks passed" % (len(results) - len(failed), len(results)), flush=True)
    print("ADDON_SELFTEST verdict=%s" % ("FAIL" if failed else "PASS"), flush=True)
    if failed:
        print("  FAILED: %s" % ", ".join(failed), flush=True)
    return 1 if failed else 0
