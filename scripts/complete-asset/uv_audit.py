"""IS THE UV LAYOUT USABLE: face-level islands, texel density, and where both fail.

    blender -b <blend> --python scripts/complete-asset/uv_audit.py -- \
        --item "Swat Armour" [--source "Swat Armour_source"] [--tex 2048] [--worst 8]

WHY THIS EXISTS. `scripts/blender/measure_uv_islands.py` reports a layout as 2285 islands for 1540
faces while also reporting that only 20.4% of edges are seams, and those two numbers cannot both
describe the same layout: cutting a connected surface into 2285 pieces needs at least 2284 cut edges.
Its island count unions LOOPS along edges that match, so any loop that is not an endpoint of a matching
edge stays its own group - it counts loop groups, not islands. On a garment whose faces meet at under
two matching edges apiece the graph is subcritical and every group is tiny, which is what it reported.

So this measures the two things that answer the actual question, neither of which the loop count can:

  ISLANDS  - union over FACES that share an edge whose UVs match at both ends. That is the definition,
             and a face is joined to its neighbour exactly when a rasteriser interpolates across it.
  DENSITY  - texels per metre per face. An island narrower than a few texels cannot carry a colour at
             all, and mipmapping averages the padding around it into the surface. That is the dark spot.

The item's AUTHORED source is measured with the same code as the control. Its own atlas produced the
garment's look, so its density is the answer the retopo has to approach; a retopo number on its own says
nothing about whether it is good enough.
"""

import os
import sys

import bpy
from mathutils import Vector


def say(message=""):
    print(message, flush=True)


def slug(name):
    bare = name.strip()
    for prefix in ("Swat ", "Camo "):
        if bare.lower().startswith(prefix.lower()):
            bare = bare[len(prefix):]
            break
    return "".join(ch if ch.isalnum() else "-" for ch in bare.lower()).strip("-")


def arguments(argv):
    box = {"item": "Swat Armour", "source": "", "tex": "2048", "worst": "8"}
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    return box


def uv_polygons(mesh):
    layer = mesh.uv_layers.active
    if layer is None:
        return []
    data = layer.data
    return [[(data[loop].uv[0], data[loop].uv[1]) for loop in poly.loop_indices]
            for poly in mesh.polygons]


def edge_table(mesh):
    """edge key -> face indices, and how many edges have exactly one face (split vertices)."""
    faces_of_edge = {}
    for poly in mesh.polygons:
        vertices = list(poly.vertices)
        for i in range(len(vertices)):
            key = (min(vertices[i], vertices[(i + 1) % len(vertices)]),
                   max(vertices[i], vertices[(i + 1) % len(vertices)]))
            faces_of_edge.setdefault(key, []).append(poly.index)
    boundary = sum(1 for faces in faces_of_edge.values() if len(faces) < 2)
    return faces_of_edge, boundary


