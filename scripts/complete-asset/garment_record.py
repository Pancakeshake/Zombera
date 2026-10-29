"""Per-garment RECORD of the current good fit: pure Python (no bpy).

Scans `clothes-fit/build<N>/steps/04-fit` for the builds that actually FITTED each item
(its report names the item, or an older run log does), then picks the record by these
rules, in order:

1. SHIPPED BY FINGERPRINT.  `clothes-fit/clothes-base.blend` (split from build261) holds
   the fitted `<Item>_M` / `<Item>_F` objects for the garments that shipped.  For each,
   the vertex SHA1 is compared with every build's `steps/04-fit/fitted.blend` and every
   published `build<N>.blend`.  A matching build is the garment's SHIPPED build
   (`status="shipped"`) whatever its check count; the oldest match is chosen (it produced
   the object) and every other match is listed.
2. OTHERWISE, FULL-CHECK BUILDS ONLY.  A build qualifies only when it fitted the item with
   the row's current `fit_args` AND recorded the item's FULL current expected check set
   (10 per body, plus the landmark-sleeve check where the row has one, plus the pair check
   for a Hands/Feet row).  The winner is ranked by fewest failing checks (`status="derived"`),
   BUT a derived build may only REPLACE the committed selection when its fitted objects are
   SHA1-equal or SAME (max vertex displacement <= 1 mm) to the committed build.  A newer
   build with different geometry is listed as a CANDIDATE (build, checks, scorecard verdict,
   max displacement); it never silently moves `good_build`.  Adoption stays explicit through
   PINS / BODY_PINS.  A build that recorded fewer checks than expected never qualifies.
3. PINS are hand decisions and win; a pin that disagrees with rule 1 is reported in the row,
   never silently overridden.  BODY_PINS pins ONE body of one item - the other body keeps the
   selection it would otherwise get - so a posed refit adopted for the male cannot move the
   female.  A body pin carries its own build, its own checks and its own fingerprint.
4. No qualifying build -> `status="review"`, with the measured reason.

Writes `garment_records.json` and `garment_records.md` beside this script.  It fingerprints
the fitted objects by launching `scripts/blender/fit_fingerprint.py` headless; every blend
is opened `--background` and never saved.

    python scripts\\complete-asset\\garment_record.py [--no-fingerprint] [--rescan-shipped]

Fingerprint contract (reused, not invented): sha1 over
    "%.9f %.9f %.9f\\n" % local vertex co   for every vertex
(see `scripts/blender/fit_fingerprint.py`).
"""
import argparse
import difflib
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time
from concurrent.futures import ThreadPoolExecutor

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import retopo_manifest as rm  # noqa: E402  (read-only helpers: read_text, load_items, ...)
import gates  # noqa: E402  (pure Python: expected-check arithmetic + pair slots)
import pipeline  # noqa: E402  (the delivered-blend/dispatch tables, imported not copied)
import garment_record_textures as texture_records  # noqa: E402  (role rule + record compare)

ROOT = rm.ROOT
BLENDER = r"C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
FINGERPRINT = os.path.join(REPO, "scripts", "blender", "fit_fingerprint.py")
RETOPO_MANIFEST = os.path.join(REPO, "artifacts", "retopo-library", "manifest.json")
BASE_BLEND = os.path.join(ROOT, "clothes-base.blend")
OUT_JSON = os.path.join(HERE, "garment_records.json")
OUT_MD = os.path.join(HERE, "garment_records.md")
# THE COMMITTED BASELINE, READ EVEN WHEN AN OVERRIDE REDIRECTS THE OUTPUT. The derived-selection
# rule and the never-drop-a-kept-folder rule compare against the committed record; a `--verify`
# regeneration into a temp dir must not lose that baseline just because OUT_JSON moved.
COMMITTED_JSON = OUT_JSON
COMMITTED_MD = OUT_MD
CACHE_JSON = os.path.join(REPO, "artifacts", "garment-record", "fingerprints.json")
SHIPPED_CACHE = os.path.join(REPO, "artifacts", "garment-record", "shipped_scan.json")
STAGED_MARKER = "stage.json"   # steps/04-fit marker of a hand-staged posed-fit build
# A READ-ONLY build's report can predate a fix to verify() itself (the foot builds predate the
# `surface faces outward` fix). A committed override is read IN PLACE of that build's report.txt;
# the build folder is never written. The file names its build, so the substitution is explicit.
REVERIFY_DIR = os.path.join(HERE, "reverify")


def report_override(number):
    path = os.path.join(REVERIFY_DIR, "build%d.report.txt" % number)
    return path if os.path.isfile(path) else ""
REFIT = ("python scripts\\complete-asset\\pipeline.py --base "
         "A:\\Zombera\\clothes-fit\\build261.blend --items \"%s\" --race both "
         "--until fit --build %s")

# The fit-args task's own in-flight / verification builds (262-272 reproduced and proved
# shipped fits). They are reproductions, not new deliverables, so they never become a
# DERIVED record.  Rule 1 still fingerprints them - the oldest match wins, so a later
# reproduction can never displace the build that produced the object.
IN_FLIGHT = frozenset(range(262, 280))
EXPERIMENT = frozenset(range(255, 260))
# TRIAL BUILDS MEASURED AND NOT ADOPTED. A build here is never a record candidate by either rule
# (derived selection or the shipped-by-SHA1 scan), so a rejected experiment cannot win on "newest on a
# tie" and cannot append itself to another row's shipped match list. Each entry is evidence-backed:
# 247/248 are the arm-path/sleeve candidates the reports call NOT ADOPTED; 252's boots folder is the
# rejected basecolor-guard experiment; 331/336 are the boot variants (b)/(c) and 333 is the Denim_Shorts
# refit that ties the kept 233 at 20/20 but is newer (artifacts/footwind2 §5-6); 332 is the Swat Armour
# orientation-fix trial that passed 22/22 but was not selected (the shipped build 218 stays).
REJECTED_BUILDS = {
    247: "arm-path candidate, NOT ADOPTED (artifacts/sleeves-2 §5-6; artifacts/jackets §6)",
    248: "sleeve candidate, NOT ADOPTED (artifacts/jackets §6 'build 248 (candidate, NOT adopted)')",
    252: "boots basecolor-guard experiment rejected, build235 maps retained (artifacts/fins-basecolor §9)",
    331: "Black_Dress_Shoes boot variant (b), not adopted (artifacts/footwind2 §5-6)",
    332: "Swat Armour orientation-fix trial, 22/22 but not selected (artifacts/footwind §4)",
    333: "Denim_Shorts refit tied 233 at 20/20 but not adopted (artifacts/footwind2 §5-6)",
    336: "Black_Dress_Shoes boot variant (c), not adopted (artifacts/footwind2 §5-6)",
}
# THE SAME GEOMETRY BUDGET. A derived build may replace the committed selection only when the
# fitted objects are SHA1-identical or every vertex is within this many millimetres. Anything
# larger is a different fit and must be adopted explicitly (PINS / BODY_PINS), never by tie-break.
SAME_MM = 1.0
# ADOPTION IS EXPLICIT. By default the committed selection is never moved by a derived build,
# even one that is SHA1-equal/SAME: it is listed as an eligible candidate. `--adopt-same` is the
# explicit opt-in for a mechanical reproduction (same geometry), and PINS/BODY_PINS remain the
# only way to adopt a DIFFERENT fit.
ADOPT_SAME = False
# THE MATCH-LIST WATERMARK. The committed record's historical match lists are kept as evidence for
# builds at or before this number. A NEW build only joins a shipped match list when its own items
# include that row: an ordinary `--until fit` run re-saves every base object into its fitted.blend,
# so without this a one-item fit would append itself to all 40 rows. This is why the stock generator
# added builds 330-336 to Backpack/Camo_*/Police_*/Swat_*/White_Shirt and the committed record does
# not. Builds above the watermark that DO fit the row are still listed (a refit is real evidence).
RECORD_WATERMARK = 329
# THE SHIPPED-MATCH EVIDENCE FREEZE. The shipped-by-fingerprint match lists are HISTORICAL evidence of
# which builds PRODUCED a base object; the committed record's lists end at build 347. A later full run
# re-saves every base object into its own `fitted.blend` (builds 356-802 did exactly that), so listing
# those would grow every row's "other matching builds" without any new production. Matches above this
# number are therefore not appended. It is deliberately separate from RECORD_WATERMARK (which decides
# whether a build above 329 may join at all): 329-347 is committed evidence, 348+ is not.
SHIPPED_MATCH_MAX = 347
SLEEVE_METHODS = ("landmarks", "rigid", "arm", "jacket")
# THE FIT SCRIPT -> METHOD NAME. Used only when a build's own `spec.json` predates `fit_method`; the
# spellings are the four `METHOD_SCRIPT` keys (pipeline.py), so an unknown script cannot invent a method.
SCRIPT_METHOD = {
    "fit_cloth_drape.py": "drape",
    "fit_posed_garment.py": "posed",
    "fit_glove_bodyshell.py": "bodyshell",
    "fit_shoe_rigid.py": "shoe_rigid",
}
# WHY A SHOE ROW POINTS AT THE BODY-SHELL COPY. Appended to a pinned shoe row's reason from the CELL's
# own method + delivered file, not from a build number, so a re-pin keeps it only when it is still true.
DELIVERED_SHOE_REASON = (
    "DELIVERED CELLS: the full build's shoe-rigid stage writes its cells to fitted-bodyshell.blend; "
    "fitted.blend still holds the pre-shoe equip objects (old retopo material). This row fingerprints "
    "the delivered _M/_F cells and sources the viewer from that file, so the authored shoe maps are used.")
# The date `write_json` stamps. `--verify` sets it to the committed record's own date so a full
# regenerate-and-diff is a true byte comparison and not a calendar test.
WRITE_DATE = None
BODIES = ("Male", "Female")
TAGS = {"Male": "M", "Female": "F"}
BODY_BY_TAG = {"M": "Male", "F": "Female"}

