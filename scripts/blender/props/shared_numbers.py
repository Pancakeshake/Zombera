"""Shared-material numbers table."""
import csv
import json
import os

OUT = r"A:\Zombera\artifacts\prop-bake\_sharedmat"
ROOT = r"A:\Condran_Game_Assets\Condran_Cleaned_Models"
PROPS = [
    ("TwinHeadStreetLamp", r"StreetEquipment\Lighting\TwinHeadStreetLamp"),
    ("AngledHeadTrafficLight", r"StreetEquipment\Lighting\AngledHeadTrafficLight"),
    ("FrontFacingTrafficLight", r"StreetEquipment\Lighting\FrontFacingTrafficLight"),
    ("BusStopShelter", r"StreetEquipment\Outdoor\BusStopShelter"),
    ("CurvedSlatReceptionDesk", r"OfficeFurniture\Tables\CurvedSlatReceptionDesk"),
    ("WoodSlatReceptionDesk", r"OfficeFurniture\Tables\WoodSlatReceptionDesk"),
    ("RoundReceptionCounter", r"OfficeFurniture\Tables\RoundReceptionCounter"),
    ("WoodDoorSideboard", r"OfficeFurniture\Storage\WoodDoorSideboard"),
    ("TieredMetalShelf", r"Decor\Storage\TieredMetalShelf"),
    ("AtmMachine", r"MallEquipment\Electronics\AtmMachine"),
]
shared = json.load(open(os.path.join(OUT, "shared-materials.json"), encoding="utf-8"))
rows = list(csv.DictReader(open(os.path.join(OUT, "shared-map.csv"), encoding="utf-8")))
per = {}
for r in rows:
    p = per.setdefault(r["prop"], {"orig": set(), "shared": set(), "de": 0})
    p["orig"].add(r["original"])
    p["shared"].add(r["shared"])
    p["de"] = max(p["de"], float(r["delta_e"]))
names = {s["name"]: s for s in shared["shared"]}
all_tex = {}
for s in shared["shared"]:
    for t in s["textures"]:
        p = t.get("path")
        if p and os.path.isfile(p):
            all_tex[p] = os.path.getsize(p)
print("| prop | mats before | mats after | slots after | max dE | shared texture MB |")
print("|---|---:|---:|---:|---:|---:|")
for name, rel in PROPS:
    st = per.get(name, {"orig": set(), "shared": set(), "de": 0})
    mb = sum(os.path.getsize(os.path.join(ROOT, rel, "Textures", t["file"]))
             for t in json.load(open(os.path.join(ROOT, rel, name + ".json"),
                                     encoding="utf-8")).get("textures", [])
             if os.path.isfile(os.path.join(ROOT, rel, "Textures", t["file"]))) / 1e6
    print("| %s | %d | %d | %d | %.2f | %.2f |" % (
        name, len(st["orig"]), len(st["shared"]), len(st["shared"]), st["de"], mb))
print("| **10 pass-through** | **%d** | **%d** | **%d** | **%.2f** | **%.2f** |" % (
    sum(len(p["orig"]) for p in per.values()), sum(len(p["shared"]) for p in per.values()),
    sum(len(p["shared"]) for p in per.values()),
    max(p["de"] for p in per.values()), sum(all_tex.values()) / 1e6))
BAK = r"A:\Zombera\artifacts\prop-bake\_provenance\bakery-proxy"
if not os.path.isfile(os.path.join(BAK, "report.json")):
    BAK = BAK + "-v1"
print("| **bakery A** | 19 | 19 | 2 | 0 | %.2f |" % (
    sum(os.path.getsize(os.path.join(BAK, "bakery-display-case-021_%s.png" % k))
        for k in ("basecolor", "roughness", "normal", "MetallicSmoothness")) / 1e6))
rep = json.load(open(os.path.join(BAK, "report.json"), encoding="utf-8"))
tex_share = sum(m["low_share"] for m in rep["source_materials"]
                if any(t.get("role") and "BaseColor" in t.get("role", "")
                       for t in m.get("textures", [])))
print("bakery textured low-area share %.4f" % tex_share)
