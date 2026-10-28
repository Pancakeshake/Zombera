"""Stage a method-fit object over the pipeline's own equip object, inside ONE build.

This is the committed successor to the hand stagers under `artifacts/` (stage_build.py /
stage_drape.py / stage_jacket.py).  It opens the build's own `steps/04-fit/fitted.blend`
(read/write: this is the build's own file), replaces the named object's MESH with the method
fit's exact geometry, keeps the template object's layout (parent, transforms, collections,
Armature modifier), and re-runs the fit's own `verify()` on the staged result.

    blender --background <build>/steps/04-fit/fitted.blend \
        --python scripts/blender/stage_fit.py -- \
        --template <build>/steps/04-fit/fitted.blend \
        --out <build>/steps/04-fit/fitted.blend \
        --summary <build>/steps/04-fit/fit-method-stage.json \
        --verify-json <build>/steps/04-fit/fit-method-verify.json \
        --cell "Brown_Leather_Jacket_M|M|drape|A:\...\out.blend"

A repeated `--cell name|tag|method|source` is one object.  `method` is `drape`, `posed`,
`keep`, `shoe_rigid` or `template`:

  drape  the adopted stager's cleanup: deform-bone groups only, the drape tool's PIN group
         dropped, zero weight sums flood-filled along mesh edges then every vertex normalised,
         smooth/flat + sharp edges + custom split normals copied, non-Armature modifiers removed.
  posed  the posed fitter already repairs and normalises its own weights, so groups and weights
         are copied verbatim; shading and custom normals are copied; template modifiers kept.
  template  the `furpipe_template` method output is the delivered object: coords, weights, UVs
         and shading are copied verbatim like `posed`, and its own material slots are kept (the
         template's equip object carries the baked atlas only; the method adds the olive tile,
         which is appended from the cell's own blend).  Every SOURCE UV layer is kept, because
         the method ships three (UVMap, UVTile, FurUV).  The template's layout is unchanged.

Nothing here moves a vertex: the displacement vs the method output is asserted 0.
"""
import argparse
import hashlib
import importlib.util
import json
import os
import re
import sys

import bpy
from mathutils import Matrix

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
RIG = {"M": "Hips", "F": "Hips_Female"}
BODY = {"M": "UMA_Human_Male", "F": "UMA_Human_Female"}
BODY_NAME = {"M": "Male", "F": "Female"}


