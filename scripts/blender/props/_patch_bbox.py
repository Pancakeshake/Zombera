p = "prop_bake.py"
s = open(p).read()
old = """    roundtrip = pb_export.export_and_roundtrip(fbx_path, low, glass)
    if prov is not None:"""
new = """    roundtrip = pb_export.export_and_roundtrip(fbx_path, low, glass)
    if roundtrip.get("actual", {}).get("bbox_m"):
        report["bbox_m"] = roundtrip["actual"]["bbox_m"]
    if prov is not None:"""
assert old in s
s = s.replace(old, new)
open(p, "w").write(s)
