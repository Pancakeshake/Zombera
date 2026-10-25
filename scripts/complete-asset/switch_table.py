"""Build the switch decision table: measurements in, hand-vs-auto table out.

For every row in `items.ITEMS` and every switch, this prints:

  * the hand value the registry uses now (resolved, so a default counts),
  * the auto value from `switch_auto.decide`,
  * the measured reason and the file the measurement came from,
  * AGREE / DISAGREE / NEEDS-RUN.

Measurements come from `artifacts/switch-auto-2/measure/<Item>.json` (`switch_measure.py`, raw source
and remesh output), `artifacts/switch-auto-2/waist/<Item>.json`, the cut logs, the fins-basecolor
JSONs and `artifacts/jacket-adopt/lab/LAB.json`. A row with no measurement gets the probe run on
the base blend (`--run-missing`; on by default). Writes `decisions.csv` and `DECISIONS.md` next to
this table, never into the registry or the pipeline.

    python scripts\\complete-asset\\switch_table.py [--run-missing]
"""
import argparse
import csv
import glob
import json
import os
import re
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
OUT = os.path.join(ROOT, "artifacts", "switch-auto-3")
LEGACY = os.path.join(ROOT, "artifacts", "switch-auto-2")
sys.path.insert(0, HERE)
import items  # noqa: E402
import switch_auto  # noqa: E402
import switch_rules_extra as extra  # noqa: E402

BLENDER = r"C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
PROBE = os.path.join(ROOT, "scripts", "blender", "switch_measure.py")
BASE_NEW = os.path.join(ROOT, "clothes-fit", "build218.blend")
BASE_OLD = os.path.join(ROOT, "clothes-fit", "build217.blend")
OLD = {"Backpack", "Camo_Hat", "Camo_Pants", "Camo_boots", "Swat Armour", "Swat Boots",
       "Swat Helmet", "Swat Pants", "Swat_Gloves", "White_Shirt"}

HAND_KEYS = {
    "openings": "openings", "source_clean": "source_clean", "size_from": "size_from",
    "sleeve_fit": "sleeve_fit", "jacket_point_clear": "jacket_point_clear",
    "remesh_split": "remesh_split", "strip_fins": "strip_fins",
    "basecolor_guard": "basecolor_guard", "place_lift_m": "place_lift_m",
    "drop_invented": "drop_invented",
}

