"""FURPIPE tile material: load the four regenerated 1024 tiles and wire them through Brown's UVMap."""
import os

import bpy

from furpipe_common import log


def tile_material(garment, race, tile_dir, report):
    me = garment.data
    if len(me.materials) < 2:
        raise SystemExit("FURPIPE: expected the Fur atlas material in slot 1")
    imgs = {}
    for key in ("basecolor", "normal", "roughness", "metallic"):
        path = os.path.join(tile_dir, "olive_canvas_%s_1024.png" % key)
        if not os.path.isfile(path):
            raise SystemExit("FURPIPE: tile missing at %s" % path)
        img = bpy.data.images.load(path, check_existing=False)
        img.name = "Fur_Tile_%s_1024" % key
        img.colorspace_settings.name = "sRGB" if key == "basecolor" else "Non-Color"
        img.pack()
        imgs[key] = img
    scale = {"M": 6.5167, "F": 5.3389}[race]
    mat = bpy.data.materials.new("Fur_Rimmed_Jacket_Tile_%s" % race)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    out.location = (700, 0)
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.location = (380, 0)
    uvn = nt.nodes.new("ShaderNodeUVMap")
    uvn.uv_map = "UVMap"
    uvn.location = (-700, 0)
    mp = nt.nodes.new("ShaderNodeMapping")
    mp.location = (-500, 0)
    mp.inputs["Scale"].default_value = (scale, scale, 1.0)
    nt.links.new(uvn.outputs["UV"], mp.inputs["Vector"])
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    def tex(key, y):
        n = nt.nodes.new("ShaderNodeTexImage")
        n.image = imgs[key]
        n.extension = "REPEAT"
        n.location = (-250, y)
        n.label = key
        nt.links.new(mp.outputs["Vector"], n.inputs["Vector"])
        return n

    bc = tex("basecolor", 300)
    rg = tex("roughness", 0)
    mt = tex("metallic", -250)
    nm = tex("normal", -500)
    nmap = nt.nodes.new("ShaderNodeNormalMap")
    nmap.space = "TANGENT"
    nmap.inputs["Strength"].default_value = 1.0
    nmap.location = (150, -450)
    nt.links.new(bc.outputs["Color"], bsdf.inputs["Base Color"])
    nt.links.new(rg.outputs["Color"], bsdf.inputs["Roughness"])
    nt.links.new(mt.outputs["Color"], bsdf.inputs["Metallic"])
    nt.links.new(nm.outputs["Color"], nmap.inputs["Color"])
    nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
    me.materials[0] = mat
    report["tile"] = {"scale": scale, "dir": tile_dir,
                      "images": {k: {"name": v.name, "size": list(v.size),
                                     "colorspace": v.colorspace_settings.name,
                                     "packed": bool(v.packed_file)} for k, v in imgs.items()},
                      "materials": [m.name if m else None for m in me.materials]}
    log(race, "tile material", mat.name, "scale", scale)
    return garment
