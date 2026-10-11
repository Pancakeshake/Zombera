"""Headless dispatcher for the Zombera pavement texture pack.

Blender's --python argument runs a script with __file__ undefined, so the
pavement modules cannot be imported by relative path from the invoked file. This
runner reconstructs the directory itself and puts it on sys.path, which is the
same trick scripts/blender/ScanFbxNodes.py gets for free by being standalone.

Blender is NOT required - the generators are pure Python and write their own
PNGs (see paver_lib.write_png). Blender is used as the host because that is the
established pattern in this repo, and because having bpy loaded means a preview
render can be added without a second toolchain.

Run (the documented repo convention; note PowerShell 5.1 is the only shell here,
so `powershell` rather than `pwsh`):

    & "C:\\Program Files\\Blender Foundation\\Blender 5.1\\blender.exe" `
        --background --factory-startup --python scripts/pavement/run_builders.py `
        -- --builder sidewalk --out A:\\Zombera\\artifacts\\pavement

Or with any plain Python 3:

    python scripts/pavement/run_builders.py --builder sidewalk --out <dir>
"""

import argparse
import os
import sys
import traceback

_THIS = os.path.dirname(os.path.abspath(__file__))
if _THIS not in sys.path:
    sys.path.insert(0, _THIS)


def _split_argv():
    """Everything after a bare '--' is ours; the rest belongs to Blender."""
    argv = sys.argv
    if "--" in argv:
        return argv[argv.index("--") + 1:]
    # Under plain python there is no Blender argument block to skip.
    return argv[1:]


# One table, not a naming convention. `--builder all` used to expand to a fixed
# list containing "curb", whose module was never written - so the whole pack
# failed with ModuleNotFoundError on a builder nobody had asked for. Everything
# that exists is registered here, and "all" means exactly these keys.
BUILDERS = {
    "sidewalk": "build_sidewalk_slab",
    "manhole": "build_manhole",
    "drains": "build_drains",
}


def main():
    ap = argparse.ArgumentParser(prog="run_builders")
    ap.add_argument("--builder", required=True,
                    choices=sorted(BUILDERS) + ["all"])
    ap.add_argument("--out", default=r"A:\Zombera\artifacts\pavement\textures")
    ap.add_argument("--size", type=int, default=2048)
    args = ap.parse_args(_split_argv())

    os.makedirs(args.out, exist_ok=True)
    wanted = sorted(BUILDERS) if args.builder == "all" else [args.builder]

    failures = []
    for name in wanted:
        module_name = BUILDERS[name]
        out_dir = os.path.join(args.out, name)
        print("=== BUILDER %s -> %s ===" % (name, out_dir))
        try:
            module = __import__(module_name)
            module.build(out_dir, size=args.size)
        except Exception:
            # Reported and carried, not swallowed: a silent skip here is how a
            # pack ships missing one of its sets and nobody notices until a
            # sidewalk renders untextured.
            failures.append(name)
            print("BUILDER_FAILED %s" % name)
            traceback.print_exc()

    if failures:
        print("PAVEMENT_PACK_FAILED=%s" % ",".join(failures))
        raise SystemExit(1)
    print("PAVEMENT_PACK_DONE")


if __name__ == "__main__":
    main()