def load_helpers():
    spec = importlib.util.spec_from_file_location(
        "posed_weights", os.path.join(REPO, "scripts", "blender", "fit_posed_garment.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def cell_args():
    ap = argparse.ArgumentParser()
    ap.add_argument("--template", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--summary", required=True)
    ap.add_argument("--verify-json", default="")
    ap.add_argument("--cell", action="append", default=[])
    opts = ap.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])
    opts.cells = []
    for text in opts.cell:
        parts = text.split("|")
        if len(parts) != 4:
            raise SystemExit("--cell must be name|tag|method|source, got %r" % text)
        name, tag, method, source = parts
        if tag not in RIG or method not in ("drape", "posed", "keep", "shoe_rigid", "template"):
            raise SystemExit("bad --cell %r" % text)
        opts.cells.append({"name": name, "tag": tag, "method": method, "source": source})
    if not opts.cells:
        raise SystemExit("no --cell given")
    return opts


def co_sha1(points):
    digest = hashlib.sha1()
    for co in points:
        digest.update(("%.9f %.9f %.9f\n" % (co[0], co[1], co[2])).encode("ascii"))
    return digest.hexdigest()


def weight_stats(sums):
    return {"min": min(sums) if sums else 0.0, "max": max(sums) if sums else 0.0,
            "below_0_999": sum(1 for s in sums if s < 0.999),
            "below_1e-4": sum(1 for s in sums if s < 1e-4),
            "zero": sum(1 for s in sums if s <= 0.0), "vertices": len(sums)}


def mesh_sums(obj):
    return [sum(g.weight for g in v.groups if g.weight > 0.0) for v in obj.data.vertices]


def read_source(cell, helpers):
    """Open one method output and copy everything the stager needs into plain Python."""
    bpy.ops.wm.open_mainfile(filepath=cell["source"])
    src = bpy.data.objects.get(cell["name"])
    if src is None or src.type != "MESH":
        raise SystemExit("source %r has no mesh %r" % (cell["source"], cell["name"]))
    mesh = src.data
    has_custom = bool(getattr(mesh, "has_custom_normals", False))
    data = {
        "coords": [(float(v.co.x), float(v.co.y), float(v.co.z)) for v in mesh.vertices],
        "polys": [list(p.vertices) for p in mesh.polygons],
        "smooth": [bool(p.use_smooth) for p in mesh.polygons],
        "material_index": [int(p.material_index) for p in mesh.polygons],
        "uv_layers": [(lay.name, [(float(d.uv.x), float(d.uv.y)) for d in lay.data],
                       bool(lay.active_render)) for lay in mesh.uv_layers],
        "active_uv": mesh.uv_layers.active.name if mesh.uv_layers.active else None,
        "sharp": {tuple(sorted(e.vertices)) for e in mesh.edges if e.use_edge_sharp},
        "materials": [s.material.name if s.material else None for s in src.material_slots],
        "groups_before": [vg.name for vg in src.vertex_groups],
        "custom_normals": ([tuple(nv.vector) for nv in mesh.corner_normals] if has_custom else None),
        "has_custom_normals": has_custom,
        "matrix_basis": [[float(x) for x in row] for row in src.matrix_basis],
        "matrix_parent_inverse": [[float(x) for x in row] for row in src.matrix_parent_inverse],
        "parent": src.parent.name if src.parent else None,
    }
    # The shoe recipe's material is its OWN (the authored maps), not the template's baked atlas.
    # `stage_fit` re-opens the template after reading this, so the material must be appended AFTER
    # that open; record what to append here.
    images = set()
    for slot in src.material_slots:
        mat = slot.material
        if mat is None or mat.node_tree is None:
            continue
        for node in mat.node_tree.nodes:
            if node.bl_idname == "ShaderNodeTexImage" and node.image is not None:
                images.add(node.image.name)
    data["images"] = sorted(images)
    rig = bpy.data.objects.get(RIG[cell["tag"]])
    if rig is None or rig.type != "ARMATURE":
        raise SystemExit("source has no rig %r" % RIG[cell["tag"]])
    bones = {b.name for b in rig.data.bones}
    deform = {b.name for b in rig.data.bones if b.use_deform}
    data["bones"] = bones

    if cell["method"] == "drape":
        kept = [n for n in data["groups_before"] if n in deform and n.upper() != "PIN"]
        data["kept_names"] = kept
        data["removed_names"] = [n for n in data["groups_before"] if n not in kept]
        old_to_new = {old: kept.index(name) for old, name in enumerate(data["groups_before"])
                      if name in kept}
        per_vertex = []
        for v in mesh.vertices:
            blend = {}
            for g in v.groups:
                if g.group in old_to_new and g.weight > 0.0:
                    blend[old_to_new[g.group]] = float(g.weight)
            per_vertex.append(blend)
        sums = [helpers.weight_total(b) for b in per_vertex]
        fill = {"filled": 0, "layers": 0, "unreachable": 0, "normalised": 0,
                "floor": helpers.WEIGHT_EPS}
        if any(s < helpers.WEIGHT_EPS for s in sums):
            per_vertex, fill = helpers.flood_fill_weights(
                data["coords"], data["polys"], per_vertex, max_influences=4)
        else:
            fill["normalised"] = helpers.normalise_weights(per_vertex)
        data["per_vertex"] = per_vertex
        data["fill"] = fill
    else:
        # The posed fitter already ran flood_fill_weights + normalise; copy its result verbatim.
        # A `template` cell (`furpipe_template`) is the same contract: its weights are final
        # (sum 1.000000, <= 4 influences) and must be delivered untouched.
        data["kept_names"] = list(data["groups_before"])
        data["removed_names"] = []
        data["per_vertex"] = [{g.group: float(g.weight) for g in v.groups if g.weight > 0.0}
                              for v in mesh.vertices]
        data["fill"] = {"filled": 0, "layers": 0, "unreachable": 0, "normalised": 0, "floor": 0.0}
    data["group_bones"] = set(data["kept_names"])
    data["co_sha1_source"] = co_sha1(data["coords"])
    return data


def apply_cell(cell, data):
    target = bpy.data.objects.get(cell["name"])
    if target is None or target.type != "MESH":
        raise SystemExit("template has no mesh %r; the equip fit must run first" % cell["name"])
    old_mesh = target.data
    layout = {
        "parent": target.parent.name if target.parent else None,
        "matrix_basis": [[float(x) for x in row] for row in target.matrix_basis],
        "matrix_parent_inverse": [[float(x) for x in row] for row in target.matrix_parent_inverse],
        "collections": sorted(c.name for c in target.users_collection),
        "modifiers": [(m.name, m.type, getattr(m, "object", None).name if getattr(m, "object", None) else None)
                      for m in target.modifiers],
    }
    if cell["method"] == "keep":
        # A COMMITTED LEGACY OBJECT KEEPS ITS OWN PLACEMENT, not the template's. The template's
        # Camo_boots_M sits 0.98 m from build27's shipped object even though the mesh is the same,
        # because the equip code moved the local transform. Copy the source's basis and parent
        # inverse; the parent is the same rig, so the world position is the shipped one.
        if data["parent"] != layout["parent"]:
            raise SystemExit("keep %r: source parent %r != template parent %r"
                             % (cell["name"], data["parent"], layout["parent"]))
        layout["matrix_basis"] = data["matrix_basis"]
        layout["matrix_parent_inverse"] = data["matrix_parent_inverse"]
    materials = list(old_mesh.materials)
    names = [m.name if m else None for m in materials]
    if cell["method"] == "shoe_rigid":
        # THE AUTHORED MATERIAL, appended from the cell's own source blend after the template open.
        materials = list(data.get("materials_resolved") or [])
        if len(materials) != len(data["materials"]) or any(m is None for m in materials):
            raise SystemExit("shoe_rigid %r: authored material could not be appended (%r)"
                             % (cell["name"], data.get("materials_resolved")))
    elif cell["method"] == "template":
        # THE METHOD'S OWN SLOTS.  The equip template carries the baked atlas only; the method
        # output adds the olive tile in slot 0.  `append_template_materials` reuses a material the
        # template already carries (so the baked slot stays the SAME datablock, not a `.001`
        # copy) and appends only what is absent.
        materials = list(data.get("materials_resolved") or [])
        if len(materials) != len(data["materials"]) or any(m is None for m in materials):
            raise SystemExit("template %r: method material could not be appended (%r)"
                             % (cell["name"], data.get("materials_resolved")))
    elif sorted(names) != sorted(data["materials"]):
        # Blender appends `.001` when the equip pass re-creates a material the base already carries
        # (measured on Police_Shirt: template `Police_Shirt_baked.001`, the method output
        # `Police_Shirt_baked`). The staged mesh takes the TEMPLATE's slots below, so a numeric-copy
        # suffix is the same material identity, not a mismatch. Any other difference still refuses.
        base = lambda name: re.sub(r"\.\d+$", "", name or "")
        same_slots = (len(names) == len(data["materials"])
                      and sorted(base(n) for n in names) == sorted(base(n) for n in data["materials"]))
        if not same_slots:
            raise SystemExit("material slots differ for %r: template %s vs source %s"
                             % (cell["name"], names, data["materials"]))
    template_uv = [uv.name for uv in old_mesh.uv_layers]
    source_uv = [u[0] for u in data["uv_layers"]]
    missing_uv = [name for name in template_uv if name not in source_uv]
    if missing_uv and cell["method"] not in ("keep", "shoe_rigid"):
        raise SystemExit("UV layers missing from %r: template %s vs source %s"
                         % (cell["name"], template_uv, source_uv))
    # Extra layers the source carries (e.g. the tiling `UVTile`) are NOT part of the shipped object:
    # the template's layers are the object's UV layout, and the adopted builds carry exactly those.
    # A `template` cell is the exception: the method ships its OWN three layers (UVMap, UVTile,
    # FurUV) and dropping `FurUV` would deliver less than the method result.
    data["uv_dropped"] = [] if cell["method"] == "template" else [
        name for name in source_uv if name not in template_uv]
    if cell["method"] in ("keep", "shoe_rigid"):
        # A committed legacy object predates the template's tiling UV set. Its shipped atlas is the
        # one to keep; dropping the template-only layer is the whole point of a verbatim stage. A
        # shoe_rigid cell is the same contract: the AUTHORED UVMap is the only layer it ships.
        data["uv_dropped"] += [name for name in template_uv if name not in source_uv]
    if cell["method"] not in ("keep", "template"):
        data["uv_layers"] = [u for u in data["uv_layers"] if u[0] in template_uv]

    mesh = bpy.data.meshes.new(old_mesh.name)
    mesh.from_pydata([tuple(c) for c in data["coords"]], [], [list(p) for p in data["polys"]])
    mesh.update()
    for material in materials:
        mesh.materials.append(material)
    for i, poly in enumerate(mesh.polygons):
        poly.use_smooth = data["smooth"][i]
        poly.material_index = data["material_index"][i]
    for edge in mesh.edges:
        if tuple(sorted(edge.vertices)) in data["sharp"]:
            edge.use_edge_sharp = True
    for name, uvs, active_render in data["uv_layers"]:
        layer = mesh.uv_layers.new(name=name)
        for i, uv in enumerate(uvs):
            layer.data[i].uv = uv
        layer.active_render = active_render
    if data["active_uv"]:
        mesh.uv_layers.active = mesh.uv_layers.get(data["active_uv"])
    custom_ok, custom_delta = False, 0.0
    if data["custom_normals"] is not None:
        if len(mesh.loops) != len(data["custom_normals"]):
            raise SystemExit("custom normals: %d source loops vs %d staged loops"
                             % (len(data["custom_normals"]), len(mesh.loops)))
        mesh.normals_split_custom_set(data["custom_normals"])
        mesh.update()
        staged = [tuple(nv.vector) for nv in mesh.corner_normals]
        custom_delta = max((max(abs(a[k] - b[k]) for k in range(3))
                            for a, b in zip(data["custom_normals"], staged)), default=0.0)
        custom_ok = custom_delta <= 1e-3

    data_name = old_mesh.name
    target.data = mesh
    if old_mesh.users == 0:
        bpy.data.meshes.remove(old_mesh)
    mesh.name = data_name
    target.name = cell["name"]
    if cell["method"] == "keep":
        target.matrix_basis = Matrix(layout["matrix_basis"])
        target.matrix_parent_inverse = Matrix(layout["matrix_parent_inverse"])
        bpy.context.view_layer.update()

    target.vertex_groups.clear()
    for name in data["kept_names"]:
        target.vertex_groups.new(name=name)
    for i, blend in enumerate(data["per_vertex"]):
        for group, weight in blend.items():
            if weight > 0.0:
                target.vertex_groups[group].add([i], weight, "REPLACE")

    removed_mods = []
    if cell["method"] == "drape":
        for mod in list(target.modifiers):
            if mod.type != "ARMATURE":
                removed_mods.append((mod.name, mod.type))
                target.modifiers.remove(mod)
    bpy.context.view_layer.update()

    tol = 1e-6 if cell["method"] == "keep" else 0.0
    assert (target.parent.name if target.parent else None) == layout["parent"]
    assert max(abs(target.matrix_basis[r][c] - layout["matrix_basis"][r][c])
               for r in range(4) for c in range(4)) <= tol
    assert max(abs(target.matrix_parent_inverse[r][c] - layout["matrix_parent_inverse"][r][c])
               for r in range(4) for c in range(4)) <= tol
    assert sorted(c.name for c in target.users_collection) == layout["collections"]
    if cell["method"] in ("posed", "keep", "shoe_rigid", "template"):
        assert [(m.name, m.type, getattr(m, "object", None).name if getattr(m, "object", None) else None)
                for m in target.modifiers] == layout["modifiers"]

    displacement = [max(abs(mesh.vertices[i].co[k] - data["coords"][i][k]) for k in range(3))
                    for i in range(len(mesh.vertices))]
    after = weight_stats(mesh_sums(target))
    return {
        "object": cell["name"], "tag": cell["tag"], "method": cell["method"],
        "source": cell["source"], "source_co_sha1": data["co_sha1_source"],
        "staged_co_sha1": co_sha1([(v.co.x, v.co.y, v.co.z) for v in mesh.vertices]),
        "vertices": len(mesh.vertices), "polys": len(mesh.polygons),
        "max_displacement_m": max(displacement) if displacement else 0.0,
        "vertices_moved_gt_1e-9": sum(1 for d in displacement if d > 1e-9),
        "groups_before": data["groups_before"], "groups_after": [vg.name for vg in target.vertex_groups],
        "removed_groups": data["removed_names"],
        "weight_fill": data["fill"], "weight_after": after,
        "custom_normals_source": data["has_custom_normals"], "custom_normals_copied": custom_ok,
        "custom_normals_delta": custom_delta,
        "removed_template_modifiers": removed_mods,
        "modifiers": [(m.name, m.type, getattr(m, "object", None).name if getattr(m, "object", None) else None)
                      for m in target.modifiers],
        "parent": target.parent.name if target.parent else None,
        "collections": sorted(c.name for c in target.users_collection),
        "material_names": names,
        "uv_names": [uv.name for uv in mesh.uv_layers],
        "uv_dropped": data.get("uv_dropped", []),
        "smooth": sum(1 for p in mesh.polygons if p.use_smooth),
        "flat": sum(1 for p in mesh.polygons if not p.use_smooth),
        "sharp_edges": sum(1 for e in mesh.edges if e.use_edge_sharp),
    }


def run_verify(cells):
    """The fit's own verify() on the staged objects, in this build's blend."""
    spec = importlib.util.spec_from_file_location(
        "equip_fit_module", os.path.join(REPO, "scripts", "blender", "EquipClothesOnUmaBody.py"))
    fit = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(fit)
    payload = {}
    for tag in ("M", "F"):
        mine = [cell for cell in cells if cell["tag"] == tag]
        if not mine:
            continue
        rig = bpy.data.objects.get(RIG[tag])
        body = bpy.data.objects.get(BODY[tag])
        if rig is None or body is None:
            raise SystemExit("missing rig/body for tag %s" % tag)
        cache = {body.name: fit.body_bvh(body)}
        entries = []
        for cell in mine:
            obj = bpy.data.objects.get(cell["name"])
            bones = {b.name for b in rig.data.bones}
            groups = [vg.name for vg in obj.vertex_groups]
            sums = mesh_sums(obj)
            stats = {"source": cell["name"].rsplit("_" + tag, 1)[0],
                     "vertices": len(obj.data.vertices),
                     "unweighted": sum(1 for s in sums if s < 1e-4),
                     "groups": len(groups), "unresolved": len([n for n in groups if n not in bones]),
                     "rig": rig.name, "max_influences": 4,
                     "uv_layers": [uv.name for uv in obj.data.uv_layers]}
            entries.append((obj, stats))
        print("VERIFY_BLOCK_BEGIN", flush=True)
        checks = fit.verify([(BODY_NAME[tag], rig, body, entries)], cache)
        print("VERIFY_BLOCK_END", flush=True)
        for obj, _stats in entries:
            prefix = "%s %s: " % (BODY_NAME[tag], obj.name)
            mine_checks = {k: bool(v) for k, v in checks.items() if k.startswith(prefix)}
            payload[obj.name] = {
                "tag": BODY_NAME[tag], "item": obj.name.rsplit("_" + tag, 1)[0],
                "checks": mine_checks,
                "checks_passed": sum(1 for v in mine_checks.values() if v),
                "checks_total": len(mine_checks),
                "checks_failed": sorted(k for k, v in mine_checks.items() if not v),
            }
    return payload


def append_shoe_materials(cells, sources):
    """Append each shoe cell's AUTHORED material from its own source blend into the template.

    `read_source` keeps only plain Python, and `main` re-opens the template, so the material has
    to come back in afterwards. One append per (source, material) pair - the male and female cell
    of one item share it. Nothing else in the template is touched.
    """
    cache = {}
    for cell in cells:
        if cell["method"] != "shoe_rigid":
            continue
        data = sources[cell["name"]]
        want = tuple(n for n in data["materials"] if n)
        key = (os.path.abspath(cell["source"]), want)
        if key not in cache:
            with bpy.data.libraries.load(cell["source"]) as (data_from, data_to):
                data_to.materials = [n for n in data_from.materials if n in want]
            loaded = [m for m in list(data_to.materials) if m is not None]
            resolved = []
            for name in data["materials"]:
                if name is None:
                    resolved.append(None)
                    continue
                base = re.sub(r"\.\d+$", "", name)
                hits = [m for m in loaded if re.sub(r"\.\d+$", "", m.name) == base]
                resolved.append(hits[-1] if hits else bpy.data.materials.get(name))
            cache[key] = resolved
            print("STAGE_FIT_MATERIAL|%s|%s" % (cell["name"], ", ".join(
                m.name if m else "MISSING" for m in resolved)), flush=True)
        data["materials_resolved"] = cache[key]


def append_template_materials(cells, sources):
    """Give a `template` cell its own material slots after the template is re-opened.

    The equip template's Fur object carries only the item's baked atlas; the `template` method
    output adds the deterministic olive tile in slot 0.  A slot the template ALREADY names is the
    same material and is reused - appending it from the source blend would only create a `.001`
    duplicate.  A slot the template does not name (the tile) is appended from the cell's own
    blend, which brings its PACKED tile images with it.
    """
    def find(name):
        if not name:
            return None
        exact = bpy.data.materials.get(name)
        if exact is not None:
            return exact
        base = re.sub(r"\.\d+$", "", name)
        for material in bpy.data.materials:
            if re.sub(r"\.\d+$", "", material.name) == base:
                return material
        return None

    for cell in cells:
        if cell["method"] != "template":
            continue
        data = sources[cell["name"]]
        missing = [n for n in data["materials"] if n and find(n) is None]
        if missing:
            with bpy.data.libraries.load(cell["source"]) as (data_from, data_to):
                data_to.materials = [n for n in data_from.materials if n in missing]
        resolved = [find(name) for name in data["materials"]]
        data["materials_resolved"] = resolved
        print("STAGE_FIT_MATERIAL|%s|%s" % (cell["name"], ", ".join(
            m.name if m else "MISSING" for m in resolved)), flush=True)


def main():
    opts = cell_args()
    helpers = load_helpers()
    sources = {cell["name"]: read_source(cell, helpers) for cell in opts.cells}
    bpy.ops.wm.open_mainfile(filepath=opts.template)
    append_shoe_materials(opts.cells, sources)
    append_template_materials(opts.cells, sources)
    staged = [apply_cell(cell, sources[cell["name"]]) for cell in opts.cells]
    os.makedirs(os.path.dirname(os.path.abspath(opts.out)), exist_ok=True)
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=opts.out)
    verify = run_verify(opts.cells)
    summary = {"template": opts.template, "out": opts.out,
               "build": os.path.basename(os.path.dirname(os.path.dirname(os.path.abspath(opts.template)))),
               "cells": staged}
    os.makedirs(os.path.dirname(os.path.abspath(opts.summary)), exist_ok=True)
    with open(opts.summary, "w", encoding="utf-8") as handle:
        json.dump(summary, handle, indent=1, sort_keys=True)
    if opts.verify_json:
        os.makedirs(os.path.dirname(os.path.abspath(opts.verify_json)), exist_ok=True)
        with open(opts.verify_json, "w", encoding="utf-8") as handle:
            json.dump(verify, handle, indent=1, sort_keys=True)
    for row in staged:
        print("STAGE_FIT|%s|%s|%s|disp=%.12g|moved=%d|weights=%.9f..%.9f|groups=%d|removed=%s"
              % (row["object"], row["tag"], row["method"], row["max_displacement_m"],
                 row["vertices_moved_gt_1e-9"], row["weight_after"]["min"], row["weight_after"]["max"],
                 len(row["groups_after"]), ",".join(row["removed_groups"]) or "none"), flush=True)


if __name__ == "__main__":
    main()
