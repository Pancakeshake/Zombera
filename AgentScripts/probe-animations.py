"""Report the animation data in a .blend, so "play the animation" has something to play.

A rig with no action and no NLA strip has nothing to evaluate, and a garment judged only in its rest pose
tells you nothing about whether the WEIGHTS are right - cloth that fits perfectly standing still can tear
the moment a shoulder rotates. This lists every action, which object it belongs to, its frame range and how
many bone channels it drives, plus whether any armature has an active action or NLA strips.

Usage:
    blender --background --factory-startup --python probe_animations.py -- <file.blend>
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <file.blend>")

bpy.ops.wm.open_mainfile(filepath=args[0])
def action_fcurves(act):
    """Blender 4.4+ moved fcurves into layered 'slots'; legacy `.fcurves` is empty for those.

    Reading only `.fcurves` reports a modern action as having zero channels - which reads as "this action
    animates nothing" when it in fact animates everything.
    """
    direct = list(getattr(act, "fcurves", []) or [])
    if direct:
        return direct
    out = []
    for layer in getattr(act, "layers", []) or []:
        for strip in getattr(layer, "strips", []) or []:
            bags = []
            try:
                bags = list(strip.channelbags)
            except AttributeError:
                pass
            for bag in bags:
                out.extend(list(getattr(bag, "fcurves", []) or []))
    return out


def action_range(act, fcurves):
    for attr in ("frame_range", "curve_frame_range"):
        rng = getattr(act, attr, None)
        if rng is not None and len(rng) == 2:
            return rng[0], rng[1]
    if fcurves:
        return (min(fc.range()[0] for fc in fcurves), max(fc.range()[1] for fc in fcurves))
    return (0.0, 0.0)


print("ANIM file=%s" % args[0])
print("ANIM actions in file: %d" % len(bpy.data.actions))

for act in sorted(bpy.data.actions, key=lambda a: a.name):
    users = [o.name for o in bpy.data.objects
             if o.animation_data and o.animation_data.action == act]
    fcurves = action_fcurves(act)
    lo, hi = action_range(act, fcurves)
    groups = len(getattr(act, "groups", []) or [])
    # Bone channels are object-level paths; report the distinct bones touched.
    bones = sorted({fc.data_path.split('"')[1] for fc in fcurves
                    if 'pose.bones' in fc.data_path and '"' in fc.data_path})
    print("ANIM   %-34s frames %.0f..%.0f  fcurves=%-5d groups=%-4d bones=%d  users=%s"
          % (act.name, lo, hi, len(fcurves), groups, len(bones), users or "-"))
    if bones[:6]:
        print("ANIM     e.g. %s" % ", ".join(bones[:6]))

print("ANIM --- animation_data per object ---")
found = False
for o in bpy.data.objects:
    ad = o.animation_data
    if ad is None:
        continue
    found = True
    strips = []
    if ad.nla_tracks:
        for tr in ad.nla_tracks:
            for st in tr.strips:
                strips.append("%s[%s %.0f..%.0f]" % (tr.name, st.action.name if st.action else "-",
                                                     st.frame_start, st.frame_end))
    print("ANIM   %-30s action=%s  nla=%s"
          % (o.name, ad.action.name if ad.action else "-", strips or "-"))
if not found:
    print("ANIM   no object carries animation data")
print("DONE_ANIM")
