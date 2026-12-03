"""Build native Godot desktop texture arrays from the project's shared 1K house surfaces.

Run with Python + Pillow and the Godot editor on PATH, or pass --library and --godot.
The resulting resources can be loaded directly by a fresh runtime or a packaged game.
"""

import argparse
import hashlib
import json
from math import isqrt
import os
import shutil
import subprocess
import tempfile
from pathlib import Path

from PIL import Image


PROJECT = Path(__file__).resolve().parents[1]
LIBRARY_SUBDIR = Path("Condran_Material_Texture/Shared_Surface_Library")
SIZE = 1024
# Stable shader indices. Keep this order in sync with GodotKitLibrary's material roles.
SLOTS = (
    "plaster_painted", "brick_common", "stucco", "concrete_wall",
    "wood_floor", "roof_tin_rusty", "roof_tiles_clay", "roof_slate",
    "planks_weathered", "wood_deck", "glass", "painted_metal",
    "planks_painted_old", "tiles_interior", "galvanised", "flat_paint",
    "corrugated_sheet", "laminate", "concrete_floor_worn", "flat_paint_metallic",
)
CHANNEL_PACK = {"albedo": 0, "normal": 2, "mask": 1}


def default_library():
    root = os.environ.get("CONDRAN_ASSETS_ROOT")
    if root:
        return Path(root) / LIBRARY_SUBDIR
    config = Path(os.environ.get("CONDRAN_ASSETS_LIBRARY_CONFIG",
                                 PROJECT.parents[1] / "scripts/orch/recipes/asset-library.json"))
    return Path(json.loads(config.read_text(encoding="utf-8-sig"))["root"]) / LIBRARY_SUBDIR


def prepare_images(library, staging, slots=SLOTS):
    rows = json.loads((library / "slots.json").read_text(encoding="utf-8-sig"))
    catalog = {row["slot"]: row for row in rows}
    layers = []
    for layer, name in enumerate(slots):
        row = catalog[name]
        layers.append({"layer": layer, "slot": name, "librarySlice": row["slice"],
                       "sourceId": row["id"], "tileMetres": row["tileMetres"],
                       "files": row["files"], "sha256": {}})

    # Exact rectangle, so the importer never emits unused black layers.
    columns = max(n for n in range(1, isqrt(len(layers)) + 1) if len(layers) % n == 0)
    rows = len(layers) // columns
    for channel, channel_pack in CHANNEL_PACK.items():
        mode = "RGBA" if channel == "mask" else "RGB"
        sheet = Image.new(mode, (columns * SIZE, rows * SIZE))
        for layer in layers:
            path = library / layer["files"][channel]
            layer["sha256"][channel] = hashlib.sha256(path.read_bytes()).hexdigest()
            with Image.open(path) as tile:
                if tile.size != (SIZE, SIZE) or tile.mode != mode:
                    raise ValueError(f"Expected {SIZE}px {mode} {channel} at {path}, got {tile.size} {tile.mode}")
                index = layer["layer"]
                sheet.paste(tile, ((index % columns) * SIZE, (index // columns) * SIZE))
        sheet.save(staging / f"{channel}.png", compress_level=1)
        (staging / f"{channel}.png.import").write_text(
            '[remap]\nimporter="2d_array_texture"\ntype="CompressedTexture2DArray"\n\n'
            f'[params]\ncompress/mode=2\ncompress/high_quality=true\ncompress/channel_pack={channel_pack}\n'
            f'mipmaps/generate=true\nslices/horizontal={columns}\nslices/vertical={rows}\n', encoding="utf-8")
    return layers


def run_godot(editor, staging, *args):
    result = subprocess.run([editor, "--headless", "--path", str(staging), *args],
                            capture_output=True, text=True, errors="replace", timeout=600)
    if result.returncode or "ERROR:" in result.stderr:
        raise RuntimeError(f"Godot failed ({result.returncode})\n{result.stdout}\n{result.stderr}")
    return result.stdout


def export(library, editor, destination, slots=SLOTS):
    destination.mkdir(parents=True, exist_ok=True)
    # Stage on the output volume. Publish complete verified files with atomic replacements.
    with tempfile.TemporaryDirectory(dir=destination.parent, prefix=".house-surfaces-") as scratch:
        staging = Path(scratch)
        (staging / "project.godot").write_text(
            'config_version=5\n[application]\nconfig/name="House Surface Import"\n'
            '[rendering]\ntextures/vram_compression/import_s3tc_bptc=true\n'
            'textures/vram_compression/import_etc2_astc=false\n', encoding="utf-8")
        layers = prepare_images(library, staging, slots)
        run_godot(editor, staging, "--import")
        for channel in CHANNEL_PACK:
            files = list((staging / ".godot/imported").glob(f"{channel}.png-*.ctexarray"))
            if len(files) != 1:
                raise ValueError(f"Expected one imported desktop array for {channel}, found {files}")
            files[0].replace(staging / f"{channel}.ctexarray")

        (staging / "verify.gd").write_text(
            'extends SceneTree\nfunc _initialize():\n'
            '    for channel in ["albedo", "normal", "mask"]:\n'
            '        var tex = load("res://%s.ctexarray" % channel)\n'
            f'        if not tex is TextureLayered or tex.get_layers() != {len(slots)} or not tex.has_mipmaps()'
            f' or tex.get_width() != {SIZE} or tex.get_height() != {SIZE}:\n'
            '            push_error("Invalid array for " + channel)\n            quit(1)\n            return\n'
            '    print("Verified all house surface arrays")\n    quit()\n', encoding="utf-8")
        proof = run_godot(editor, staging, "--script", "verify.gd")
        if "Verified all house surface arrays" not in proof:
            raise RuntimeError(proof)
        manifest = {"library": LIBRARY_SUBDIR.as_posix(), "catalog": "slots.json", "tilePixels": SIZE,
                    "normal": "OpenGL tangent space (+Y)", "maskRGBA": ["metallic", "ao", "tint", "smoothness"],
                    "layers": layers}
        (staging / "layers.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
        for filename in ("albedo.ctexarray", "normal.ctexarray", "mask.ctexarray", "layers.json"):
            (staging / filename).replace(destination / filename)
    print(f"Verified {len(slots)} {SIZE}px mipmapped layers in each of 3 arrays at {destination}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--library", type=Path, help="Shared_Surface_Library directory")
    parser.add_argument("--godot", default=shutil.which("godot"), help="Godot 4 editor executable")
    parser.add_argument("--output", type=Path, default=PROJECT / "assets/house_surfaces")
    args = parser.parse_args()
    if not args.godot:
        parser.error("Godot was not found on PATH. Supply --godot.")
    export(args.library or default_library(), args.godot, args.output)