PINS = {
    'Backpack': (347,
        'build 347: M reproduced (EXACT vs shipped); F reproduced (EXACT vs shipped); EXACT (SHA1) vs build 346 for every moved cell; commit b0f920542; artifacts/adoptbuild/'),
    'Black_Canvas_Shoes': (399,
        'build 399: full 40-item --until fit of the committed registry with the shoe_rigid recipe (commits e3c35a791, 6a62c46b7); 14/14 shoe cells EXACT to the reproducible pair 400/401; 153/153 non-shoe cells EXACT to the 383 full build; architect adopted M+F from the sheets (committed scorecard GOOD x2); artifacts/shoefix/REPORT.md, artifacts/shoeadopt/'),
    'Black_Dress_Shoes': (399,
        'build 399: full 40-item --until fit of the committed registry with the shoe_rigid recipe (commits e3c35a791, 6a62c46b7); 14/14 shoe cells EXACT to the reproducible pair 400/401; 153/153 non-shoe cells EXACT to the 383 full build; architect adopted M+F from the sheets (committed scorecard GOOD x2); artifacts/shoefix/REPORT.md, artifacts/shoeadopt/'),
    'Black_Tactical_Gloves': (347,
        'build 347: M body-shell (DIFFERENT vs shipped); F body-shell (DIFFERENT vs shipped); EXACT (SHA1) vs build 346 for every moved cell; commit b0f920542; artifacts/adoptbuild/'),
    'Black_Thongs': (1008,
        'build 1008: targeted Black_Thongs-only --until fit (--race both --jobs 2); strap_conform="yband" (scripts/blender/shoe_strap.py, fit_shoe_rigid.py) replaces the authored strap band (buried 92.7/91.2 % in build 399) with a swept 13.5 x 3.0 mm Y-strap (toe post -> instep junction 5.0 mm -> both sole edges), visible strap inside 0.000 %, p05 +1.25 mm, sole 0.000 mm moved, Foot/ToeBase weights; verify-records 2 CHANGED(expected) 0 DIFF, textures EXACT; user adopted 1008 from the sheets; artifacts/thongstrap4/REPORT.md'),
    'Boxing_Gloves': (347,
        'build 347: M reproduced (EXACT vs shipped); F reproduced (EXACT vs shipped); EXACT (SHA1) vs build 346 for every moved cell; commit b0f920542; artifacts/adoptbuild/'),
    'Brown_Cowboy_Boots': (399,
        'build 399: full 40-item --until fit of the committed registry with the shoe_rigid recipe (commits e3c35a791, 6a62c46b7); 14/14 shoe cells EXACT to the reproducible pair 400/401; 153/153 non-shoe cells EXACT to the 383 full build; architect adopted M+F from the sheets (committed scorecard GOOD x2); artifacts/shoefix/REPORT.md, artifacts/shoeadopt/'),
    'Brown_Leather_Gloves': (347,
        'build 347: M body-shell (DIFFERENT vs shipped); F body-shell (DIFFERENT vs shipped); EXACT (SHA1) vs build 346 for every moved cell; commit b0f920542; artifacts/adoptbuild/'),
    'Brown_Leather_Jacket': (347,
        'build 347: M reproduced (EXACT vs shipped); F reproduced (EXACT vs shipped); EXACT (SHA1) vs build 346 for every moved cell; commit b0f920542; artifacts/adoptbuild/'),
    'Button_Up_Shirt': (347,
        'build 347: M reproduced (EXACT vs shipped); F reproduced (EXACT vs shipped); EXACT (SHA1) vs build 346 for every moved cell; commit b0f920542; artifacts/adoptbuild/'),
    'Camo_Hat': (347,
        'build 347: M staged shipped (EXACT vs shipped); F staged shipped (EXACT vs shipped); EXACT (SHA1) vs build 346 for every moved cell; commit b0f920542; artifacts/adoptbuild/'),
    'Camo_Pants': (347,
        'build 347: M staged shipped (EXACT vs shipped); F staged shipped (EXACT vs shipped); re-frozen cell(s) M+F: EXACT vs shipped, DIFFERENT vs build 346 by design; commit b0f920542; artifacts/adoptbuild/'),
    'Camo_boots': (399,
        'build 399: full 40-item --until fit of the committed registry with the shoe_rigid recipe (commits e3c35a791, 6a62c46b7); 14/14 shoe cells EXACT to the reproducible pair 400/401; 153/153 non-shoe cells EXACT to the 383 full build; architect adopted M+F from the sheets (committed scorecard CLOSE x2); artifacts/shoefix/REPORT.md, artifacts/shoeadopt/'),
    'Denim_Jacket': (605,
        'build 605: full 40-item both-race --until fit from build383/steps/03-assemble/assembled.blend with the committed sleeve-zip recipe (commits fe8438a02, d5ae62b09); 604 vs 605 all 80 cells SHA1-equal; 605 vs 399 72/72 non-zip cells local+world EXACT; fit report 753/810 vs 399 751/810 with ONLY Denim M stand-off FAIL->OK and Plaid M body-through FAIL->OK; architect adopted M+F from the sheets; artifacts/jacketproof/REPORT.md, artifacts/jacketzipadopt/'),
    'Denim_Shorts': (383,
        'build 383: full 40-item --until fit from clothes-base.blend with the committed lower-body code 752e48d86; READY, committed scorecard GOOD -> GOOD (circ 0.995/0.995, stretch 1.10/1.06); architect adopted M+F; artifacts/lowerfix2/REPORT.md section 10, artifacts/loweradopt/'),
    'Fire_Man_Helmet': (347,
        'build 347: M reproduced (EXACT vs shipped); F reproduced (EXACT vs shipped); EXACT (SHA1) vs build 346 for every moved cell; commit b0f920542; artifacts/adoptbuild/'),
    'Fire_Mans_Gloves': (1047,
        'build 1047: fingerprint EXACT vs 347 (ae8ef528.../63a14ad3...) and its 1024 shell basecolor EXACT (TEXTURES|...|EXACT|1 role(s)); stays the donor of Swat_Gloves\' borrowed mesh and keeps its shell material\'s constant metallic 0.0 / roughness 0.68. NOTE: the same recipe run from build 347\'s *fitted-bodyshell* base (build 1044) re-bakes the shell basecolor to different bytes, so the pin is 1047; user adopted ("Pin 1047"); artifacts/gloveswap4/REPORT.md'),
    'Fur_Rimmed_Jacket': (1016,
        'build 1016: the Fur `template` fit method (furpipe_template.py + 9 furpipe modules) rebuilds '
        'both bodies from Brown_Leather_Jacket build 347; stage_fit.py --cell ...|template stages the '
        'method result into steps/04-fit/fitted.blend. FURPIPE3 fixed the one regression: the neckline '
        'and right-cuff fur rim ribbons were wound inside-out (open strips, boundary-loop direction), '
        'so `surface faces outward` failed; a final per-island signed-volume pass reverses those 84 '
        'faces and the check now PASSES (worst island +0.0003 m3). Positions, weights and UVs are '
        'bit-identical to build 1012 (1455 verts / 1336 polys, 3 UV layers, 2 materials); the local '
        'fingerprints are c7f26e05e2577b0b1e96d3917aa9e06f4d019eba (M) and '
        '44f82c38a452ae4c7f84487371f60c694f52f4a9 (F), which are ALSO build 1012s - the fingerprint '
        'is winding-blind - so the proof of the fix is artifacts/furpipe3/work/compare_1012_1016_*.json. '
        'verify-records exact=0 changed=2 diff=0 (the two Fur cells, expected); textures diff=2 '
        '(expected: the method adds a second material); delivered report 18/20, failing only stand-off '
        'M/F; user adopted ("the jacket is perfect now"); artifacts/furpipe3/REPORT.md'),
    'Gym_Shorts': (383,
        'build 383: full 40-item --until fit from clothes-base.blend with the committed lower-body code 752e48d86; READY, committed scorecard CLOSE -> GOOD (circ 0.994/0.994, stretch 1.11/1.08); architect adopted M+F; artifacts/lowerfix2/REPORT.md section 10, artifacts/loweradopt/'),
    'Hi_Vis_Jacket': (605,
        'build 605: full 40-item both-race --until fit from build383/steps/03-assemble/assembled.blend with the committed sleeve-zip recipe (commits fe8438a02, d5ae62b09); 604 vs 605 all 80 cells SHA1-equal; 605 vs 399 72/72 non-zip cells local+world EXACT; fit report 753/810 vs 399 751/810 with ONLY Denim M stand-off FAIL->OK and Plaid M body-through FAIL->OK; architect adopted M+F from the sheets; artifacts/jacketproof/REPORT.md, artifacts/jacketzipadopt/'),
    'Hi_Vis_Pants': (383,
        'build 383: full 40-item --until fit from clothes-base.blend with the committed lower-body code 752e48d86; READY, committed scorecard GOOD -> GOOD, 0 body vertices outside the cuff, stretch <= 1.20; architect adopted M+F; artifacts/lowerfix2/REPORT.md section 10, artifacts/loweradopt/'),
    'High_Collared_Jacket': (605,
        'build 605: full 40-item both-race --until fit from build383/steps/03-assemble/assembled.blend with the committed sleeve-zip recipe (commits fe8438a02, d5ae62b09); 604 vs 605 all 80 cells SHA1-equal; 605 vs 399 72/72 non-zip cells local+world EXACT; fit report 753/810 vs 399 751/810 with ONLY Denim M stand-off FAIL->OK and Plaid M body-through FAIL->OK; architect adopted M+F from the sheets; artifacts/jacketproof/REPORT.md, artifacts/jacketzipadopt/'),
    'Leather_Pants': (383,
        'build 383: full 40-item --until fit from clothes-base.blend with the committed lower-body code 752e48d86; READY, committed scorecard GOOD -> GOOD, 0 body vertices outside the cuff, F +5 mm, stretch 1.41; architect adopted M+F; artifacts/lowerfix2/REPORT.md section 10, artifacts/loweradopt/'),
    'Long_shirt': (347,
        'build 347: M reproduced (EXACT vs shipped); F reproduced (EXACT vs shipped); EXACT (SHA1) vs build 346 for every moved cell; commit b0f920542; artifacts/adoptbuild/'),
    'Plaid_Jacket': (605,
        'build 605: full 40-item both-race --until fit from build383/steps/03-assemble/assembled.blend with the committed sleeve-zip recipe (commits fe8438a02, d5ae62b09); 604 vs 605 all 80 cells SHA1-equal; 605 vs 399 72/72 non-zip cells local+world EXACT; fit report 753/810 vs 399 751/810 with ONLY Denim M stand-off FAIL->OK and Plaid M body-through FAIL->OK; architect adopted M+F from the sheets; artifacts/jacketproof/REPORT.md, artifacts/jacketzipadopt/'),
    'Police_Hat': (909,
        'build 909: targeted both-race rebuild of the build-904 bake (artifacts/hatseam2/); mesh SHA1 3f280a9c/de1d7fc2 EXACT vs 904; transfer-bake now bakes a hit mask with its colour rays (cage 0.12 m / max ray 0.25 m) and fills covered-but-unhit texels by the stage-2b nearest-colour rule, normal flat; black texels inside coverage 119,265/121,327 -> 0/0 (basecolor, normal, roughness; independent counter); UV-on-padding 0.00%; Police_Shirt control build 910 mesh+4 image SHAs equal to 901; artifacts/hatseam2/'),
    'Police_Helmet': (347,
        'build 347: M reproduced (SAME vs shipped); F reproduced (SAME vs shipped); EXACT (SHA1) vs build 346 for every moved cell; commit b0f920542; artifacts/adoptbuild/'),
    'Police_Pants': (383,
        'build 383: full 40-item --until fit from clothes-base.blend with the committed lower-body code 752e48d86; READY, committed scorecard GOOD -> GOOD, inner-shin strip gone, 0 body vertices outside the cuff, no weld needed; architect adopted M+F; artifacts/lowerfix2/REPORT.md section 10, artifacts/loweradopt/'),
    'Police_Shirt': (901,
        'build 901: targeted both-race rebuild (artifacts/policeatlas/); mesh SHA1 90317de5/58093e2e EXACT vs pinned 363; authored-keyed atlas bound to the delivered material (basecolor/roughness/metallic byte-identical, normal neutral only outside coverage+16 px; normal SHA ea388e93 = policetex prototype); UV-on-padding 0.00%; jackets control build 902 12/12 EXACT; artifacts/policetex/, artifacts/policeatlas/'),
    'Red_Joggers': (399,
        'build 399: full 40-item --until fit of the committed registry with the shoe_rigid recipe (commits e3c35a791, 6a62c46b7); 14/14 shoe cells EXACT to the reproducible pair 400/401; 153/153 non-shoe cells EXACT to the 383 full build; architect adopted M+F from the sheets (committed scorecard GOOD x2); artifacts/shoefix/REPORT.md, artifacts/shoeadopt/'),
    'Rubber_Gloves': (347,
        'build 347: M body-shell (DIFFERENT vs shipped); F body-shell (DIFFERENT vs shipped); EXACT (SHA1) vs build 346 for every moved cell; commit b0f920542; artifacts/adoptbuild/'),
    'Singlet_Shirt': (347,
        'build 347: M staged shipped (EXACT vs shipped); F staged shipped (EXACT vs shipped); EXACT (SHA1) vs build 346 for every moved cell; commit b0f920542; artifacts/adoptbuild/'),
    'Suit_Pants': (383,
        'build 383: full 40-item --until fit from clothes-base.blend with the committed lower-body code 752e48d86; READY, committed scorecard GOOD -> GOOD, 0 body vertices outside the cuff, F +5 mm; architect adopted M+F; artifacts/lowerfix2/REPORT.md section 10, artifacts/loweradopt/'),
    'Surgical_Gloves': (347,
        'build 347: M body-shell (DIFFERENT vs shipped); F body-shell (DIFFERENT vs shipped); EXACT (SHA1) vs build 346 for every moved cell; commit b0f920542; artifacts/adoptbuild/'),
    'Swat Armour': (347,
        'build 347: M from-source (DIFFERENT vs shipped); F staged shipped (EXACT vs shipped); re-frozen cell(s) F: EXACT vs shipped, DIFFERENT vs build 346 by design; commit b0f920542; artifacts/adoptbuild/'),
    'Swat Boots': (399,
        'build 399: full 40-item --until fit of the committed registry with the shoe_rigid recipe (commits e3c35a791, 6a62c46b7); 14/14 shoe cells EXACT to the reproducible pair 400/401; 153/153 non-shoe cells EXACT to the 383 full build; architect adopted M+F from the sheets DESPITE the committed scorecard BAD on M (through_pct=33.3 on a 3-boundary-sample denominator; F GOOD) - adopted anyway; artifacts/shoefix/REPORT.md, artifacts/shoeadopt/'),
    'Swat Helmet': (347,
        'build 347: M from-source (DIFFERENT vs shipped); F staged shipped (EXACT vs shipped); EXACT (SHA1) vs build 346 for every moved cell; commit b0f920542; artifacts/adoptbuild/'),
    'Swat Pants': (383,
        'build 383: full 40-item --until fit from clothes-base.blend with the committed lower-body code 752e48d86; READY, committed scorecard GOOD -> GOOD, 0 body vertices outside the cuff; architect adopted M+F; artifacts/lowerfix2/REPORT.md section 10, artifacts/loweradopt/'),
    'Swat_Gloves': (1047,
        'build 1047: borrows Fire_Mans_Gloves\' fitted mesh (mesh/position/weight SHA1 EXACT to the donor per race: M e4d931971149/ae8ef528fc5d/8b5b53f72729, F f51eed00e74d/63a14ad38dea/a6cbb2f0b12b); Swat 2048 kit transfer-baked onto the borrowed UVs. GLOVESWAP4: a mesh_from row resolves through the donor\'s delivered blend (fitted-bodyshell.blend) and the retired 937-poly object is dropped from fitted.blend; the explicit normal-transfer atlas is baked and recorded but NOT wired - measured 4.89 % back-facing nearest-source hits (lined shell, median 1.35 mm) gave cos(n_world,targetN) mean 0.851 / p05 -0.197 and rendered as mirror shards; unlinked is the proven matte look. Fire_Mans fingerprint+textures EXACT and every other glove cell EXACT; user adopted ("Pin 1047"); artifacts/gloveswap4/REPORT.md'),
    'White_Shirt': (347,
        'build 347: M reproduced (EXACT vs shipped); F staged shipped (EXACT vs shipped); EXACT (SHA1) vs build 346 for every moved cell; commit b0f920542; artifacts/adoptbuild/'),
}

# WHICH BUILDS ACTUALLY RAN THE WHITE_SHIRT BEST FLAG SET. Kept as an explicit map because these builds'
# `spec.json` predates the `fit_args` key: the evidence is each build's own lab script / report signature.
# A build only counts as a record candidate when this value equals the row's recorded `fit_args`, so a fit
# made with the wrong flags can never become a row's "good build" just because it scored better.
FIT_FLAG_BUILDS = {
    231: "fit-new6 REPORT §3: all-six final run with the White_Shirt best set",
    232: "artifacts/sizing: six-item run with the White_Shirt best set",
    233: "artifacts/sleeve-waist/REPORT §3: same White_Shirt best flags for the all-six run",
    240: "artifacts/long-sleeves/make_lab.py BEST; jacket-sleeve-2 §8 re-ran this spec with those flags",
    249: "artifacts/jacket-sleeve REPORT: six jackets, same flags",
    250: "artifacts/jacket-sleeve-2/diag.ps1 $flags = BEST; report carries the flag signature",
    253: "artifacts/jacket-adopt/lab/configs.json flags=BEST; build253 report signature",
    266: "fit-args task proof: --extra-args <BEST>, report 40/44 = build 253's numbers",
}

