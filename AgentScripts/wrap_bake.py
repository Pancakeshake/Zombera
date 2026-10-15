"""One-off structural fix for qr_bake_textures.py: move the deferral block to the END and wrap the
body in main(), so deferring is a plain return instead of SystemExit (which killed Blender outright).

Mechanical - the 250-line body is re-indented programmatically, never retyped.
"""
import io

PATH = r"A:\Zombera\scripts\blender\qr_bake_textures.py"

with io.open(PATH, "r", encoding="utf-8") as handle:
    text = handle.read()

marker = "# ---- Defer in GUI mode"
defer_idx = text.index(marker)
body_start_idx = text.index("\nbpy.ops.wm.open_mainfile(filepath=SRC)")

head = text[:defer_idx].rstrip()          # imports + arg parsing
body = text[body_start_idx:].rstrip()     # everything from open_mainfile to the end

indented = "\n".join(("    " + ln) if ln.strip() else ln for ln in body.split("\n"))
indented = indented.rstrip()

tail = '''

# ---- Defer in GUI mode -------------------------------------------------------------------------
# MEASURED: in GUI mode a --python script runs BEFORE the window finishes initialising, so the first
# context-sensitive operator dies with
#     RuntimeError: Operator bpy.ops.object.mode_set.poll() Context missing active object
# That does not happen under --background, which is why the earlier background bakes worked and the GUI
# one failed.
#
# The deferral MUST return rather than raise: raise SystemExit(0) propagated out of the script and quit
# the whole Blender process before the timer could fire. Re-entering the file with runpy, guarded by an
# env flag set inside the callback, keeps this idempotent - the re-entered run sees the flag and runs
# main() directly.
_RERUN_ENV = "_QR_BAKE_RERUNNING"


def _rerun():
    import runpy
    os.environ[_RERUN_ENV] = "1"
    try:
        runpy.run_path(os.path.abspath(__file__), run_name="__main__")
    except Exception:  # noqa: BLE001
        import traceback
        print("deferred run FAILED:\\n%s" % traceback.format_exc())


if not bpy.app.background and os.environ.get(_RERUN_ENV) != "1":
    print("GUI mode: deferring to the first timer tick so the context is ready")
    bpy.app.timers.register(_rerun, first_interval=0.5)
else:
    main()
'''

out = head + "\n\n\ndef main():\n" + indented + "\n" + tail

with io.open(PATH, "w", encoding="utf-8") as handle:
    handle.write(out)

print("rewrote %s" % PATH)
print("total lines: %d" % (out.count("\n") + 1))
print("--- def main() line ---")
for i, ln in enumerate(out.split("\n"), 1):
    if ln.startswith("def main():"):
        print("  line %d: %s" % (i, ln))
for i, ln in enumerate(out.split("\n"), 1):
    if ln.startswith("if not bpy.app.background"):
        print("  defer at line %d" % i)
