"""The seven gates: the checks that decide whether a stage actually did its job.

WHY THIS IS A SEPARATE, PURE MODULE. Every gate in this repo is an artifact-exists test plus a log-marker
grep, and NOT ONE OF THEM MAY USE AN EXIT CODE: a healthy Blender run here exits 1 (measured repeatedly -
stderr DeprecationWarnings become a terminating error under PowerShell's `Stop`). Three shipped gates read a
log and then never compared the number they read, and one of them (`run_swat_build.ps1:108-111`) printed
"N / N checks passed" without comparing N to anything while a comment above it claimed the count WAS the gate.

So the gates live here as plain functions over text, with no Blender and no filesystem access, because a gate
that cannot be tested without a 52-second bake does not get tested. Every threshold below is calibrated
against a real log quoted in the docstring.

Each returns `(ok, detail)`. `detail` is what a human needs when it fails, and it is printed either way.
"""

import json
import re

# A PAIRED GARMENT PUTS ONE PIECE ON EACH SIDE. The wardrobe slot names the sides; the fitted
# object's two largest islands must each sit nearest a DIFFERENT one of them, within
# `PAIR_MAX_M`. This is the check the fit report never had: clothes-fit/build242 fitted a
# Brown_Leather_Gloves whose remesh had fused the pair into one island and both gloves sat on the
# LEFT hand (centroid 85 mm from `LeftHand`, 1.30 m from `RightHand`) while every existing fit
# number passed it - a pair worn on one hand intersects nothing.
PAIR_SLOTS = {"Hands": ("LeftHand", "RightHand"), "Feet": ("LeftFoot", "RightFoot")}
# Islands under 2% of the vertices are ignored: the rule is about the pieces that carry the pair,
# not about the many near-degenerate shells a remesh leaves behind.
PAIR_SMALL_ISLAND_SHARE = 0.02
# Measured on the passing controls, not guessed (the sweep in `artifacts/pair-check/REPORT.md` lists every
# island's distance): the worst passing glove island is 0.148 m from its hand and the worst passing boot
# island 0.141 m from its foot, while a wrong-side HAND island is ~1.2 m away. Hands 0.160 m leaves 8% headroom
# over the glove control; Feet 0.200 m leaves 42% over the boot control. The tolerance is not what separates
# a fused pair - a fused centroid sits 0.085 m from one hand - the island COUNT does; this only rejects an
# island that is nearest one side while floating nowhere near it.
PAIR_MAX_M = {"Hands": 0.160, "Feet": 0.200}


def pair_slot(item):
    """The wardrobe slot when `item` is a paired Hands/Feet registry row, else None.

    Read from `items.py`, never from a name list: the registry is the one place a slot lives, and
    a row that moves out of Hands/Feet must lose the check without anyone editing this module.
    """
    try:
        import items as registry
        slot = registry.resolve(str(item))["slot"]
    except Exception:
        return None
    return slot if slot in PAIR_SLOTS else None


def pair_items(items):
    """{item: slot} for the paired garments in `items`; order follows the input."""
    found = {}
    for item in items or ():
        name = str(item).strip()
        slot = pair_slot(name) if name else None
        if slot:
            found[name] = slot
    return found


