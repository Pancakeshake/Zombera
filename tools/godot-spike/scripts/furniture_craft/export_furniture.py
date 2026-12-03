"""Rebuild engine-native furniture pieces and their self-contained material from shared inputs."""

import argparse
import json
import shutil
import sys
import tempfile
from pathlib import Path
from geometry import Mesh
from models import bed, sofa, shelves, checkout, wardrobe
from woven_linen import register_woven_linen
from labels import draw_labels
from civic_fixtures import CIVIC_PIECES
from home_activity import ACTIVITY
from home_storage import STORAGE
from home_services import SERVICES
from home_common import COMMON
from home_personal import WARDROBE
from domestic import counter, hob, shower, sink_cabinet, washer
from shop_displays import apothecary, bread_stand, otc_gondola
from retail_service import RETAIL_PIECES
from publish import publish

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from ExportHouseSurfaces import default_library, export, run_godot, PROJECT

SLOTS = ("woven_linen", "plywood", "galvanised", "plastic_rough", "flat_paint")
# These authored shop modules supplement the legacy prop binding catalog.
SHOP_MODULES = {"shop-bread-display": [1.65, 1.07, 0.64], "shop-dispensary-display": [1.75, 1.64, 0.53],
               "shop-otc-gondola": [1.61, 1.04, 0.64]}
HOME_MODULES = {"home-hob": [0.665, 0.849, 0.552], "home-sink-cabinet": [0.77, 0.80, 0.474], "home-shower": [0.90, 2.08, 0.90],
                "home-washer": [0.646, 0.96, 0.686], "home-worktop": [0.90, 0.88, 0.62]}
AMENITIES = STORAGE | ACTIVITY | SERVICES | COMMON | WARDROBE
HOME_MODULES.update({key: size for key, (_, size) in AMENITIES.items()})
PARTS = {
    "home-worktop": (counter,),
    "home-sink-cabinet": (sink_cabinet,),
    "home-hob": (hob,),
    "home-shower": (shower,),
    "home-washer": (washer,),
    "shop-bread-display": (bread_stand,),
    "shop-dispensary-display": (apothecary,),
    "shop-otc-gondola": (otc_gondola,),
    "bed_double": (bed, False),
    "bed_single": (bed, True),
    "sofa_3seat": (sofa, 3),
    "sofa_2seat": (sofa, 2),
    "armchair": (sofa, 1),
    "wardrobe_oak": (wardrobe, False),
    "wardrobe_compact": (wardrobe, True),
    "shop_counter": (checkout,),
    "shop_shelf_grocery": (shelves, 0),
    "shop_shelf_bagged": (shelves, 1),
    "shop_shelf_beverages": (shelves, 2),
    "shop_shelf_assorted": (shelves, 3),
    "shop_single_cooler": (shelves, 4),
    "shop_multideck_cooler": (shelves, 5),
}

PARTS.update({key: (recipe,) for key, (recipe, _) in AMENITIES.items()})
CIVIC_MODULES = {key: size for key, (_, size) in CIVIC_PIECES.items()}
PARTS.update({key: (recipe,) for key, (recipe, _) in CIVIC_PIECES.items()})
SHOP_MODULES.update({key: size for key, (_,size) in RETAIL_PIECES.items()})
PARTS.update({key: (recipe,) for key, (recipe,_) in RETAIL_PIECES.items()})


def build(library, manifest, editor, output, meshes_only, selected=None):
    if not meshes_only:
        register_woven_linen(library)
        export(library, editor, output, SLOTS)
    colors = json.loads((library / "palette.json").read_text(encoding="utf-8-sig"))

    def linear(v):
        return ((v / 255 + 0.055) / 1.055) ** 2.4 if v > 10 else v / (255 * 12.92)

    palette = {c["name"]: [*(linear(v) for v in c["rgb"]), 1] for c in colors}
    data = json.loads(manifest.read_text(encoding="utf-8-sig"))
    entries = next(
        a for a in data.values() if isinstance(a, list) and a and "propId" in a[0]
    )
    props = {key: r for r in entries for key in r["propKeys"]}
    props.update({k: {"propId": k, "propKeys": [k], "normalizedSize": size} for k, size in (SHOP_MODULES | HOME_MODULES | CIVIC_MODULES).items()})
    meta = {}
    with tempfile.TemporaryDirectory() as t:
        staging = Path(t)
        (staging / "project.godot").write_text("config_version=5\n")
        shutil.copy(Path(__file__).with_name("bake.gd"), staging / "bake.gd")
        draw_labels(staging / "product_labels.png", colors)
        for key, (fn, *params) in PARTS.items():
            if selected and key not in selected:
                continue
            row = props[key]
            mesh = Mesh(palette)
            fn(mesh, *params)
            count = mesh.write(
                staging / (row["propId"] + ".buf"), row["normalizedSize"]
            )
            if count > 4000:
                raise ValueError(f"{key} has {count} triangles")
            meta[row["propId"]] = {
                "propKeys": row["propKeys"],
                "triangles": count,
                "surfaces": 1,
                "size": row["normalizedSize"],
            }
        bake_dir = staging / "meshes"
        bake_dir.mkdir(exist_ok=True)
        run_godot(editor, staging, "--script", "bake.gd", "--", str(staging), str(bake_dir))
        publish(bake_dir,output,meta,bool(selected),not selected or any(key in RETAIL_PIECES for key in selected))


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--library", type=Path)
    p.add_argument("--manifest", type=Path, required=True)
    p.add_argument("--godot", required=True)
    p.add_argument("--meshes-only", action="store_true")
    p.add_argument("--piece", choices=PARTS, action="append")
    a = p.parse_args()
    build(
        a.library or default_library(),
        a.manifest,
        a.godot,
        PROJECT / "assets/furniture_craft",
        a.meshes_only,
        a.piece,
    )
