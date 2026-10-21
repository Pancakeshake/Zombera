"""Why did the padded-texture swap report success but change nothing?

MEASURED PROBLEM. `apply_padded` repoints each baked image, calls `img.reload()` and `img.pack()`, and
reports `swapped 4 channels`. But `image_darkness` reads IDENTICAL numbers before and after:

    before-pad Nurse_basecolor_2048.png  p50=0.0000  black_frac=0.580
    after-pad  Nurse_basecolor_2048.png  p50=0.0000  black_frac=0.580

Independently measured, the two files on disk genuinely differ: the unpadded basecolor is 58% black with
p50 0.000, the padded one 11% black with p50 0.234. So the swap either did not repoint the image, or
Blender kept serving the already-packed buffer.

This script establishes which, by comparing:
  * the same file loaded fresh (a true read from disk)
  * the image as it exists in the ARP .blend
  * the image after the exact swap sequence apply_padded performs
and printing filepath / packed / source / pixel statistics at each step.

Usage: blender --background --python diag-padded-swap.py -- <blend> <padded_dir>
"""
import sys

import bpy
import numpy as np

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
BLEND, PADDED = args[0], args[1]
NAME = "Nurse_basecolor_2048.png"


def lum(img):
    a = np.array(img.pixels[:], dtype=np.float32)
    a = a.reshape(-1, 4)[:, :3].mean(axis=1)
    return float(np.percentile(a, 50)), float((a < 0.02).mean())


def state(img, tag):
    packed = img.packed_file is not None
    try:
        p50, black = lum(img)
    except Exception as exc:  # noqa: BLE001
        p50, black = -1.0, -1.0
        print("DG %-22s pixel read FAILED: %s" % (tag, exc))
    print("DG %-22s fp=%s packed=%s source=%s p50=%.4f black=%.3f"
          % (tag, (img.filepath or "<none>")[-46:], packed, img.source, p50, black))


# 1. fresh loads, straight off disk - the ground truth
for tag, path in (("fresh/unpadded", r"A:\Zombera\artifacts\pipeline\Nurse_basecolor_2048.png"),
                  ("fresh/padded", PADDED + "\\" + NAME)):
    try:
        img = bpy.data.images.load(path)
        state(img, tag)
        bpy.data.images.remove(img)
    except Exception as exc:  # noqa: BLE001
        print("DG %-22s LOAD FAILED: %s" % (tag, exc))

# 2. the image as it lives in the ARP blend
bpy.ops.wm.open_mainfile(filepath=BLEND)
img = bpy.data.images.get(NAME)
if img is None:
    print("DG image %r NOT FOUND in %s" % (NAME, BLEND))
    print("DG images present: %s" % [i.name for i in bpy.data.images if i.name.startswith("Nurse")])
    raise SystemExit(0)
state(img, "in-blend")

# 3. replay the swap exactly as apply_padded does it
path = PADDED + "\\" + NAME
img.filepath = path
img.filepath_raw = path
print("DG after repoint: filepath=%s" % img.filepath)
try:
    img.reload()
    print("DG reload() ok")
except Exception as exc:  # noqa: BLE001
    print("DG reload() FAILED: %s" % exc)
state(img, "after-reload")

try:
    img.pack()
    print("DG pack() ok")
except Exception as exc:  # noqa: BLE001
    print("DG pack() FAILED: %s" % exc)
state(img, "after-pack")

# 4. the fix candidate: drop the cached pixels, then re-read
try:
    img.unpack(method="REMOVE")
    print("DG unpack(REMOVE) ok")
except Exception as exc:  # noqa: BLE001
    print("DG unpack FAILED: %s" % exc)
try:
    img.reload()
except Exception as exc:  # noqa: BLE001
    print("DG second reload FAILED: %s" % exc)
state(img, "after-unpack+reload")

print("DONE_DG")