# PER-BODY ADOPTIONS. `(item, tag) -> (build, reason)`.  A body pin overrides ONLY that body's checks,
# fingerprint and build; the other body keeps whatever rule 1-4 chose for it.  It is deliberately
# separate from `PINS` (which moves the whole item) because the 2026-10 posed-fit adoption shipped one
# body of an item at a time: White_Shirt male adopts the posed fit while the female keeps clothes-base.
# A body pin does NOT have to carry the row's `fit_args`: these builds were produced by
# `scripts/blender/fit_posed_garment.py`, a different fitter whose flags are recorded in its own
# `spec.json`/`run-notes.txt`.  The pin is the hand decision; the checks are still the fit's own
# `verify()` output read from the build report.
BODY_PINS = {
    ('Brown_Leather_Jacket', 'F'): (
        321, "build 347 reproduces the drape fit SHA1-exactly; this body pin stays on build 321, whose stage.json records the method's fit input; commit b0f920542; artifacts/adoptbuild/"),
    ('Brown_Leather_Jacket', 'M'): (
        320, "build 347 reproduces the drape fit SHA1-exactly; this body pin stays on build 320, whose stage.json records the method's fit input; commit b0f920542; artifacts/adoptbuild/"),
    ('Button_Up_Shirt', 'F'): (
        309, "build 347 reproduces the posed fit SHA1-exactly; this body pin stays on build 309, whose stage.json records the method's fit input; commit b0f920542; artifacts/adoptbuild/"),
    ('Button_Up_Shirt', 'M'): (
        308, "build 347 reproduces the posed fit SHA1-exactly; this body pin stays on build 308, whose stage.json records the method's fit input; commit b0f920542; artifacts/adoptbuild/"),
    ('Long_shirt', 'F'): (
        315, "build 347 reproduces the drape fit SHA1-exactly; this body pin stays on build 315, whose stage.json records the method's fit input; commit b0f920542; artifacts/adoptbuild/"),
    ('Long_shirt', 'M'): (
        314, "build 347 reproduces the drape fit SHA1-exactly; this body pin stays on build 314, whose stage.json records the method's fit input; commit b0f920542; artifacts/adoptbuild/"),
    ('Singlet_Shirt', 'F'): (
        311, "build 347 reproduces the posed fit SHA1-exactly; this body pin stays on build 311, whose stage.json records the method's fit input; commit b0f920542; artifacts/adoptbuild/"),
    ('Singlet_Shirt', 'M'): (
        316, "build 347 reproduces the drape fit SHA1-exactly; this body pin stays on build 316, whose stage.json records the method's fit input; commit b0f920542; artifacts/adoptbuild/"),
    ('White_Shirt', 'M'): (
        312, "build 347 reproduces the posed fit SHA1-exactly; this body pin stays on build 312, whose stage.json records the method's fit input; commit b0f920542; artifacts/adoptbuild/"),
}


_BUILD = re.compile(r"^build(\d+)$")
_PUBLISHED = re.compile(r"^build(\d+)\.blend$")
_SPEC_PATH = re.compile(r"^\s*spec\s*:\s*(.+?)\s+\((\d+) items?\)", re.M)
_CHECKS = re.compile(r"^\s+(Male|Female)\s+(.+?):\s+(.+?)\s+(OK|FAIL)\b(.*)$", re.M)
_TOTAL = re.compile(r"^\s+(\d+) / (\d+) checks passed", re.M)
_EXPECTED = re.compile(r"^\s+(\d+) checks expected", re.M)
_VERDICT = re.compile(r"fit verdict \+ full checks\s+(\S+)\s+verdict=(\S+)(?:\s*-\s*(.+))?")
_RUNLOG = re.compile(r"^run(\d*)\.log$", re.I)
_RETOPO_BUILD = re.compile(r"retopo-build(\d+)")


def canon(name):
    return rm._canon((name or "").strip())


def strip_suffix(name):
    for suffix in ("_M", "_F"):
        if name.endswith(suffix):
            return name[:-2]
    return name


def human_bytes(value):
    for unit in ("B", "KiB", "MiB", "GiB", "TiB"):
        if value < 1024.0 or unit == "TiB":
            return "%.1f %s" % (value, unit)
        value /= 1024.0


def natural_logs(build_dir):
    found = []
    for name in os.listdir(build_dir):
        match = _RUNLOG.match(name)
        if match:
            found.append((int(match.group(1) or 1), os.path.join(build_dir, name)))
    return [path for _, path in sorted(found)]


def read_spec_json(path):
    try:
        with open(path, encoding="utf-8") as handle:
            data = json.load(handle)
        return data if isinstance(data, list) else []
    except (OSError, ValueError):
        return []


def read_json_dict(path):
    """A JSON object, or {} when it is absent / not an object. Never raises."""
    try:
        with open(path, encoding="utf-8") as handle:
            data = json.load(handle)
        return data if isinstance(data, dict) else {}
    except (OSError, ValueError):
        return {}


def spec_index(entries):
    """item -> entry, matching item_name (_M/_F) or source_object."""
    out = {}
    for entry in entries:
        source = entry.get("source_object")
        base = strip_suffix(entry.get("item_name") or "")
        for key in (source, base):
            if key:
                out.setdefault(canon(key), entry)
    return out


def best_fit_args():
    """The one global flag string this repo's shipped shirt/jacket fits used, from the registry's own text."""
    return rm.load_items().WHITE_SHIRT_BEST_FIT_ARGS


def build_fit_args(build, item):
    """The flags THIS build's run used for `item`, or "" when it ran the historical command.

    A new build records the value in its spec entry. For the pre-`fit_args` builds the evidence is the map
    above: an explicit, per-build lab script / report signature, never a guess from a build number.
    """
    entry = (build.spec_by_item or {}).get(item) or {}
    if "fit_args" in entry:
        return " ".join(str(entry.get("fit_args") or "").split())
    if build.number in FIT_FLAG_BUILDS:
        return " ".join(best_fit_args().split())
    return ""


def build_fit_args_source(build, item):
    entry = (build.spec_by_item or {}).get(item) or {}
    if "fit_args" in entry:
        return "spec.json"
    if build.number in FIT_FLAG_BUILDS:
        return FIT_FLAG_BUILDS[build.number]
    return "no best-flag signature in this build's report"


def expected_per_body(item, row=None):
    """The checks the CURRENT suite expects per body: 10 + sleeve + pair.

    This is the arithmetic `gates.fit_expected_checks` uses for one item over both bodies,
    divided by two: `PER_GARMENT` (10) plus the landmark-sleeve check for a row whose
    `sleeve_fit` runs one of the fit passes, plus the pair check for a Hands/Feet row.
    """
    row = row or rm.load_items().resolve(item)
    count = gates.PER_GARMENT
    if row.get("sleeve_fit") in SLEEVE_METHODS:
        count += 1
    if gates.pair_slot(item):
        count += 1
    return count


def expected_suffix(item, row=None):
    row = row or rm.load_items().resolve(item)
    bits = ["10 per body"]
    if row.get("sleeve_fit") in SLEEVE_METHODS:
        bits.append("+ landmark sleeve")
    if gates.pair_slot(item):
        bits.append("+ pair")
    return " ".join(bits)


class BuildInfo(object):
    def __init__(self, number, build_dir):
        self.number = number
        self.dir = build_dir
        fit_dir = os.path.join(build_dir, "steps", "04-fit")
        self.fit_dir = fit_dir
        self.fitted_blend = os.path.join(fit_dir, "fitted.blend")
        # A hand-staged adoption has no `out`; the pipeline's normal run has no `stage.json` at all.
        # Keeping the whole dict lets the record resolve a cell's method/input from the build's own
        # evidence, exactly as `pipeline.method_inputs()` does.
        self.stage = read_json_dict(os.path.join(fit_dir, STAGED_MARKER))
        self.stage_path = os.path.join(fit_dir, STAGED_MARKER)
        report = os.path.join(fit_dir, "report.txt")
        override = report_override(number)
        self.report_source = override or report
        self.report_text = (rm.read_text(self.report_source)
                            if os.path.isfile(self.report_source) else "")
        self.report_items = set()
        self.items = set()
        self.checks = {}          # (body, item) -> [(check, status, detail)]
        self.report_total = None  # (passed, expected)
        self.report_expected = None
        self.failed = []
        self.log_fits = {}        # item -> {"failing": [...]}
        self.spec_path = ""
        self.spec = []
        self._parse_report(fit_dir)
        self._parse_logs(build_dir)

    def _parse_report(self, fit_dir):
        text = self.report_text
        for match in rm._SPEC_ITEM.finditer(text):
            self.report_items.add(canon(match.group(1)))
        for match in rm._SOURCES.finditer(text):
            for name in match.group(1).split(","):
                if name.strip():
                    self.report_items.add(canon(name))
        self.items |= self.report_items
        for body, name, check, status, detail in _CHECKS.findall(text):
            key = (body, canon(strip_suffix(name)))
            self.checks.setdefault(key, []).append((check.strip(), status, detail.strip()))
        total = _TOTAL.findall(text)
        if total:
            self.report_total = (int(total[-1][0]), int(total[-1][1]))
        expected = _EXPECTED.findall(text)
        if expected:
            self.report_expected = int(expected[-1])
        failed = re.findall(r"^\s+FAILED: (.+)$", text, re.M)
        if failed:
            self.failed = [x.strip() for x in failed[-1].split(",") if x.strip()]

        spec_json = os.path.join(fit_dir, "spec.json")
        if os.path.isfile(spec_json):
            self.spec = read_spec_json(spec_json)
        if not self.spec:
            match = _SPEC_PATH.search(text)
            if match:
                path = match.group(1)
                if not os.path.isabs(path):
                    path = os.path.join(REPO, path)
                if os.path.isfile(path):
                    self.spec_path = path
                    self.spec = read_spec_json(path)
        if not self.spec_path and self.spec:
            self.spec_path = spec_json
        self.spec_by_item = spec_index(self.spec)
        # THE BUILD'S OWN ITEM SET. A spec entry is the build saying it fitted this row, which is
        # what distinguishes a producer from a build that merely re-saved the base object.
        for entry in self.spec:
            name = entry.get("source_object") or strip_suffix(entry.get("item_name") or "")
            if name:
                self.items.add(canon(name))

    def _parse_logs(self, build_dir):
        for path in natural_logs(build_dir):
            text = rm.read_text(path)
            names = {canon(m.group(1)) for m in rm._RUN_ITEM.finditer(text)}
            verdict = _VERDICT.search(text)
            failing = []
            if verdict and verdict.group(3):
                for piece in verdict.group(3).split(", "):
                    match = re.match(r"(Male|Female)\s+(.+?):\s+(.+)$", piece.strip())
                    if match:
                        failing.append("%s %s: %s" % (match.group(1), match.group(2), match.group(3)))
            for item in names:
                slot = self.log_fits.setdefault(item, {"failing": []})
                if verdict:
                    mine = []
                    for line in failing:
                        match = re.match(r"(Male|Female)\s+(.+?):\s+(.+)$", line)
                        if match and canon(strip_suffix(match.group(2))) == item:
                            mine.append(line)
                    slot["failing"] = mine
                self.items.add(item)


def all_build_dirs():
    """Every `build<N>` directory under clothes-fit that holds a fitted.blend, experiment included."""
    found = {}
    for name in sorted(os.listdir(ROOT)):
        match = _BUILD.match(name)
        if not match:
            continue
        build_dir = os.path.join(ROOT, name)
        if os.path.isfile(os.path.join(build_dir, "steps", "04-fit", "fitted.blend")):
            found[int(match.group(1))] = build_dir
    return found


def scan_builds():
    builds = {}
    for number, build_dir in all_build_dirs().items():
        if number in EXPERIMENT or number in IN_FLIGHT or number in REJECTED_BUILDS:
            continue
        if not rm.build_is_quad_remesher(build_dir):
            continue
        builds[number] = BuildInfo(number, build_dir)
    return builds


def get_build(number, builds=None):
    """BuildInfo for any numbered build, even one scan_builds deliberately skipped."""
    builds = builds if builds is not None else {}
    if number in builds:
        return builds[number]
    build_dir = os.path.join(ROOT, "build%d" % number)
    if not os.path.isdir(os.path.join(build_dir, "steps", "04-fit")):
        return None
    return BuildInfo(number, build_dir)


def mesh_from_donor(item):
    """The donor item a `mesh_from` row borrows its fitted mesh from, or "".

    GLOVESWAP4: a `mesh_from` row (registry `mesh_from`, no `fit_method`) is not fitted at all - the
    pipeline clones the donor cell and transfer-bakes the borrower's kit onto it. Its delivered blend
    and its fit checks therefore belong to the DONOR, never to the borrower's own `equip` fallback.
    """
    try:
        row = rm.load_items().resolve(item)
    except (OSError, ValueError, KeyError):
        return ""
    donor = row.get("mesh_from") or ""
    return donor if donor and donor != item else ""


def registry_method(item, tag):
    """The method TODAY'S registry declares for a cell, or `equip` when it declares none."""
    try:
        row = rm.load_items().resolve(item)
    except (OSError, ValueError, KeyError):
        return "equip"
    cell = (row.get("fit_method") or {}).get(tag)
    method = cell.get("method") if isinstance(cell, dict) else (
        cell[0] if isinstance(cell, (list, tuple)) and cell else "")
    return method or "equip"


