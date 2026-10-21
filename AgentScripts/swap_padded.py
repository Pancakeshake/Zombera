"""Rename objects in a padded blend and save it where the pipeline looks.

    blender -b <in.blend> --python AgentScripts/swap_padded.py -- \
        --out <out.blend> --rename "Swat_Shirt:Swat Armour,Swat_Shirt_source:Swat Armour_source"

The master stores the SWAT armour as `Swat_Shirt`, the registry calls it `Swat Armour`, and the cut matches objects by
EXACT name - so a regenerated blend has to be renamed on the way in or `cut` reports "source=None retopo=None" and
skips the item as if it had no geometry.
"""

import sys

import bpy


def say(message=""):
    print(message, flush=True)


def main(argv):
    out, pairs = "", []
    i = 0
    while i < len(argv):
        if argv[i] == "--out" and i + 1 < len(argv):
            out = argv[i + 1]
            i += 2
        elif argv[i] == "--rename" and i + 1 < len(argv):
            for part in argv[i + 1].split(","):
                if ":" in part:
                    old, new = part.split(":", 1)
                    pairs.append((old.strip(), new.strip()))
            i += 2
        else:
            i += 1
    for old, new in pairs:
        obj = bpy.data.objects.get(old)
        if obj is None:
            say("SWAP_SKIP %r not in this file" % old)
            continue
        data = obj.data
        obj.name = new
        if data is not None and data.users == 1:
            data.name = new
        say("SWAP %-22s -> %-22s verts=%d" % (old, new, len(data.vertices) if data else 0))
    if not out:
        say("SWAP_FAIL no --out")
        return
    bpy.ops.wm.save_as_mainfile(filepath=out)
    say("SWAP_SAVED %s" % out)


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