# One line per DISAGREE: which value the existing evidence supports. Citations are reports/builds.
EVIDENCE = {
    ("Hi_Vis_Jacket", "openings"): "hand: the jacket sleeve path and `openings=jacket` were adopted after 20/22 checks (artifacts/jacket-adopt/REPORT.md §6); the loops are a valid closed-jacket set. Behaviourally identical to shirt (same expected multiset), so unknown by loops alone.",
    ("High_Collared_Jacket", "openings"): "hand: registry row and the committed jacket path; loops are hem+collar+cuffs, which is also a valid closed-jacket set (garment_openings.EXPECTED_ALTERNATIVES). Unknown by loops alone.",
    ("Police_Pants", "source_clean"): "hand: build-218 continuity on the ripped import; auto sees the measured 0 boundary loops, where a rips clean is a no-op and `all` only welds (artifacts/openings-gate/REPORT.md §4). Auto is what the measurement supports; hand is continuity only.",
    ("Swat Boots", "openings"): "auto: two 108 mm ankle loops are measured; hand `none` is the pinned old rule (items.py: 'PINNED, not measured'). Auto footwear is better supported by the loops; the pin was for the toe-to-heel pair orientation, not an absent aperture.",
    ("Swat_Gloves", "openings"): "auto: two 90 mm wrist loops are measured on the two hand islands; hand `none` is a pinned gate opt-out (items.py: 'pinned, not measured'). Auto gloves is better supported by the geometry.",
    ("Fire_Mans_Gloves", "openings"): "hand: 0 wrist loops, so the boundary loops do not support footwear/gloves either way; hand `none` is the pinned old rule and the source is a closed shell. UNKNOWN, leaning hand (the pins exist because the cut would otherwise gate a shell that fits).",
    ("Suit_Pants", "size_from"): "hand: 20/20 at the box scale in build241/242; the waist opening measures 0.773 m against a 1.150 m body section, so the opening rule would enlarge it 1.49x. Hand (no size_from) is better supported; the rule's waist basis is wrong for this source.",
    ("Brown_Leather_Gloves", "remesh_split"): "hand: the pair-split report says only Surgical fuses (artifacts/pair-split/REPORT.md §2), but this artifact (retopo-build234 padded) measures ONE 1043-vert island spanning both sides, i.e. fused. Auto x is supported by the artifact; whether the shipped build uses the same remesh is UNKNOWN.",
    ("Fur_Rimmed_Jacket", "strip_fins"): "hand: the fin collapse consumed a 7-vertex / 8.96 mm rim and the openings guard refused (artifacts/fins-basecolor/REPORT.md §3), so hand False is better supported; auto sees 4 collapsible fins but not their proximity to the rim.",
    ("Police_Shirt", "source_clean"): "auto: build218 source has 3 rips and the rips-only clean keeps hem/cuffs but misses the collar (artifacts/openings-gate/REPORT.md §1/§4); `all` is the row's stated build-218 behaviour.",
    ("Police_Hat", "source_clean"): "hand: 85 invented faces were removed at the cut (build219 cut-Police_Hat log) and the row reproduces build-218; auto 'rips' only sees 1 measured rip.",
    ("Police_Helmet", "source_clean"): "hand: build-218 continuity on a ripped import; auto 'rips' sees 0 rips and 2 loops. Unknown which clean is better.",
    ("Fire_Man_Helmet", "source_clean"): "hand: build-218 continuity; auto 'rips' sees 0 rips. The cut removed 8 invented faces (build219), but that is a cut membrane, not a source rip.",
    ("White_Shirt", "sleeve_fit"): "hand: 20/20 with the committed graded drop (artifacts/fits regress, e.g. artifacts/fins-basecolor/REPORT.md §8); auto arm is triggered by cuff z_frac 0.78 but that is a short sleeve (9 rings), so the hand value is better supported.",
    ("Hi_Vis_Jacket", "sleeve_fit"): "hand: the jacket path is 20/22 with the point clear (artifacts/jacket-adopt/REPORT.md §6); the arm path measured 16/22 with 37/29 inside (artifacts/long-sleeves/REPORT.md §4), so hand jacket is better supported.",
    ("High_Collared_Jacket", "sleeve_fit"): "hand: committed jacket row passes 20/22 (artifacts/jacket-adopt/REPORT.md §6); the arm path measured 16/22 (artifacts/long-sleeves/REPORT.md §4), so hand jacket is better supported.",
    ("Swat Armour", "sleeve_fit"): "hand: rigid is 22/22 on the cut row (artifacts/fins-basecolor/REPORT.md §8); rigidity is a material property, not geometry, so the auto 'arm' is not supported by a measurement. UNKNOWN for the rigid branch.",
    ("Leather_Pants", "place_lift_m"): "hand: 0.03 was the build-230/231 adopted rise; this artifact's armature modifier evaluates to a 30x span so no drop could be measured. UNKNOWN.",
    ("Camo_Pants", "place_lift_m"): "hand: no lift, fitted as the committed control; no usable waist artifact. UNKNOWN.",
    ("Suit_Pants", "place_lift_m"): "hand: 0.03 adopted in build242; the lift-0 build241 measures 23.3 mm below the waist, inside the 30 mm tolerance, so auto 0 is better supported.",
    ("Hi_Vis_Pants", "place_lift_m"): "auto: build241 (lift 0) measures 44.9 mm below the waist, outside 30 mm; hand 0 leaves the waistband low. Auto 0.04 is better supported.",
    ("Police_Pants", "place_lift_m"): "auto: build218 residual is 34.5 mm below the waist after the 30 mm nudge, i.e. 64.5 mm un-nudged -> 0.06; hand 0.03 is 30 mm short. Auto better supported, though the 0.03 was adopted to close a different gap.",
}

FIN_JSON = {}
for path in glob.glob(os.path.join(ROOT, "artifacts", "fins-basecolor", "fins-*.json")):
    try:
        FIN_JSON[os.path.basename(path)[5:-5]] = json.load(open(path))
    except ValueError:
        pass

def _tag(name):
    return re.sub(r"[^A-Za-z0-9_.-]", "_", name)

def _measure_path(name):
    return os.path.join(OUT, "measure", _tag(name) + ".json")

def _legacy_path(name, kind):
    return os.path.join(LEGACY, kind, _tag(name) + ".json")

