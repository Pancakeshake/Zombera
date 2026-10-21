"""Find the ARP axis/scale combination that matches the reference asset Unity already renders correctly.

THE TARGET, measured from `Nurse_Zombie.fbx` - the model the game currently shows upright:

    UpAxis = 1 (Y)      geometry TALL ALONG Y      UnitScaleFactor = 1.0

Two ARP exports were measured and neither matches:

    arp_export_bake_axis_convert = False   UpAxis=1 (Y), geometry TALL ALONG Z, unit=1.0
                                           -> axes MISMATCH: Unity applies no correction to Z-up data,
                                              so the character arrives lying down / rotated
    arp_export_bake_axis_convert = True    UpAxis=2 (Z), geometry TALL ALONG Z, unit=100.0
                                           -> axes consistent, but Unity honours useFileUnits=1 and
                                              divides by 100, so the model is 100x too small

Both are wrong in different ways, so the answer is a THIRD combination. Candidates that could produce
Y-up geometry with unit scale 1:

  A. axis-bake on  + arp_units_x100 on    (the x100 flag may be what the axis-bake path expects)
  B. axis-bake on  + arp_global_scale ... (tested via arp_global_scale)
  C. axis-bake off + arp_units_x100 on

Rather than reason about which, this exports each and MEASURES the result with the FBX decoders, so the
answer comes from the file.

Usage: blender --factory-startup <rigged.blend> --python arp-axis-matrix-test.py -- <outdir>
"""
import contextlib
import itertools
import os
import subprocess
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
OUTDIR = args[0] if args else os.path.join(os.environ.get("TEMP", "."), "arp-axis-matrix")
os.makedirs(OUTDIR, exist_ok=True)

REPO = r"A:\Zombera"
DECODER = os.path.join(REPO, "scripts", "blender", "fbx-geometry-axis.py")


@contextlib.contextmanager
def ui_context():
    wm = bpy.context.window_manager
    window = bpy.context.window or (wm.windows[0] if len(wm.windows) else None)
    screen = window.screen
    area = next((a for a in screen.areas if a.type == "VIEW_3D"), screen.areas[0])
    region = next((r for r in area.regions if r.type == "WINDOW"), area.regions[0])
    with bpy.context.temp_override(window=window, screen=screen, area=area, region=region):
        yield


def log(m):
    print("[axm] %s" % m, flush=True)
    sys.stdout.flush()


if not bpy.data.filepath:
    raise SystemExit("pass the rigged .blend as a launch argument")

scn = bpy.context.scene
body = bpy.data.objects.get("Nurse")
rig = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
if body is None or rig is None:
    raise SystemExit("need 'Nurse' mesh and an armature")

for o in bpy.context.view_layer.objects:
    o.select_set(False)
body.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig

SCALE_OPTS = ["FBX_SCALE_NONE", "FBX_SCALE_ALL"]
for use_axis_bake, use_x100, scale_opt in itertools.product((True, False), (True, False), SCALE_OPTS):
    label = "axis%d_x100%d_%s" % (int(use_axis_bake), int(use_x100), scale_opt.replace("FBX_SCALE_", ""))
    for key, val in (("arp_export_rig_type", "HUMANOID"), ("arp_engine_type", "UNITY"),
                     ("arp_export_twist", False), ("arp_bake_anim", False),
                     ("arp_export_bake_axis_convert", use_axis_bake),
                     ("arp_units_x100", use_x100),
                     ("arp_apply_mods", True)):
        if hasattr(scn, key):
            setattr(scn, key, val)
    if hasattr(scn, "arp_apply_scale_options"):
        setattr(scn, "arp_apply_scale_options", scale_opt)

    out = os.path.join(OUTDIR, "nurse_%s.fbx" % label)
    scn.arp_ge_fp = os.path.abspath(out)
    try:
        with ui_context():
            r = bpy.ops.arp.arp_export_fbx_panel(filepath=os.path.abspath(out), quick_export=True)
        log("%-28s export %s  %.2f MB" % (label, r, os.path.getsize(out) / 1024 / 1024
                                          if os.path.exists(out) else 0))
    except Exception as exc:  # noqa: BLE001
        log("%-28s EXPORT FAILED: %s" % (label, exc))
        continue

    # Measure the file with the decoders - the verdict has to come from the bytes, not from ARP.
    try:
        out_txt = subprocess.run([sys.executable, DECODER, out], capture_output=True,
                                 text=True, timeout=180).stdout
    except Exception as exc:  # noqa: BLE001
        log("%-28s decode failed: %s" % (label, exc))
        continue
    for line in out_txt.splitlines():
        line = line.strip()
        if line.startswith(("vertices=", "declared", "->")):
            log("    %-24s %s" % (label[:24], line))

log("outputs in %s" % OUTDIR)
log("DONE_AXM")