def build_cell_method(build, item, tag):
    """The method THIS BUILD ran for `item`/`tag`, from the build's own evidence.

    A derived record must read the build that produced the object, not today's registry: a row can
    be re-recipe'd after an older build was adopted. The build's `spec.json` records `fit_method`
    per cell; a hand-staged `stage.json` records the fit command that made it; a normal pipeline
    build records a `method/<Object>.json` for a drape/posed cell. Only when all of those are
    silent does the current registry's method apply.
    """
    if build is None:
        return registry_method(item, tag)
    donor = mesh_from_donor(item)
    # Only a build that ran the borrow (its glove-transfer.json exists) holds the borrowed cell; an
    # older adopted build still delivers the row's own object, so it keeps the normal resolution.
    if donor and os.path.isfile(os.path.join(build.fit_dir, "glove-transfer.json")):
        # A BORROWED CELL IS DELIVERED WHERE ITS DONOR WAS. `stage_mesh_from_cells` runs after the
        # body-shell pass and writes into `ctx.fitted` - i.e. into `fitted-bodyshell.blend` when the
        # donor is a body-shell cell. Without this the row falls back to `equip` and the record (and
        # `--verify-records`) reads `fitted.blend`, which still holds the RETIRED object under the
        # live name. Resolve through the donor instead of guessing from the borrower's empty recipe.
        return build_cell_method(build, donor, tag)
    entry = (build.spec_by_item or {}).get(item) or {}
    cell = (entry.get("fit_method") or {}).get(tag)
    method = cell.get("method") if isinstance(cell, dict) else (
        cell[0] if isinstance(cell, (list, tuple)) and cell else "")
    if method:
        return method
    stage = build.stage or {}
    command = str(stage.get("fit_command") or stage.get("command") or "")
    for script, name in SCRIPT_METHOD.items():
        if script in command:
            return name
    if os.path.isfile(os.path.join(build.fit_dir, "method", "%s_%s.json" % (item, tag))):
        method = registry_method(item, tag)
        return method if method in ("drape", "posed") else "drape"
    if cell_fit_input(build, item, tag):
        method = registry_method(item, tag)
        if method in ("drape", "posed", "bodyshell", "shoe_rigid"):
            return method
    return registry_method(item, tag)


def cell_fit_input(build, item, tag):
    """The blend a cell's recipe READ, by the pipeline's own precedence.

    `stage.json` first (`fit_input`, then the staged `template`), else the cell's recorded
    `method/<Object>.json` `blend_input`, else the registry's `FIT_METHOD_INPUTS`. This is
    `pipeline.method_inputs()` for one cell; it is what lets the record say which build's evidence
    it followed instead of re-deriving the delivered file from an input that never fed this build.
    """
    if build is None:
        return ""
    stage = build.stage or {}
    for key in ("fit_input", "template"):
        path = stage.get(key) or ""
        if path and os.path.isfile(path):
            return path
    report = os.path.join(build.fit_dir, "method", "%s_%s.json" % (item, tag))
    path = (read_json_dict(report) or {}).get("blend_input") or ""
    if path and os.path.isfile(path):
        return path
    path = (getattr(rm.load_items(), "FIT_METHOD_INPUTS", {}) or {}).get((item, tag), "")
    return path if path and os.path.isfile(path) else ""


def _blend_source_label(path, build=None):
    """The record's `fitted_blend_source`: `steps/04-fit/<file>` for a fit-step file, else repo-relative."""
    if build is not None:
        try:
            if os.path.normcase(os.path.dirname(os.path.abspath(path))) == os.path.normcase(
                    os.path.abspath(build.fit_dir)):
                return "steps/04-fit/" + os.path.basename(path)
        except (OSError, ValueError):
            pass
    try:
        return os.path.relpath(path, ROOT).replace(os.sep, "/")
    except ValueError:
        return path.replace(os.sep, "/")


def cell_delivered_blend(build, item, tag):
    """(absolute blend, source label) of the object this cell DELIVERS, or ("", "").

    The delivered file is the pipeline's final staging output, derived from
    `pipeline.DELIVERED_BLEND` - NOT a hard-coded `fitted.blend`. A hand-staged build records its
    own `out`; a normal build's body-shell pass writes `fitted-bodyshell.blend` and the shoe pass
    stages into that same copy. When the declared file is absent (a build that ran no body-shell
    cell), the fallback is `pipeline.DELIVERED_BLEND_DEFAULT`, which is what the pipeline used.
    """
    if build is None:
        return "", ""
    stage = build.stage or {}
    out = stage.get("out") or ""
    if out and os.path.isfile(out):
        return out, _blend_source_label(out, build)
    method = build_cell_method(build, item, tag)
    name = pipeline.delivered_blend(method)
    path = os.path.join(build.fit_dir, name)
    if not os.path.isfile(path):
        path = os.path.join(build.fit_dir, pipeline.DELIVERED_BLEND_DEFAULT)
    if os.path.isfile(path):
        return path, _blend_source_label(path, build)
    published = os.path.join(ROOT, "build%d.blend" % build.number)
    if os.path.isfile(published):
        return published, "build%d.blend" % build.number
    return "", ""


def committed_cell_blend(rec, tag, builds=None):
    """(blend, source) for one committed record cell, resolved from ITS recorded build."""
    number = ((rec.get("body_builds") or {}).get(tag)
              or rec.get("good_build"))
    build = get_build(number, builds or {})
    return cell_delivered_blend(build, rec["item"], tag)


def body_checks(build, item):
    out = {}
    donor = mesh_from_donor(item)
    for body in BODIES:
        rows = build.checks.get((body, item), [])
        if not rows and donor:
            # GLOVESWAP4: a `mesh_from` cell is a byte copy of the donor's fitted object, so the
            # fit never runs its per-body checks and the report has no `Male/Female <Item>:` lines
            # for it. The donor's rows ARE its rows (same mesh) - inherit them instead of recording
            # a misleading 0/0 with no evidence.
            rows = build.checks.get((body, donor), [])
        failing = [check for check, status, _ in rows if status != "OK"]
        passed = sum(1 for _, status, _ in rows if status == "OK")
        out[body] = {"passed": passed, "expected": len(rows), "failing": failing,
                     "rows": [{"check": c, "status": s, "value": v} for c, s, v in rows],
                     "inferred": False}
    return out


def log_checks(failing, expected=0):
    """Run-log verdicts name failures but not counts.

    For a SHIPPED row only, the counts can be inferred from the current expected set: a
    body that recorded no failures in a full run passed every check the run expected.
    `expected` stays 0 for the derived selection, where a lost count must never qualify as
    a recorded full check set.
    """
    out = {body: {"passed": 0, "expected": 0, "failing": [], "rows": [], "inferred": False}
           for body in BODIES}
    for line in failing:
        match = re.match(r"(Male|Female)\s+(.+?):\s+(.+)$", line)
        if not match:
            continue
        body, check = match.group(1), match.group(3)
        out[body]["failing"].append(check)
        out[body]["rows"].append({"check": check, "status": "FAIL",
                                  "value": "from run.log verdict"})
    if expected:
        for body in BODIES:
            out[body]["expected"] = expected
            out[body]["passed"] = max(0, expected - len(out[body]["failing"]))
            out[body]["inferred"] = True
    return out


def candidate(build, item, log_expected=0):
    """Evidence that THIS build fitted the item, or None."""
    if build is None:
        return None
    in_report = item in build.report_items
    entry = build.spec_by_item.get(item)
    flags = build_fit_args(build, item)
    if in_report:
        checks = body_checks(build, item)
        return {"build": build.number, "evidence": "report", "checks": checks,
                "spec_entry": entry, "spec_path": build.spec_path,
                "report_total": build.report_total, "fit_args": flags,
                "failing": ["%s %s: %s" % (b, item, c)
                            for b in BODIES for c in checks[b]["failing"]]}
    if entry is not None:
        checks = body_checks(build, item)
        return {"build": build.number, "evidence": "spec.json only", "checks": checks,
                "spec_entry": entry, "spec_path": build.spec_path,
                "report_total": build.report_total, "fit_args": flags,
                "failing": ["%s %s: %s" % (b, item, c)
                            for b in BODIES for c in checks[b]["failing"]]}
    log = build.log_fits.get(item)
    if log is not None:
        failing = log["failing"]
        checks = log_checks(failing, log_expected)
        return {"build": build.number, "evidence": "run.log", "checks": checks,
                "spec_entry": None, "spec_path": "", "report_total": None, "fit_args": flags,
                "failing": failing}
    return None


def checks_failing(cand):
    return sum(len(cand["checks"].get(b, {}).get("failing", [])) for b in BODIES)


def records_full_set(cand, expected):
    return all(cand["checks"].get(b, {}).get("expected", 0) >= expected for b in BODIES)


def score(cand):
    checks = cand["checks"]
    passed = sum(checks.get(b, {}).get("passed", 0) for b in BODIES)
    expected = sum(checks.get(b, {}).get("expected", 0) for b in BODIES)
    return (passed / float(expected) if expected else -1.0, passed, expected)


def spec_for(cand, item):
    entry = (cand or {}).get("spec_entry")
    if not entry:
        return {"M": None, "F": None, "path": "", "note": "no spec entry survives in this build"}
    male = json.loads(json.dumps(entry))
    female = json.loads(json.dumps(entry))
    female["item_name"] = item + "_F"
    male["item_name"] = item + "_M"
    return {"M": male, "F": female, "path": cand["spec_path"],
            "note": "spec.json holds one row per item; the pipeline mirrors it to _F "
                    "(pipeline.py SUFFIX); all other keys are identical"}


def source_for(item, entry):
    source_object = (entry or {}).get("source_object") or rm.SOURCE_OBJECT.get(item, item)
    return {"object": source_object}


def load_retopo():
    try:
        with open(RETOPO_MANIFEST, encoding="utf-8") as handle:
            data = json.load(handle)
        return {entry["item"]: entry for entry in data.get("items", [])}
    except (OSError, ValueError, KeyError):
        return {}


def retopo_build(retopo_row):
    """The numeric retopo build the approved `_retopo` came from, or None for a legacy folder."""
    value = (retopo_row or {}).get("retopo_build")
    if isinstance(value, bool):
        return None
    if isinstance(value, int):
        return value
    if isinstance(value, str) and value.strip().isdigit():
        return int(value.strip())
    path = (retopo_row or {}).get("from_path") or ""
    match = _RETOPO_BUILD.search(path)
    if match:
        return int(match.group(1))
    return None


# ---------------------------------------------------------------------------------------------
# Shipped-by-fingerprint scan
# ---------------------------------------------------------------------------------------------

def _file_sig(path):
    stat = os.stat(path)
    return {"size": stat.st_size, "mtime_ns": stat.st_mtime_ns}


def load_shipped_cache():
    try:
        with open(SHIPPED_CACHE, encoding="utf-8") as handle:
            data = json.load(handle)
        if isinstance(data, dict) and isinstance(data.get("files"), dict):
            return data
    except (OSError, ValueError):
        pass
    return {"files": {}}


def save_shipped_cache(cache):
    os.makedirs(os.path.dirname(SHIPPED_CACHE), exist_ok=True)
    with open(SHIPPED_CACHE, "w", encoding="utf-8") as handle:
        json.dump(cache, handle, indent=1, sort_keys=True)


def fingerprint_objects(blend, objects, cache, textures=False):
    """SHA1 of `objects` in `blend`, cached by path + size + mtime.

    `textures=True` adds the material-bound image SHA1s (`textures` + `texture_dir`) and uses a
    SEPARATE cache partition, so a mesh-only entry can never be served as a textured one. The
    mesh-only path is unchanged, byte for byte.
    """
    objects = [name for name in objects if name]
    if textures:
        return texture_records.fingerprint(blend, objects, cache, BLENDER, FINGERPRINT)
    key = os.path.abspath(blend)
    signature = _file_sig(blend)
    entry = cache.get("files", {}).get(key)
    if entry and entry.get("signature") == signature:
        have = entry.get("objects") or {}
        if all(name in have for name in objects):
            return have

    cmd = [BLENDER, "--background", blend, "--python", FINGERPRINT,
           "--", "--objects", ",".join(objects)]
    proc = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=900)
    text = proc.stdout.decode("utf-8", errors="replace")
    found = None
    for line in reversed(text.splitlines()):
        if line.startswith("{") and '"objects"' in line:
            try:
                found = json.loads(line)["objects"]
                break
            except ValueError:
                continue
    if found is None:
        found = {name: {"error": "no JSON from fit_fingerprint.py", "tail": text[-600:]}
                 for name in objects}
    cache.setdefault("files", {})[key] = {"signature": signature, "objects": found}
    return found


def shipped_files():
    """build number -> [(source, path)] for fitted.blend and published build<N>.blend.

    A STAGED POSED-FIT BUILD IS NOT A RULE-1 SOURCE.  Builds 308-312 were assembled by hand from
    a v2 posed-fit object plus a template `fitted.blend`; everything else in those files is the
    template's own content, so a SHA1 match there does not answer the scan's question ("which
    build PRODUCED this object").  They carry `steps/04-fit/stage.json` as the marker and are
    skipped, which keeps every untouched row's `shipped.matches` exactly what it was.  Their
    adopted bodies are read through BODY_PINS instead.
    """
    files = {}

    def add(number, source, path):
        files.setdefault(number, []).append((source, path))

    for name in sorted(os.listdir(ROOT)):
        match = _BUILD.match(name)
        if match:
            number = int(match.group(1))
            if number in REJECTED_BUILDS or number > SHIPPED_MATCH_MAX:
                continue
            fit_dir = os.path.join(ROOT, name, "steps", "04-fit")
            path = os.path.join(fit_dir, "fitted.blend")
            if os.path.isfile(path) and not os.path.isfile(os.path.join(fit_dir, STAGED_MARKER)):
                add(number, "fitted", path)
            continue
        match = _PUBLISHED.match(name)
        if match:
            number = int(match.group(1))
            if number > SHIPPED_MATCH_MAX:
                continue
            add(number, "published", os.path.join(ROOT, name))
    for sources in files.values():
        sources.sort(key=lambda pair: 0 if pair[0] == "fitted" else 1)
    return files


