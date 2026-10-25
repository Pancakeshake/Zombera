"""Open a CLOSED legwear shell's ankles: delete the downward-facing cap at the bottom of each leg.

WHY THE CUT CANNOT DO THIS. `cut_transfer.py` removes SEALING PATCHES - the fill a Quad Remesher leaves across
an opening the authored mesh had. A trouser authored as a closed shell has no opening at all: measured on
build 225, Police_Pants cut to `openings_before=0 openings_after=4` with `found=waist missing=leg,leg`, and the
two ankle ends rendered as solid caps. There was no patch for the cut's rule to recognise.

THE RULE, MEASURED ON THAT CUT MESH. Split the mesh at its own centre x. On each side take the LOWEST face
centre as that leg's floor, then delete the connected patch of downward-facing faces (normal.z <= -0.5) whose
centres lie within BAND_FRACTION of the garment's height above that floor. On build 225's
`cut-police-pants.blend`: height 0.95172 m; each ankle cap is a 7-face component with normal.z -0.585..-0.980,
centre z_frac 0.0104..0.0520. The next downward-facing patch on the same side starts at z_frac 0.1193, so a
0.07 band (0.0666 m here) sits 1.35x above the cap's top and 1.7x below that next patch. The band is a fraction
of the mesh's own height, never a metre constant, and the script prints the metres it resolved.

A cap is only deleted when its patch is CLOSED (every edge has two faces). An already-open leg has a boundary
rim at the bottom, so its lowest downward faces touch one-face edges and are left alone. The pipeline also only
calls this when the openings probe reports a missing `leg`, which is why Denim/Gym/Leather are never touched.

    blender --background <cut.blend> --python AgentScripts\\open_leg_ends.py -- --object Police_Pants \
        [--write] [--out legends.blend]
"""
import argparse
import sys

import bmesh
import bpy

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser()
parser.add_argument("--object", required=True)
parser.add_argument("--band-fraction", type=float, default=0.07,
                    help="cap band as a fraction of garment height (measured: 0.07, see the header)")
parser.add_argument("--cap-normal-z", type=float, default=-0.5, help="a cap face points down by at least this")
parser.add_argument("--write", action="store_true")
parser.add_argument("--out", default="")
opt = parser.parse_args(argv)

obj = bpy.data.objects.get(opt.object)
if obj is None or obj.type != "MESH":
    raise SystemExit("no mesh %r" % opt.object)

bm = bmesh.new()
bm.from_mesh(obj.data)
bm.faces.ensure_lookup_table()
bm.verts.ensure_lookup_table()
bm.normal_update()


def component(seed, allowed):
    """The face patch reachable from `seed` through shared edges, restricted to `allowed`."""
    group, seen, stack = [], {seed.index}, [seed]
    while stack:
        face = stack.pop()
        group.append(face)
        for edge in face.edges:
            for other in edge.link_faces:
                if other.index in allowed and other.index not in seen:
                    seen.add(other.index)
                    stack.append(other)
    return group


def centre(face):
    return face.calc_center_median()


zs = [v.co.z for v in bm.verts]
xs = [v.co.x for v in bm.verts]
zmin, zmax = min(zs), max(zs)
height = max(zmax - zmin, 1e-9)
centre_x = (min(xs) + max(xs)) * 0.5
band = height * opt.band_fraction
print("OBJECT %s  %d faces  height=%.5f m  band=%.5f m  centre_x=%.5f"
      % (obj.name, len(bm.faces), height, band, centre_x))

doomed = []
for side, label in ((-1, "left"), (1, "right")):
    faces = [f for f in bm.faces if (centre(f).x - centre_x) * side > 0]
    if not faces:
        print("LEG|%s|side=%s|action=skip|why=no faces on this side" % (obj.name, label))
        continue
    floor = min(centre(f).z for f in faces)
    allowed = {f.index for f in faces
               if centre(f).z <= floor + band and f.normal.z <= opt.cap_normal_z}
    if not allowed:
        print("LEG|%s|side=%s|floor_z=%.5f|action=skip|why=no downward cap in band" % (obj.name, label, floor))
        continue
    lowest = min((f for f in bm.faces if f.index in allowed), key=lambda f: centre(f).z)
    patch = component(lowest, allowed)
    closed = all(len(edge.link_faces) == 2 for face in patch for edge in face.edges)
    patch_z = [centre(f).z for f in patch]
    print("LEG|%s|side=%s|floor_z=%.5f|band_m=%.5f|cap_faces=%d|cap_z=%.5f..%.5f|cap_zfrac=%.4f..%.4f"
          "|closed=%s|action=%s"
          % (obj.name, label, floor, band, len(patch), min(patch_z), max(patch_z),
             (min(patch_z) - zmin) / height, (max(patch_z) - zmin) / height,
             "yes" if closed else "no", "delete" if closed else "skip"))
    if closed:
        doomed.extend(patch)

deleted = 0
if doomed and opt.write:
    bmesh.ops.delete(bm, geom=doomed, context="FACES")
    bm.to_mesh(obj.data)
    obj.data.update()
    deleted = len(doomed)

bm.free()
bm = bmesh.new()
bm.from_mesh(obj.data)
bm.verts.ensure_lookup_table()
border = [e for e in bm.edges if len(e.link_faces) == 1]
print("OPEN_LEG_ENDS|%s|deleted=%d|boundary_edges=%d" % (obj.name, deleted, len(border)))
if opt.write and deleted:
    bm.to_mesh(obj.data)
    if opt.out:
        bpy.ops.wm.save_as_mainfile(filepath=opt.out)
        print("SAVED %s" % opt.out)
    else:
        bpy.ops.wm.save_mainfile()
        print("SAVED %s" % bpy.data.filepath)
bm.free()
