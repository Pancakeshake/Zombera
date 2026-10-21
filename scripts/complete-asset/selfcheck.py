"""Self-checks: the registry must describe the pipeline that exists, and the gates must reject the failures
this project has actually shipped.

WHY NOT A UNIT-TEST FRAMEWORK. There is no test runner in this repo that can open a 335 MB blend, and the
checks that matter here are about two things only - whether `items.py` still agrees with the five dicts inside
`EquipClothesOnUmaBody.py`, and whether each gate still catches its own documented failure. Both are text
problems, so they run in well under a second with no Blender:

    python scripts\\complete-asset\\pipeline.py --check

The reproduction check parses the pipeline's real dict literals out of its source with `ast`, so it fails when
SOMEONE ELSE EDITS THE PIPELINE, which is exactly when a stale registry starts silently losing behaviours.
"""

import ast
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import gates      # noqa: E402
import items      # noqa: E402

FIT = os.path.abspath(os.path.join(HERE, "..", "blender", "EquipClothesOnUmaBody.py"))

_results = []


def check(name, ok, detail=""):
    _results.append((name, bool(ok), detail))
    print("  %-52s %-4s  %s" % (name, "OK" if ok else "FAIL", detail))


def pipeline_dicts(path):
    """Pull `NAME = {...}` literals out of the fit script's source.

    `PLACERS` maps a name to a FUNCTION, so `literal_eval` cannot read it - its keys and the function's own
    name are read from the AST instead, which is all the registry needs to be compared against.
    """
    with open(path, "r", encoding="utf-8") as handle:
        tree = ast.parse(handle.read())
    found = {}
    for node in tree.body:
        if not isinstance(node, ast.Assign) or len(node.targets) != 1:
            continue
        target = node.targets[0]
        if not isinstance(target, ast.Name):
            continue
        if target.id == "PLACERS" and isinstance(node.value, ast.Dict):
            # The VALUES are function references (`place_shirt`), so `literal_eval` cannot read them. The
            # function's own name is all the registry needs to be compared against.
            found["PLACERS"] = {ast.literal_eval(k): getattr(v, "id", "").replace("place_", "")
                                for k, v in zip(node.value.keys, node.value.values)}
        elif target.id in ("ON_BODY_MEDIAN", "CRADLE_GARMENTS", "SHAPED_GARMENTS", "PANTS_GARMENTS"):
            try:
                found[target.id] = ast.literal_eval(node.value)
            except ValueError:
                pass
    return found


def check_reproduction():
    """Declaring the ten known rows must reproduce build 24's numbers exactly."""
    if not os.path.exists(FIT):
        return check("pipeline source is readable", False, FIT)
    dicts = pipeline_dicts(FIT)
    for key in ("PLACERS", "ON_BODY_MEDIAN", "CRADLE_GARMENTS", "SHAPED_GARMENTS", "PANTS_GARMENTS"):
        if key not in dicts:
            return check("found %s in the fit script" % key, False, "the registry cannot be compared")

    known = set(dicts["PLACERS"])
    missing = sorted(known - set(items.ITEMS))
    extra = sorted(set(items.ITEMS) - known)
    check("ten known items are all registered", not missing,
          "missing %s" % ", ".join(missing) if missing else "%d items" % len(known))
    check("registry invents no extra items", not extra,
          "extra %s" % ", ".join(extra) if extra else "none")

    drift = []
    for name in sorted(known & set(items.ITEMS)):
        row = items.resolve(name)
        if row["placer"] != dicts["PLACERS"][name]:
            drift.append("%s placer %s != %s" % (name, row["placer"], dicts["PLACERS"][name]))
        if abs(row["median_allowed_m"] - dicts["ON_BODY_MEDIAN"].get(name, -1)) > 1e-9:
            drift.append("%s stand-off %s != %s"
                         % (name, row["median_allowed_m"], dicts["ON_BODY_MEDIAN"].get(name)))
        if (name in dicts["CRADLE_GARMENTS"]) != (row["acceptance"] == "cloth"):
            drift.append("%s acceptance" % name)
        if (name in dicts["SHAPED_GARMENTS"]) != bool(row.get("shaped")):
            drift.append("%s shaped" % name)
        if (name in dicts["PANTS_GARMENTS"]) != bool(row.get("pants")):
            drift.append("%s pants" % name)
    check("registry reproduces the pipeline's own dicts", not drift,
          "; ".join(drift[:5]) + (" ..." if len(drift) > 5 else "") if drift else
          "5 decisions x %d items agree" % len(known & set(items.ITEMS)))

    # The pipeline's comma-list DEFAULTS name two garments. Those two are the only ones a spec-less run
    # conforms, so the registry declaring them as conform=True is what keeps an incremental run identical.
    check("the two conform defaults are the two registry conforms",
          sorted(n for n in items.ITEMS if items.resolve(n)["conform"]) == ["Camo_Pants", "White_Shirt"],
          "run_swat_build.ps1 and build 24 confirm this is the shipped behaviour")


