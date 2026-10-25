import os, sys
import bpy
REPO = r"A:\Zombera"
sys.path.insert(0, os.path.join(REPO, "scripts", "complete-asset"))
import cut_report
bpy.ops.wm.open_mainfile(filepath=r"A:\Zombera\clothes-fit\rebuild\armour-shell2.blend")
obj = bpy.data.objects.get("Swat Armour_Rebuild")
m = obj.matrix_world
points = [m @ v.co for v in obj.data.vertices]
polys = [list(p.vertices) for p in obj.data.polygons]
areas = [cut_report.polygon_area(points, f) for f in polys]
surface = sum(areas)
enclosed = cut_report.enclosed_faces(points, polys)
print("ENCLOSED_SURVEY")
for comp in cut_report.surface_components(polys):
    share = sum(1 for f in comp if enclosed[f]) / float(len(comp))
    area = sum(areas[f] for f in comp)
    if share >= 0.55:
        verts = {v for f in comp for v in polys[f]}
        cz = sum(points[v].z for v in verts) / len(verts)
        cx = sum(points[v].x for v in verts) / len(verts)
        print("COMP faces=%4d share=%.2f area=%.4f (%.1f%% of surface) centre=(%.3f, %.3f) -> FILL?"
              % (len(comp), share, area, 100.0 * area / surface, cx, cz))
print("DONE")