def scan_shipped(items, cache, builds=None):
    """Base-object SHA1s and the builds whose fitted/published blend carries each one.

    A match above RECORD_WATERMARK is listed only when the build's OWN ITEMS include the row. An
    ordinary `--until fit` run re-saves every base object into its `fitted.blend`, so a one-item
    fit would otherwise append itself to every shipped row's match list without ever producing
    those objects (builds 330-336 did exactly that). Historical matches at or below the watermark
    are the committed record's evidence and are kept. A `published build<N>.blend` is the
    deliverable for the whole registry, so it is always a source.
    THE EVIDENCE FREEZE: matches above SHIPPED_MATCH_MAX are not scanned at all. Builds 348+ are
    later full runs that re-saved the same base objects; they produced nothing new, and the
    committed match lists end at 347. `shipped_files` applies the cutoff.
    """
    builds = builds or {}
    labels = []
    for item in items:
        for tag in ("M", "F"):
            labels.append("%s_%s" % (item, tag))
    base = fingerprint_objects(BASE_BLEND, labels, cache, textures=True)
    base_by_item = {}
    for item in items:
        entry = {}
        for tag in ("M", "F"):
            value = base.get("%s_%s" % (item, tag)) or {}
            if value.get("sha1"):
                entry[tag] = value
        if entry:
            base_by_item[item] = entry

    build_fps = {}
    for number, sources in sorted(shipped_files().items()):
        per_source = {}
        for source, path in sources:
            per_source[source] = fingerprint_objects(path, labels, cache)
        build_fps[number] = per_source
    save_shipped_cache(cache)

    shipped = {}
    for item, base_entry in base_by_item.items():
        matches = {"M": [], "F": []}
        for tag in ("M", "F"):
            want = (base_entry.get(tag) or {}).get("sha1")
            if not want:
                continue
            for number, per_source in sorted(build_fps.items()):
                owner = builds.get(number)
                owned = owner.items if owner is not None else set()
                for source in ("fitted", "published"):
                    value = (per_source.get(source) or {}).get("%s_%s" % (item, tag)) or {}
                    if value.get("sha1") == want:
                        # A NEW build that re-saved this base object did not produce it: only a build
                        # whose own items include the row joins the list above the watermark.
                        if (source == "fitted" and number > RECORD_WATERMARK
                                and canon(item) not in owned):
                            continue
                        matches[tag].append({
                            "build": number, "source": source,
                            "object": value.get("object"), "verts": value.get("verts"),
                            "sha1": want,
                        })
                        break
        male = [row["build"] for row in matches["M"]]
        female = [row["build"] for row in matches["F"]]
        common = sorted(set(male) & set(female))
        if common:
            chosen, basis = common[0], "both bodies match"
        elif male:
            chosen, basis = male[0], "oldest male match (female has no SHA1 match)"
        elif female:
            chosen, basis = female[0], "oldest female match (male has no SHA1 match)"
        else:
            shipped[item] = {"base": base_entry, "build": None, "matches": matches,
                             "basis": "no fitted.blend or build<N>.blend carries the SHA1"}
            continue
        shipped[item] = {"base": base_entry, "build": chosen, "matches": matches,
                         "basis": basis, "common": common}
    return shipped, base_by_item


# ---------------------------------------------------------------------------------------------
# Picking a record
# ---------------------------------------------------------------------------------------------

def empty_checks():
    return {body: {"passed": 0, "expected": 0, "failing": [], "rows": [], "inferred": False}
            for body in BODIES}


def strip_rows(checks):
    return {body: {"passed": checks.get(body, {}).get("passed", 0),
                   "expected": checks.get(body, {}).get("expected", 0),
                   "failing": list(checks.get(body, {}).get("failing", [])),
                   "inferred": bool(checks.get(body, {}).get("inferred"))}
            for body in BODIES}


def pin_record(item, builds, row_fit_args, shipped):
    number, reason = PINS[item]
    build = get_build(number, builds)
    cand = candidate(build, item) if build else None
    if cand is None:
        return {"build": number, "status": "review", "checks": empty_checks(),
                "reason": "PINNED to %s (%s) but that build holds no fit evidence for the item"
                          % (number, reason), "spec": {"M": None, "F": None},
                "evidence": "missing", "fit_args": cand and cand["fit_args"] or "",
                "failing": [], "candidate": None}
    if cand["fit_args"] != row_fit_args:
        return {"build": None, "status": "review", "checks": empty_checks(),
                "reason": "PINNED to %s (%s) but that build ran fit_args %r while the row records %r"
                          % (number, reason, cand["fit_args"] or "none", row_fit_args or "none"),
                "spec": {"M": None, "F": None}, "evidence": "wrong flags",
                "fit_args": cand["fit_args"], "failing": [], "candidate": cand}
    result = {"build": number, "status": "pinned", "checks": cand["checks"],
              "reason": reason, "spec": spec_for(cand, item),
              "evidence": cand["evidence"], "failing": cand["failing"],
              "report_total": cand["report_total"], "fit_args": cand["fit_args"],
              "candidate": cand}
    if shipped and shipped.get("build") is not None:
        if shipped["build"] == number:
            result["reason"] += "; agrees with the shipped-by-fingerprint build"
        else:
            result["pin_disagrees_with_shipped"] = shipped["build"]
            result["reason"] += ("; PIN DISAGREES WITH FINGERPRINT: the base object's SHA1 is carried "
                                 "by build %s (oldest match), not the pinned %s"
                                 % (shipped["build"], number))
    # A SHOE ROW'S DELIVERED CELLS ARE IN THE BODY-SHELL COPY. Say so from the build's own method and
    # the file the pipeline declares, so the note disappears if a future build stages shoes elsewhere.
    delivered = [cell_delivered_blend(build, item, tag) for tag in ("M", "F")]
    if (any((build_cell_method(build, item, tag) == "shoe_rigid") for tag in ("M", "F"))
            and any(os.path.basename(path) == pipeline.DELIVERED_BLEND["bodyshell"]
                    for path, _source in delivered)):
        result["reason"] += "; " + DELIVERED_SHOE_REASON
    return result


def shipped_record(item, builds, shipped, expected):
    number = shipped["build"]
    build = get_build(number, builds)
    cand = candidate(build, item, expected) if build else None
    checks = cand["checks"] if cand else empty_checks()
    if cand is None:
        checks_source = "no checks recorded in this build (report overwritten or item not checked)"
    elif cand["evidence"] == "run.log":
        checks_source = ("run.log verdict; counts inferred from the row's current %d checks/body"
                         % expected)
    else:
        checks_source = cand["evidence"]
    matches = shipped["matches"]
    reason = ("SHA1 matches clothes-base (%s / %s); oldest of %d male and %d female match(es) - %s"
              % ((shipped["base"].get("M") or {}).get("sha1", "-"),
                 (shipped["base"].get("F") or {}).get("sha1", "-"),
                 len(matches["M"]), len(matches["F"]), shipped["basis"]))
    if cand is None:
        reason += "; this build's report records no checks for the item, so none can be shown"
    return {"build": number, "status": "shipped", "checks": checks, "reason": reason,
            "spec": spec_for(cand, item), "evidence": cand["evidence"] if cand else "fingerprint",
            "failing": cand["failing"] if cand else [],
            "report_total": cand["report_total"] if cand else None,
            "fit_args": cand["fit_args"] if cand else "",
            "candidate": cand, "shipped": shipped, "checks_source": checks_source,
            "fingerprints": {tag: shipped["base"].get(tag) for tag in ("M", "F")}}


def committed_selection(path=None):
    """item -> the build the COMMITTED record currently selects, or {} when there is no record.

    Read before this run overwrites `garment_records.json`. The committed value is the only
    thing a derived candidate is allowed to replace, and only when the geometry is the same.
    `COMMITTED_JSON` is the baseline even when an override moves the output (`--verify`).
    """
    try:
        with open(path or COMMITTED_JSON, encoding="utf-8") as handle:
            data = json.load(handle)
    except (OSError, ValueError):
        return {}
    if isinstance(data, dict) and isinstance(data.get("items"), list):
        data = data["items"]
    if not isinstance(data, list):
        return {}
    out = {}
    for rec in data:
        if not isinstance(rec, dict) or not rec.get("item"):
            continue
        out[rec["item"]] = {"build": rec.get("good_build"),
                            "status": rec.get("status"),
                            "checks": rec.get("checks"),
                            "keep_builds": list(rec.get("keep_builds") or [])}
    return out


def scorecard_verdict(item, build):
    """The scorecard verdict recorded for `item` on `build`, when one has been written.

    `artifacts/fitconverge/scorecard-<build>.json` is this task's file; a few older paths are
    also accepted so the record can show a verdict without depending on one exact producer.
    Missing evidence is an empty string, never an invented verdict.
    """
    candidates = [
        os.path.join(REPO, "artifacts", "fitconverge", "scorecard-%d.json" % build),
        os.path.join(ROOT, "build%d" % build, "scorecard.json"),
    ]
    for path in candidates:
        try:
            with open(path, encoding="utf-8") as handle:
                data = json.load(handle)
        except (OSError, ValueError):
            continue
        cells = data.get("cells") if isinstance(data, dict) else data
        if isinstance(cells, list):
            for cell in cells:
                if not isinstance(cell, dict) or cell.get("item") != item:
                    continue
                tag = cell.get("tag") or ""
                if tag in ("M", "F"):
                    return str(cell.get("verdict") or "")
                return str(cell.get("verdict") or cell.get("scorecard") or "")
        elif isinstance(cells, dict):
            value = cells.get(item)
            if isinstance(value, dict):
                return str(value.get("verdict") or value.get("scorecard") or "")
            if value:
                return str(value)
    return ""


def max_displacement_mm(blend_a, blend_b, object_name):
    """Largest index-wise local-vertex displacement between two fitted objects, in millimetres.

    Runs one headless Blender with an inline script, because no existing helper reports a
    distance and the record must be pure Python. Returns None when the objects cannot be
    compared (missing, or different vertex counts) - never a made-up number.
    """
    if not blend_a or not blend_b or not os.path.isfile(blend_a) or not os.path.isfile(blend_b):
        return None
    code = r"""
import bpy

def load(path, name):
    before = {id(o) for o in bpy.data.objects}
    try:
        with bpy.data.libraries.load(path, link=False) as (src, dst):
            if name not in src.objects:
                return None
            dst.objects = [name]
    except Exception:
        return None
    for o in bpy.data.objects:
        if id(o) not in before and o.type == 'MESH':
            return o
    return None

a = load(%r, %r)
b = load(%r, %r)
if a is None or b is None or len(a.data.vertices) != len(b.data.vertices):
    print('SAME_MM=-1')
else:
    worst = 0.0
    for va, vb in zip(a.data.vertices, b.data.vertices):
        d = (va.co - vb.co).length
        if d > worst:
            worst = d
    print('SAME_MM=%%.6f' %% (worst * 1000.0))
""" % (os.path.abspath(blend_a), object_name, os.path.abspath(blend_b), object_name)
    try:
        proc = subprocess.run([BLENDER, "--background", "--factory-startup", "--python-expr", code],
                              stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=300)
    except (OSError, subprocess.SubprocessError):
        return None
    text = proc.stdout.decode("utf-8", errors="replace")
    for line in reversed(text.splitlines()):
        if line.startswith("SAME_MM="):
            try:
                value = float(line.split("=", 1)[1])
            except ValueError:
                return None
            return None if value < 0 else value
    return None


def geometry_relation(candidate_build, current_build, item, cache):
    """('sha1'|'same'|'different', max_mm) between two builds' fitted objects.

    SHA1 equality is the record's own contract, so it is checked first. When the SHA differs,
    a same-count vertex comparison decides SAME at `SAME_MM`; different counts are DIFFERENT
    without a misleading distance.
    """
    labels = ["%s_%s" % (item, tag) for tag in ("M", "F")]
    a_blend = fitted_blend_path(candidate_build, item)
    b_blend = fitted_blend_path(current_build, item)
    if not a_blend or not b_blend:
        return "different", None
    a = fingerprint_objects(a_blend, labels, cache)
    b = fingerprint_objects(b_blend, labels, cache)
    shared = [name for name in labels if (a.get(name) or {}).get("sha1") and (b.get(name) or {}).get("sha1")]
    if shared and all((a.get(name) or {}).get("sha1") == (b.get(name) or {}).get("sha1")
                      for name in shared) and len(shared) == len(labels):
        return "sha1", 0.0
    worst = None
    for name in labels:
        if not (a.get(name) or {}).get("verts") or not (b.get(name) or {}).get("verts"):
            return "different", None
        if a[name]["verts"] != b[name]["verts"]:
            return "different", None
        value = max_displacement_mm(a_blend, b_blend, name)
        if value is None:
            return "different", None
        worst = value if worst is None else max(worst, value)
    if worst is not None and worst <= SAME_MM:
        return "same", worst
    return "different", worst


