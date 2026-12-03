"""Register the project-owned, seamless 1K woven linen shared surface."""

import json
import numpy as np
from PIL import Image


def register_woven_linen(library):
    slot = "woven_linen"
    catalog_path = library / "slots.json"
    initial = catalog_path.read_bytes()
    rows = json.loads(initial.decode("utf-8-sig"))
    existing = next((row for row in rows if row["slot"] == slot), None)
    if existing:
        if existing["id"] != "ZOM-WEAVE-01":
            raise ValueError(
                "The woven_linen identifier already belongs to another source."
            )
        return existing
    if library.resolve().drive.upper() == "D:":
        raise ValueError(
            "The D: asset archive is read-only. Supply the owned Shared_Surface_Library on A: or a working copy."
        )
    size = 1024
    z, x = np.indices((size, size), dtype=np.float32) / size
    tau = np.float32(2 * np.pi)
    # Sixty-four warp and weft yarns per tile. All displacement terms repeat at the tile border.
    warp = 64 * x + 0.11 * np.sin(tau * (3 * z + x)) + 0.07 * np.sin(tau * (7 * z - x))
    weft = 64 * z + 0.12 * np.sin(tau * (2 * x - z)) + 0.05 * np.cos(tau * (5 * x + z))
    ridge_x = 0.5 + 0.5 * np.cos(tau * warp)
    ridge_z = 0.5 + 0.5 * np.cos(tau * weft)
    over = 0.5 + 0.5 * np.cos(tau / 2 * warp) * np.cos(tau / 2 * weft)
    height = np.maximum(ridge_x * (0.52 + 0.45 * over), ridge_z * (0.97 - 0.45 * over))
    fibre = 0.018 * np.sin(tau * (177 * x + 11 * z)) + 0.014 * np.cos(
        tau * (13 * x + 215 * z)
    )
    base = 0.66 + 0.16 * height + fibre + 0.015 * np.sin(tau * (5 * x - 7 * z))
    normal = np.stack(
        [
            2.0 * (np.roll(height, 1, 1) - np.roll(height, -1, 1)),
            2.0 * (np.roll(height, -1, 0) - np.roll(height, 1, 0)),
            np.ones_like(x),
        ],
        axis=-1,
    )
    normal /= np.linalg.norm(normal, axis=-1, keepdims=True)
    directory = library / "slots" / "Textiles" / slot
    directory.mkdir(parents=True, exist_ok=True)
    images = {
        "albedo": np.stack([base, base * 0.992, base * 0.977], axis=-1),
        "normal": 0.5 + 0.5 * normal,
        "mask": np.stack(
            [
                np.zeros_like(x),
                0.88 + 0.12 * height,
                np.ones_like(x),
                0.14 + 0.07 * height,
            ],
            axis=-1,
        ),
    }
    files = {}
    for channel, data in images.items():
        dest = directory / f"{slot}_{channel}.png"
        Image.fromarray(np.rint(np.clip(data, 0, 1) * 255).astype("uint8")).save(dest)
        files[channel] = dest.relative_to(library).as_posix()
    row = {
        "slice": max(item["slice"] for item in rows) + 1,
        "slot": slot,
        "group": "Textiles",
        "id": "ZOM-WEAVE-01",
        "tileMetres": 0.20,
        "files": files,
        "tints": [
            "cream",
            "greige",
            "sagegreen",
            "teal",
            "navy_1",
            "terracotta",
            "paleblue",
        ],
        "fallbacks": [],
        "stats": {
            "metalShare": 0,
            "tintShare": 1,
            "smoothP5": 0.15,
            "smoothP95": 0.21,
            "albedoLumMedian": round(float(np.median(base)), 4),
        },
        "source": "Project-authored seamless warp/weft, scripts/furniture_craft/woven_linen.py",
    }
    if catalog_path.read_bytes() != initial:
        raise RuntimeError(
            "Shared catalog changed while weaving; rerun to claim its next free slice."
        )
    target = catalog_path.with_suffix(".woven-linen.tmp")
    target.write_text(
        json.dumps([*rows, row], indent=2, ensure_ascii=False) + "\n", encoding="utf-8"
    )
    target.replace(catalog_path)
    return row