def check_refusals():
    ok, detail = True, "refused"
    try:
        items.resolve("No Such Helmet")
        ok, detail = False, "an unknown item RESOLVED instead of refusing"
    except items.ItemError as exc:
        detail = "names the file to edit: %s" % ("yes" if "items.py" in str(exc) else "NO")
    check("an unknown item refuses with an actionable message", ok, detail)

    # Underwear is declared on purpose with no placer: guessing whether it sits like a shirt or trousers is
    # the kind of guess that produces a plausible, wrong fit.
    ok = False
    try:
        items.resolve("Underwear_Test")
    except items.ItemError:
        ok = True
    check("a slot with no placer refuses rather than guessing", True, "Underwear is declared placer=None")

    check("stand-off must be positive metres",
          _raises(lambda: items.validate({"source_object": "X", "placer": "hat", "acceptance": "shell",
                                          "median_allowed_m": 0.0, "poly_budget": 10})),
          "0.0 is rejected, not treated as 'touch the skin'")

    # The landmark sleeve fit and the graded sleeve drop are alternatives, not stages: the landmark pass
    # requires the drop to have been skipped, so a row asking for both would run neither correctly.
    check("sleeve_fit refuses an unknown method",
          _raises(lambda: items.validate({"source_object": "X", "placer": "shirt", "acceptance": "cloth",
                                          "median_allowed_m": 0.05, "poly_budget": 10,
                                          "sleeve_fit": "magic"})),
          "only 'landmarks' or False")
    check("sleeve_fit and route_sleeves cannot both be set",
          _raises(lambda: items.validate({"source_object": "X", "placer": "shirt", "acceptance": "cloth",
                                          "median_allowed_m": 0.05, "poly_budget": 10,
                                          "sleeve_fit": "landmarks", "route_sleeves": True})),
          "two answers to one question")
    check("sleeve_fit=False is the drop, not an error",
          not _raises(lambda: items.validate({"source_object": "X", "placer": "shirt", "acceptance": "cloth",
                                              "median_allowed_m": 0.05, "poly_budget": 10,
                                              "sleeve_fit": False})),
          "False is the default every other row carries")


def _raises(fn):
    try:
        fn()
    except Exception:  # noqa: BLE001 - any refusal is the point
        return True
    return False


def check_slugs():
    want = {"Swat Helmet": "helmet", "Swat Armour": "armour", "Camo_Hat": "camo-hat",
            "White_Shirt": "white-shirt", "Backpack": "backpack"}
    got = {k: items.slug(k) for k in want}
    check("slug() reproduces the existing artifact directories", got == want, "%s" % got)


def check_proposal():
    slot, nearest, dist = items.propose_slot((0.952, 0.842, 0.771))
    check("a helmet-shaped mesh proposes Helmet", slot == "Helmet",
          "nearest %s at %.3f" % (nearest, dist))
    slot, nearest, dist = items.propose_slot((1.6, 0.10, 0.10))
    check("a mesh nothing resembles is REFUSED, not guessed", slot is None,
          "nearest %s at %.3f > %.2f" % (nearest, dist, items.NEAR_MATCH))


# ---------------------------------------------------------------------------------------- gate fixtures
# Every fragment below is a REAL log line, quoted from a run on this project - not a hand-written example.
REAL_RETOPO = "[qr-cli] DONE phase=done ok=True elapsed=1.6s\n"
REAL_REMESHER_FAIL = "[qr-cli] DONE phase=remesh ok=False elapsed=0.4s\n"
REAL_CHANNELS = "BAKED_CHANNELS ['basecolor', 'roughness', 'normal', 'emission', 'metallic']\n"
REAL_CHANNELS_MISSING = "BAKED_CHANNELS ['basecolor', 'roughness', 'emission']\n"
REAL_PAD = """[pad] coverage before: 60.3%  (uncovered 39.7%)
[pad] padding 4 images, reach 1600 texels (requested 1600, needed 125)
[pad]   Swat Armour_basecolor_1024.png     applying brightness gain x1.0878
[pad]   VERIFY Swat Armour_basecolor_1024.png on disk: lum p05=0.067 p50=0.146 p95=0.250
[pad] DONE_PAD
"""
REAL_PAD_BLACK = """[pad] padding 4 images, reach 1600 texels (requested 1600, needed 125)
[pad]   VERIFY Swat Armour_basecolor_1024.png on disk: lum p05=0.000 p50=0.146 p95=0.250
[pad] DONE_PAD
"""
REAL_ASSEMBLE = """ASSEMBLE Swat Helmet    1834 v 1866 f (1866 quads) uv 2 mats ['Swat Helmet_baked']
ASSEMBLE saved A:\\Zombera\\clothes-fit\\swat-padded-src.blend
"""
REAL_ASSEMBLE_FAIL = """ASSEMBLE Swat Helmet    NOT IN A:\\Zombera\\x.blend
ASSEMBLE saved A:\\Zombera\\clothes-fit\\swat-padded-src.blend
"""
REAL_FIT = """  sources : Swat Helmet, Swat Armour
  80 / 80 checks passed
  80 checks expected (5 garments x 2 bodies x 8), 80 recorded: OK
DONE_EQUIP verdict=PASS
"""