def face_islands(mesh, uvs):
    """Islands by the only definition that matters: faces joined across a matching edge."""
    loop_of = []
    for poly in mesh.polygons:
        loop_of.append({mesh.loops[li].vertex_index: li for li in poly.loop_indices})
    faces_of_edge, boundary = edge_table(mesh)

    parent = list(range(len(mesh.polygons)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    def union(a, b):
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[rb] = ra

    seams = 0
    matched = 0
    for (v0, v1), faces in faces_of_edge.items():
        if len(faces) < 2:
            continue
        a, b = faces[0], faces[1]
        la0, la1 = loop_of[a].get(v0), loop_of[a].get(v1)
        lb0, lb1 = loop_of[b].get(v0), loop_of[b].get(v1)
        if None in (la0, la1, lb0, lb1):
            continue
        ua0 = uv_of(mesh, a, la0)
        ua1 = uv_of(mesh, a, la1)
        ub0 = uv_of(mesh, b, lb0)
        ub1 = uv_of(mesh, b, lb1)
        same = (abs(ua0[0] - ub0[0]) < 1e-6 and abs(ua0[1] - ub0[1]) < 1e-6
                and abs(ua1[0] - ub1[0]) < 1e-6 and abs(ua1[1] - ub1[1]) < 1e-6)
        if same:
            matched += 1
            union(a, b)
        else:
            seams += 1
    groups = {}
    for index in parent:
        groups.setdefault(find(index), []).append(index)
    ordered = sorted(groups.values(), key=len, reverse=True)
    return ordered, seams, matched, boundary


def uv_of(mesh, face, loop):
    layer = mesh.uv_layers.active
    return layer.data[loop].uv


def uv_area(poly):
    total = 0.0
    for slot in range(len(poly)):
        u1, v1 = poly[slot]
        u2, v2 = poly[(slot + 1) % len(poly)]
        total += u1 * v2 - u2 * v1
    return abs(total) * 0.5


def face_rows(mesh, uvs, tex):
    """One row per face: 3D area, UV area, texels per metre, centre."""
    rows = []
    for index, poly in enumerate(mesh.polygons):
        points = [mesh.vertices[v].co for v in poly.vertices]
        area3d = 0.0
        for slot in range(1, len(points) - 1):
            area3d += (points[slot] - points[0]).cross(points[slot + 1] - points[0]).length * 0.5
        area_uv = uv_area(uvs[index])
        if area3d < 1e-12 or area_uv < 1e-12:
            continue
        density = (area_uv / area3d) ** 0.5 * tex
        centre = sum(points, Vector()) / len(points)
        across = (area_uv * tex * tex) ** 0.5
        rows.append({"face": index, "area3d": area3d, "area_uv": area_uv,
                     "density": density, "across": across, "centre": centre})
    return rows


def percent(values, fraction):
    if not values:
        return 0.0
    return values[min(len(values) - 1, int(len(values) * fraction))]


def audit(label, obj, tex, worst):
    mesh = obj.data
    uvs = uv_polygons(mesh)
    if not uvs:
        say("UV_AUDIT %-24s NO UV LAYER" % label)
        return None
    groups, seams, matched, boundary = face_islands(mesh, uvs)
    rows = face_rows(mesh, uvs, tex)
    if not rows:
        say("UV_AUDIT %-24s no measurable faces" % label)
        return None

    sizes = [len(group) for group in groups]
    faces = len(mesh.polygons)
    densities = sorted(row["density"] for row in rows)
    across = sorted(row["across"] for row in rows)
    area3d = sum(row["area3d"] for row in rows)
    area_uv = sum(row["area_uv"] for row in rows)
    big = sizes[0] if sizes else 0
    area_of = {row["face"]: row["area3d"] for row in rows}
    tiny_faces = sum(len(group) for group in groups if len(group) <= 2)
    tiny_area = sum(area_of.get(face, 0.0) for group in groups if len(group) <= 2 for face in group)

    say("UV_AUDIT %-24s faces=%-5d islands=%-4d largest=%-5d (%4.1f%% of faces) median=%-3d"
        % (label, faces, len(sizes), big, 100.0 * big / faces,
           sizes[len(sizes) // 2] if sizes else 0))
    say("UV_AUDIT %-24s matched_edges=%-5d seam_edges=%-4d boundary_edges=%-4d splits=%.1f%%"
        % (label, matched, seams, boundary,
           100.0 * boundary / max(1, matched + seams + boundary)))
    say("UV_AUDIT %-24s uv_area=%.3f texels_per_face_p50=%.0f density_tex_per_m p05=%.0f "
        "p50=%.0f p95=%.0f spread=%.1fx"
        % (label, area_uv, percent(across, 0.5), percent(densities, 0.05),
           percent(densities, 0.5), percent(densities, 0.95),
           percent(densities, 0.95) / max(1e-6, percent(densities, 0.05))))
    say("UV_AUDIT %-24s faces_under_4_texels_across=%d (%.1f%%) under_8=%d (%.1f%%)"
        % (label, sum(1 for a in across if a < 4.0), 100.0 * sum(1 for a in across if a < 4.0) / faces,
           sum(1 for a in across if a < 8.0), 100.0 * sum(1 for a in across if a < 8.0) / faces))

    median = percent(densities, 0.5)
    for row in sorted(rows, key=lambda r: r["density"])[:worst]:
        c = row["centre"]
        say("UV_STARVED %-10s face=%-4d across_texels=%5.1f density=%.0f (%.0f%% of median) "
            "at=(%+.3f,%+.3f,%+.3f)"
            % (label, row["face"], row["across"], row["density"],
               100.0 * row["density"] / max(1e-6, median), c.x, c.y, c.z))

    # The collar is a height band, so a band table says whether the complaint is localised or uniform.
    low = min(row["centre"].z for row in rows)
    high = max(row["centre"].z for row in rows)
    for step in range(8):
        bottom = low + (high - low) * step / 8.0
        top = low + (high - low) * (step + 1) / 8.0
        band = [row for row in rows if bottom <= row["centre"].z < top]
        if not band:
            continue
        values = sorted(row["density"] for row in band)
        say("UV_BAND %-10s z=%.3f..%.3f faces=%-4d median_density=%.0f min=%.0f under_half=%d"
            % (label, bottom, top, len(band), percent(values, 0.5), values[0],
               sum(1 for v in values if v < median * 0.5)))

    # Islands too small to hold a colour: the ones padding cannot save.
    say("UV_AUDIT %-24s islands_of_1_or_2_faces=%d (%.1f%% of islands) carrying %.4f m2 (%.1f%%)"
        % (label, len([s for s in sizes if s <= 2]),
           100.0 * len([s for s in sizes if s <= 2]) / max(1, len(sizes)),
           tiny_area, 100.0 * tiny_area / max(1e-9, area3d)))
    return {"islands": len(sizes), "median_density": median, "area3d": area3d,
            "tiny_faces": tiny_faces}


def main(argv):
    box = arguments(argv)
    tex = int(box["tex"])
    worst = int(box["worst"])
    if box.get("blend"):
        bpy.ops.wm.open_mainfile(filepath=os.path.abspath(box["blend"]))
    item = bpy.data.objects.get(box["item"])
    if item is None:
        say("UV_AUDIT_FAIL no object %r; meshes are %s"
            % (box["item"], ", ".join(o.name for o in bpy.data.objects if o.type == "MESH")))
        return
    audit(item.name, item, tex, worst)
    source = bpy.data.objects.get(box["source"]) if box["source"] else None
    if source is not None:
        say("")
        audit(source.name, source, tex, worst)
    say("UV_AUDIT_DONE")


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
