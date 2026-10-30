import csv
import os
import random

CAT = r"A:\Zombera\artifacts\asset-library\discovery\catalogue.csv"
OUT = r"A:\Zombera\artifacts\prop-bake\_pipeline-pilot\pilot-list.csv"
os.makedirs(os.path.dirname(OUT), exist_ok=True)
rows = [r for r in csv.DictReader(open(CAT, encoding="utf-8-sig"))
        if r["action"] == "convert"]
rng = random.Random(7)
want = {
    "tiny": ["Food", "Decor", "Books", "Kitchen Appliances"],
    "small": ["Furniture", "Lighting", "Bathroom", "Electronics"],
    "medium": ["Supermarket", "Exterior", "Lighting"],
    "large": ["Doors", "Street Equipment", "Supermarket", "Building Materials"],
    "huge": ["Exterior", "Street Equipment", "Mall Equipment", "Furniture"],
}
picked = []
for sc, cats in want.items():
    pool = [r for r in rows if r["size_class"] == sc and r["category"] in cats]
    for cat in cats:
        c = [r for r in pool if r["category"] == cat]
        if c:
            picked.append(rng.choice(c))
# explicit withdrawn pedestal, medium Furniture
ped = next(r for r in csv.DictReader(open(CAT, encoding="utf-8-sig"))
           if r["stem"] == "pedestal-coffee-table-013")
picked = [r for r in picked if r["category"] != "Furniture" or r["size_class"] != "medium"]
picked.append(ped)
# top up to 20 with unique class/category, seed order
rng.shuffle(rows)
seen = {(r["size_class"], r["category"]) for r in picked}
while len(picked) < 20:
    r = next(x for x in rows if (x["size_class"], x["category"]) not in seen)
    picked.append(r)
    seen.add((r["size_class"], r["category"]))
keys = ["stem", "relpath", "category", "size_class", "target_tris_min", "target_tris_max",
        "texture_size", "scale_factor", "real_bbox_m", "action"]
with open(OUT, "w", newline="", encoding="utf-8") as f:
    w = csv.DictWriter(f, fieldnames=keys)
    w.writeheader()
    for r in picked:
        w.writerow({k: r[k] for k in keys})
print("wrote", OUT, len(picked))
for r in picked:
    print(r["size_class"], r["category"], r["stem"], r["target_tris_min"], r["target_tris_max"])