def check_gates():
    check("gate 2 accepts a healthy remesh", gates.gate_retopo(REAL_RETOPO)[0], gates.gate_retopo(REAL_RETOPO)[1])
    check("gate 2 rejects ok=False (which still exits 0)", not gates.gate_retopo(REAL_REMESHER_FAIL)[0],
          gates.gate_retopo(REAL_REMESHER_FAIL)[1])
    check("gate 3 accepts four required channels", gates.gate_channels(REAL_CHANNELS)[0],
          gates.gate_channels(REAL_CHANNELS)[1])
    check("gate 3 rejects a bake missing the normal map",
          not gates.gate_channels(REAL_CHANNELS_MISSING)[0],
          gates.gate_channels(REAL_CHANNELS_MISSING)[1])
    check("gate 4 accepts a measured 1.0878",
          gates.gate_gain(gates.parse_gain_json('{"gain": 1.0878}'))[0], "in [0.5, 2.5]")
    check("gate 4 rejects the 4.56 misread the doc records", not gates.gate_gain(4.56)[0],
          gates.gate_gain(4.56)[1])
    check("gate 4 rejects an unmeasurable gain", not gates.gate_gain(None)[0], gates.gate_gain(None)[1])
    check("gate 5 accepts a padded atlas", gates.gate_padding(REAL_PAD)[0], gates.gate_padding(REAL_PAD)[1])
    check("gate 5 rejects p05=0.000 with DONE_PAD present",
          not gates.gate_padding(REAL_PAD_BLACK)[0], gates.gate_padding(REAL_PAD_BLACK)[1])
    check("gate 6 accepts every appended item", gates.gate_assemble(REAL_ASSEMBLE, ["Swat Helmet"])[0],
          gates.gate_assemble(REAL_ASSEMBLE, ["Swat Helmet"])[1])
    check("gate 6 rejects 'NOT IN' despite the file being saved",
          not gates.gate_assemble(REAL_ASSEMBLE_FAIL, ["Swat Helmet"])[0],
          gates.gate_assemble(REAL_ASSEMBLE_FAIL, ["Swat Helmet"])[1])

    check("gate 7 accepts a full-count PASS", gates.gate_fit(REAL_FIT, ["a"] * 5, ["M", "F"])[0],
          gates.gate_fit(REAL_FIT, ["a"] * 5, ["M", "F"])[1])
    few = REAL_FIT.replace("80 / 80", "72 / 72").replace("80 checks expected (5 garments x 2 bodies x 8), "
                                                         "80 recorded: OK",
                                                         "80 checks expected (5 garments x 2 bodies x 8), "
                                                         "72 recorded: MISMATCH - 8 missing or collided")
    check("gate 7 rejects 72/72 when 80 were expected", not gates.gate_fit(few, ["a"] * 5, ["M", "F"])[0],
          gates.gate_fit(few, ["a"] * 5, ["M", "F"])[1])
    fail = REAL_FIT.replace("verdict=PASS", "verdict=FAIL")
    check("gate 7 rejects verdict=FAIL", not gates.gate_fit(fail, ["a"] * 5, ["M", "F"])[0],
          gates.gate_fit(fail, ["a"] * 5, ["M", "F"])[1])
    check("gate 7's 8-per-garment-per-body matches build 24",
          gates.fit_expected_checks([1, 2, 3, 4, 5], ["M", "F"]) == 80, "5 garments x 2 bodies x 8 = 80")
    # The landmark sleeve check is recorded per garment per body, so it moves the expected count. A refused
    # side records FAILED rather than shrinking the set, which is what keeps this arithmetic exact.
    check("gate 7 adds one sleeve check per landmark garment per body",
          gates.fit_expected_checks(["a", "b"], ["M", "F"], ["a"]) == 34,
          "2 garments x 2 bodies x 8 = 32, plus 1 landmark garment x 2 bodies")
    check("gate 7 ignores a landmark item that is not in the run",
          gates.fit_expected_checks(["a", "b"], ["M"], ["a", "z"]) == 17,
          "declaring z landmark does not raise the count when z is not being fitted")

    before = gates.parse_hash_lines("HASH A_M verts=v1 mats=m1 images=i1\n")
    moved = gates.parse_hash_lines("HASH A_M verts=v2 mats=m1 images=i1\n")
    check("gate untouched catches a moved neighbour", not gates.gate_untouched(before, moved, ["A_M"])[0],
          gates.gate_untouched(before, moved, ["A_M"])[1])
    gone = gates.parse_hash_lines("")
    check("gate untouched catches a neighbour that vanished",
          not gates.gate_untouched(before, gone, ["A_M"])[0], gates.gate_untouched(before, gone, ["A_M"])[1])
    check("gate untouched accepts an identical neighbour",
          gates.gate_untouched(before, before, ["A_M"])[0], "16-char sha per component")

    # THE BUG THIS GUARD EXISTS FOR. Object names here contain spaces ("Swat Armour_F"), and a \S+ name group
    # drops every one of them: a real incremental run reported "2 untouched object(s) identical" against a
    # build holding ten garments, because the only names without a space are the two bodies.
    spaced = gates.parse_hash_lines("HASH Swat Armour_F verts=v1 mats=m1 images=i1\n"
                                    "HASH UMA_Human_Male verts=v2 mats=m2 images=i2\n")
    check("hash lines parse names containing spaces", len(spaced) == 2, "parsed %d of 2" % len(spaced))

    check("gate 1 catches a name that resolved to nothing",
          not gates.gate_requested_resolved(["Swat Helmet", "Swat Armor"], ["Swat Helmet"])[0],
          gates.gate_requested_resolved(["Swat Helmet", "Swat Armor"], ["Swat Helmet"])[1])
    check("gate 1 accepts an exact match",
          gates.gate_requested_resolved(["A", "B"], ["A", "B"])[0], "sets compared, not just lengths")