def _overlay(name, data):
    """Fresh phase-2b probes on top of the cached phase-2a source measurement.

    * `remesh/` is the PRE-STRIP remesh probe - the mesh the fin gate runs on, with the rim built
      from `garment_openings.walk_loops` and each collapsible fin's collapse outcome measured.
    * `fitted/` is the fitted garment vs the POSED body stand-off (chest/shoulder p50/p90).
    """
    remesh_path = os.path.join(OUT, "remesh", _tag(name) + ".json")
    if os.path.exists(remesh_path):
        fresh = json.load(open(remesh_path)).get("remesh")
        if fresh:
            # Keep cached fields the fresh probe does not recompute (basecolor cage-hit share,
            # thickness) so a fin re-probe cannot erase the basecolor_guard evidence.
            merged = dict(data.get("remesh") or {})
            merged.update(fresh)
            data["remesh"] = merged
            if fresh.get("fins") is not None:
                data["fins"] = fresh["fins"]
    fit_path = os.path.join(OUT, "fit", _tag(name) + ".json")
    if os.path.exists(fit_path):
        sides = json.load(open(fit_path)).get("sides") or {}
        rows = {}
        for side, row in sides.items():
            tag = "male" if side == "M" else "female"
            rows[tag] = {"side": tag, "object": row.get("object"),
                         "chest": (row.get("bands") or {}).get("chest"),
                         "shoulder": (row.get("bands") or {}).get("shoulder"),
                         "thickness": row.get("thickness")}
        if rows:
            data["fitted"] = rows
    return data