def pair_island_verdict(points, tris, bones, slot, tolerance_m=None):
    """One island on each side, or a reason it is not a pair.

    `points` are evaluated world-space vertex coordinates (any 3-item sequence), `tris` its polygons
    (vertex-index sequences), and `bones` a {bone-name: coordinate} map for the body's own rig - the
    fit passes `rig.matrix_world @ bone.head_local`, the same rest-bone position `measure_body` uses.
    Pure Python so the self-check can drive synthetic islands through it with no Blender.

    Returns `(ok, detail, rows)`. `rows` carries the measurement for the report/sweep table: one
    entry per counted island with its vertex count, centroid and distance to BOTH side bones.
    """
    left_name, right_name = PAIR_SLOTS[slot]
    tol = PAIR_MAX_M[slot] if tolerance_m is None else float(tolerance_m)
    missing = [n for n in (left_name, right_name) if n not in bones]
    if missing:
        return False, "bone(s) missing on this rig: %s" % ", ".join(missing), []
    if not points or not tris:
        return False, "empty mesh: no islands to measure", []

    parent = list(range(len(points)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for tri in tris:
        root = find(tri[0])
        for j in tri[1:]:
            rj = find(j)
            if rj != root:
                parent[rj] = root

    groups = {}
    for tri in tris:
        root = find(tri[0])
        group = groups.get(root)
        if group is None:
            group = set()
            groups[root] = group
        group.update(tri)
    limit = PAIR_SMALL_ISLAND_SHARE * len(points)
    counted = sorted((sorted(v) for v in groups.values() if len(v) >= limit), key=len, reverse=True)

    def centroid(indices):
        n = float(len(indices))
        return tuple(sum(points[i][k] for i in indices) / n for k in range(3))

    def distance(a, b):
        return ((a[0] - b[0]) ** 2 + (a[1] - b[1]) ** 2 + (a[2] - b[2]) ** 2) ** 0.5

    rows = []
    for indices in counted[:2]:
        c = centroid(indices)
        dist = {left_name: distance(c, bones[left_name]), right_name: distance(c, bones[right_name])}
        nearest = min(dist, key=dist.get)
        rows.append({"verts": len(indices), "centroid": c, "nearest": nearest,
                     "distance": dist[nearest], "distances": dist})

    if len(counted) < 2:
        row = rows[0] if rows else None
        if row is None:
            return False, "no island holds 2%% of the vertices", []
        return False, ("FUSED PAIR: one island (%d verts, %s %.3f m / %s %.3f m) - a pair split into "
                       "one piece per side is required, not one piece" %
                       (row["verts"], left_name, row["distances"][left_name],
                        right_name, row["distances"][right_name])), rows

    a, b = rows
    extra = (" (+%d smaller island(s) over 2%%)" % (len(counted) - 2)) if len(counted) > 2 else ""
    detail = ("islands %d/%d verts%s: island 1 nearest %s %.3f m, island 2 nearest %s %.3f m "
              "(tolerance %.3f m)" % (a["verts"], b["verts"], extra, a["nearest"], a["distance"],
                                      b["nearest"], b["distance"], tol))
    if a["nearest"] == b["nearest"]:
        side = "hand" if slot == "Hands" else "foot"
        return False, detail + " - BOTH pieces on the same %s" % side, rows
    for row in rows:
        if row["distance"] > tol:
            return False, detail + " - %.3f m exceeds the %.3f m tolerance" % (row["distance"], tol), rows
    return True, detail, rows

# The four channels a garment must ship. `emission` is deliberately NOT required: a cloth garment has no
# emission, and `qr_bake_textures.py:204` lists five CHANNELS where the fifth is optional - it prints
# `SKIP emission: ... is neither linked nor non-zero` and carries on.
REQUIRED_CHANNELS = ("basecolor", "roughness", "normal", "metallic")

# Checks `verify()` records per garment per body. Mirrors `CHECKS_PER_GARMENT` in EquipClothesOnUmaBody.py;
# the two are pinned together by a self-check because the fit runs inside Blender and cannot import this.
PER_GARMENT = 10

# The bake darkens, so the padding applies a measured gain. The doc for `measure_albedo_gain.py` records the
# measurement reading 4.56 where the true ratio was 1.95, so an out-of-window value is a measurement failure,
# not a brightness one. Real swat set: 1.0285, 1.0373, 1.0418, 1.0589, 1.0878.
GAIN_MIN, GAIN_MAX = 0.5, 2.5

# A padded atlas has its empty area flooded with island colour, so its darkest 5% is still fabric. Measured on
# the five swat atlases: p05 = 0.029, 0.047, 0.051, 0.059, 0.067. The documented failure (24 averaging passes)
# measured p05 = 0.000. The threshold sits an order of magnitude below the worst healthy value.
PAD_P05_MIN = 0.005


def _fail(detail):
    return False, detail


def gate_requested_resolved(requested, resolved):
    """1. Every requested item resolved to exactly one object - and nothing extra.

    The expensive version of this failure is silent: `main()` filtered its garment list with
    `if bpy.data.objects.get(n) is not None`, so a typo in one name turned "fit the helmet" into a clean run
    that never touched a helmet. Comparison is on ordered lists, so a duplicate request is also a failure.
    """
    requested = [str(r).strip() for r in requested if str(r).strip()]
    resolved = [str(r).strip() for r in resolved if str(r).strip()]
    missing = [r for r in requested if r not in resolved]
    extra = [r for r in resolved if r not in requested]
    if missing:
        return _fail("requested but not resolved: %s" % ", ".join(missing))
    if extra:
        return _fail("resolved but not requested: %s" % ", ".join(extra))
    if len(resolved) != len(set(resolved)):
        return _fail("the same item resolved twice: %s" % ", ".join(resolved))
    return True, "%d requested, %d resolved, same set" % (len(requested), len(resolved))


def gate_retopo(log):
    """2. Quad Remesher reported success for the phase it was asked to run.

    `quad_remesh_gui_cli.py` prints `[qr-cli] DONE phase=done ok=True elapsed=1.6s` - measured on all five
    swat garments (1.6, 1.6, 1.6, 3.7, 4.0 s). A refusal prints `ok=False` AND still exits 0, which is why
    this cannot be an exit-code check.
    """
    dones = re.findall(r"DONE\s+phase=(\S+)\s+ok=(\w+)", log or "")
    if not dones:
        return _fail("no 'DONE phase=... ok=...' line: quad remesher never reported")
    bad = [ph for ph, ok in dones if ok.lower() != "true"]
    if bad:
        return _fail("phase %s reported ok=False" % ", ".join(bad))
    return True, ", ".join("%s ok=%s" % (ph, ok) for ph, ok in dones)


def gate_glove_retopo(log):
    """2b. The hand-rebuilt glove was retopo'd WITHOUT the surface moving.

    `scripts/complete-asset/retopo_glove.py` prints one line:

        GLOVE_RETOPO|Swat Gloves|result|verts=688 faces=708 quads=644 tris=64 ngons=0
            quad_pct=91.0|islands=91|coverage=62.3|delta=0.000000|out=...

    Two numbers carry the gate. `quad_pct` proves the triangulated hand shell became a quad mesh (95.3 % is
    what the converter recovers before the joint loops, 91 % after them). `delta` proves the retopo only
    changed TOPOLOGY: the 4 mm hand offset - and the 98.8 % finger coverage measured on it - belongs to the
    surface, so a retopo that moved the surface would invalidate the fit it exists to serve. 0.5 mm is the
    tolerance; the measured value is 0.000000.
    """
    line = ""
    for candidate in (log or "").splitlines():
        if candidate.startswith("GLOVE_RETOPO|") and "|result|" in candidate:
            line = candidate
            break
    if not line:
        return _fail("no 'GLOVE_RETOPO|...|result|' line: the retopo never reported")

    def field(key):
        hit = re.search(r"%s=([0-9.]+)" % key, line)
        return float(hit.group(1)) if hit else None

    quad_pct = field("quad_pct")
    ngons = field("ngons")
    coverage = field("coverage")
    delta = field("delta")
    if quad_pct is None or delta is None:
        return _fail("result line is missing quad_pct/delta: %s" % line)
    if quad_pct < 85.0:
        return _fail("quad_pct=%.1f is under 85: the retopo left the mesh triangulated" % quad_pct)
    if ngons:
        return _fail("ngons=%d: a cut plane left polygons the converter cannot pair" % int(ngons))
    if coverage is not None and coverage < 40.0:
        return _fail("atlas coverage=%.1f%%: the UV layout is too sparse to paint" % coverage)
    if delta > 0.0005:
        return _fail("surface moved %.6f m (limit 0.0005): the retopo is not topology-only" % delta)
    return True, "quad_pct=%.1f ngons=%d coverage=%.1f%% surface_delta=%.6f m" % (
        quad_pct, int(ngons or 0), coverage or 0.0, delta)


def gate_channels(log):
    """3. The bake wrote every channel the material will read.

    `qr_bake_textures.py:426` prints `BAKED_CHANNELS ['basecolor', 'roughness', 'normal', 'emission',
    'metallic']`. A channel that failed prints `BAKE_FAILED <label>: ...` and is simply absent from the list,
    so "the bake ran" is not the same as "the map exists" - a garment missing its normal map renders flat and
    still passes every fit check.
    """
    lines = re.findall(r"BAKED_CHANNELS\s+(\[[^\]]*\])", log or "")
    if not lines:
        return _fail("no BAKED_CHANNELS line: the bake never completed")
    names = re.findall(r"'([^']+)'|\"([^\"]+)\"", lines[-1])
    baked = {a or b for a, b in names}
    missing = [c for c in REQUIRED_CHANNELS if c not in baked]
    if missing:
        return _fail("missing channel(s) %s; baked %s" % (", ".join(missing), ", ".join(sorted(baked))))
    return True, "baked %s" % ", ".join(c for c in REQUIRED_CHANNELS if c in baked)


def gate_gain(measured, log=""):
    """4. The bake's brightness loss was MEASURED, and the number is believable.

    `measure_albedo_gain.py` writes `<Item>_albedo_gain.json` with `gain = source_mean / atlas_mean`, and
    `run_swat_stage2b.ps1:94-100` refuses to pad without it - because the pipeline's own fallback is 1.0
    WITH A WARNING, which ships a dark model while the log reads fine.
    """
    if measured is None:
        return _fail("no measured gain: measure_albedo_gain.py produced no number")
    try:
        gain = float(measured)
    except (TypeError, ValueError):
        return _fail("gain %r is not a number" % (measured,))
    if not (GAIN_MIN <= gain <= GAIN_MAX):
        return _fail("gain %.4f is outside [%.1f, %.1f] - measure again rather than padding at it"
                     % (gain, GAIN_MIN, GAIN_MAX))
    return True, "gain %.4f measured" % gain


def parse_gain_json(text):
    """The gain out of a `.json` report, or None. The report carries atlas_p50/source_p50 too, which is what
    makes an implausible gain diagnosable rather than mysterious."""
    try:
        blob = json.loads(text)
    except (TypeError, ValueError):
        return None
    if not isinstance(blob, dict):
        return None
    return blob.get("gain")


def gate_padding(log):
    """5. Padding covered the atlas - ALL of it, and the result is on disk and not black.

    Two separate failures live here, and the second is the expensive one:

    * "at least one image was padded" passes while three channels stayed black, so the count must be read;
    * `pad_baked_textures.py` loads its own output back and prints
      `VERIFY Swat Armour_basecolor_1024.png on disk: lum p05=0.067 p50=0.146 p95=0.250`. The documented
      failure of averaging instead of flood-filling measured `p05=0.000` AFTER 24 passes with the log reading
      success. Measured healthy range across the five swat atlases: 0.029 - 0.067.
    """
    if "DONE_PAD" not in (log or ""):
        return _fail("no DONE_PAD: padding never finished")
    counts = [int(n) for n in re.findall(r"padding\s+(\d+)\s+images?", log)]
    if not counts:
        return _fail("no 'padding N images' line: nothing was padded")
    if counts[-1] < 1:
        return _fail("padding reported %d images" % counts[-1])

    # The image name contains SPACES ("Swat Armour_basecolor_1024.png"), so it cannot be \S+.
    verifies = re.findall(r"VERIFY\s+(.+?)\s+on disk:.*?p05=([0-9.]+)", log)
    basecolor = [(n, float(v)) for n, v in verifies if "basecolor" in n.lower()]
    if not basecolor:
        return _fail("padded %d image(s) but never verified a basecolor on disk" % counts[-1])
    black = ["%s p05=%.3f" % (n, v) for n, v in basecolor if v <= PAD_P05_MIN]
    if black:
        return _fail("padded atlas still black: %s (threshold %.3f)" % (", ".join(black), PAD_P05_MIN))
    return True, "%d image(s), basecolor %s" % (
        counts[-1], ", ".join("p05=%.3f" % v for _, v in basecolor))


def gate_assemble(log, names):
    """6. The assembler appended EVERY item it was asked for.

    `AssembleGarmentSources.py` fails OPEN by design: an object missing from the padded blend prints
    `ASSEMBLE <name> NOT IN <path>` and `continue`s, and a bad append prints `expected 1 appended object, got
    N` and continues, and the file is saved either way at the end. So the file existing proves nothing; the
    per-item success lines are:
        ASSEMBLE Swat Helmet    1834 v 1866 f (1866 quads) uv 2 mats ['Swat Helmet_baked']
    """
    names = [str(n).strip() for n in names if str(n).strip()]
    log = log or ""
    problems = []
    for name in names:
        if re.search(r"^ASSEMBLE\s+%s\s+NOT IN" % re.escape(name), log, re.M):
            problems.append("%s NOT IN its padded blend" % name)
            continue
        if re.search(r"^ASSEMBLE\s+%s\s+expected 1 appended object" % re.escape(name), log, re.M):
            problems.append("%s appended the wrong number of objects" % name)
            continue
        if not re.search(r"^ASSEMBLE\s+%s\s+\d+\s+v\s+\d+\s+f" % re.escape(name), log, re.M):
            problems.append("%s has no success line" % name)
    if problems:
        return _fail("; ".join(problems))
    if "ASSEMBLE saved" not in log:
        return _fail("assembler never printed 'ASSEMBLE saved'")
    return True, "%d item(s) appended, saved" % len(names)


def fit_expected_checks(items, bodies, sleeve_items=()):
    """10 checks are recorded per garment per body: modifier, parent, groups, weighted, stand-off,
    touches-the-body, one of the cloth/shell pair, surface-faces-outward, no-body-through-the-cloth, and the
    pose test.

    WHY THE TWO IN THE MIDDLE. The eight that came before are all satisfied by a garment that renders with the
    body showing through it: every one of them samples vertices, and the defects that put skin on screen are a
    property of the winding and of the face CENTRE. Measured on clothes-fit/build95.blend, the male Swat Armour
    read 18/18 checks passed while 65% of its visible surface was wound inside-out and 2.9% of its faces had
    the body outside the cloth.

    PLUS one landmark-sleeve check per garment that asked for the landmark sleeve fit, per body. That check is
    recorded for every such garment even when a side is REFUSED (it then records as FAILED rather than being
    skipped), which is what keeps this arithmetic exact: the fit's own `expected` counts a refused side, so a
    refusal fails the verdict instead of quietly shrinking the check set.

    PLUS one pair check per Hands/Feet garment, per body. The slot comes from `items.py`; the fit records that
    check for the same rows, so a pair check that never ran makes this count fail rather than pass.

    `PER_GARMENT` is duplicated in EquipClothesOnUmaBody as `CHECKS_PER_GARMENT` and the selfcheck pins the
    two together; the fit cannot import this module, so the pair is checked rather than shared.
    """
    garments = [i for i in items if str(i).strip()]
    counts = [b for b in bodies if str(b).strip()]
    landmark = [i for i in garments if i in set(sleeve_items or ())]
    paired = pair_items(garments)
    return (PER_GARMENT * len(garments) + len(landmark) + len(paired)) * len(counts)


def gate_fit(report, items, bodies, sleeve_items=()):
    """7. The fit's own verdict passed, and it ran the FULL set of checks.

    Both halves are needed and each has shipped broken on its own:

    * `run_swat_build.ps1:109` refuses a report containing `verdict=FAIL`, which is fine as far as it goes -
      but 80/80 passed once while the armour was invisible, so the count is the real gate;
    * and the count itself is not enough either, because `checks` is a dict keyed by label. A colliding label
      REPLACES its twin, so 72 checks can read 72/72 while 8 never ran. Hence the report prints
      "N checks expected (i garments x b bodies x 8), M recorded: OK" and refuses to save on a mismatch.

    Hands/Feet rows add the pair check, so the expected count moves with the registry slot rather than a
    hand-maintained list.
    """
    report = report or ""
    verdict = re.search(r"DONE_EQUIP\s+verdict=(\w+)", report)
    if not verdict:
        return _fail("no DONE_EQUIP verdict line: the fit never finished")
    if verdict.group(1) != "PASS":
        failed = re.search(r"FAILED:\s*(.+)", report)
        return _fail("verdict=%s%s" % (verdict.group(1), (" - " + failed.group(1).strip()) if failed else ""))

    counts = re.findall(r"(\d+)\s*/\s*(\d+)\s+checks passed", report)
    if not counts:
        return _fail("no 'N / N checks passed' line: verification did not run")
    passed, total = (int(v) for v in counts[-1])
    expected = fit_expected_checks(items, bodies, sleeve_items)
    if passed != total:
        return _fail("%d of %d checks failed" % (total - passed, total))
    if total != expected:
        return _fail("%d checks recorded, %d expected for %d item(s) x %d body(ies) x %d (+%d landmark sleeve, "
                     "+%d pair)"
                     % (total, expected, len([i for i in items if str(i).strip()]),
                        len([b for b in bodies if str(b).strip()]), PER_GARMENT,
                        len([i for i in items if i in set(sleeve_items or ())])
                        * len([b for b in bodies if str(b).strip()]),
                        len(pair_items([i for i in items if str(i).strip()]))
                        * len([b for b in bodies if str(b).strip()])))
    if "MISMATCH" in report:
        return _fail("report contains a check-count MISMATCH")
    return True, "%d/%d checks, expected %d" % (passed, total, expected)


# -----------------------------------------------------------------------------------------------------------
# The cut report's gates. Report-only by design, so the question is never "did it cut" but "did it MEASURE
# something", and a run that found no loops and proposed nothing has measured nothing.
# -----------------------------------------------------------------------------------------------------------
def gate_cut(log, items):
    """The report ran to completion, covered every requested item, and produced something to look at.

    `items` is the requested set, because the failure this exists for is the same one gate 1 exists for: an
    object name that is not in the file prints `CUT_SKIP <name>` and carries on, so "the report wrote a file"
    and "the report covered the item" are different claims.
    """
    log = log or ""
    items = [str(i).strip() for i in items if str(i).strip()]
    if "DONE_CUT verdict=PASS" not in log:
        return _fail("no 'DONE_CUT verdict=PASS': the report did not finish")

    skipped = re.findall(r"^CUT_SKIP\s+(.+?)\s+-\s+", log, re.M)
    if skipped:
        return _fail("not a mesh in this file: %s" % ", ".join(skipped))

    summaries = re.findall(r"^CUT_SUMMARY\s+(.+?)\s+loops=(\d+)\s+closed=(\w+)", log, re.M)
    covered = {name.strip() for name, _, _ in summaries}
    missing = [item for item in items if item not in covered]
    if missing:
        return _fail("no summary for: %s" % ", ".join(missing))

    loops = sum(int(count) for _, count, _ in summaries)
    proposals = len(re.findall(r"^CUT_PROPOSED", log, re.M))
    # "closing patches", never "caps": a cap is the FLAT PATCH that seals a tube, and opening it is a cut. The
    # other sense of cap - bridging two rims into one edge - is the opposite direction of the same decision and
    # does not exist yet, so it must not be counted here as if it did.
    patches = len(re.findall(r"^CUT_PATCH", log, re.M))
    if loops == 0 and proposals == 0 and patches == 0:
        return _fail("found %d loop(s), %d proposal(s) and %d closing patch(es) across %d object(s) - "
                     "nothing was measured"
                     % (loops, proposals, patches, len(summaries)))
    closed = [name.strip() for name, count, is_closed in summaries if is_closed == "yes"]
    return True, "%d object(s), %d loop(s), %d proposal(s), %d closing patch(es)%s" % (
        len(summaries), loops, proposals, patches,
        (" (%s closed)" % ", ".join(closed)) if closed else "")


def gate_transfer(log, slugs):
    """Every item's decision must have been APPLIED to its retopo, and the application must remove something.

    The failure this exists for is a cut that reports a decision and applies it to nothing - which is exactly what
    happens when the projection cap is tighter than the retopo's drift away from the authored surface, or when the
    item's retopo is not in the file. The run then looks complete, the log is full of numbers, every gate passes,
    and no quad was removed. Keyed on SLUGS, not object names, because the names contain spaces.
    """
    results = {}
    for line in (log or "").splitlines():
        match = re.match(r"^CUT_RESULT\s+(.+)$", line.strip())
        if not match:
            continue
        fields = dict(part.split("=", 1) for part in match.group(1).split() if "=" in part)
        results[fields.get("slug", "")] = fields
    problems = []
    for name in [str(slug).strip() for slug in slugs if str(slug).strip()]:
        fields = results.get(name)
        if fields is None:
            problems.append("%s: no CUT_RESULT line" % name)
            continue
        if int(fields.get("quads", 0)) <= 0:
            # NOTHING TO CUT IS A CORRECT OUTCOME WHEN THE ITEM ARRIVES OPEN. This gate exists because a decision
            # that fails to recognise a sealing patch removes nothing and looks like success; the converse -
            # an item whose openings are already boundary loops - removes nothing because there is nothing to
            # remove. Measured on the re-authored SWAT glove pair (2026-10-22): 4,206 authored polys, its cuffs
            # already open, `seals=0 fills=0 quads=0 openings 2 -> 2`. Requiring a removal there fails a glove
            # that is right, so a zero is accepted when the decision found no seal/fill AND the retopo kept its
            # opening count. `openings_before` must be non-zero, i.e. the garment already HAS its apertures.
            already_open = (int(fields.get("seals", 0)) == 0 and int(fields.get("fills", 0)) == 0
                            and int(fields.get("plugs", 0)) == 0
                            and int(fields.get("openings_before", 0)) > 0
                            and int(fields.get("openings_after", 0)) == int(fields.get("openings_before", 0)))
            # OPENED FROM CLOSED is the other legitimate zero: a glove authored as a closed shell has no patch to
            # remove, so the cut's cuff rule derives the wrist end and opens it. The opening count RISES while
            # nothing is removed, which the patch rule above cannot express.
            opened_from_closed = (int(fields.get("openings_before", 0)) == 0
                                  and int(fields.get("openings_after", 0)) > 0)
            # NOTHING TO OPEN is the third legitimate zero: a garment with no apertures at all and no opening to
            # derive. Measured on Black_Thongs (2026-10-25): a flip-flop arrives a closed shell, its registry kind
            # is `none` because a flip-flop has no ankle, and the cut correctly removes nothing (0 -> 0). An item
            # that DOES need an aperture is still caught by `gate_openings` (`missing=...`), so accepting the
            # empty result here cannot hide a sealed hem, collar, cuff, wrist or ankle.
            nothing_to_open = (int(fields.get("openings_before", 0)) == 0
                               and int(fields.get("openings_after", 0)) == 0
                               and int(fields.get("seals", 0)) == 0
                               and int(fields.get("fills", 0)) == 0)
            if not (already_open or opened_from_closed or nothing_to_open):
                problems.append("%s: decision applied to 0 quads (seals=%s fills=%s, openings %s -> %s)"
                                % (name, fields.get("seals"), fields.get("fills"),
                                   fields.get("openings_before"), fields.get("openings_after")))
            continue
        # A PLUG IS A CLOSED SHELL. Removing it hollows the garment without creating a boundary loop, so it is the
        # one cut that legitimately leaves the opening count unchanged - requiring a new opening failed the helmet,
        # which is the case that was right.
        if int(fields.get("plugs", 0)) > 0:
            continue
        if int(fields.get("openings_after", 0)) <= int(fields.get("openings_before", 0)):
            problems.append("%s: opened nothing (%s openings -> %s)"
                            % (name, fields.get("openings_before"), fields.get("openings_after")))
    if problems:
        return _fail("cut did not apply cleanly - " + "; ".join(problems))
    quads = sum(int(fields.get("quads", 0)) for fields in results.values())
    return True, "%d item(s) cut on their retopo, %d quad(s) removed" % (len(results), quads)


def gate_openings(log, items):
    """Every garment must still have the openings its KIND requires after the cut.

    The line is written by `scripts/complete-asset/openings_probe.py`, which opens each CUT blend and calls
    `scripts/blender/garment_openings.py`:

        CUT_OPENINGS|Long_shirt|kind=shirt|found=collar,cuff,hem|missing=-|extra=0
        CUT_OPENINGS|Leather_Pants|kind=legwear|found=leg,waist|missing=-|extra=2

    WHY THIS EXISTS. Build 220's cut run reported `25 / 25 gates passed` on six garments whose apertures had
    been filled by the clean step: Long_shirt kept hem + both cuffs but its collar was sealed, Button_Up kept
    one cuff, Singlet kept one armhole, Gym's leg ends were 1.5 cm pinholes, and Leather had no waist. No gate
    looked at the openings, so every one of those passed. `extra` counts rims the classifier calls `other`
    (pockets, flaps): reported, never a failure, because keeping them is the correct behaviour.
    """
    log = log or ""
    items = [str(i).strip() for i in items if str(i).strip()]
    rows = {}
    for line in log.splitlines():
        if not line.strip().startswith("CUT_OPENINGS|"):
            continue
        parts = [part.strip() for part in line.strip().split("|")]
        if len(parts) < 3:
            continue
        fields = dict(part.split("=", 1) for part in parts[2:] if "=" in part)
        rows[parts[1]] = fields
    problems = []
    checked = 0
    for name in items:
        fields = rows.get(name)
        if fields is None:
            problems.append("%s: no CUT_OPENINGS line" % name)
            continue
        if fields.get("kind", "none") == "none":
            continue
        checked += 1
        if "missing" not in fields:
            problems.append("%s: CUT_OPENINGS line has no missing= field" % name)
            continue
        missing = [label for label in fields["missing"].split(",") if label and label != "-"]
        if missing:
            problems.append("%s (%s): missing %s" % (name, fields.get("kind"), ", ".join(missing)))
    if problems:
        return _fail("cut left openings sealed - " + "; ".join(problems))
    return True, "%d garment(s) have the openings their kind requires" % checked


def gate_cut_images(log, objects):
    """One rendered view set per object, when rendering was asked for."""
    objects = [str(o).strip() for o in objects if str(o).strip()]
    images = re.findall(r"^CUT_IMAGE\s+(.+)$", log or "", re.M)
    if not images:
        return _fail("no CUT_IMAGE line: nothing was rendered")
    covered = 0
    for name in objects:
        stem = name.replace(" ", "_")
        if any(stem in path for path in images):
            covered += 1
    if covered != len(objects):
        return _fail("%d of %d object(s) have no render" % (len(objects) - covered, len(objects)))
    return True, "%d image(s) across %d object(s)" % (len(images), covered)


# -----------------------------------------------------------------------------------------------------------
# Incremental re-fit. Three hashes per untouched object, because each catches a different way a re-fit can
# damage something it was not asked to touch, and any one of them alone would miss two of the three:
#   verts  - the geometry moved (a shared mesh, a pose left dirty, a scale baked into the wrong object)
#   mats   - the material SLOT assignment changed (an append that renamed `X` to `X.001` re-points a slot)
#   images - the material still reads the same images (the duplicate-atlas failure: 349.8 -> 334.9 MB after
#            the padded copy stopped shadowing the clean name)
# -----------------------------------------------------------------------------------------------------------
def parse_hash_lines(log):
    """`HASH <object> verts=<sha> mats=<sha> images=<sha>` -> {object: (verts, mats, images)}.

    THE OBJECT NAME CONTAINS SPACES ("Swat Armour_F"). A `\\S+` here matches only the first word, so the line
    silently fails to parse and the object drops out of the comparison - measured: an incremental re-fit
    reported "2 untouched object(s) identical" against a build holding TEN garments, because the only names
    without a space are the two bodies. A gate that quietly stops checking most of its subjects is worse than
    no gate, which is why `selfcheck.py` asserts this parse on a spaced name.
    """
    out = {}
    for line in (log or "").splitlines():
        m = re.match(r"^HASH\s+(.+?)\s+verts=(\S+)\s+mats=(\S+)\s+images=(\S+)", line.strip())
        if m:
            out[m.group(1).strip()] = (m.group(2), m.group(3), m.group(4))
    return out


def gate_untouched(before, after, names):
    """Nothing outside the requested item set may change. `before`/`after` are parse_hash_lines dicts."""
    names = [str(n).strip() for n in names if str(n).strip()]
    problems = []
    for name in names:
        if name not in before:
            problems.append("%s was not hashed before the fit" % name)
            continue
        if name not in after:
            problems.append("%s is MISSING after the fit" % name)
            continue
        for label, old, new in zip(("verts", "mats", "images"), before[name], after[name]):
            if old != new:
                problems.append("%s %s changed (%s -> %s)" % (name, label, old, new))
    if problems:
        return _fail("; ".join(problems[:6]) + (" ..." if len(problems) > 6 else ""))
    if not names:
        return _fail("nothing was hashed, so nothing was proved - the base held no other garment")
    return True, "%d untouched object(s) identical" % len(names)


def parse_pose_lines(log):
    """`POSE <rig> <sha>` -> {rig: sha}."""
    return {m.group(1): m.group(2)
            for m in re.finditer(r"^POSE\s+(\S+)\s+(\S+)", log or "", re.M)}


def gate_rig_pose(before, after, rigs):
    """The rigs must be exactly as they were found.

    `verify()` poses each rig to prove every garment follows it, and the old version finished by zeroing
    location/rotation_euler/scale on every bone and forcing rotation_mode to XYZ - i.e. it left the rig at
    REST with a changed mode on every bone. Invisible on the male rig, which stands at rest anyway; on a posed
    rig it flattens the pose for every garment in the file, including ones the run was not asked to touch.
    """
    rigs = [str(r).strip() for r in rigs if str(r).strip()]
    problems = []
    for rig in rigs:
        if rig not in before:
            problems.append("%s was not hashed before the fit" % rig)
            continue
        if rig not in after:
            problems.append("%s is MISSING after the fit" % rig)
            continue
        if before[rig] != after[rig]:
            problems.append("%s pose changed (%s -> %s)" % (rig, before[rig], after[rig]))
    if problems:
        return _fail("; ".join(problems))
    return True, "%d rig(s) at the pose they were found in" % len(rigs)


# -----------------------------------------------------------------------------------------------------------
# The four-pass material diagnostic. One item, four renders that each remove one explanation for a patch:
#
#     lit     what ships            albedo  what was painted into the map (emission, unlit)
#     flat    geometry alone        uv      the atlas, as a checker
#
# The parse is the gate because the failure it was written for is silent: `--background` resolved a relative
# render path against the DRIVE ROOT while `os.makedirs` resolved it against the working directory, so all four
# renders were written to `C:\AgentScripts\...` and the script still printed `DIAG_PASS` four times and exited 0.
# A pass is only real when the file it names is on disk, which is why `exists` is injectable.
# -----------------------------------------------------------------------------------------------------------
DIAG_PASSES = ("lit", "albedo", "flat", "uv")


def parse_diag_passes(log):
    """`DIAG_TARGET <object>` then four `DIAG_PASS <pass> <path>` -> [(object, {pass: path})].

    THE OBJECT NAME CONTAINS SPACES, so the split is on the `uv=` field that follows it rather than on
    whitespace - the same trap as `parse_hash_lines`, and the same consequence (a spaced name silently drops
    out of the check while the gate still reports success).
    """
    sheets = []
    for line in (log or "").splitlines():
        line = line.strip()
        target = re.match(r"^DIAG_TARGET\s+(.+?)\s+uv=", line)
        if target:
            sheets.append([target.group(1).strip(), {}])
            continue
        passed = re.match(r"^DIAG_PASS\s+(\S+)\s+(.+)$", line)
        if passed and sheets:
            sheets[-1][1][passed.group(1)] = passed.group(2).strip()
    return [(name, passes) for name, passes in sheets]


def gate_diag(sheets, expected, exists=None):
    """Every expected item must have produced every pass, and the file it named must be readable.

    `exists` is a callable so this module stays filesystem-free; the driver passes `os.path.exists`. Without it
    the check degrades to the log markers, which is exactly the reading that let four missing PNGs pass.
    """
    expected = [str(e).strip() for e in expected if str(e).strip()]
    found = {name: passes for name, passes in sheets}
    problems = []
    for name in expected:
        if name not in found:
            problems.append("%s never reported a target" % name)
            continue
        passes = found[name]
        missing = [p for p in DIAG_PASSES if p not in passes]
        if missing:
            problems.append("%s is missing pass(es) %s" % (name, ", ".join(missing)))
        if exists is not None:
            absent = [p for p in DIAG_PASSES if p in passes and not exists(passes[p])]
            if absent:
                problems.append("%s wrote no file for %s" % (name, ", ".join(absent)))
    extra = [name for name in found if name not in expected]
    if extra:
        problems.append("rendered but not requested: %s" % ", ".join(sorted(extra)))
    if problems:
        return _fail("; ".join(problems[:6]))
    return True, "%d item(s) x 4 passes on disk" % len(expected)