def _derived_result(item, builds, best, reason, committed, geo_cache, adopt_same=None):
    """Apply the commit rule to a derived winner, then shape the record.

    The committed selection is authoritative. A derived winner is listed as a CANDIDATE; the
    only automatic replacement is an explicit `--adopt-same` run whose geometry is SHA1-equal or
    SAME (<= SAME_MM). A different fit can only be adopted through PINS/BODY_PINS.
    """
    adopt_same = ADOPT_SAME if adopt_same is None else adopt_same
    committed = committed or {}
    current = committed.get(item) or {}
    current_build = current.get("build")
    base = {"build": best["build"], "status": "derived", "checks": best["checks"],
            "reason": reason, "spec": spec_for(best, item), "evidence": best["evidence"],
            "failing": best["failing"], "report_total": best["report_total"],
            "fit_args": best["fit_args"], "candidate": best,
            "checks_source": best["evidence"]}
    if current_build is None or current_build == best["build"]:
        return base
    current_build = int(current_build)
    current_cand = candidate(get_build(current_build, builds), item)
    relation, max_mm = geometry_relation(best["build"], current_build, item,
                                         geo_cache if geo_cache is not None else {"files": {}})
    if max_mm is not None and max_mm > 1000.0:
        max_mm = None   # index order changed; not a displacement
    eligible = relation in ("sha1", "same")
    if adopt_same and eligible:
        base["reason"] = ("%s; build %d ADOPTED because its fitted objects are %s to the "
                          "committed build %d (max %s mm)"
                          % (reason, best["build"],
                             "SHA1-equal" if relation == "sha1" else "SAME",
                             current_build, "0" if max_mm is None else "%.4f" % max_mm))
        base["adopted_from_build"] = current_build
        base["candidates"] = [_candidate_row(best, max_mm, item, relation, eligible=True)]
        return base
    keep = current_cand or {"checks": current.get("checks") or empty_checks(),
                            "spec_entry": None, "spec_path": "", "fit_args": "",
                            "evidence": "committed record", "report_total": None,
                            "failing": []}
    kept = {"build": current_build, "status": "derived", "checks": keep["checks"],
            "reason": ("committed build %d KEPT; build %d is a CANDIDATE (%s%s); adopt it only "
                       "through PINS/BODY_PINS or an explicit --adopt-same"
                       % (current_build, best["build"],
                          ("SHA1-equal" if relation == "sha1" else
                           "SAME" if relation == "same" else "DIFFERENT"),
                          "" if max_mm is None else ", max %.4f mm" % max_mm)),
            "spec": spec_for(keep, item), "evidence": keep.get("evidence", "committed record"),
            "failing": keep.get("failing", []), "report_total": keep.get("report_total"),
            "fit_args": keep.get("fit_args", ""), "candidate": keep,
            "checks_source": keep.get("evidence", "committed record"),
            "best_candidate": best["build"],
            "candidates": [_candidate_row(best, max_mm, item, relation, eligible)]}
    if current.get("status") == "review":
        kept["status"] = "review"
    return kept


def _candidate_row(best, max_mm, item, relation="different", eligible=False):
    """One md/json entry for a derived build that is NOT adopted."""
    m = best["checks"].get("Male", {})
    f = best["checks"].get("Female", {})
    # An index-wise max above 1 m is not a displacement - it means the vertex order changed
    # (topology/ordering), so report it as n/a rather than a misleading number.
    if max_mm is not None and max_mm > 1000.0:
        max_mm = None
    return {"build": best["build"], "max_mm": None if max_mm is None else round(max_mm, 4),
            "verdict": scorecard_verdict(item, best["build"]),
            "relation": relation, "eligible": bool(eligible),
            "checks": {"Male": [m.get("passed", 0), m.get("expected", 0)],
                       "Female": [f.get("passed", 0), f.get("expected", 0)]},
            "fit_args": best["fit_args"]}


def derived_record(item, builds, row_fit_args, expected, committed=None, geo_cache=None,
                   adopt_same=None):
    cands = [c for c in (candidate(b, item) for b in builds.values()) if c]
    if not cands:
        return {"build": None, "status": "review", "checks": empty_checks(),
                "reason": "no scanned build fitted this item (hand-authored base object)",
                "spec": {"M": None, "F": None}, "evidence": "none", "failing": [],
                "fit_args": "", "candidate": None}
    flagged = [c for c in cands if c["fit_args"] == row_fit_args]
    if not flagged:
        numbers = ", ".join(str(c["build"]) for c in sorted(cands, key=lambda c: c["build"]))
        return {"build": None, "status": "review", "checks": empty_checks(),
                "reason": "no scanned build fitted this item with the row's fit_args (%r); "
                          "fitted in builds %s with other flags"
                          % (row_fit_args or "none", numbers),
                "spec": {"M": None, "F": None}, "evidence": "wrong flags", "failing": [],
                "fit_args": "", "candidate": None}

    qualified = [c for c in flagged if records_full_set(c, expected)]
    if qualified:
        best = min(qualified, key=lambda c: (checks_failing(c), -c["build"]))
        reason = ("fewest failing checks (%d) among %d build(s) that recorded the full current %d "
                  "checks/body and ran the row's fit_args"
                  % (checks_failing(best), len(qualified), expected))
        return _derived_result(item, builds, best, reason, committed, geo_cache,
                               adopt_same=adopt_same)

    ranked = sorted(flagged, key=lambda c: (score(c), c["build"]), reverse=True)
    best = ranked[0]
    full = [c for c in flagged if records_full_set(c, expected)]
    recorded = max((c["checks"].get(b, {}).get("expected", 0)
                    for c in flagged for b in BODIES), default=0)
    male_only = all(c["checks"].get("Female", {}).get("expected", 0) == 0 for c in flagged)
    female_only = all(c["checks"].get("Male", {}).get("expected", 0) == 0 for c in flagged)
    numbers = sorted(c["build"] for c in flagged)
    reason = ("no build recorded the full current %d checks/body (%s) with the row's fit_args"
              % (expected, expected_suffix(item)))
    if male_only and not female_only:
        reason += "; female never fitted (only male checks were recorded)"
    elif female_only and not male_only:
        reason += "; male never fitted (only female checks were recorded)"
    reason += "; builds that fitted it: %s (best recorded %d checks/body)" % (
        _ranges(numbers), recorded)
    if full:
        reason += "; %d build(s) recorded the full set but none is the chosen tie" % len(full)
    if best["failing"]:
        reason += "; best build %d has %d failing: %s" % (
            best["build"], checks_failing(best), "; ".join(best["failing"]))
    return {"build": None, "status": "review", "checks": best["checks"],
            "reason": reason, "spec": spec_for(best, item), "evidence": best["evidence"],
            "failing": best["failing"], "report_total": best["report_total"],
            "fit_args": best["fit_args"], "candidate": best,
            "best_candidate": best["build"],
            "checks_source": best["evidence"]}


def _ranges(numbers):
    """'71-93, 181' from a sorted build list, for readable review reasons."""
    if not numbers:
        return "none"
    spans, start, previous = [], numbers[0], numbers[0]
    for number in numbers[1:]:
        if number == previous + 1:
            previous = number
            continue
        spans.append(str(start) if start == previous else "%d-%d" % (start, previous))
        start = previous = number
    spans.append(str(start) if start == previous else "%d-%d" % (start, previous))
    return ", ".join(spans)


def pick(item, builds, row_fit_args, shipped, expected, committed=None, geo_cache=None):
    if item in PINS:
        return pin_record(item, builds, row_fit_args, shipped)
    if shipped and shipped.get("build") is not None:
        return shipped_record(item, builds, shipped, expected)
    result = derived_record(item, builds, row_fit_args, expected, committed, geo_cache)
    if shipped:
        result["reason"] = ("clothes-base holds fitted objects for this item but no scanned blend "
                            "carries their SHA1. " + result["reason"])
    return result


# ---------------------------------------------------------------------------------------------
# Fingerprints of the chosen build (derived / pinned rows)
# ---------------------------------------------------------------------------------------------

def load_fingerprint_cache():
    """The per-blend fingerprint cache, `{"files": {path: {signature, objects}}}`.

    The cache is keyed by the BLEND PATH, not by build+item: after the delivered-blend fix a row
    can read a different file for the same build, and a build+item key would silently reuse the
    pre-body-shell fingerprint. `fingerprint_objects` already reads/writes this format.
    """
    data = read_json_dict(CACHE_JSON)
    if not isinstance(data.get("files"), dict):
        data = {"files": {}}
    return data


def fingerprint_records(records, workers=2):
    """Hash every recorded cell from the DELIVERED blend, one Blender launch per blend.

    A row's two bodies can come from different builds (BODY_PINS), so the request set is assembled
    per cell first. Grouping by blend keeps the run cheap: the five body-shell gloves are two
    objects in ONE file, not five launches. The cache is content-addressed by path + size + mtime.
    """
    cache = load_fingerprint_cache()
    need = {}
    cell_blend = {}
    for rec in records:
        if rec.get("status") == "shipped":
            continue
        item = rec["item"]
        pins = rec.get("body_pins") or {}
        if rec.get("good_build") is None and not pins:
            rec["fingerprints"] = {"M": None, "F": None}
            continue
        for tag in ("M", "F"):
            blend = ((rec.get("body_fitted_blend") or {}).get(tag)
                     if tag in pins else rec.get("fitted_blend")) or ""
            if not blend:
                continue
            key = os.path.abspath(blend)
            need.setdefault(key, set()).add("%s_%s" % (item, tag))
            cell_blend[(item, tag)] = key

    results = {}
    todo = []
    for key, labels in sorted(need.items()):
        entry = (cache.get("files") or {}).get(texture_records.cache_key(key)) or {}
        try:
            signature = _file_sig(key)
        except OSError:
            signature = None
        if signature is not None and entry.get("signature") == signature and all(
                label in (entry.get("objects") or {}) for label in labels):
            results[key] = entry.get("objects") or {}
            continue
        todo.append((key, sorted(labels)))
    print("fingerprints: %d blend(s), %d cached, %d to run"
          % (len(need), len(need) - len(todo), len(todo)), flush=True)
    if todo:
        with ThreadPoolExecutor(max_workers=workers) as pool:
            futures = {pool.submit(fingerprint_objects, key, labels, cache, True): (key, labels)
                       for key, labels in todo}
            for future, (key, labels) in futures.items():
                try:
                    results[key] = future.result()
                except Exception as exc:  # noqa: BLE001 - record the failure, keep going
                    results[key] = {label: {"error": "%s: %s" % (type(exc).__name__, exc)}
                                    for label in labels}
                ok = all("error" not in (results[key].get(label) or {}) for label in labels)
                print("  fingerprint %-58s %s" % (os.path.basename(key), "ok" if ok else "FAILED"),
                      flush=True)
        os.makedirs(os.path.dirname(CACHE_JSON), exist_ok=True)
        with open(CACHE_JSON, "w", encoding="utf-8") as handle:
            json.dump(cache, handle, indent=1, sort_keys=True)

    for rec in records:
        if rec.get("status") == "shipped":
            continue
        pins = rec.get("body_pins") or {}
        if rec.get("good_build") is None and not pins:
            continue
        fingerprints = {}
        for tag in ("M", "F"):
            key = cell_blend.get((rec["item"], tag))
            value = (results.get(key) or {}).get("%s_%s" % (rec["item"], tag)) if key else None
            if value is None:
                value = {"error": "no blend on disk for %s %s" % (rec["item"], tag)}
            if tag in pins:
                value = dict(value)
                value["build"] = pins[tag]["build"]
            fingerprints[tag] = value
        rec["fingerprints"] = fingerprints


# ---------------------------------------------------------------------------------------------
# Records
# ---------------------------------------------------------------------------------------------

def _fit_args_source_for(number, item, builds):
    if number is None:
        return "no good build"
    build = get_build(number, builds)
    if build is None:
        return "published build<N>.blend only; no steps/04-fit to read flags from"
    return build_fit_args_source(build, item)


def fitted_blend_path(number, item=None, tag="M"):
    """The blend a build DELIVERS for `item` (method-aware), else fitted.blend/published.

    The optional item keeps the derived-candidate geometry comparison on the same file the record
    reads; without it (legacy callers) the historical fitted.blend/published fallback is unchanged.
    """
    if number is None:
        return ""
    if item is not None:
        blend, _source = cell_delivered_blend(get_build(number), item, tag)
        if blend:
            return blend
    fitted = os.path.join(ROOT, "build%d" % number, "steps", "04-fit", "fitted.blend")
    if os.path.isfile(fitted):
        return fitted
    published = os.path.join(ROOT, "build%d.blend" % number)
    if os.path.isfile(published):
        return published
    return ""


def body_pin_candidate(item, tag, builds):
    """The checks a body pin contributes, or None when its build has no evidence for that body.

    A body pin is a HAND DECISION (the architect adopted the posed fit), so it does not have to
    run the row's `fit_args` - a posed fit is a different fitter.  It IS refused when the build
    records no checks for the body: a pin may choose between measured fits, never invent one.
    """
    pin = BODY_PINS.get((item, tag))
    if pin is None:
        return None
    number, reason = pin
    build = get_build(number, builds)
    cand = candidate(build, item) if build is not None else None
    body = BODY_BY_TAG[tag]
    if cand is None or cand["checks"].get(body, {}).get("expected", 0) == 0:
        return None
    return {"build": number, "reason": reason, "checks": cand["checks"][body],
            "fit_args": cand["fit_args"], "evidence": cand["evidence"],
            "candidate": cand}


