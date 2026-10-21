import bpy, sys
args = sys.argv[sys.argv.index("--")+1:]
name = args[0]
o = bpy.data.objects[name]
mw = o.matrix_world
me = o.data
pts = [mw @ v.co for v in me.vertices]
zmin = min(p.z for p in pts); zmax = max(p.z for p in pts)
print("PROBE %s z %.4f .. %.4f" % (name, zmin, zmax))
band = [p for p in pts if p.z <= zmin + 0.012]
print("PROBE vertices within 12mm of the bottom: %d" % len(band))
fl = [(mw @ ply.center).z for ply in me.polygons if (mw.to_3x3() @ ply.normal).z < -0.5]
print("PROBE downward faces: %d, lowest centre %.4f, count below z 0.02: %d"
      % (len(fl), min(fl) if fl else 9, sum(1 for z in fl if z < 0.02)))
import collections
c = collections.Counter()
for p in pts:
    c[round(p.z,2)] += 1
print("PROBE z histogram: %s" % ", ".join("%.2f:%d" % (k, c[k]) for k in sorted(c)))