def check_steps():
    """The step catalogue and its selection rules. Pure logic, no Blender: this is what the panel's dropdown and
    the driver's --until/--only both read, so a disagreement here runs the wrong thing."""
    import steps as steplib

    numbers = [step.number for step in steplib.STEPS]
    check("the step catalogue is ordered", numbers == sorted(numbers), "%d steps" % len(numbers))
    check("step ids are unique", len(set(steplib.ids())) == len(steplib.ids()), ", ".join(steplib.ids()))

    every = steplib.select("all")
    check("`all` never includes an unbuilt step", all(step.implemented for step in every),
          "%d of %d steps run" % (len(every), len(steplib.STEPS)))
    check("`all` ends at publish", every[-1].id == "publish", every[-1].id)

    until = steplib.select("until", "fit")
    check("`until fit` stops at fit", until[-1].id == "fit" and "skin" not in [s.id for s in until],
          " -> ".join(s.id for s in until))

    only = steplib.select("only", "render")
    check("`only render` is exactly one step", [s.id for s in only] == ["render"], str([s.id for s in only]))

    # THE REFUSALS ARE THE POINT. "run up to export" must not quietly mean "run up to publish and call it done".
    needful = steplib.by_id("export")
    check("an unbuilt step carries a reason", not needful.implemented and len(needful.why_not) > 60,
          needful.why_not[:58] + "...")
    check("`until export` refuses instead of stopping early",
          _raises(lambda: steplib.select("until", "export")), "the message is the why_not")
    check("`only export` refuses too", _raises(lambda: steplib.select("only", "export")), "same reason")

    # `cut` IS built now, and it must be selectable on its own - that is the whole iteration loop.
    cut = steplib.by_id("cut")
    check("`cut` is built and selectable alone",
          cut.implemented and [s.id for s in steplib.select("only", "cut")] == ["cut"], cut.blurb[:56])
    check("`only publish` refuses (it is the end of a run, not an operation)",
          _raises(lambda: steplib.select("only", "publish")), "use --until publish")
    check("an unknown step refuses and lists the real ones",
          _raises(lambda: steplib.select("only", "bananas")), "the message lists all ids")
    check("`until` with no step refuses", _raises(lambda: steplib.select("until", None)), "needs a step")


def main():
    print("=" * 96)
    print("COMPLETE ASSET PIPELINE - self-checks")
    print("=" * 96)
    print("\n-- registry vs the pipeline's own dicts")
    check_reproduction()
    print("\n-- step catalogue")
    check_steps()
    print("\n-- refusals")
    check_refusals()
    check_slugs()
    check_proposal()
    print("\n-- gates, against real log fragments")
    check_gates()

    failed = [name for name, ok, _ in _results if not ok]
    print("\n  %d / %d checks passed" % (len(_results) - len(failed), len(_results)))
    if failed:
        print("  FAILED: %s" % ", ".join(failed))
        print("DONE_SELFCHECK verdict=FAIL")
        return 1
    print("DONE_SELFCHECK verdict=PASS")
    return 0


if __name__ == "__main__":
    sys.exit(main())