def build_records(builds, retopo, shipped, committed=None):
    items = rm.load_items()
    records = []
    geo_cache = {"files": {}}
    for item, row in items.ITEMS.items():
        row_args = " ".join(str(items.resolve(item).get("fit_args") or "").split())
        expected = expected_per_body(item)
        picked = pick(item, builds, row_args, shipped.get(item), expected, committed, geo_cache)
        number = picked["build"]
        # A BORROWED CELL HAS NO CHECKS OF ITS OWN, so its rows come from the donor's report. Say so
        # instead of reporting the spec-only evidence the borrower's empty recipe would imply.
        picked_checks_source = picked.get("checks_source", picked["evidence"])
        donor = mesh_from_donor(item)
        if donor and picked_checks_source == "spec.json only":
            picked_checks_source = "report (inherited from %s)" % donor
        # THE DELIVERED OBJECT, FROM THE METHOD THE BUILD RAN. A body-shell/shoe cell is delivered in
        # `fitted-bodyshell.blend`; every other method in `fitted.blend`. The mapping comes from
        # `pipeline.DELIVERED_BLEND`, so the record cannot drift from the staging table. The row-level
        # field is the common path when both bodies agree (they do for every committed row); otherwise
        # the male's, as the historical record did.
        build = get_build(number, builds) if number is not None else None
        male_blend, male_source = cell_delivered_blend(build, item, "M")
        female_blend, female_source = cell_delivered_blend(build, item, "F")
        if male_blend and (not female_blend or male_blend == female_blend):
            blend, blend_source = male_blend, male_source
        elif female_blend:
            blend, blend_source = female_blend, female_source
        else:
            blend, blend_source = male_blend, male_source
        source = source_for(item, (picked.get("spec") or {}).get("M"))
        r = retopo.get(item, {})
        picked_checks = picked["checks"]
        # PER-BODY PINS: override one body's checks/build/checks source, leave the other body alone.
        body_pins, body_builds, body_blends, body_notes = {}, {}, {}, []
        pin_failing = []
        for tag in ("M", "F"):
            body_builds[tag] = number
            pin = body_pin_candidate(item, tag, builds)
            if pin is None:
                if (item, tag) in BODY_PINS:
                    body_notes.append("BODY PIN %s -> build %s has no recorded checks for %s; NOT applied"
                                      % (tag, BODY_PINS[(item, tag)][0], BODY_BY_TAG[tag]))
                continue
            body = BODY_BY_TAG[tag]
            picked_checks[body] = pin["checks"]
            body_pins[tag] = {"build": pin["build"], "reason": pin["reason"],
                              "checks": {"passed": pin["checks"]["passed"],
                                         "expected": pin["checks"]["expected"]},
                              "fit_args": pin["fit_args"], "evidence": pin["evidence"]}
            body_builds[tag] = pin["build"]
            pin_build = get_build(pin["build"], builds)
            body_blends[tag] = cell_delivered_blend(pin_build, item, tag)[0]
            body_notes.append("BODY PIN %s -> build %d (%s): %d/%d checks"
                              % (tag, pin["build"], pin["reason"], pin["checks"]["passed"],
                                 pin["checks"]["expected"]))
            pin_failing += ["%s %s: %s" % (body, item, c) for c in pin["checks"]["failing"]]
        # KEEP ENTRIES ARE FOLDER NAMES, not bare numbers: a fit lives in `build<N>`, an approved retopo in
        # `retopo-build<N>` (or a legacy folder such as `swat-retopo`), and the prune must not confuse them.
        # A review row keeps its best candidate too - it is the only fit that garment has.
        keep = set()
        keep_numbers = [number, PINS.get(item, (None,))[0], picked.get("best_candidate")]
        keep_numbers += [pin["build"] for pin in body_pins.values()]
        keep_numbers += [c["build"] for c in (picked.get("candidates") or [])]
        for fit_build in keep_numbers:
            if fit_build is not None:
                keep.add("build%d" % fit_build)
        rb = retopo_build(r)
        if rb is not None:
            keep.add("retopo-build%d" % rb)
        legacy = os.path.relpath(r.get("from_path") or ROOT, ROOT).split(os.sep)[0]
        if rb is None and legacy not in (".", "..") and os.path.isdir(os.path.join(ROOT, legacy)):
            keep.add(legacy)
        # A KEPT FOLDER IS NEVER DROPPED. A re-pin (e.g. the jacket rows moving from 347 to 605 and
        # their old body pins 322-328 becoming unused) removes the reason but must not remove the
        # evidence: the committed row is the floor. This is the rule the shoe/jacket patches applied
        # by hand, moved into the generator.
        keep |= {folder for folder in ((committed.get(item) or {}).get("keep_builds") or [])
                 if isinstance(folder, str)}
        reason = picked["reason"]
        if body_notes:
            reason += "; " + "; ".join(body_notes)
        record = {
            "item": item,
            "slot": row["slot"],
            "good_build": number,
            "status": picked["status"],
            "reason": reason,
            "evidence": picked["evidence"],
            "expected_checks_per_body": expected,
            # THE ROW'S RECORDED FLAGS: the value a refit will pass. `good_build_fit_args` is what the
            # recorded build ACTUALLY ran, so a mismatch is visible instead of implied.
            "fit_args": row_args,
            "good_build_fit_args": (picked.get("fit_args") or ""),
            "fit_args_source": (_fit_args_source_for(number, item, builds)),
            "checks": strip_rows(picked_checks),
            "checks_source": picked_checks_source,
            "failing": list(dict.fromkeys(list(picked["failing"]) + pin_failing)),
            "spec": picked["spec"],
            "fitted_blend": blend,
            "fitted_blend_source": blend_source,
            "source": {
                "clothes_source_object": source["object"],
                "retopo_kind": r.get("retopo_kind", "MISSING"),
                "retopo_path": r.get("from_path", ""),
                "from_build": rb,
            },
            "fingerprints": picked.get("fingerprints", {"M": None, "F": None}),
            "refit_command": REFIT % (item, number if number is not None else "<N>"),
            "keep_builds": sorted(keep),
        }
        if picked.get("best_candidate") is not None:
            record["best_candidate"] = picked["best_candidate"]
        if picked.get("candidates"):
            record["candidates"] = picked["candidates"]
        if body_pins:
            record["body_pins"] = body_pins
            record["body_builds"] = body_builds
            record["body_fitted_blend"] = body_blends
        if picked.get("pin_disagrees_with_shipped") is not None:
            record["pin_disagrees_with_shipped"] = picked["pin_disagrees_with_shipped"]
        if "shipped" in picked:
            shipped_row = picked["shipped"]
            record["shipped"] = {
                "build": shipped_row.get("build"),
                "basis": shipped_row.get("basis"),
                "sha1": {tag: (shipped_row.get("base") or {}).get(tag, {}).get("sha1")
                         for tag in ("M", "F")},
                "objects": {tag: (shipped_row.get("base") or {}).get(tag, {}).get("object")
                            for tag in ("M", "F")},
                "matches": {
                    tag: [{"build": m["build"], "source": m["source"],
                           "object": m["object"], "verts": m["verts"]}
                          for m in shipped_row["matches"][tag]]
                    for tag in ("M", "F")
                },
            }
        records.append(record)
    return records


def build_disk_bytes(folder):
    """Everything a kept folder owns on disk: `<folder>/` (recursive) plus `<folder>.blend` if published."""
    total = 0
    paths = []
    build_dir = os.path.join(ROOT, folder)
    if os.path.isdir(build_dir):
        dir_total = 0
        for base, _dirs, files in os.walk(build_dir):
            for name in files:
                try:
                    dir_total += os.path.getsize(os.path.join(base, name))
                except OSError:
                    pass
        total += dir_total
        paths.append({"path": folder + "/", "bytes": dir_total})
    published = os.path.join(ROOT, folder + ".blend")
    if os.path.isfile(published):
        size = os.path.getsize(published)
        total += size
        paths.append({"path": folder + ".blend", "bytes": size})
    return total, paths


def keep_build_summary(records):
    union = sorted({folder for rec in records for folder in rec["keep_builds"]},
                   key=lambda name: (re.sub(r"\d+", "", name), int(re.sub(r"\D", "", name) or 0)))
    detail = {}
    total = 0
    for folder in union:
        size, paths = build_disk_bytes(folder)
        detail[folder] = {"bytes": size, "paths": paths,
                          "items": [rec["item"] for rec in records if folder in rec["keep_builds"]]}
        total += size
    return union, total, detail


def write_json(records, keep, keep_bytes, keep_detail, shipped):
    generated = WRITE_DATE or time.strftime("%Y-%m-%d")
    payload = {
        "generated": generated,
        "root": ROOT,
        "base_blend": BASE_BLEND,
        "blender": BLENDER,
        "fingerprint_contract": "sha1(for v in vertices: '%.9f %.9f %.9f\\n' % local co)",
        "rule": "shipped by SHA1 against clothes-base first; otherwise builds recording the full current "
                "check set, fewest failing; a derived winner may replace the committed selection only when "
                "SHA1-equal or SAME (max <= %g mm), else it is a listed candidate; pins win" % SAME_MM,
        "candidate_rule": "a derived build is adopted only when its fitted objects are SHA1-equal or SAME "
                          "(max vertex displacement <= %g mm) to the committed selection; otherwise it is "
                          "listed in `candidates` and never changes `good_build`" % SAME_MM,
        "pins": {k: {"build": v[0], "reason": v[1]} for k, v in PINS.items()},
        "body_pins": {"%s|%s" % k: {"build": v[0], "reason": v[1]}
                      for k, v in sorted(BODY_PINS.items())},
        "fit_flag_builds": {str(k): v for k, v in FIT_FLAG_BUILDS.items()},
        "shipped": {item: {"build": row.get("build"), "basis": row.get("basis"),
                           "sha1": {tag: (row.get("base") or {}).get(tag, {}).get("sha1")
                                    for tag in ("M", "F")},
                           "matches": {tag: [m["build"] for m in row["matches"][tag]]
                                       for tag in ("M", "F")}}
                    for item, row in sorted(shipped.items())},
        "keep_builds": keep,
        "keep_builds_size_bytes": keep_bytes,
        "keep_builds_size": human_bytes(keep_bytes),
        "keep_builds_detail": keep_detail,
        "items": records,
    }
    # IDEMPOTENT ACROSS DAYS. If the only field that would change is `generated`, keep the committed
    # date: a re-run of unchanged inputs must be byte-identical, not a calendar event. `--verify`
    # pins the date explicitly, so it never depends on this rule.
    if WRITE_DATE is None and os.path.isfile(OUT_JSON):
        previous = read_json_dict(OUT_JSON)
        if previous.get("generated"):
            old_body = dict(previous)
            new_body = dict(payload)
            old_body.pop("generated", None)
            new_body.pop("generated", None)
            if old_body == new_body:
                payload["generated"] = previous["generated"]
    with open(OUT_JSON, "w", encoding="utf-8") as handle:
        json.dump(payload, handle, indent=2, sort_keys=True)
        handle.write("\n")


def _md_cell(value, limit=200):
    text = str(value).replace("|", "/").replace("\n", " ")
    return text if len(text) <= limit else text[:limit - 3] + "..."


def _md_textures(rec, tag):
    """The `.md` texture cell: `role=first8hex` for every role the cell's material binds."""
    fingerprint = ((rec.get("fingerprints") or {}).get(tag) or {})
    return texture_records.brief(fingerprint.get("textures") or {})


