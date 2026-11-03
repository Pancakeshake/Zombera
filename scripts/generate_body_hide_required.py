#!/usr/bin/env python3
"""Generate Assets/Editor/UmaContent/BodyHideRequired.txt from the measured catalogue table.

The rule is the one approved in artifacts/garmentswap-unity/design-body-hide-stage.md:

  * every Chest item, EXCEPT items excluded from the catalogue build (Fur_Rimmed_Jacket) - the
    Chest wardrobe slot has no whole-slot hide, so the mask is the only hide;
  * every Legs item whose garment leaves 25% or more of the body's legs slot with no cloth over it -
    a whole-slot hide would remove skin that should show.

It reads artifacts/garmentswap-hide/masks3/required_masks.csv, which holds the 78 catalogue cells and,
for each legs slot, the measured "bare" share. It deliberately does NOT use the CSV's needs_mask column:
that column is the rejected first attempt's rule (hidden > 50 and bare >= 5%), not this one.

Run from the repository root:

    python scripts/generate_body_hide_required.py
    python scripts/generate_body_hide_required.py --csv <csv> --output <txt> --verify-dir <masks2>

The output is data, not a code test: the pipeline reads the file, and the stage fails when a listed
item's mask is missing.
"""
import argparse
import csv
import os
import re
import sys

EXCLUDED_FROM_CATALOGUE = {"Fur_Rimmed_Jacket"}
LEGS_BARE_THRESHOLD = 0.25
EXPECTED_COUNT = 26


def base_item(cell):
    if cell.endswith("_F") or cell.endswith("_M"):
        return cell[:-2]
    return cell


def legs_slot_for(cell):
    return "FemaleLegs" if cell.endswith("_F") else "MaleLegs"


def bare_share(detail, slot):
    match = re.search(r"(?:^|;\s*)" + re.escape(slot) + r"\s+hidden=\d+\s+bare=([0-9]*\.?[0-9]+)", detail)
    if not match:
        raise ValueError("no measured bare share for %s in %r" % (slot, detail))
    return float(match.group(1))


def required_items(rows):
    items = set()
    for row in rows:
        cell = row["cell"].strip()
        slot = row["slot"].strip()
        if slot == "Chest":
            if base_item(cell) not in EXCLUDED_FROM_CATALOGUE:
                items.add(cell)
        elif slot == "Legs":
            bare = bare_share(row["detail"], legs_slot_for(cell))
            if bare >= LEGS_BARE_THRESHOLD:
                items.add(cell)
    return sorted(items)


def verify_against_directory(items, directory):
    actual = sorted(
        os.path.splitext(name)[0]
        for name in os.listdir(directory)
        if name.endswith(".json")
    )
    if items != actual:
        missing = sorted(set(actual) - set(items))
        extra = sorted(set(items) - set(actual))
        raise SystemExit(
            "existing mask set mismatch: missing=%s extra=%s" % (missing, extra)
        )
    return len(actual)


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument(
        "--csv",
        default=os.path.join("artifacts", "garmentswap-hide", "masks3", "required_masks.csv"),
    )
    parser.add_argument(
        "--output",
        default=os.path.join("Assets", "Editor", "UmaContent", "BodyHideRequired.txt"),
    )
    parser.add_argument(
        "--verify-dir",
        default=None,
        help="optional directory of existing <Item>.json masks to compare the generated set against",
    )
    parser.add_argument("--expect-count", type=int, default=EXPECTED_COUNT)
    args = parser.parse_args(argv)

    with open(args.csv, newline="", encoding="utf-8") as handle:
        rows = list(csv.DictReader(handle))

    items = required_items(rows)
    if len(items) != args.expect_count:
        raise SystemExit(
            "generated %d item(s), expected %d: %s" % (len(items), args.expect_count, ", ".join(items))
        )

    if args.verify_dir:
        count = verify_against_directory(items, args.verify_dir)
        print("verified %d item(s) against %s" % (count, args.verify_dir))

    folder = os.path.dirname(os.path.abspath(args.output))
    os.makedirs(folder, exist_ok=True)
    with open(args.output, "w", newline="\n", encoding="utf-8") as handle:
        handle.write("\n".join(items) + "\n")

    print("wrote %d item(s) to %s" % (len(items), args.output))
    for item in items:
        print(item)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
