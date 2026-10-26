"""Read the `Clothes Retopo` library: one `<Item>_retopo` per garment, plus the LIVE source hash.

The retopo-reuse decision needs two facts that only the base blend can give:

  * the custom properties the approved retopo was stamped with (`source_hash`, `budget`,
    `settings`, `retopo_kind`, `from_build`, ...), and
  * the hash of the `Clothes Source` object as it is in THAT base today.

The second one is computed by the same function that stamped the first one - `source_hash()` in
`scripts/blender/build_retopo_base.py`, imported rather than copied, because two hash
implementations would disagree exactly when it matters.

Prints exactly one machine line:

    RETOPO_PROBE|{"base": "...", "items": {"<item>": {...}, ...}}

Run headless:

    blender --background --factory-startup --python scripts\\blender\\retopo_probe.py -- \\
        --base A:\\Zombera\\clothes-fit\\build261.blend \\
        --pairs "Long_shirt=Long_shirt,Swat Boots=Black_Boots"

`--pairs` is `<item>=<Clothes Source object>`; a pair with no `=` uses the item name for both.
"""
import argparse
import json
import os
import sys

import bpy

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import build_retopo_base  # noqa: E402  (source_hash is the one hash contract)

PROPS = ("source_hash", "budget", "quads", "settings", "engine", "from_build", "from_path",
         "padded_path", "shipped_fit_build", "retopo_kind", "approved")


def parse_pairs(text):
    pairs = []
    for chunk in (text or "").split(","):
        chunk = chunk.strip()
        if not chunk:
            continue
        item, _, source = chunk.partition("=")
        pairs.append((item.strip(), (source or item).strip()))
    return pairs


def main():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser(prog="retopo-probe")
    parser.add_argument("--base", required=True)
    parser.add_argument("--pairs", required=True)
    opts = parser.parse_args(args)

    bpy.ops.wm.open_mainfile(filepath=opts.base)
    out = {"base": opts.base, "items": {}}
    for item, source_name in parse_pairs(opts.pairs):
        record = {"item": item, "source_object": source_name, "retopo": None, "props": {},
                  "live_hash": None, "source_found": False, "fitted_present": False}
        source = bpy.data.objects.get(source_name)
        if source is not None and source.type == "MESH":
            record["source_found"] = True
            record["live_hash"] = build_retopo_base.source_hash(source)
        # The fit writes `<Item>_M` / `<Item>_F` into the race collections; either means the item
        # already has a shipped fit in this base and must not be re-sourced just because the
        # approved retopo is missing (the five MISSING rows are exactly that case).
        record["fitted_present"] = any(
            bpy.data.objects.get("%s%s" % (item, suffix)) is not None for suffix in ("_M", "_F"))
        retopo = bpy.data.objects.get(item + "_retopo")
        if retopo is not None:
            record["retopo"] = retopo.name
            record["props"] = {key: retopo.get(key) for key in PROPS if key in retopo.keys()}
            record["props"]["faces"] = len(retopo.data.polygons)
            record["props"]["verts"] = len(retopo.data.vertices)
        out["items"][item] = record
    print("RETOPO_PROBE|" + json.dumps(out, sort_keys=True))


if __name__ == "__main__":
    main()