def write_md(records, keep, keep_bytes, keep_detail):
    counts = {}
    for rec in records:
        counts[rec["status"]] = counts.get(rec["status"], 0) + 1
    lines = ["# Garment records", "",
             "Generated by `scripts/complete-asset/garment_record.py`. Each row is this garment's one",
             "GOOD build for pruning:", "",
             "1. **shipped** - the oldest build whose `steps/04-fit/fitted.blend` or `build<N>.blend`",
             "   carries the same vertex SHA1 as the fitted object in `clothes-fit/clothes-base.blend`.",
             "   Its check count is whatever that build recorded.",
             "2. **derived** - otherwise, the build with the fewest failing checks among those that",
             "   recorded the item's FULL current expected check set (`10 per body + sleeve + pair`)",
             "   with the row's `fit_args`. A winner may replace a committed build only when its fitted",
             "   objects are SHA1-equal or SAME (max vertex displacement <= %g mm); otherwise it is" % SAME_MM,
             "   listed under **Candidates** and `good_build` stays put. Adoption is explicit via PINS.",
             "3. **pinned** - a hand decision; a pin that disagrees with a SHA1 match is flagged.",
             "   A **body pin** moves one body only; the other keeps its normal selection.",
             "4. **review** - no qualifying build; the measured reason is in the row and repeated below.",
             "",
             "Status counts: " + ", ".join("**%s**=%d" % (k, counts[k]) for k in sorted(counts)) + "",
             "`keep_builds` (top level) is the union of every row's good/pinned/best-candidate `build<N>`, the",
             "folder its approved `_retopo` came from, and any legacy retopo folder: **%d folders, %s** on disk."
             % (len(keep), human_bytes(keep_bytes)), "",
             "| item | slot | good build | status | checks M | checks F | failing | textures M | textures F | reason |",
             "|---|---|---|---|---|---|---|---|---|---|"]
    for rec in records:
        m = rec["checks"]["Male"]
        f = rec["checks"]["Female"]
        m_text = "%d/%d" % (m["passed"], m["expected"]) if m["expected"] else (
            "0/0" if rec["checks_source"].startswith("no checks") else "-")
        f_text = "%d/%d" % (f["passed"], f["expected"]) if f["expected"] else (
            "0/0" if rec["checks_source"].startswith("no checks") else "-")
        failing = rec["failing"] or []
        fail_text = "; ".join(failing) if failing else "-"
        lines.append("| %s | %s | %s | %s | %s | %s | %s | %s | %s | %s |" % (
            rec["item"], rec["slot"],
            rec["good_build"] if rec["good_build"] is not None else "-",
            rec["status"], m_text, f_text, _md_cell(fail_text, 160),
            _md_cell(_md_textures(rec, "M"), 200), _md_cell(_md_textures(rec, "F"), 200),
            _md_cell(rec["reason"], 220)))
    lines += ["", "## Candidates (measured, NOT adopted)", "",
              "A derived build whose fitted objects are neither SHA1-equal nor SAME (max <= %g mm)" % SAME_MM,
              "to the committed selection is listed here. `good_build` is unchanged; adopting one is an",
              "explicit PINS / BODY_PINS decision by the architect.", "",
              "| item | candidate build | relation | max vs committed | scorecard | checks M | checks F |",
              "|---|---:|---|---:|---|---|---|"]
    any_candidate = False
    for rec in records:
        for cand in rec.get("candidates") or []:
            any_candidate = True
            m, f = cand["checks"]["Male"], cand["checks"]["Female"]
            lines.append("| %s | %d | %s | %s | %s | %d/%d | %d/%d |" % (
                rec["item"], cand["build"], cand.get("relation") or "different",
                "n/a" if cand.get("max_mm") is None else "%.4f mm" % cand["max_mm"],
                cand.get("verdict") or "-", m[0], m[1], f[0], f[1]))
    if not any_candidate:
        lines.append("| - | - | - | - | - | - | - |")
    lines += ["", "## Shipped by fingerprint (SHA1 matches)", "",
              "SHA1 contract: `sha1(for v in vertices: \"%.9f %.9f %.9f\\n\" % local co)`.",
              "`matches` is every build carrying the same SHA1; the good build is the oldest.",
              "",
              "| item | object | SHA1 | oldest build | other matching builds |",
              "|---|---|---|---|---|"]
    shipped_rows = [rec for rec in records if rec["status"] == "shipped"]
    for rec in shipped_rows:
        for tag in ("M", "F"):
            obj = rec["shipped"]["objects"].get(tag) or "-"
            sha = rec["shipped"]["sha1"].get(tag) or "-"
            matches = rec["shipped"]["matches"].get(tag) or []
            others = [str(m["build"]) for m in matches if m["build"] != rec["good_build"]]
            lines.append("| %s | %s | `%s` | %s | %s |" % (
                rec["item"], obj, sha, rec["good_build"],
                ", ".join(others[:12]) + (" ..." if len(others) > 12 else "") if others else "-"))
    lines += ["", "## Review rows", ""]
    any_review = False
    for rec in records:
        if rec["status"] != "review":
            continue
        any_review = True
        lines.append("### %s" % rec["item"])
        lines.append("")
        lines.append("- good build: none%s" % (
            " (best candidate: %s)" % rec["best_candidate"] if rec.get("best_candidate") else ""))
        lines.append("- expected: %d checks per body (%s)" % (
            rec["expected_checks_per_body"], expected_suffix(rec["item"])))
        lines.append("- %s" % rec["reason"])
        for tag in ("Male", "Female"):
            c = rec["checks"][tag]
            if c["failing"]:
                lines.append("- %s failing: %s" % (tag, ", ".join(c["failing"])))
        lines.append("- kept: %s" % (", ".join(rec["keep_builds"]) or "none"))
        lines.append("")
    if not any_review:
        lines.append("_None._")
        lines.append("")
    lines += ["## Pins", ""]
    for item in sorted(PINS):
        number, reason = PINS[item]
        rec = next((r for r in records if r["item"] == item), None)
        mark = ""
        if rec and rec.get("pin_disagrees_with_shipped") is not None:
            mark = " - **DISAGREES with shipped build %s**" % rec["pin_disagrees_with_shipped"]
        lines.append("- `%s` -> build %d - %s%s" % (item, number, reason, mark))
    lines += ["", "## Body pins", "",
              "One body of one item, pointed at its own build. The other body keeps the row's normal",
              "selection, so only these rows can differ body by body.", ""]
    for (item, tag) in sorted(BODY_PINS):
        number, reason = BODY_PINS[(item, tag)]
        rec = next((r for r in records if r["item"] == item), None)
        got = (rec or {}).get("body_builds", {}).get(tag)
        mark = "" if got == number else " - **NOT APPLIED (build records no checks for this body)**"
        lines.append("- `%s` %s -> build %d - %s%s" % (item, tag, number, reason, mark))
    lines += ["", "## keep_builds", "",
              "Union over all 40 rows of the good/pinned/best-candidate fit build + the retopo folder.",
              "**%d folders, %s**. Size is everything the folder owns: `<folder>/` recursively"
              % (len(keep), human_bytes(keep_bytes)),
              "plus `<folder>.blend` when it exists.", "",
              "| folder | size | kept for |", "|---|---:|---|"]
    for folder in keep:
        detail = keep_detail[folder]
        lines.append("| %s | %s | %s |" % (
            folder, human_bytes(detail["bytes"]), _md_cell(", ".join(detail["items"]), 120)))
    lines += ["", "## Notes", "",
              "- Builds 255-259 (QuadriFlow/QuadWild bake-off) are never a derived record.",
              "- Builds 262-279 are the fit-args task's verification reproductions; they are",
              "  fingerprinted but never become a derived record (the oldest match wins for shipped).",
              "- `shipped` scans BOTH `steps/04-fit/fitted.blend` and a published `build<N>.blend`.",
              "- `checks_source` says where the check rows came from. A shipped build whose report was",
              "  overwritten shows `run.log verdict` with counts inferred from the current expected set,",
              "  or `no checks recorded` - never an invented pass.",
              "- `fit_args` is the row's recorded extra command line; `good_build_fit_args` is what the",
              "  recorded build actually ran.",
              ""]
    with open(OUT_MD, "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines))


def _committed_payload(path=None):
    try:
        with open(path or COMMITTED_JSON, encoding="utf-8") as handle:
            data = json.load(handle)
    except (OSError, ValueError):
        return None
    if isinstance(data, dict) and isinstance(data.get("items"), list):
        return data
    return None


def check_records(path=None):
    """PURE PYTHON: every committed cell resolves to the blend the committed row records.

    No Blender, no report scan - it reads the committed builds' own `spec.json` / `stage.json` /
    `method/<Object>.json` and the delivered-blend table, so `--check` stays cheap enough to run in
    `selfcheck.py`. Also pins the table itself, which is the thing the pipeline and this generator
    must share.
    """
    payload = _committed_payload(path)
    if payload is None:
        print("RECORD_CHECK FAIL no committed record at %s" % (path or COMMITTED_JSON))
        return False
    failures = []
    for method, name in (("bodyshell", "fitted-bodyshell.blend"),
                         ("shoe_rigid", "fitted-bodyshell.blend"),
                         ("drape", "fitted.blend"), ("posed", "fitted.blend"),
                         ("equip", "fitted.blend")):
        got = pipeline.delivered_blend(method)
        if got != name:
            failures.append("delivered-blend table: %s -> %s, expected %s" % (method, got, name))
    builds = {}
    for rec in payload["items"]:
        item = rec.get("item")
        for tag in ("M", "F"):
            blend, _source = committed_cell_blend(rec, tag, builds)
            want = ((rec.get("body_fitted_blend") or {}).get(tag)
                    or rec.get("fitted_blend") or "")
            if os.path.normcase(os.path.abspath(blend or "")) != os.path.normcase(
                    os.path.abspath(want)):
                failures.append("%s %s: resolved %s, committed %s"
                                % (item, tag, blend or "-", want or "-"))
    print("RECORD_CHECK rows=%d blend_failures=%d" % (len(payload["items"]), len(failures)))
    for failure in failures:
        print("  FAIL " + failure)
    return not failures


def _write_outputs(records, keep, keep_bytes, keep_detail, shipped):
    write_json(records, keep, keep_bytes, keep_detail, shipped)
    write_md(records, keep, keep_bytes, keep_detail)


def generate_records(opts, committed=None):
    builds = scan_builds()
    print("scanned %d builds (%s)" % (len(builds), ", ".join(map(str, sorted(builds)[-8:]))))
    items = list(rm.load_items().ITEMS)
    cache = load_shipped_cache()
    if opts.rescan_shipped:
        cache = {"files": {}}
    print("shipped: hashing clothes-base and %d build blend(s)..." % len(shipped_files()), flush=True)
    shipped, _base_by_item = scan_shipped(items, cache, builds)
    # READ THE COMMITTED SELECTION BEFORE OVERWRITING IT. A derived candidate may only replace
    # an item's committed build when the fitted objects are SHA1-equal/SAME (<= SAME_MM); the
    # rest are listed as candidates. Adoption is explicit through PINS/BODY_PINS.
    if committed is None:
        committed = committed_selection()
    records = build_records(builds, load_retopo(), shipped, committed=committed)
    if not opts.no_fingerprint:
        fingerprint_records(records)
    keep, keep_bytes, keep_detail = keep_build_summary(records)
    return records, keep, keep_bytes, keep_detail, shipped


def _file_diff(path_a, path_b, limit=40):
    """Unified diff lines of two text files (line endings normalised), for a failed --verify."""
    try:
        with open(path_a, encoding="utf-8") as handle:
            a = handle.read().replace("\r\n", "\n").splitlines()
        with open(path_b, encoding="utf-8") as handle:
            b = handle.read().replace("\r\n", "\n").splitlines()
    except OSError as exc:
        return ["cannot read: %s" % exc]
    return list(difflib.unified_diff(a, b, "committed", "regenerated", lineterm=""))[:limit]


def _read_normalized(path):
    """File bytes with CRLF collapsed to LF - the normalisation git applies to a text record."""
    with open(path, "rb") as handle:
        return handle.read().replace(b"\r\n", b"\n")


def verify_records(opts):
    """FULL regenerate into a temp dir, byte-diff against the committed JSON/MD. No writes to them.

    `generated` is pinned to the committed record's own date, so the diff tests the record, not the
    calendar. Fingerprints are content-addressed, so a warm cache makes this the cheap gate.
    """
    global OUT_JSON, OUT_MD, WRITE_DATE
    committed_payload = _committed_payload(COMMITTED_JSON)
    if committed_payload is None:
        print("VERIFY FAIL no committed record at %s" % COMMITTED_JSON)
        return False
    real_json, real_md, real_date = OUT_JSON, OUT_MD, WRITE_DATE
    committed = committed_selection(COMMITTED_JSON)
    tmp = tempfile.mkdtemp(prefix="garment-record-verify-")
    try:
        OUT_JSON = os.path.join(tmp, "garment_records.json")
        OUT_MD = os.path.join(tmp, "garment_records.md")
        WRITE_DATE = committed_payload.get("generated")
        records, keep, keep_bytes, keep_detail, shipped = generate_records(opts, committed)
        _write_outputs(records, keep, keep_bytes, keep_detail, shipped)
        ok_json = os.path.isfile(COMMITTED_JSON) and _read_normalized(COMMITTED_JSON) == _read_normalized(
            OUT_JSON)
        ok_md = os.path.isfile(COMMITTED_MD) and _read_normalized(COMMITTED_MD) == _read_normalized(
            OUT_MD)
        texture_lines = []
        try:
            texture_lines = texture_records.record_diffs(read_json_dict(COMMITTED_JSON),
                                                         read_json_dict(OUT_JSON))
        except (OSError, ValueError):
            pass
        for line in texture_lines:
            print("  " + line)
        print("VERIFY json=%s md=%s textures=%s (generated pinned to %s)"
              % ("MATCH" if ok_json else "DIFF", "MATCH" if ok_md else "DIFF",
                 "MATCH" if not texture_lines else "DIFF(%d role(s))" % len(texture_lines),
                 WRITE_DATE))
        if not ok_json:
            for line in _file_diff(COMMITTED_JSON, OUT_JSON):
                print("  " + line)
        if not ok_md:
            for line in _file_diff(COMMITTED_MD, OUT_MD):
                print("  " + line)
        return ok_json and ok_md
    finally:
        OUT_JSON, OUT_MD, WRITE_DATE = real_json, real_md, real_date
        shutil.rmtree(tmp, ignore_errors=True)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--no-fingerprint", action="store_true")
    ap.add_argument("--rescan-shipped", action="store_true",
                    help="ignore the shipped_scan cache and re-hash every fitted/published blend")
    ap.add_argument("--check", action="store_true",
                    help="pure-Python: every committed row's cell resolves to the committed blend "
                         "path, from the pipeline's own delivered-blend table (no Blender)")
    ap.add_argument("--verify", action="store_true",
                    help="regenerate into a temp dir and byte-diff the committed garment_records "
                         "JSON/MD; exits 0 only on a 0-byte difference")
    ap.add_argument("--adopt-same", action="store_true",
                    help="allow a derived build that is SHA1-equal/SAME (<= %g mm) to the committed "
                         "selection to replace it; never applies to a different fit (PINS/BODY_PINS "
                         "are the only route for that)" % SAME_MM)
    ap.add_argument("--verbose", action="store_true")
    opts = ap.parse_args()
    global ADOPT_SAME
    ADOPT_SAME = bool(opts.adopt_same)
    if opts.check:
        return 0 if check_records() else 1
    if opts.verify:
        return 0 if verify_records(opts) else 1

    records, keep, keep_bytes, keep_detail, shipped = generate_records(opts)
    _write_outputs(records, keep, keep_bytes, keep_detail, shipped)
    counts = {}
    for rec in records:
        counts[rec["status"]] = counts.get(rec["status"], 0) + 1
    print("wrote %s and %s" % (OUT_JSON, OUT_MD))
    print("status: " + ", ".join("%s=%d" % (k, counts[k]) for k in sorted(counts)))
    print("keep_builds: %d build(s), %s" % (len(keep), human_bytes(keep_bytes)))
    print("%-26s %-6s %-8s %-7s %-7s %s" % ("item", "build", "status", "M", "F", "failing"))
    for rec in records:
        m = rec["checks"]["Male"]
        f = rec["checks"]["Female"]
        m_text = "%d/%d" % (m["passed"], m["expected"]) if m["expected"] else "0/0"
        f_text = "%d/%d" % (f["passed"], f["expected"]) if f["expected"] else "0/0"
        print("%-26s %-6s %-8s %-7s %-7s %s" % (
            rec["item"], rec["good_build"] if rec["good_build"] is not None else "-",
            rec["status"], m_text, f_text, "; ".join(rec["failing"])[:110]))
        if opts.verbose and rec["status"] == "review":
            print("    " + rec["reason"])
    return 0


if __name__ == "__main__":
    sys.exit(main())