def _run_missing(name):
    """Run the probe on the raw base when no cached measurement exists."""
    blend = BASE_OLD if name in OLD else BASE_NEW
    out = _measure_path(name)
    os.makedirs(os.path.dirname(out), exist_ok=True)
    cmd = [BLENDER, "--background", "--factory-startup", "--python", PROBE, "--",
           "--blend", blend, "--object", name, "--out", out]
    subprocess.run(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    return os.path.exists(out)

def _latest_cut():
    """{slug: {faces, removed, build}} from the newest CUT_INVENTED line per slug."""
    found = {}
    for log in glob.glob(os.path.join(ROOT, "clothes-fit", "build*", "steps", "02-cut", "cut-*.log")):
        build = int(re.search(r"build(\d+)", log).group(1)) if re.search(r"build(\d+)", log) else 0
        for line in open(log, encoding="utf-8", errors="replace"):
            match = re.match(r"CUT_INVENTED slug=(\S+) faces=(\d+) removed=(\d+)", line)
            if match:
                slug = match.group(1)
                if slug not in found or build >= found[slug]["build"]:
                    found[slug] = {"faces": int(match.group(2)), "removed": int(match.group(3)),
                                   "build": build, "log": os.path.relpath(log, ROOT)}
    return found

def _sleeve_faces(where):
    """Sleeve-located inside face centres out of a `where` line like '6 (cuff/wrist 6)'."""
    if not where:
        return None
    sleeve, unknown = 0, False
    for region, count in re.findall(r"([A-Za-z/ ]+?)\s+(\d+)", where):
        region = region.strip().lower()
        if "torso" in region:
            continue
        if any(word in region for word in ("cuff", "forearm", "upper arm", "armpit", "armhole")):
            sleeve += int(count)
        else:
            unknown = True
    return None if unknown and sleeve == 0 else sleeve

def _jacket_inside():
    """{garment: {sleeve_faces, where, build}} from the committed jacket lab."""
    out = {}
    path = os.path.join(ROOT, "artifacts", "jacket-adopt", "lab", "LAB.json")
    if not os.path.exists(path):
        return out
    for row in json.load(open(path)):
        if row.get("id") != "committed":
            continue
        sleeves = [_sleeve_faces(row.get("where_M")), _sleeve_faces(row.get("where_F"))]
        known = [value for value in sleeves if value is not None]
        out[row["garment"]] = {
            "sleeve_faces": sum(known) if known else None,
            "where": "M %s; F %s" % (row.get("where_M") or "-", row.get("where_F") or "-"),
            "build": 253,
        }
    return out

def load_measurement(name, rows):
    path = _measure_path(name)
    legacy = _legacy_path(name, "measure")
    if not os.path.exists(path) and os.path.exists(legacy):
        data = json.load(open(legacy))
    elif os.path.exists(path):
        data = json.load(open(path))
    elif not RUN_MISSING or not _run_missing(name):
        return None
    else:
        data = json.load(open(path))
    data["item"] = name
    data["slot"] = rows[name]["slot"]
    slug = items.slug(name)
    cut = CUT.get(slug)
    if cut:
        data["cut"] = cut
    if name in JACKET_INSIDE:
        data["jacket_inside"] = JACKET_INSIDE[name]
    waist_path = os.path.join(OUT, "waist", _tag(name) + ".json")
    if not os.path.exists(waist_path):
        waist_path = _legacy_path(name, "waist")
    if os.path.exists(waist_path):
        data["waist"] = json.load(open(waist_path))
    return _overlay(name, data)

def _hand(rows, name, switch):
    """The value the pipeline consumes; an absent key means the registry default."""
    value = rows[name].get(HAND_KEYS[switch])
    if switch == "place_lift_m":
        return 0.0 if value is None else value
    if switch == "size_from":
        return "" if value is None else value
    if switch == "jacket_point_clear":
        return value
    if switch == "source_clean":
        return False if value is None else value
    if switch == "openings":
        return value
    return False if value is None else value

def _same(hand, auto):
    if isinstance(hand, bool) or isinstance(auto, bool):
        return bool(hand) == bool(auto)
    if isinstance(hand, (int, float)) and isinstance(auto, (int, float)):
        return abs(float(hand) - float(auto)) < 1e-9
    return (hand or None) == (auto or None)

def _show(value):
    if value is None:
        return "-"
    if value is False:
        return "False"
    if value == "":
        return "(default)"
    if isinstance(value, float):
        return "%.3f" % value
    return str(value)

def _evidence(row):
    explicit = EVIDENCE.get((row["garment"], row["switch"]))
    if explicit:
        return explicit
    if row["switch"] == "drop_invented":
        return ("auto: the newest cut log measured 0 invented faces, so the hand `True` is a "
                "precautionary no-op on this row; auto False is what the cut measurement supports "
                "(behaviourally identical).")
    if row["switch"] == "source_clean":
        if row["hand"] == "False":
            return ("auto: the source has authored loops and 0 measured rips, so a rips-only clean "
                    "is a no-op (`decision=skip`, artifacts/openings-gate/REPORT.md §4); hand False "
                    "leaves the clean off. Both are inert; the brief's rule picks rips.")
        return ("auto: 0 boundary loops, so a rips clean is a no-op; the hand value cannot change "
                "this mesh. Equally inert.")
    if row["switch"] == "strip_fins":
        return ("auto: the fin gate matched collapsible face(s), but only Button/Denim/Gym and the "
                "fins-basecolor controls were studied (REPORT §2/§3); this row was not render-read, "
                "so the auto True is a candidate, not an accepted texture change - UNKNOWN.")
    if row["switch"] == "basecolor_guard":
        return ("auto: the share is inside the refill band, but only Hi_Vis_Pants was render-accepted "
                "(fins-basecolor REPORT §6); this row was not render-tested - UNKNOWN.")
    return "unknown from the collected evidence (hand `%s` vs auto `%s`)." % (row["hand"], row["auto"])

def _source(name, switch, data):
    files = [os.path.relpath(_measure_path(name), ROOT)]
    if not os.path.exists(_measure_path(name)):
        files = [os.path.relpath(_legacy_path(name, "measure"), ROOT)]
    if switch == "strip_fins" and os.path.exists(os.path.join(OUT, "remesh", _tag(name) + ".json")):
        files.append(os.path.relpath(os.path.join(OUT, "remesh", _tag(name) + ".json"), ROOT))
    if switch in ("openings", "sleeve_fit") \
            and os.path.exists(os.path.join(OUT, "fit", _tag(name) + ".json")):
        files.append(os.path.relpath(os.path.join(OUT, "fit", _tag(name) + ".json"), ROOT))
    if switch == "drop_invented" and data.get("cut"):
        files.append(data["cut"]["log"])
    if switch == "place_lift_m" and data.get("waist"):
        path = os.path.join(OUT, "waist", _tag(name) + ".json")
        files.append(os.path.relpath(path if os.path.exists(path)
                                     else _legacy_path(name, "waist"), ROOT))
    if switch == "jacket_point_clear" and data.get("jacket_inside"):
        files.append("artifacts/jacket-adopt/lab/LAB.json")
    return "; ".join(files)

def main():
    global RUN_MISSING, CUT, JACKET_INSIDE
    parser = argparse.ArgumentParser()
    parser.add_argument("--run-missing", action="store_true", default=True)
    opts = parser.parse_args()
    RUN_MISSING = opts.run_missing
    rows = {name: items.resolve(name) for name in items.ITEMS}
    CUT = _latest_cut()
    JACKET_INSIDE = _jacket_inside()
    os.makedirs(OUT, exist_ok=True)

    records, by_switch = [], {}
    for name in items.ITEMS:
        data = load_measurement(name, rows)
        if data is None:
            for switch in switch_auto.SWITCHES:
                records.append({"garment": name, "slot": rows[name]["slot"],
                                "switch": switch[0], "hand": _show(_hand(rows, name, switch[0])),
                                "auto": "needs run", "measurement": "no measurement artifact",
                                "source": "-", "status": "NEEDS-RUN"})
                by_switch.setdefault(switch[0], []).append("NEEDS-RUN")
            continue
        decided = switch_auto.decide(data)
        for switch, _rule in switch_auto.SWITCHES:
            hand = _hand(rows, name, switch)
            result = decided[switch]
            auto = result["value"]
            inert = False
            if result["needs_run"]:
                status, auto_text = "NEEDS-RUN", "needs run"
            else:
                same = _same(hand, auto)
                inert = (not same) and bool(result.get("inert")) and extra.inert_pair(
                    switch, hand, auto, data)
                status = "AGREE" if (same or inert) else "DISAGREE"
                auto_text = _show(auto) + (" (inert)" if inert else "")
            records.append({"garment": name, "slot": rows[name]["slot"], "switch": switch,
                            "hand": _show(hand), "auto": auto_text,
                            "measurement": result["reason"], "source": _source(name, switch, data),
                            "status": status, "inert": inert})
            by_switch.setdefault(switch, []).append(status)

    with open(os.path.join(OUT, "decisions.csv"), "w", newline="", encoding="utf-8") as handle:
        writer = csv.DictWriter(handle, fieldnames=("garment", "slot", "switch", "hand", "auto",
                                                    "measurement", "source", "status", "inert"))
        writer.writeheader()
        writer.writerows(records)

    counts = {switch: {"AGREE": 0, "DISAGREE": 0, "NEEDS-RUN": 0} for switch, _ in switch_auto.SWITCHES}
    for row in records:
        counts[row["switch"]][row["status"]] += 1

    lines = ["# Per-row switch decisions (phase 2b, read-only)", "",
             "Auto values from `scripts/complete-asset/switch_auto.py`; measurements from "
             "`scripts/blender/switch_measure.py` (phase-2a source pass cached under "
             "`switch-auto-2/measure`, phase-2b pre-strip remesh and fitted stand-off under "
             "`switch-auto-3/remesh` and `switch-auto-3/fit`). Nothing here is wired into the "
             "pipeline or into `items.py`.", "",
             "## Agreement per switch", "",
             "| switch | agree | disagree | needs run |", "|---|---|---|---|"]
    for switch, _rule in switch_auto.SWITCHES:
        value = counts[switch]
        lines.append("| `%s` | %d | %d | %d |" % (switch, value["AGREE"], value["DISAGREE"],
                                                  value["NEEDS-RUN"]))
    lines.append("")
    for switch, _rule in switch_auto.SWITCHES:
        lines += ["## `%s`" % switch, "",
                  "| garment | slot | hand | auto | measurement | source | status |",
                  "|---|---|---|---|---|---|---|"]
        for row in records:
            if row["switch"] != switch:
                continue
            tag = row["status"] + (" (inert)" if row.get("inert") else "")
            lines.append("| %s | %s | `%s` | `%s` | %s | %s | **%s** |"
                         % (row["garment"], row["slot"], row["hand"], row["auto"],
                            row["measurement"].replace("|", "/"),
                            row["source"].replace("|", "/"), tag))
        lines.append("")
    lines += ["## DISAGREE — which value the existing evidence supports", ""]
    for row in records:
        if row["status"] != "DISAGREE":
            continue
        line = _evidence(row)
        lines.append("- **%s / %s** — %s" % (row["garment"], row["switch"], line))
    lines += ["", "## NEEDS-RUN", ""]
    for row in records:
        if row["status"] == "NEEDS-RUN":
            lines.append("- **%s / %s** — %s" % (row["garment"], row["switch"], row["measurement"]))
    with open(os.path.join(OUT, "DECISIONS.md"), "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines) + "\n")

    print("records=%d  %s" % (len(records), "  ".join(
        "%s A%d D%d N%d" % (switch, counts[switch]["AGREE"], counts[switch]["DISAGREE"],
                            counts[switch]["NEEDS-RUN"]) for switch, _ in switch_auto.SWITCHES)))
    for row in records:
        if row["status"] == "DISAGREE":
            print("DISAGREE %-24s %-20s hand=%-10s auto=%-10s | %s"
                  % (row["garment"], row["switch"], row["hand"], row["auto"],
                     row["measurement"][:90]))
    return 0

if __name__ == "__main__":
    sys.exit(main())
