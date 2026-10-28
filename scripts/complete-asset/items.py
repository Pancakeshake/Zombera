"""The item registry: one row per garment, and the only place its fitting facts live.

WHY THIS FILE EXISTS. `EquipClothesOnUmaBody.py` decides eleven things from the garment's NAME, and they are
spread across five dicts (:122, :216-217, :2158, :2183) plus four comma-list flags (`--conform-garments`,
`--shell-clear-garments`, `--rotate-z-garments`, `--route-sleeves-garments`). That is why a dropped-in item
silently loses behaviours: the only injectable ones were the dicts, and the flags have defaults that name
specific garments (`--conform-garments` defaults to the two names "White_Shirt,Camo_Pants", so every other
item silently skips the pass that makes cloth lie on the body).

The row is keyed by SOURCE OBJECT NAME, because that is what every lookup in the fit uses. It is NOT the item
name and NOT the wardrobe slot:

    source object     item name (Unity)      fitted object      artifact dir
    White_Shirt       White_Shirt_M          White_Shirt_M      shirt
    Camo_boots        Camo_Boots_M           Camo_boots_M       boots
    Swat Armour       Swat_Armour_M          Swat Armour_M      armour

Three naming schemes, one authority. `slug()` is the only place the third is derived.

WARDROBE SLOT IS AN OPAQUE STRING. Its vocabulary is Unity's - `UmaWardrobeSlotMap.KnownWardrobeSlots`, with
`RaceData.wardrobeSlots` as the authority and the content-pipeline registry asserting the two agree. Blender
does not keep a fourth copy; it records what it is told. See `SLOT_DEFAULTS` for the defaults each slot
implies, which is a different thing from the vocabulary.

No bpy, no I/O, no argparse: importable from the host-Python driver and from inside Blender alike.
"""

# -----------------------------------------------------------------------------------------------------------
# Slot defaults: what a wardrobe slot implies before the item row says otherwise.
#
# `acceptance` is which of the two mutually-exclusive verification tests judges the item (fit :5554):
#   cloth -> "low penetration", at most 2% of vertices more than 2 mm inside the body
#   shell -> "shell outer surface outside", at least 20% of vertices outside, because a closed shell's INNER
#            wall is meant to be inside the body. One rule for both classes produced four false failures.
# `conform` is whether the projection family runs at all. It defaults OFF here even for cloth, because the
# pipeline's own default list named two items and switching it on generally is unmeasured; on a rigid plate
# it is the documented 315-fold destruction.
# -----------------------------------------------------------------------------------------------------------
SLOT_DEFAULTS = {
    "Helmet": dict(placer="headwear_helmet", acceptance="shell", conform=False, median_allowed_m=0.060,
                   regions=["cap"], poly_budget=500),
    "Chest": dict(placer="shirt", acceptance="cloth", conform=False, median_allowed_m=0.050,
                  regions=["torso", "sleeves", "collar", "hem"], poly_budget=1000),
    "Legs": dict(placer="pants", acceptance="cloth", conform=False, median_allowed_m=0.050,
                 regions=["waist", "legs"], poly_budget=1000),
    "Feet": dict(placer="boots", acceptance="shell", conform=False, median_allowed_m=0.075,
                 regions=["feet"], poly_budget=500),
    "Hands": dict(placer="gloves", acceptance="cloth", conform=False, median_allowed_m=0.060,
                  regions=["hands"], poly_budget=1000),
    "Cape": dict(placer="backpack", acceptance="shell", conform=False, median_allowed_m=0.320,
                 regions=["back"], poly_budget=1000),
    # Declared, refused until a placer exists. Underwear sits like a shirt or trousers and which one has not
    # been measured, so the row would carry no placer and `resolve()` says so rather than guessing.
    "Underwear": dict(placer=None, acceptance="cloth", conform=False, median_allowed_m=0.050,
                      regions=["waist", "legs"], poly_budget=500),
}

# Placers that actually exist in EquipClothesOnUmaBody.py. A row naming one outside this set is a typo, and
# `validate()` says so before a run starts rather than at the KeyError 4,700 lines in.
# `headwear_cap` AND `headwear_helmet` ARE DIFFERENT QUESTIONS, which is why both are here: a helmet is a rigid
# shell seated in the head frame (`headwear_seat`), a cap is a surface that rests on the skull and is anchored to
# the crown. See `place_headwear_cap` in the fit for the measurement that made the split necessary.
#
# RENAMED 2026-10-24 from `hat` / `cap`, deliberately without an alias: `hat` read as "any hat" and was what the
# brimmed caps were defaulting to. A row still naming either old placer fails `validate()` by name.
PLACER_NAMES = ("shirt", "pants", "headwear_helmet", "headwear_cap", "boots", "gloves", "backpack")

# THE HELMET SEAT IS A DEFAULT, measured on the SWAT helmet (see its row): pitch +6 deg rocks the skirt back over the
# nape, dy -20 mm brings the mask to the face, dz +5 mm keeps the chin edge off the neck - in the HEAD frame, so it
# reproduces on both rigs. Every `headwear_helmet` row gets it unless the row declares its own `headwear_seat`;
# an EMPTY seat (`headwear_seat={}`) opts out and leaves the placer's own seat alone.
HEADWEAR_SEAT_DEFAULT = dict(pitch_deg=6.0, dy=-0.020, dz=0.005)
HEADWEAR_SEAT_KEYS = ("scale", "pitch_deg", "dx", "dy", "dz")

# A CAP'S FRONT IS DECLARED, NOT DETECTED. `headwear_cap` turns this authored direction onto the body's forward (from
# the eye bones), so it must be the side the PEAK is on in the source. Two geometric rules were measured and both
# were fooled by the police cap's raised, tilted crown (`AgentScripts/probe_headwear_brim.py`, build 218):
#   "the brim is the thin end"        -> its tall raised front read as the back; the cap shipped turned 180 deg
#   "the farthest bottom-band points" -> picked the low back lip of the tilted crown (+Y) over the short peak (-Y)
# The badge island (74 verts at y -0.354) and the peak both sit at -Y. A missing front refuses rather than guesses;
# `AgentScripts/dump_object_verts.py` plus a side projection is how to read it off a new source.
CAP_FRONT_AXES = ("-Y", "+Y", "-X", "+X")

# -----------------------------------------------------------------------------------------------------------
# SET NAMES: the sub-collection a garment ships under inside its race's fit collection.
#
# A build holds twenty fitted garments (ten per body) and reading it one outfit at a time is the whole point, so
# the fit writes `Weighted_Optimised_Clothes_Male/Swat`, `/Camo`, `/General` (and the same under `_Female`).
# The set is declared HERE because it is a fact about the item, not something a Blender script should guess from
# a name - but it also has an honest default: the leading maker word, or `General` when there is none.
#
#   Swat Armour -> Swat      Camo_Pants -> Camo      White_Shirt -> General      Backpack -> General
#
# A row may override it with `set_name=` when the maker word would be wrong (a new set whose pieces are not
# prefixed with its name, or one item that belongs with a set it is not named after).
SET_NAMES = {"swat": "Swat", "camo": "Camo"}
SET_FALLBACK = "General"

# SOURCE OBJECTS GET RENAMED BY HAND, and every artifact, material table and placer map in this repo is keyed on
# the object NAME. A rename therefore used to mean "the registry no longer knows this garment" - `resolve()` would
# refuse a run naming the new name. These aliases keep the row reachable from either spelling, which matters
# because the row is also the record of what was measured on that mesh.
#
#   2026-10-24, in `Clothes Source/Gloves` and `Clothes Source/Boots` (slot sub-collections): the finished SWAT
#   glove and boot sources were renamed to describe what they are, so the police outfit can wear them unchanged.
ALIASES = {
    "Black_Armoured_Gloves": "Swat_Gloves",
    "Black_Boots": "Swat Boots",
}

# -----------------------------------------------------------------------------------------------------------
# CATEGORIES: the one grouping a human names on the command line (`--category jackets`).
#
# THIS IS TARGETING METADATA, NOT A FITTING FACT. No row value is copied here, and nothing in the fit reads it:
# a category only resolves to the item names the run should rebuild. Every registry row belongs to exactly one
# category (`selfcheck.py` asserts the partition), so a category can never silently omit an item.
#
# The grouping is the garment noun a person says out loud. `Swat Armour` is its own category even though its
# wardrobe slot is Chest, because "rebuild the shirts" must not pull in a rigid plate; `Swat Helmet`,
# `Police_Hat` and `Camo_Hat` share hats/helmets because that is the same question ("headwear").
# -----------------------------------------------------------------------------------------------------------
CATEGORIES = {
    "jackets": ("Brown_Leather_Jacket", "Denim_Jacket", "Fur_Rimmed_Jacket", "Hi_Vis_Jacket",
                "High_Collared_Jacket", "Plaid_Jacket"),
    "shirts": ("Button_Up_Shirt", "Long_shirt", "Police_Shirt", "Singlet_Shirt", "White_Shirt"),
    "pants": ("Camo_Pants", "Hi_Vis_Pants", "Leather_Pants", "Police_Pants", "Suit_Pants", "Swat Pants"),
    "shorts": ("Denim_Shorts", "Gym_Shorts"),
    "shoes": ("Black_Canvas_Shoes", "Black_Dress_Shoes", "Black_Thongs", "Brown_Cowboy_Boots",
              "Camo_boots", "Red_Joggers", "Swat Boots"),
    "gloves": ("Black_Tactical_Gloves", "Boxing_Gloves", "Brown_Leather_Gloves", "Fire_Mans_Gloves",
               "Rubber_Gloves", "Surgical_Gloves", "Swat_Gloves"),
    "hats/helmets": ("Camo_Hat", "Fire_Man_Helmet", "Police_Hat", "Police_Helmet", "Swat Helmet"),
    "armour": ("Swat Armour",),
    "backpack": ("Backpack",),
}

# ROWS WHOSE COMMITTED SELECTION IS STAGED, NOT RE-FITTED. These are the rows whose from-source
# fit did not pass the build-337 judgement (`artifacts/unfreeze/REPORT.md`): a worse scorecard
# verdict, a detached-garment reading, or a visibly worse render. The committed selection is the
# shipped geometry, so the pipeline stages that object over this build's own layout instead of
# re-fitting it. This is a recorded rule, not a build-number special case: the source build comes
# from each item's `body_builds` in `garment_records.json`.
#
# REMOVED AFTER THE BUILD-337 JUDGEMENT (now derived, not staged -- evidence in
# `artifacts/unfreeze/REPORT.md`, "ADOPT-SOURCE" table):
#   Brown_Cowboy_Boots, Denim_Shorts, Swat Armour, Swat Boots, Swat Pants  (both bodies)
# and the F body of Denim_Jacket / Fur_Rimmed_Jacket (their recorded drape recipe is SHA1-exact) /
# Hi_Vis_Pants / Leather_Pants / Suit_Pants and the M body of Police_Pants / Swat_Gloves / Swat
# Helmet (those live in KEEP_SELECTED_BODIES below).
KEEP_SELECTED = frozenset({
    "Camo_Hat",
    # Camo_Pants RETURNED (Option A): pin 347 is STAGED shipped geometry, not a computed fit
    # (artifacts/camopants/REPORT.md), so staging is the only way the registry reproduces 347.
    "Camo_Pants",
    # Gym_Shorts LEFT this set for the lower-body fixes: its row now carries the
    # measured fix (trouser legs for the shorts), so it must derive
    # from source and be judged on the new numbers, not on an older build's object. Camo_boots
    # also LEFT (2026-10-27): its row is a `shoe_rigid` cell now, so the authored boot is the
    # recipe and staging the build347 object over it would defeat the point.
    "Police_Hat",
    # Police_Shirt LEFT this set when its welded shell drape + detail bind became a real recipe:
    # both bodies now derive from source (`fit_method` + `detail_bind=True`) and reproduce the
    # accepted `artifacts/policeweld3` geometry SHA1-exactly (artifacts/policerecipe).
    "Singlet_Shirt",
})
# Items whose shipped object is only in the fitted RECORD snapshot (`clothes-base.blend`); the
# record's `good_build` report is not the blend that carries the fingerprint (Swat Helmet's M).
KEEP_SELECTED_FROM_BASE = frozenset({"Swat Helmet"})
# One body only. `White_Shirt` F is the equip fit that regressed; `Swat Helmet` F and `Swat_Gloves` M
# keep the body whose from-source fit did not pass the render/verdict/detach judgement in
# artifacts/unfreeze/REPORT.md. The lower-body cells that used to live here now derive from source.
KEEP_SELECTED_BODIES = dict([
    ("White_Shirt", {"F"}),
    # Swat Armour F re-frozen by the architect: the from-source fit shows skin through the back of
    # the shoulders in a same-lighting render; M is the same as shipped and stays derived.
    ("Swat Armour", {"F"}),
    # Denim_Jacket M and Fur_Rimmed_Jacket M LEFT this table when their seeded drape was adopted:
    # their fit_method below reproduces the adopted geometry SHA1-exactly (artifacts/seedadopt/).
    # Hi_Vis_Pants F / Leather_Pants F / Police_Pants M / Suit_Pants F LEFT it for the lower-body fixes:
    # their rows now carry the cuff anchor (and Police_Pants the trouser behaviour), so both bodies
    # derive from source.
    ("Swat Helmet", {"F"}),
    ("Swat_Gloves", {"M"}),
])

# RECORDED INPUT BLEND for a method cell whose adopted build has no `steps/04-fit/stage.json`.
#
# A drape is deterministic but CHAOTIC in its input, so WHICH blend the recipe read is part of the
# recipe, not something a later run may re-derive from the master. Most adopted method builds record
# it in their own stage.json (`fit_input`); the two seeded drape cells were rebuilt inside a normal
# pipeline build, which writes no stage.json, so the blend each recipe read is recorded here. It is
# keyed by (source object, body tag) - never by a build number - and `pipeline.method_inputs()`
# resolves it after trying the adopted build's own stage.json. `pipeline.py --check` refuses an entry
# whose blend no longer exists.
FIT_METHOD_INPUTS = {
    ("Denim_Jacket", "M"): r"A:\Zombera\clothes-fit\build271\steps\03-assemble\assembled.blend",
    ("Fur_Rimmed_Jacket", "M"): r"A:\Zombera\clothes-fit\build317\steps\03-assemble\assembled.blend",
}

# THE CONFORM SET HAS TWO ORIGINS AND THEY ARE NOT THE SAME LIST. `--conform-garments` defaults to the two names
# the draped pieces were measured on (`White_Shirt,Camo_Pants`), which is what makes a spec-less run reproduce
# build 24. Any OTHER row that asks for conform is a deliberate exception, declared here so `--check` can hold the
# registry to both facts at once: the two defaults must still conform, and nothing may conform quietly.
CONFORM_DEFAULTS = ("Camo_Pants", "White_Shirt")
CONFORM_EXTRAS = {"Police_Shirt", "Police_Pants",
                  # The six 2026-10-25 imports: measured in `artifacts/fit-new6/lab231` - conform is what takes
                  # every one of them from 14-18/20 checks to 18-20/20 and face-centres-inside to 0-1.
                  "Button_Up_Shirt", "Long_shirt", "Singlet_Shirt", "Denim_Shorts", "Gym_Shorts",
                  "Leather_Pants",
                  # The two new trousers take conform for the same reason (cloth over a body); the gloves use
                  # the separate `glove_conform` pass, and footwear is a shell and takes none.
                  "Hi_Vis_Pants", "Suit_Pants"}


# THE WHITE_SHIRT BEST FLAG SET, as one string because it is ONE decision measured once and then used by
# every shipped shirt/jacket fit. Origin: `artifacts/shirt-fit-iter/iter14b` (q0 is the exact string). It was
# passed by hand as the pipeline's single `--extra-args` through builds 231-253; `fit_args` now records it on
# the rows whose shipped/good fit actually ran with it, so a refit reproduces the shipped result instead of
# silently dropping the flags (build 265 vs 266 measured exactly that on Denim: body-through 13.34% -> 0.23%).
# These are GLOBAL `EquipClothesOnUmaBody.py` options; several act only on `SHAPED_GARMENTS` rows.
WHITE_SHIRT_BEST_FIT_ARGS = (
    "--conform-iterations 24 --hem-restore --seat-by shoulders --hem-below-hip 0.03 --collar-dip 0.04 "
    "--collar-radius 0.09 --face-clearance --face-clearance-standoff 0.008 --sleeve-trim 0 "
    "--sleeve-size --sleeve-size-bodies F --sleeve-size-rings 14")


def set_name(source_object):
    """The SET a source object belongs in, unless its row declares one."""
    parts = [t for t in source_object.replace("_", " ").split() if t]
    if not parts:
        return SET_FALLBACK
    return SET_NAMES.get(parts[0].lower(), SET_FALLBACK)

# Sleeve-placement methods.
#
#   False        the graded sleeve drop, which rotates a T-posed sleeve down by the body's own arm angle.
#   "landmarks"  `sleeve_landmark.py`: walks inward from the cuff boundary loop and REPARAMETERISES the sleeve
#                onto shoulder -> elbow -> wrist, scaling each band's radius by the local axial Jacobian.
#   "keep"       the sleeve is NOT re-placed. The graded drop is skipped and the landmark pass does not run, so the
#                sleeve ships as the source authored it. This exists for a source whose sleeve is already the tube
#                that ships (a rebuilt shell swept along the bone path), where ANY map is a re-derivation of
#                geometry that is already right - and re-deriving a tube from a cuff walk is how a tube becomes a
#                cone.
#
# They are alternatives, not stages: the landmark pass requires the drop to have been skipped, and `keep` requires
# both to be skipped. `keep` also tells the CUT step not to remove the sleeve's own shoulder seal
# (`--keep-sleeve-caps`), because a sleeve that is already a tube has nothing at that end to open.
#
#   "rigid"      same walk and the same CUT guard as "landmarks", but the sleeve is PLACED rather than rebuilt:
#                it is swung about the shoulder onto the arm's axis and scaled only ALONG that axis, so the cuff
#                lands on the wrist while every ring keeps its authored radius. This is the answer for a sleeve
#                that is already a tube and has to end at the wrist - the map re-derives the cross-section, and
#                on the SWAT armour that turned a 0.196 m shoulder ring into the top of a 0.054 m cuff (a cone).
#   "jacket"     the jacket-only bounded selector: cuff -> armhole rings that stop before the hem/front
#                boundary or a width jump, rotated onto the body's shoulder->wrist axis and rebuilt band by
#                band as a tube at limb radius + 16 mm. Refused on any row whose openings are not "jacket".
SLEEVE_FIT_METHODS = ("landmarks", "rigid", "keep", "arm", "jacket")
# Per-row OPT-IN knobs for `sleeve_fit="jacket"` only. The default (no key) is the committed jacket path.
# "authored" = put each ring at the authored ring station (`garment_jacket_rings.py`) instead of the
# geodesic fraction; it helped the three unadopted jackets and hurt the three adopted ones, so it is never
# a default. "normal" = the targeted inside-face-centre clearance (`clear_point_faces`).
JACKET_RING_MAPS = ("authored",)
JACKET_POINT_CLEARS = ("normal",)
# Must match `sleeve_landmark.SLEEVE_ANCHORS`; kept here so the registry can refuse a typo at plan time rather
# than have the Blender pass refuse it mid-run.
SLEEVE_ANCHORS = ("armhole", "shoulder")

# -----------------------------------------------------------------------------------------------------------
# SHOE RIGID: the authored shoe under ONE similarity, not a remeshed shell.
#
# `fit_method` selects the cell; `shoe_scale` carries the recipe's numbers and `shoe_source` the AUTHORED
# object name in `clothes-fit\clothes-base.blend` (`Swat Boots` is authored as `Black_Boots`). The method
# (`scripts\blender\fit_shoe_rigid.py`, proved in `artifacts\shoerigid2\`) splits the authored UV seams,
# fits one similarity per foot (ease 1.06 low / 1.03 boots, heel seat, sole 9 mm under the foot), applies
# `sole_plane_widen` on the A1 rows (cap +8 %), skins only `Foot` / `ToeBase` with a 55 mm ball smoothstep,
# and closes the collar toward the leg + 6 mm ease over the top 40 % of the shaft. `collar=False` only on
# the thong (a sandal has no shaft). `boot_fit` stays on these rows but is INERT: the equip pass still
# builds the template object the stager replaces, and the recipe does not read `boot_fit`. `boot_shaft_from_
# trousers` is REMOVED from Swat Boots: a shoe_rigid row must not run that boot pass.
# -----------------------------------------------------------------------------------------------------------
SHOE_SCALE_KEYS = ("ease", "widen", "cap", "collar", "cover", "enclose")
SHOE_SCALE_DEFAULTS = {"ease": 1.06, "widen": True, "cap": 1.08, "collar": True,
                       "cover": False, "enclose": False}
# The seven footwear rows, for the self-check and the pipeline's recorded-input table.
SHOE_ITEMS = ("Black_Canvas_Shoes", "Black_Dress_Shoes", "Black_Thongs", "Red_Joggers",
              "Brown_Cowboy_Boots", "Camo_boots", "Swat Boots")


#
# -----------------------------------------------------------------------------------------------------------
# BOOT FIT: per-item overrides for the boot placer, in the same spirit as `hat_seat`.
#
# WHY THIS IS PER ITEM. A boot's authored proportions are a property of the MESH, and the two boots this project
# fits are not the same shape. Measured in their own sole frames:
#
#     Camo_boots   sole 0.435 x 0.200 m (aspect 2.18)     foot 0.3192 x 0.1496 m (aspect 2.13)
#     Swat Boots   sole 0.9528 x 0.3035 m (aspect 3.14)   foot 0.3192 x 0.1496 m (aspect 2.13)
#
# One uniform scale cannot fit both. The Camo boot is right at 1.12/1.24; the SWAT boot, scaled the same way,
# comes out 0.5824 m long - 0.1316 m past the toe AND the heel - and still passes every fit gate because the
# shell acceptance test only asks whether the garment is OUTSIDE the body. That is the clown shoe this table
# exists to make impossible to re-introduce silently.
#
# Only values that differ from the placer's own defaults belong in a row. A missing key falls back to the
# command-line flag, so a spec-less run behaves exactly as before.
# -----------------------------------------------------------------------------------------------------------
BOOT_FIT_NUMBERS = {
    "yaw_gain":    (0.0, 1.0),
    "length_gain": (0.5, 2.5),
    "width_gain":  (0.5, 3.0),
    "shaft_gain":  (0.0, 2.0),
    "shaft_clear": (0.0, 0.10),
    "sink":        (0.0, 0.10),
    "sole_clear":  (0.0, 0.10),
    "cover_reach": (0.01, 0.20),
    "cover_cap":   (0.001, 0.05),
}
BOOT_FIT_INTS = {"rim_smooth": (0, 50)}
BOOT_FIT_BOOLS = ("plan_separate", "sole_follow", "enclose", "cover_faces")
BOOT_FIT_CHOICES = {"height_follow": ("width", "length", "mean")}
BOOT_FIT_KEYS = tuple(sorted(set(BOOT_FIT_NUMBERS) | set(BOOT_FIT_INTS)
                             | set(BOOT_FIT_BOOLS) | set(BOOT_FIT_CHOICES)))

# THE TROUSER CUFF ANCHOR. The fit's conform/relax family pulls a loose trouser hem UP the leg
# (measured: Hi_Vis_Pants +50 mm, Leather_Pants +62 mm, Police_Pants +118 mm above the ankle) and
# spreads the hem ring (radial stretch 1.7-8.6) while the trunk stays right. This row value runs one
# last geometry pass over each leg's own boundary rings:
#   ""      off (every existing row)
#   "ankle" put the bottom three rings on the body's ankle plane and make them circular
#   "round" make the bottom three rings circular at their OWN height - the short's mid-thigh hem,
#           where the ankle plane would be wrong but the ring still has to be a leg opening
# It is a ROW VALUE because the correction depends on the garment's authored hem, not build order.
CUFF_ANCHORS = ("", "ankle", "round")

# WHICH TROUSERS A BOOT MAY CLEAR. The boot placer's `pants_ankle_taper` and `widen_boot_shaft`
# passes cross item boundaries: they read another garment's fitted mesh. They used to read ANY
# fitted trousers in the same blend, which is why the long pants' cuffs moved during Swat Boots'
# fit (Camo_Pants was tapered at the ankle). A trouser row now opts IN with `boot_ankle_clear=True`;
# with no trouser opted in, BOTH passes are skipped and every boot keeps its authored shaft. This is
# a row rule, not a build-number case: "no boot in this trouser's fit context".


def validate_boot_fit(name, placer, fit):
    """Refuse a boot_fit that the fit would either ignore or misread.

    A key the placer does not read is the drift this registry exists to stop, so it is an error here rather
    than a value that sits in the row looking authoritative.
    """
    if fit is None:
        return
    if placer != "boots":
        raise ItemError("%r declares boot_fit but its placer is %r; boot_fit only means anything on a boot"
                        % (name, placer))
    if not isinstance(fit, dict):
        raise ItemError("%r has boot_fit %r; must be an object of %s" % (name, fit, ", ".join(BOOT_FIT_KEYS)))
    unknown = sorted(set(fit) - set(BOOT_FIT_KEYS))
    if unknown:
        raise ItemError("%r has unknown boot_fit keys %s; known are %s"
                        % (name, unknown, ", ".join(BOOT_FIT_KEYS)))
    for key, value in fit.items():
        if key in BOOT_FIT_BOOLS:
            if not isinstance(value, bool):
                raise ItemError("%r boot_fit[%r] is %r; must be True or False" % (name, key, value))
            continue
        if key in BOOT_FIT_CHOICES:
            if value not in BOOT_FIT_CHOICES[key]:
                raise ItemError("%r boot_fit[%r] is %r; must be one of %s"
                                % (name, key, value, ", ".join(repr(v) for v in BOOT_FIT_CHOICES[key])))
            continue
        if key in BOOT_FIT_INTS:
            lo, hi = BOOT_FIT_INTS[key]
            if isinstance(value, bool) or not isinstance(value, int) or not lo <= value <= hi:
                raise ItemError("%r boot_fit[%r] is %r; must be an integer in [%d, %d]"
                                % (name, key, value, lo, hi))
            continue
        lo, hi = BOOT_FIT_NUMBERS[key]
        if isinstance(value, bool) or not isinstance(value, (int, float)) or not lo <= value <= hi:
            raise ItemError("%r boot_fit[%r] is %r; must be a number in [%s, %s]"
                            % (name, key, value, lo, hi))

# -----------------------------------------------------------------------------------------------------------
# SLEEVE-ZIP ROW VALUES. The opt-in post-pass (`scripts/blender/sleeve_zip.py`) is driven by ONE argv
# string per body under the row key `sleeve_zip`. Absent = inert. These are the exact commands the
# `artifacts/jacketzip2` prototype ran (REPORT.md section 8), renamed to the pipeline's prefixed flags;
# every value not named here is the prototype's default, so the strings stay short.
#
#   F4  the F recipe: face push + cap-torso yoke + spike smoothing.
#   M4  the M recipe: face push, no cap-torso/yoke top blend, peak cap 34.
#   Denim M is the control cell and runs the v1 argv only (no new flags).
# -----------------------------------------------------------------------------------------------------------
SLEEVE_ZIP_F4 = (
    "--sleeve-zip --sleeve-zip-zip-ease-mm 12 --sleeve-zip-theta-cut-deg 88 "
    "--sleeve-zip-cap-smooth 20 --sleeve-zip-no-strip-pull "
    "--sleeve-zip-s-top-m -0.08 --sleeve-zip-cap-torso-s 0.85 --sleeve-zip-cap-torso-ease-mm 18 "
    "--sleeve-zip-face-clear 16 --sleeve-zip-face-clear-mm 12 "
    "--sleeve-zip-face-clear-region-mm 170 --sleeve-zip-peak-cap-mm 42 "
    "--sleeve-zip-spike-smooth 20 --sleeve-zip-spike-dih-deg 120 "
    "--sleeve-zip-spike-step-mm 1.0 --sleeve-zip-spike-total-mm 8 "
    "--sleeve-zip-short-relax-mm 1.0 --sleeve-zip-weight-smooth 6 --sleeve-zip-ring-s-cut 0.78")
SLEEVE_ZIP_M4 = (
    "--sleeve-zip --sleeve-zip-zip-ease-mm 12 --sleeve-zip-theta-cut-deg 88 "
    "--sleeve-zip-cap-smooth 20 --sleeve-zip-no-strip-pull "
    "--sleeve-zip-face-clear 16 --sleeve-zip-face-clear-mm 12 "
    "--sleeve-zip-face-clear-region-mm 170 --sleeve-zip-peak-cap-mm 34 "
    "--sleeve-zip-spike-smooth 20 --sleeve-zip-spike-dih-deg 120 "
    "--sleeve-zip-spike-step-mm 1.0 --sleeve-zip-spike-total-mm 8 "
    "--sleeve-zip-short-relax-mm 1.0 --sleeve-zip-weight-smooth 6 --sleeve-zip-ring-s-cut 0.78")
SLEEVE_ZIP_DENIM_M = (
    "--sleeve-zip --sleeve-zip-zip-ease-mm 12 --sleeve-zip-theta-cut-deg 88 "
    "--sleeve-zip-cap-smooth 20 --sleeve-zip-no-strip-pull")


def sleeve_zip_rows(f_extra="", m_extra="", ring_s_cut=None, f_gap="0.06", m_gap=None):
    """The two per-body argv strings, built from the tested F4/M4 bases.

    `ring_s_cut`/`f_gap`/`m_gap` are the only per-item overrides the prototype used (Fur's 0.55 table
    and 0.062 M cuff gap). `f_extra`/`m_extra` append any further flags verbatim.
    """
    f = SLEEVE_ZIP_F4 if ring_s_cut is None else SLEEVE_ZIP_F4.replace(
        "--sleeve-zip-ring-s-cut 0.78", "--sleeve-zip-ring-s-cut %s" % ring_s_cut)
    m = SLEEVE_ZIP_M4 if ring_s_cut is None else SLEEVE_ZIP_M4.replace(
        "--sleeve-zip-ring-s-cut 0.78", "--sleeve-zip-ring-s-cut %s" % ring_s_cut)
    f = f + " --sleeve-zip-cuff-gap " + f_gap
    m = m + (" --sleeve-zip-cuff-gap " + (m_gap or "0.09"))
    if f_extra:
        f += " " + f_extra
    if m_extra:
        m += " " + m_extra
    return {"M": " ".join(m.split()), "F": " ".join(f.split())}


# -----------------------------------------------------------------------------------------------------------
# The ten known rows. THIS IS THE REPRODUCTION FIXTURE: declaring these ten must reproduce build 24's numbers
# for every one of them. Each value is what the fit hard-codes today, so a disagreement is a bug in this file.
#
# Only the fields that differ from the slot defaults are listed. Every stand-off is spelled out deliberately:
# rigidity does NOT predict it (Chest splits 2.4x, Legs and Feet and Helmet split 1.2x, and the Feet "pair" is
# two boots), and the Helmet slot alone needs two different values.
# -----------------------------------------------------------------------------------------------------------
ITEMS = {
    # -----------------------------------------------------------------------------------------------------------
    # POLICE UNIFORM - added by hand 2026-10-24 into `Clothes Source/Shirts`, `/Pants`, `/Hats/Helmets`.
    #
    # These are imported shells, not hand-authored garments: shirt 804 v / 1,217 f, pants 530 v / 1,016 f, hat
    # 532 v / 1,009 f, all three on a generic `Material_0.00x` (an FBX import, so the atlas has to be baked from
    # the material rather than read from the file). They take the ordinary retopo -> re-UV -> bake -> pad chain,
    # and the slot budgets match their authored density: 1000 quads for shirt and trousers, 500 for the cap,
    # which is the same pair of targets the Camo set uses.
    #
    # `conform=True` on the shirt and trousers for the same reason `White_Shirt` and `Camo_Pants` carry it - both
    # are loose cloth over a body, and the conform is what stops the body coming through a loose panel. The cap
    # takes no conform: it is a rigid shell and the hat placer sizes it off the skull.
    #
    # `shaped` and `pants` are DELIBERATELY OFF, which is what the SWAT trousers also do. Both flags gate the
    # hand-fitting passes (hem-to-hips, gusset, collar drop, cuff round, neck lift, pants-to-bones) that were
    # measured on the Camo and White_Shirt sources; switching them on for an unmeasured import would reshape it
    # with someone else's numbers. `chest_lift` in particular is `opts.chest_lift if src.name in SHAPED_GARMENTS`,
    # so a default-shaped import silently inherits a lift chosen for another mesh.
    #
    # `set_name="Police"` is NOT the default: `set_name()` derives from a leading maker word, and "Police_Shirt"
    # would fall through to `General` because "police" is not in `SET_NAMES`. Declared here so the three pieces
    # land together under `Weighted_Optimised_Clothes_*/Police` instead of being scattered into the general set.
    # -----------------------------------------------------------------------------------------------------------
    # THE WAIST IS CLOSED, and it took four measured attempts to find what actually moves a hem on this garment.
    # Each one is recorded because each looked correct in the log and wrong in the render:
    #   1. `garment_stretch_z=1.12` (per-item plumbing added for it) - the conform has nowhere to put 12 % more
    #      cloth, so the surplus slid UP: collar ballooned into a cone, holes at the shoulder seam. Rejected.
    #   2. `hem_lift_m=-0.14` blended from spine1 - moved 775 vertices and dragged the shoulders and sleeve
    #      junctions down with the skirt, which reads exactly as "it moved the neck hem, not the bottom".
    #   3. `hem_blend_below=0.22` - the same lift, blended from a fixed distance above the hem, moves 412 vertices
    #      and leaves the top alone. This is the knob that made it closer.
    #   4. What finally closed it: `hem_to_waist` (solved per body from `lower_back`) + `hem_island` (measure and
    #      move only the garment's BOTTOM PANELS) + a per-vertex target inside `set_hem`, so each panel's hem is
    #      pulled ONTO the waist line rather than moved by one shared delta.
    # MEASURED, front/back bare midriff (negative = the shirt overlaps the trousers): his +9.6 cm -> -7.3 cm,
    # hers +10.1 cm -> -7.0 cm. The last step was the only one that closed HER: her front panel is a separate
    # island from the shell AND its hem sits ~13 cm above the back's, so a shared delta tracked it 10 cm behind
    # through three runs (10.1 -> 7.2 -> 5.9 -> 4.5 cm) while he closed after the first.
    # `drop_invented` auto True (non-legwear, cut): the 124-face collar membrane is dropped, which found hem/collar/cuffs
    # (build 224) and improved the fit (chest-step4 score 88.57/104.49 -> 84.41/92.53, folds 58/197 -> 42/80).
    # WELDED-SHELL DRAPE (the accepted `artifacts/policeweld3` prototype, made reproducible).
    #
    # The source is 54 loose islands: one structural shell (777 v / 744 f, neck/hem/2 cuffs open) plus
    # 53 authored details (epaulettes, pocket flaps, duty pouches, buttons). The weld stage attaches
    # every detail island at three spread rim points and proves ONE component with 0 non-manifold edges;
    # the DRAPE then runs on the structural shell alone and the detail bind carries each island onto the
    # draped shell with one rigid similarity (Kabsch, det +1) over its full bound correspondence.
    #
    # THE SCALE IS THE HEM-AT-WAIST SOLVE, not a collar/bbox basis: put the authored hem on the body's
    # waistband. The authored source's z span is 0.89815 m (z -0.44792..0.45023), and `--post-sim-hem`
    # lowers the lower garment once by the measured sim rise:
    #     scale = (shoulder_top - waist) / 0.89815
    #     M: (1.682516 - 1.043248) / 0.89815 = 0.7118
    #     F: (1.689360 - 1.086817) / 0.89815 = 0.6707
    # These are the solved numbers, recorded per body exactly as Long_shirt F records its 1.1208.
    # `detail_bind=True` is the new post-drape row key: it runs the weld before the drape and the bind
    # after it, and defaults OFF on every other row.
    "Police_Shirt":  dict(slot="Chest", conform=True, shaped=False, hem_to_waist=0.085, hem_blend_below=0.22, hem_island=True,
                          # DIFFERS: auto "rips" (2 rip loops, missing hem/collar/cuff); pin keeps build-218 all-clean
                          source_clean="all", set_name="Police",  # DIFFERS: pin keeps build-218 all-clean
                          fit_method={"M": ("drape", "--preset shirt --variant A --placement v3 --v3-seat top --scale 0.7118 --post-sim-hem"),
                                      "F": ("drape", "--preset shirt --variant A --placement v3 --v3-seat top --scale 0.6707 --post-sim-hem")},
                          detail_bind=True, atlas_from_authored=True),
    # ...and the trousers wear HIGHER, which is the other half of closing that gap. `place_lift_m` on a trouser is
    # the rise: it lifts the waistband seat rigidly (seat 1.0832 -> 1.1132 m on him, 1.1268 -> 1.1568 m on her),
    # so the waist comes up without stretching the legs - the knob did not exist for a trouser until now.
    # NOT `drop_invented`: tried in build 226 - its 4 membranes (61 faces) are not the leg ends. Removing them cut
    # holes in the thighs and hip (r 74-100 mm at z 0.31-0.72) while both ankle ends stayed capped.
    "Police_Pants":  dict(slot="Legs", conform=True, pants=True, place_lift_m=0.03,
                          trouser_cuff_anchor="ankle",
                          source_clean="all", set_name="Police"),  # DIFFERS: auto False (0 boundary loops, inert); pin keeps build-218 all-clean
    # THE CAP HAS ITS OWN PLACER (`headwear_cap`), and it replaces the hand seat that was here. `place_headwear_helmet`
    # anchors a hat's top 4 mm BELOW the skull's top, which puts the skull outside the crown by construction - measured
    # 232 of 580 face centres inside the body (40 %) and a pink disc at the crown in the render. `place_headwear_cap`
    # anchors the crown 6 mm ABOVE the skull instead and leaves the scale to the existing enclosure search, so
    # it anchors the same way on HIS head and on HERS with no per-race number. The `hat_seat(dz=+0.018)` that
    # used to sit here fixed his crown and floated the cap above her skull - one hand-picked number cannot be
    # right for two heads, which is exactly why the helmet has per-item seat numbers and a cap should not.
    # THE RETOPO INVENTED A FLOOR. After the cap was turned, centred on its opening and levelled, the last 38 faces inside
    # the head (6.2 %, 50-55 mm deep) were ONE sheet across the inside of the band - present in every placement tried.
    # `Police_Hat_source` has nothing there (1 face in that volume); the retopo has 85 connected faces a median 103 mm
    # from any authored face. `drop_invented` has the cut remove them (`AgentScripts/probe_retopo_invented.py`).
    "Police_Hat":    dict(slot="Helmet", median_allowed_m=0.050, placer="headwear_cap", front_axis="-Y",
                          source_clean="all", set_name="Police",  # DIFFERS: auto False (0 boundary loops); pin keeps build-218 all-clean
                          atlas_from_authored=True,
                          # THE HAT'S OWN ATLAS, TRANSFER-BAKED. The delivered 538 v hat carries the
                          # AUTHORED UV set, but the committed selection it is staged from points at the
                          # 493 v retopo bake. No authored-UV-keyed hat atlas exists: the original
                          # `Image_0.006` source measures 1.0875 on the delivered mask but its islands do
                          # not line up (rendered, it is still a shard mosaic). So this row bake-transfers
                          # the retopo atlas onto the delivered UVs: the authored `clothes-base` hat is
                          # the frame bridge (same 538 v topology; median vertex residual 0.00006 mm),
                          # and the cut retopo is put on that frame (0.255 mm median surface residual,
                          # <= 3 mm). The pipeline runs `bake_hat_atlas.py`; colour maps are padded
                          # nearest-colour, the normal flat outside coverage+16 px.
                          atlas_source=dict(
                              mode="bake",
                              authored_blend="clothes-fit/clothes-base.blend",
                              authored_object="Police_Hat",
                              retopo_object="Police_Hat")),
    # HEADWEAR TEST SET, added by hand 2026-10-24 to `Clothes Source` in build218.blend: two more shapes for the helmet
    # placer beside the SWAT control. Both fronts were read off side projections of the source, not guessed:
    #   Fire_Man_Helmet - dome, tall FRONT SHIELD and short peak at -Y, long tail brim at +Y, chin strap. The shield
    #                     makes -Y the taller end, the trap that turned the police cap; the declared front skips it.
    #   Police_Helmet   - full-face shell, visor opening and chin bar at -Y; the closest shape to the SWAT helmet, so it
    #                     tests the SWAT seat as a default.
    # Both are imports (529 v / 968 f, 534 v / 1,001 f), so they take the retopo -> bake -> pad source step.
    # 1000, NOT THE SLOT'S 500, FOR THE FIRE HELMET: at 500 quads the remesher dropped its thin tail brim and front
    # shield - retopo 0.905 m deep against the source's 0.965 m, centres 30 mm apart - and the bake refused it as
    # misaligned (build 219). `drop_invented` is auto True on both (non-legwear): the clean step capped each head
    # opening (`capped=1`, 56 and 63 boundary edges -> 0), the same thing that made the police cap's membrane.
    # `keep_closed`: a helmet opens nothing. The cut read the fire helmet's flat crown top as a seal (1 seal + 1 fill,
    # 48 quads, openings 4 -> 10) and the scalp showed through the 137 mm hole in every render
    # (`AgentScripts/render_boundary_loops.py`, police-iter/11-loops-*). The police helmet's cut removed nothing.
    # A/B 2026-10-24, ONE CHANGE: this FRONT-DECLARED helmet skips the SWAT seat. The enclosure search covers the
    # skull completely BEFORE the seat, and the seat then leaves 28 of 98 / 25 of 113 skull points uncovered
    # (build 219), so the seat is the suspected regression on a helmet that declares its own front. An empty
    # `headwear_seat` opts out (`resolve` fills the default only when the key is absent). The same run is the
    # evidence for whether the seat drives the interior headband 15-42 mm into the forehead.
    # Revert to the default if coverage, stand-off or the opaque render get worse.
    "Fire_Man_Helmet": dict(slot="Helmet", front_axis="-Y", poly_budget=1000,
                            keep_closed=True, source_clean="all", set_name="Fireman", headwear_seat={}),  # DIFFERS: auto False (0 rips, inert); pin keeps build-218 all-clean
    "Police_Helmet": dict(slot="Helmet", front_axis="-Y", keep_closed=True,
                          source_clean="all", set_name="Police"),  # DIFFERS: auto False (0 rips, inert); pin keeps build-218 all-clean
    # 2026-10-24, TWO ONE-CHANGE ATTEMPTS. The source is a T-pose T-shirt with short, wide sleeves, and the fit
    # shows no sleeve down the arm. First tried the RIGID placement the SWAT armour uses: it refused the male's
    # left sleeve (only 2 bands survived the walk) and stretched the right x6.39 to reach the wrist, so it is
    # reverted. The likely cause is the default `axis` weighting itself - a T-pose sleeve sits ~0.2 m off the
    # body's A-pose arm axis, past the fade, so the graded drop has ZERO weight exactly where the sleeve is.
    # The A/B therefore runs the existing `--sleeve-weights x` (|x| from the centre, which a T-posed sleeve
    # reaches at full gain) through --extra-args; make it a row key only if the render wins.
    "White_Shirt":   dict(slot="Chest",  conform=True, shaped=True,
                          # fit_method: only the male body is adopted from the posed fit - build312,
                          # artifacts/posedshirts/v2 (F keeps the equip fit). The posed fitter normalises
                          # its own weights, so staging copies them verbatim.
                          fit_method={"M": ("posed", "")}),
    "Camo_Pants":    dict(slot="Legs",   conform=True, pants=True,
                          trouser_cuff_anchor="ankle"),
    # A BRIMMED CAP, so `headwear_cap` - moved from the helmet placer 2026-10-24 as one of the four headwear test shapes.
    # The bill is at -Y in the source (side projection, `AgentScripts/dump_object_verts.py`). It is a CLOSED shell with
    # no boundary loop, so the cap placer anchors it on its crown rather than on a head opening.
    "Camo_Hat":      dict(slot="Helmet", median_allowed_m=0.050, placer="headwear_cap", front_axis="-Y"),
    # NO `height_follow` / plan-separate: this source is the item the global boot defaults were
    # measured on. Its sole is 0.435 x 0.200 m (aspect 2.18) against a 0.319 x 0.150 m foot
    # (aspect 2.13), so a UNIFORM scale is already the right answer. It is written explicitly now
    # because the row is no longer staged: the shipped object carried a 4.63 anisotropy, which the
    # from-source uniform fit must be measured against.
    "Camo_boots":    dict(slot="Feet", openings="none",  # pinned: pair lies toe-to-heel along Y, not side by X
                          median_allowed_m=0.075,
                          fit_method={"M": ("shoe_rigid", ""), "F": ("shoe_rigid", "")},
                          # A0: the authored boot is already wider than this foot (kw 1.000), so widening
                          # is off; the collar pass still closes the far shaft top.
                          shoe_scale=dict(ease=1.03, widen=False, cap=1.08, collar=True,
                                         cover=False, enclose=False)),
    # The backpack is authored in the Cape slot, not Shoulders - `scripts/blender/ExportOutfitSet.ps1:60,66`
    # is the project's own working manifest and it says Cape. Shoulders has no placer of its own.
    # source_clean pinned off: the measured rule says "rips" (4 rip loops) but that changes the remesh input and
    # has never been remeshed/rendered; keep today's behaviour until a remesh lab shows it is better.
    "Backpack":      dict(slot="Cape",   median_allowed_m=0.320,
                          source_clean=False,  # DIFFERS: auto "rips" (4 rip loops); pin keeps today's remesh input until a lab shows better
                          # THE HARNESS IS PART OF THE FITTED OBJECT, NOT THE SOURCE. The master's
                          # `Backpack` is 2,524 v (the pack); the shipped `Backpack_M/F` are
                          # 2,562/2,551 (pack + straps joined). Re-fitting the raw source drops the
                          # straps and leaves the pack ~0.18 m off the back - exactly build 337's
                          # float. Keep the joined object already in the base; no fit step may
                          # replace it (build27's shipped SHA1 is 1dd6da2b / 626d7708).
                          fit_keep=True),
    # 1500, NOT 1000, AND IT IS THE COLLAR. At 1000 the remesher collapses the corner where the collar meets the
    # shoulder: measured on the padded retopo, six vertices sat 5-7.5 cm off the authored surface, all of them in one
    # cluster at (x +0.15..0.21, y +0.12..0.17, z 0.35..0.40), and the result reads as a folded collar with dark
    # blotches on it. The budget is the fix and the measurement is unambiguous - same input, same symmetry:
    #     1000 quads -> max 0.0745 m, 34 verts over 1 cm, 6 over 5 cm
    #     1500 quads -> max 0.0272 m, 22 verts over 1 cm, 0 over 5 cm
    #     2500 quads -> max 0.0272 m, 33 over 1 cm, 0 over 5 cm   (no further gain, 1.6x the quads)
    # `--symmetry X` is correct FOR THE GARMENTS and must not be changed to Y: the repo's note recommending Y is about
    # the UMA BODY, whose FBX frame differs. Measured on this garment, Y gives 648 vertices over 1 cm against 34.
    #
    # `sleeve_fit="landmarks"`: the sleeves are placed by `sleeve_landmark.py` from the garment's own natural points,
    # NOT by the graded sleeve drop, which is skipped for this item. MEASURED, and the reason the drop cannot work
    # here: the fit applies `arm_angle_deg` (41.63 deg on the male) as an INCREMENT, correct for a T-posed source,
    # but this garment's sleeves are authored **62.4 deg below horizontal** (cuff centres 0.80 m below the collar,
    # 0.42 m outboard, left/right agreeing to 0.3 deg), so 62.4 + 41.63 = **104 deg** - past vertical, across the
    # torso. Its proximity band (full 0.0898 m, zero beyond 0.2694 m) also reaches only **53 of 981** shell vertices,
    # so the rest of the sleeve never rotated at all. Result: a flat cape from shoulder to hip with the arms bare.
    # `route_sleeves` was the previous attempt and stays OFF: it rotates on the same wrong premise, and its `|x|`
    # selector also caught the torso's side panels (self-intersections placed 399 -> 814). The landmark pass instead
    # walks BFS rings inward from each CUFF boundary loop, stops on the ring radius against the body's own arm
    # radius, and reparameterises t=0..1 onto armhole -> elbow (t=0.5) -> wrist (t=1), scaling the radius by the same
    # factor it shortens the axis by so the map stays locally a similarity.
    #
    # RESULT, measured on the male (build 28, --only fit, landmark, wrap 0.7): 17 rings each side, sleeve 0.632 /
    # 0.625 m of surface (symmetric to 7 mm), k1 0.774 / 0.770 and k2 0.888 / 0.897, armhole ring 0.196 / 0.195 m to
    # a cuff 0.054 / 0.055 m against a 0.035 m wrist section, all 9 checks PASS, and the shell's share within 6 cm of
    # an arm bone rose from **2% (19/981) to 20% (199/981)** - a 10.5x increase - while self-intersections FELL from
    # placed 399 / shell 608 to 260 / 467. Sharp edges on the shell rose 297 -> 408. The renders show both sleeves on
    # the arms where the arms were completely bare before.
    # NOT solved, and recorded so it is not mistaken for done: the BFS wavefront escapes through the armhole into the
    # torso, so the shoulder cap is outside the selection (measured at ring 16: 0.176 m from the arm axis against
    # 0.177 m from the spine - the crossover) and the shoulder reads bare in the render. The earlier note here blamed
    # the x6.6 / x10.6 edge stretch on THAT SEAM and that was wrong: all 80 edges crossing the selection boundary
    # measure x1.00, because the armhole ring is at weight 0 and never moves. The tear is 2-4 rows inside, from the
    # ramp - see `sleeve_ramp_m` below.
    #
    # `sleeve_wrap=0.7`: the radius rule alone is FAITHFUL, and faithful preserves this sleeve's authored
    # cross-section, which is a FLAT PANEL - the render showed two boards rather than sleeves. `wrap` moves a
    # ring toward a target section to round it; 0.7 is how far.
    # THE TARGET IS THE DESIGNED SIZE, NOT THE BODY'S. It used to be the body's own section, which asks for
    # 1.0x and made this loose tactical sleeve skin-tight: at the cuff it took 1.54x down to 1.32x, and on two
    # bands a bad section measurement took it INSIDE the arm. Measured from the garment's own openings against
    # the body they sit on (in the placed frame): the cuff loops come out 1.71x and 1.65x the wrist by their
    # own loop perimeters, and 1.854 / 1.843 by the walk's cuff loop over the wrist section - both sides
    # agreeing to 0.6%. Applied down the sleeve that reproduces the authored radius to within 2% (band 12:
    # 0.0627 m upper arm x 1.71 = 0.1072 against 0.1049 authored), so the sleeve IS a uniform-looseness tube
    # and the ratio is measured per run rather than chosen. Cuff clearance went +12.7 / +12.9 -> +29.3 mm.
    # The hem matches at 1.16x and the armhole rim at 2.10x, so the garment's looseness is NOT uniform over
    # the whole piece - it is uniform over the SLEEVE, which is the part this pass maps.
    #
    # `sleeve_ramp_m=0.45`: the weight ramp is what tears this sleeve, not the armhole seam. Measured sweep of
    # the whole mesh (1,564 verts), worst edge stretch and the count of shell within 6 cm of an arm bone:
    #   ramp 0.20 -> x6.56 / x10.64, 25 edges over x3, 18.0% near an arm   (the old default)
    #   ramp 0.30 -> x4.19 /  x7.81, 13 edges over x3, 17.8%               (free: same coverage)
    #   ramp 0.45 -> x2.54 /  x4.82,  2 edges over x3, 16.8%               (chosen)
    #   ramp 0.60 -> x2.75 /  x3.37,  1 edge  over x3, 14.3%               (starts costing coverage)
    # The mechanism is the one already recorded against `--sleeve-ramp`: a GRADED rotation does not preserve edge
    # length, and this retopo's rows are 5-10x denser around the armhole than down the sleeve, so a weight step
    # lands across a 6.6-25 mm edge and opens it to 46-111 mm. The 80 edges that actually cross the selection
    # boundary measure x1.00 - the seam was never the problem.
    #
    # `hem_lift_m=0.03`: the piece sat 3 cm too low. Measured, the hem was at 0.8907 m; it now ends at 0.9207.
    # The blend stops at 1.1673 m, which is 5 cm below the lowest mapped cuff (1.2173 m), so 524 vertices move
    # and the sleeves keep the size the sleeve map gave them - cuff clearance is unchanged at +29.3 / +29.2 mm.
    # `conform=True` was tried and REVERTED, and the numbers it produced are the reason it needs recording:
    # shell self-intersections 611 -> 191, sharp edges 360 -> 270, chords 313 -> 25, median stand-off
    # 28.4 -> 15.5 mm, all 9 checks still passing - and the piece destroyed. The whole conform FAMILY is gated
    # together (conform, equidistribute, iron) and `iron` smooths the cloth until the flat chest panel lies
    # inside the torso, so the render shows bare skin where the front panel was. Reducing it to 2 iterations
    # with 0.25/0.30 damping changed nothing. Every proxy improved while the garment got worse, so the metrics
    # alone cannot decide this one - look at the render.
    # TWO SLEEVE EXPERIMENTS THAT WERE REVERTED, so neither is re-derived:
    #  * an arm-radius PROFILE (sample the arm at 9 stations, fill the untrusted ones, so all 17 bands get a
    #    target instead of 12). Mechanically it worked - 17 of 17 targeted - and changed nothing that matters:
    #    sleeve 177 -> 220 on body but far >50 mm 195 -> 210, stand-off median 29.3 -> 30.3, arm median
    #    30.2 -> 32.2 mm. The top bands sit at weight near ZERO by design, so a radius target there is
    #    irrelevant; the lever is the weight, not the radius.
    #  * `blend="relaxed"` (a displacement field instead of the ramp), swept by decay: 0.15 gave x5.31 with 28
    #    edges over x3 and 9 vertices penetrating, 0.25 gave x9.28/20, 0.35 gave x4.61/6 with penetration back
    #    to 1. At 0.35 the SLEEVE improved a lot - far >50 mm 195 -> 122, p90 69.1 -> 60.4 mm - while the TORSO
    #    regressed 224 -> 326 far, because the same field moves torso cloth too. Aggregate far rose 419 -> 448
    #    and stretch 4 -> 6 over x3, so it was reverted. The conclusion is structural: the sleeve and the torso
    #    pull against each other through ONE weight field, so making sleeve cloth travel further at the armhole
    #    necessarily drags torso cloth with it.
    # BACK TO THE BUILD-75 SLEEVE. The `rigid` experiment is reverted to the landmark map that produced build 75:
    # the map re-forms the sleeve from the walk's own bands (0.196 m armhole ring down to a 0.054 m cuff), which is
    # the flared cone - but it is the configuration that shipped, and the alternative only moved the problem.
    #
    # `sleeve_fit="rigid"`, NOT "landmarks", AND IT IS THE MAP'S OWN DEFINITION THAT DECIDES IT. `mode="map"`
    # REPARAMETERISES the sleeve: every band is re-stationed onto armhole -> elbow (t=0.5) -> wrist and its radius
    # re-derived from the local axial Jacobian. That is the operation that splits a tube which was already the
    # right tube, and it is why the shipped sleeve reads as a cone with a kink at the elbow: it is not an authored
    # defect being preserved, it is two differently-scaled halves of one sleeve being joined at t = 0.5.
    # `mode="rigid"` moves the AUTHORED tube instead - a rigid turn of its own axis onto the arm's axis plus a
    # scale along that axis only. Every ring keeps its radius and every edge within a ring keeps its length, so
    # the authored cross-section survives at both ends of the blend and therefore everywhere between them.
    # The axial factor is what makes "the tube ends at the wrist" true rather than approximate: this sleeve is
    # authored longer than armhole -> wrist, and the rigid branch pins both of its ends.
    # `sleeve_anchor` is deliberately ABSENT: it selects where the MAP's destination path starts, and rigid
    # mode cannot use it (it pivots on the sleeve's own armhole ring) - `items.validate` refuses the combination.
    "Swat Armour":   dict(slot="Chest",  median_allowed_m=0.120, shell_clear=True, shaped=False,
                          sleeve_fit="rigid", sleeve_ramp_m=0.60,
                          torso_hem_bone="lower_back",
                          # THE HEM SITS 42 mm HIGHER THAN THE SEAT ALONE PUTS IT, and that is build 112's vest,
                          # measured off the only record of it that survived (the proof render - the blend was
                          # overwritten by a later gloves run). Vest top is identical at y=238 px in 112 and in
                          # the seat-only refit, while the hem reads 396 px against 414 px at 2.345 mm/px: the
                          # difference is the skirt riding up under a fixed collar, not a different source mesh
                          # and not a reshape. `hem_lift` runs after the seat and blends from below the cuffs, so
                          # the sleeves and collar do not move; the two used to be refused together.
                          hem_lift_m=-0.039,
                          deltoid_conform=True, deltoid_standoff=0.012,
                          deltoid_along="-0.15,0.25", deltoid_levels=1,
                          torso_girth=True, chest_conform=True, chest_levels=2,
                          chest_volume_m=0.020, chest_volume_f=0.020,
                          pit_conform=True, pit_standoff=0.012, pit_wedge=115.0,
                          pit_along="0.02,0.17", pit_levels=1,
                          place_shift_y_m=-0.0221, place_pitch_deg=-7.04,
                          poly_budget=1500),
    "Swat Pants":    dict(slot="Legs",   median_allowed_m=0.060, shell_clear=True, pants=False,
                          trouser_cuff_anchor="ankle",
                          source_clean=False,  # DIFFERS: auto "rips" (1 rip loop); pin keeps today's remesh input until a lab shows better
                          # THE SEAT IS THE ONE THING `shell_clear` CANNOT REACH. Measured on build 112: every
                          # one of the 1,122 trouser vertices is OUTSIDE the body, so `clear_penetration` has
                          # nothing to raise - while the glutes poke through the middle of five faces by up to
                          # 5.9 mm and twelve body vertices stand 11.8 mm proud of the cloth, which renders as
                          # two pink windows either side of the spine. There is no boundary edge there and the
                          # winding is consistent (`probe_garment_gaps.py`), so it is neither a hole nor an
                          # inside-out island: the panel is simply sunk, and only subdividing it and lifting the
                          # new surface can fix that. `probe_face_side.py` reports the before-number.
                          seat_conform=True, seat_standoff=0.012, seat_along="0.17,0.03", seat_levels=2,
                          poly_budget=1000),
    # THE SWAT BOOT WAS THE REASON `plan_separate` EXISTED. It is now OFF, because the rail itself is
    # what the diagnostic measured as the distortion: three independent factors (length / width /
    # height) is an anisotropic map by construction, and the shipped boot read 67-82 mm per-shoe p95.
    # The uniform rail keeps the authored shaft-to-sole proportion and seats the shoe on the foot.
    # The old measured values are kept only as gains: `length_gain=1.12` / `width_gain=1.24` still
    # ask for +12 %/+24 % over the footprint, and the uniform max() takes the more demanding one.
    # `height_follow` is deliberately GONE: the uniform rail has no height factor to follow.
    # `shaft_gain` / `shaft_clear` / `pants_ankle_taper` remain as the measured boot-to-trouser values,
    # but they are now INERT unless a trouser row opts in with `boot_ankle_clear=True` (none does), so
    # this boot cannot move another garment and no other garment moves it. `cover_faces` still runs.
    # SECOND PASS: the uniform scale did not reproduce the shipped boot on either body. The old
    # row (plan_separate=True) is restored exactly from `1ab6548cc^`; the boot is not staged, so the
    # plan rebuild is the evidence. `pants_ankle_taper` stays declared but the TROUSER must opt in
    # (`boot_ankle_clear`) before it can move another garment - no trouser does.
    "Swat Boots":    dict(slot="Feet", openings="none",  # pinned, not measured under the 2026-10-25 rule
                          median_allowed_m=0.090, poly_budget=500,
                          # INERT on a shoe_rigid row: the equip pass still builds the template object
                          # the stager replaces, but the rigid recipe reads only the authored mesh.
                          boot_fit=dict(plan_separate=True, height_follow="mean",
                                        length_gain=1.12, width_gain=1.24,
                                        shaft_gain=0.5, shaft_clear=0.005,
                                        cover_faces=True),
                          # A shoe_rigid row must NOT run the boot pass that reads the fitted trouser
                          # (commit 752e48d86): the authored shaft is the shape, and the collar pass
                          # closes it toward the leg. `pants_ankle_taper` stays declared but inert.
                          boot_shaft_from_trousers=False,
                          pants_ankle_taper=0.006,
                          fit_method={"M": ("shoe_rigid", ""), "F": ("shoe_rigid", "")},
                          # The authored object is `Black_Boots` (items.ALIASES maps the source name).
                          shoe_source="Black_Boots",
                          shoe_scale=dict(ease=1.03, widen=True, cap=1.08, collar=True,
                                         cover=True, enclose=True)),
    # The SWAT helmet is a FULL-FACE shell with a rear skirt, not a cap. The cap placer sizes it off the
    # skull and then centres the CROWN, which left the mask 4-6 cm forward of the face and the nape outside
    # the skirt: measured on build 27, 18/23 head points had no helmet in front of them and the nape was
    # completely uncovered. The seat re-seats it in the head frame (eye line + Head bone): pitch +6 deg
    # rocks the skirt back over the nape, dy -20 mm brings the mask to the face, dz +5 mm keeps the chin
    # edge off the neck. Measured after: 4/4 points uncovered, all of them temple CONTACTS (0.7-0.8 mm, in
    # the ear-cup opening, not exposed skin), crown gap 13.5/12.6 mm, nape gap 13.9/15.3 mm, and zero
    # helmet vertices inside the body on the female (19 hidden rim vertices on the male, worst 14 mm).
    # Values are metres/degrees in the HEAD frame, so they reproduce on both rigs; do not translate them
    # into world axes - the male rig is rotated ~90 deg about the vertical.
    # These numbers ARE `HEADWEAR_SEAT_DEFAULT` now, so the row no longer spells them out: every helmet gets the
    # seat that was measured to work here, and this row is the measurement behind it.
    "Swat Helmet":   dict(slot="Helmet", median_allowed_m=0.060, rotate_z=True, poly_budget=500),
    # 500, not 1000: measured side by side, the 500-quad gloves are indistinguishable from the 1000 ones at
    # knuckle pad, palm pad, strap and all five fingers, and the atlas is no coarser - 1174 tex/m against 1188,
    # because half the mesh means less surface to pack (uv area 0.491 against 0.507). The cut also gets cheaper:
    # 14 quads sealed instead of 33 for the same two wrist openings.
    #
    # REAUTHORED, 2026-10-22. Four independent attempts to place the IMPORTED pair - the rigid placer, the +45
    # roll, per-finger lengthening, and a by-eye hand placement - all leave 55-64 % of the hand skin outside the
    # glove, because the authored fingers are 22-91 mm short of this hand's and spaced differently. The glove is
    # therefore generated from the hand itself, retopo'd with knuckle loops, given its own UV and an external
    # retexture kit. NOTE: `source_method` is no longer written here - it is the `Hands` SLOT's default in
    # `resolve()` below, so any future glove gets the same treatment without remembering this row.
    # NAMED AFTER THE SOURCE OBJECT, because the retopo chain is: `run_clothes_source_remesh.ps1 -Garments
    # <name>` extracts that object out of the master's `Clothes Source`, remeshes it to `-Quads`, re-UVs it,
    # bakes and pads, and writes `work/<name>_<quads>_padded.blend` with the object still called <name>. The
    # object in `Clothes Source` is `Swat_Gloves` (1,188 verts, re-authored 2026-10-22), so the row is spelled
    # the same way - an alias would have to be undone inside three separate blends.
    #
    # NO HAND REBUILD. The rebuilt glove was the answer while the only source was the imported pair, whose
    # fingers measure 22-91 mm short of this hand and are spaced differently - no placement could cover the hand
    # with it. `source_method=False` opts out of that path, which matters for more than the mesh: `hand-rebuild`
    # makes the pipeline pass `--glove-prefitted`, and that flag skips BOTH `place_gloves` and the shell
    # clearance, dropping the pair wherever the source happened to sit. Measured on builds 111/112: median
    # stand-off 0.334 m, 245 unweighted vertices on the female, 19 of 482 face centres inside the body.
    #
    # SET TO 500 QUADS. `poly_budget` is the `-Quads` argument for that chain.
    #
    # RE-SOURCED AND RE-PLACED, 2026-10-23. The master's `Swat_Gloves` is now the 522-vertex pair that
    # `Fire_Mans_Gloves` uses - identical geometry, retextured - so the frozen `glove_place` (solved against a
    # 521-vertex-per-hand authoring) and the 521-vertex `glove_field` no longer describe the mesh in the build:
    # build 111 refused the field ("field holds 521 vertices, the mesh has 133") and the mirror threw the
    # shells 184-562 mm off, leaving them by the feet. Both are cleared, and the row now uses the same
    # frame-matching placer as `Fire_Mans_Gloves`: the thumb side decides the hand, one rotation decides the
    # pose, the hand's own middle finger decides the size, the cuff lands on the wrist. The conform numbers
    # below were measured on this glove family and are kept.
    # `openings="none"`: PINNED. The Hands slot now defaults to the `gloves` (one wrist per hand) gate added
    # 2026-10-25; this row's cut output was not measured against that rule, so it keeps the old no-gate behaviour.
    "Swat_Gloves": dict(slot="Hands", openings="none", median_allowed_m=0.060, shell_clear=False, poly_budget=1000,
                        glove_conform=True, source_method=False, glove_fingers=False, glove_slide=True,
                        glove_placer="frames", glove_register=True,
                        # THE FROZEN SEAT IS KEPT, MEASURED. Removing it so the frame placer owns the seat was
                        # tried and is WORSE: the pair then measures 17.7 mm off the hand, against 12.8 mm with
                        # this transform. The frame placer still decides the hand, the pose and the size - the log
                        # prints `glove L: 476 verts, scale 0.2969, thumb alignment +0.901` - and this only
                        # replaces where the resulting pair sits.
                        #
                        # SOLVED AGAINST THE MASTER, 2026-10-24. The 6.1 mm pair was NOT an unreachable
                        # hand-adjustment: it is this seat, with the roll and the scale corrected. Measured by
                        # solving `source -> master` as a similarity per shell in this exact convention (scale
                        # about the shell centroid, Euler XYZ, centroid at `loc`), then running the result back
                        # through `glove_xform.apply_xform` itself:
                        #
                        #   scale 0.4      -> 0.3925   (the pair was 1.9 % too small)
                        #   Z     55       -> 85.7     (roll 30.7 deg short; X/Y move by <=2.7 deg)
                        #   loc            -> unchanged to 4 mm. Only the rotation and the scale were wrong.
                        #   seat alone: 17.96 mm -> 6.45 mm median; master's stored pair is 6.12 mm.
                        #
                        # The reason the old numbers could never self-correct downstream: `glove_conform` only
                        # pushes cloth OUT, so it rescues penetration but cannot pull a stand-off back in - the
                        # build's p95 stayed at 42.74 mm against this seat's 43.29 mm, i.e. the pass changed
                        # nothing about the seat it inherited. `--only fit` was verified to reproduce both numbers.
                        #
                        # WHAT THAT BUYS (build 188, `--only fit`, male / female, same probe as the master's 6.12):
                        #   median  13.18 -> 8.32 mm / 14.05 -> 11.27   (master 6.12 / 15.52)
                        #   p95     42.74 -> 15.48 mm / 41.30 -> 26.92   (master 14.75 / 31.76)
                        #   inside      10 -> 5 verts /    12 -> 7        (master     1 /      0)
                        # The male is the point: p95 now matches the master to 0.7 mm. She is better than the
                        # master on every column, which is why the seat is not a male-only correction.
                        #
                        # STILL 2.2 mm OFF ON THE MEDIAN, and the cause is measured, not guessed. Per stage
                        # (the fit dumps each one): seat 6.45 (98 verts inside) -> register 6.50 (94) -> conform
                        # 8.32 (5). The conform is what buys the penetration fix and it pays for it in median,
                        # because a glove 6 mm from a hand has ~half its vertices inside the stand-off, so
                        # pushing them all out to 6 mm lifts the distribution. Dropping its face-centre rounds
                        # recovers the median (7.66) and the worst vertex (-10.83 -> -3.08) but lands 2.99 % of
                        # face centres inside the body, over the 1.0 % gate - so the rounds stay. The master's
                        # own pair is within 4.53 mm of a pure scaled placement with only 1 vertex inside, i.e.
                        # it was SHAPED, not pushed; matching it bit-for-bit needs a per-vertex correction, and
                        # `glove_field` cannot carry this mesh because its two shells have different vertex
                        # counts (476 against 477) while the field holds one island and mirrors it.
                        #
                        # `glove_slide` IS OFF, AND THE CLEARANCE TABLE SAID OTHERWISE. It reported 10.45 mm
                        # against 11.27 on the female, which is why it was briefly kept - but a slide pass
                        # shrinks each finger's cloth to 0.72 of the hand's finger length, and cloth that has
                        # withdrawn off a fingertip is simply NEARER nothing, so the median improves by exposing
                        # skin. Rendered, it detached the male thumb into a floating stub and pulled the
                        # female's cloth short of her fingertips; with it off both hands match the master's own
                        # render. A clearance median cannot see a garment that has backed off the end of its
                        # host - check the render before trusting a lower number.
                        glove_xform="0.3925; 141.1,13.4,85.7; 0.6791,0.0064,1.1391; 140.5,-13.7,-85.6; -0.7097,0.0066,1.1395",
                        # GIRTH IS THE FINGER FIX, and it had never run. `glove_girth` is the CAP passed to
                        # `glove_register` as `widen_cap`, and 1.0 means OFF - which is what this row said while
                        # the digits came out narrower than the fingers. Measured cloth/skin radius per digit:
                        # 04 at 0.52-0.69, 03 at 0.63-0.94, 01 at 0.71-0.81, 02 at 0.90-0.95 - and the thumb at
                        # 1.39 was the ONLY digit fully covered (0 % skin outside, against 52-65 % on 03/04).
                        # So the exposure is not placement and not flatness (the tubes measure round, 0.85-1.58
                        # width-against-thickness); the cloth digits are simply thinner than the fingers.
                        # 2.8 is the cap, not the factor: the factor is measured per digit as
                        # (finger radius + standoff) / cloth radius, and it self-limits because the second
                        # register pass re-measures and finds nothing left to do.
                        #
                        # TWO MORE THINGS HAD TO CHANGE, both in `glove_register`, before the digits covered:
                        #   * THE GIRTH FADE. It faded the widening from the knuckle to the TIP, as the lateral
                        #     slide does, so mid-finger only 37 % of it applied (smoothstep(0.41)) and digits
                        #     measured 1.03-1.28 of the finger's radius against a target of ~1.3-1.5. It now
                        #     reaches full width 0.25 of the way past the knuckle and holds it.
                        #   * THE LENGTH PASS. `slide_fingers` rescaled the WHOLE digit about the knuckle to make
                        #     its tip reach the fingertip, which also pulled back the part that was correctly
                        #     covering the finger - with the girth fixed that exposed the fingertips again. It now
                        #     trims only the cloth hanging PAST the fingertip (37 vertices on finger 01) and
                        #     leaves the rest exactly where it is.
                        #
                        # MEASURED AS VISIBLE SKIN, per digit, by casting a ray out of each finger's own skin
                        # along its normal and asking whether it hits cloth - which is what the eye does, and
                        # unlike a vertex-to-vertex distance it does not miscount skin sitting in a fold between
                        # two digits. MALE, exposed skin vertices per digit, build 188 (before any of this):
                        #   01 0, 02 0, 03 3.4 %, 04 16.7 %, 05 0  |  right: 03 10.3 %, 04 16.7 %, rest 0
                        # now: right 03 3.4 % (ONE vertex), every other digit 0. Twelve exposed vertices -> one.
                        #
                        # THE THUMB WAS THE FEMALE'S. Two separate faults, both now fixed:
                        #   * `glove_xform.hand_frame` took the hand's roll from the BONE's Z column, and UMA's
                        #     male rig is not mirrored in its bone rolls (his left frame euler (-141.2, 22.9,
                        #     91.2) against his right's (-144.3, -8.8, -80.1)). The carry `F_female @ inv(F_male)`
                        #     inherited it - 14.1 deg on her left hand, 0.5 deg on her right - so her right
                        #     thumb landed 31.7 mm off against 10.7 mm on the left. The frame is now built from
                        #     wrist / middle knuckle / index knuckle, which is mirrored by construction: the
                        #     carry is 1.3 deg on BOTH sides and each thumb carries exactly as well as finger 03.
                        #   * `glove_register` skipped the thumb (`THUMB = "05"`), and it is the one digit no
                        #     other pass touches - so nothing could correct what the carry got wrong. With
                        #     `glove_thumb` on, both her thumbs went 71.4 % -> 0 % and the male was unchanged.
                        # HER 03/04 ARE STILL EXPOSED (24 / 31 % left, 21 / 28 % right) and the CONFORM is what
                        # re-exposes them: per stage, her left 03 reads 42.4 % after the seat, 36.4 % after the
                        # trim, 21.2 % after the register and 39.4 % after the conform, while her thumbs go the
                        # other way (53.6 % -> 0). A global push in the gap between two digits takes cloth off one
                        # and puts it on its neighbour. `glove_regirth` therefore replays the widening AFTER the
                        # conform (gain 0, so nothing it settled is undone): 46 exposed vertices -> 38, male
                        # unchanged. A 14 mm standoff instead of the item's 6 reaches 31 but inflates every digit
                        # to 1.8x the finger's radius and makes the sections less round, so it is not taken.
                        # THE LAST TWO FIXES, both in `glove_register`, and both found by counting the RIGHT
                        # thing. The digits are now centred on the FLESH rather than on the bone: measured per
                        # digit, a finger's flesh centre sits 13-15 mm off its straight bone chain (3-5 mm on the
                        # thumb), more than the finger's own 9-12 mm radius, so the chain is a chord across a
                        # curve. `flesh_gain` 0.6 is measured, not chosen: 1.0 overshoots and cost the male
                        # vertices he already had covered, 0.6 is the point where both races improve.
                        # And the overhang trim keeps 35 % of the excess past the fingertip, because the source
                        # glove's digit tips are OPEN tubes - ending the cloth level with the fingertip shows
                        # skin through the opening, which is exactly what a thumb did in build 203.
                        # LENGTH: the digits now end ~1.19x the finger's length, i.e. PAST the fingertips -
                        # `slide_fingers` keeps 55 % of the overhang instead of 35 %. Longer is not free: the
                        # longer the digit, the more of it the conform can fold, but it measured level on
                        # coverage (male exposed skin 32 either way) and it puts cloth where a glove has it.
                        #
                        # REALISTIC SIZE IS NOT REACHABLE YET, and this was tried four ways, all measured with
                        # the tip-aware count (exposed skin vertices, male / female):
                        #   6 mm standoff (this row)      32 / 15   <- best coverage, and it is what clubs them
                        #   4 mm standoff                 38 / 44
                        #   2 mm standoff                 55 / 67
                        #   per-vertex radial profile     62 / 52
                        #   projection onto the finger    48 / 67  (see glove_register.project_digits)
                        # The blocker is not the size, it is that the tube's AXIS is only good to a few mm and
                        # clearance has to exceed that error to stay covered. Projection is the right idea and
                        # fails for a specific reason: a digit carries WEBBING between two fingers, so on the
                        # concave side the nearest surface belongs to the neighbour. It needs a per-vertex
                        # "which finger is this" decision before projecting.
                        # WHAT IS NOT A BUG: the thin panels hanging between the finger stubs. They are in the
                        # source glove's webbing, hidden between digits there, and they are identical with the
                        # trim switched off and on - cutting them away is a source change, not a fit one.
                        # A CONSTANT OFFSET FROM EACH DIGIT'S OWN FINGER, on top of the girth scale. The
                        # two are complementary, not alternatives: the girth pass SUPPLIES the material (a
                        # tube 0.5-0.95x the finger's girth has less circumference than the finger and no
                        # projection can add it), and `glove_offset` then puts that material at 2.2 mm from
                        # the finger's own surface - in as well as out - instead of leaving it at the 6 mm
                        # garment-wide standoff that clubbed the digits to 1.3-2.3x.
                        # The pass projects RADIALLY FROM THE FLESH CENTRE LINE (the bone sits ~2 mm under
                        # the palm-side skin, so nearest-surface collapses a closed tube onto one side) and
                        # FADES its move across the palm boundary (`knuckle` 0.12, `fade` 0.32) - without the
                        # fade the faces spanning snapped digits and pinned palm tore open, which was the
                        # pink slashes through the fingers in builds 208/209.
                        # MEASURED, textured: builds 208/209 showed slashes; 211 (1.8 mm) and 213 (2.2 mm) did
                        # not, on either race. REMAINING: his digits still fold between the fingers - excess
                        # material in the gaps, which needs a cut/gusset, not a placement.
                        # THE SLASHES ARE SKIN IN FRONT OF CLOTH, NOT TEARS, and that decides the fix.
                        # `AgentScripts/probe_glove_boundaries.py` counts open boundary loops: the fitted glove
                        # has 953 verts, 937 faces, 32 boundary edges in exactly TWO 16-edge loops at the cuffs,
                        # and ZERO non-manifold edges - identical in builds 213 and 215. So nothing is torn and
                        # no hole can be closed by pushing geometry around: the body crosses the cloth inside a
                        # face. (208/209 themselves were not probed; the "tore open" line above is now the
                        # weaker claim, kept for its history.) Two consequences, both measured:
                        #   * the conform's face-centre loop, not its magnitude, was the binding constraint.
                        #     Each round gives a face's three corners `deficit / 3`, so three rounds recover
                        #     about 70 % of a deficit and the residue measured 0.0059 m (209), 0.0083 m (213)
                        #     and 0.0096 m (214) - 7-9 mm inside the skin is exactly the visible slash. Eight
                        #     rounds (glove_conform.face_rounds) took the female's worst deficit 0.0096 -> 0.0025
                        #     and the male's 0.0071 -> 0.0019, which removed most of the slashes.
                        #   * the remaining FINGERTIP pink was length, not girth: `slide_fingers` stretched each
                        #     digit to exactly the hand finger's length, so the closed tip of the tube sat level
                        #     with a DOME of skin and the dome crossed the end face. TIP_EXTEND = 1.06 puts the
                        #     tube's end 6 % past the fingertip - it cannot re-club anything because it only
                        #     moves along the digit's own axis.
                        # SO THE ROW BELOW IS BUILD 217, which is the slim hand with the fingertip closed: her
                        # left hand shows one small sliver beside the index knuckle and nothing at any fingertip.
                        # 2 -> 3 mm of stand-off was taken WITH the offset at 2.0 mm: at 2 mm the digits are
                        # slimmer still but the knuckle slivers survive, and since the offset owns digit radius
                        # while the conform owns everything the offset did not touch, 3 mm costs the digits
                        # almost nothing and buys the palm a millimetre.
                        # NOTE the exposure probe is NOT monotonic with the visible defect: a ray that misses
                        # cloth also counts cloth TUCKED INSIDE the skin, which is hidden. That is why 213
                        # scores worse than 206 on that metric while visibly showing less skin. Judge these
                        # with the textured render (AgentScripts/render_glove_textured.py) until the probe
                        # separates "no cloth" from "cloth inside".
                        # WHY 213 LOOKED NOTHING LIKE 209, read off the two logs. Same passes, same 953 placed
                        # points, same seat; only three numbers differ. The female's per-digit girth multipliers
                        # in the FIRST register read 1.26/1.75/1.63/1.72/1.20 at a 6 mm stand-off against
                        # 1.00/1.43/1.34/1.40/0.97 at 2 mm - a 1.21-1.27x bigger tube on every digit, the same
                        # factor on the male (1.22-1.26x), because the girth target is `(finger_r + standoff)/
                        # cloth_r` and 4 mm is a large share of a finger's radius. It then costs twice more:
                        # the 6 mm conform pushed every digit out another 4 mm (worst correction 21.1 mm against
                        # 4.0 mm at 2 mm), and `glove_regirth` replayed the widening AFTER the offset
                        # (x1.43-1.71 per digit), so the one pass that had slimmed the digit was undone last.
                        # 209 has no post-conform register at all: its last digit-touching pass is the offset,
                        # landing 820 vertices at exactly 1.80 mm (p05 = p95 = 1.80 on all ten digits).
                        # THE OFFSET VALUE WAS NEVER THE CAUSE - build 211 (offset 1.8 + 6 mm + regirth) is as
                        # puffed as 213. So: ONE PASS OWNS DIGIT RADIUS. The offset sizes the digit, the conform
                        # stand-off is kept close to it so the conform cannot re-inflate what the offset placed,
                        # and nothing touches the digits afterwards.
                        # FROZEN 2026-10-24 - BUILD 217 IS THE FINISHED SWAT SET. It was hand-edited in the GUI
                        # and saved as the deliverable `clothes-fit/build217.blend` (byte-identical copy of
                        # `build217/steps/04-fit/fitted.blend`, sha256 198685B8...1098, 317,156,682 bytes).
                        # NO FURTHER PIPELINE RUN FOR THIS SET: nothing in this row reproduces the saved hand,
                        # because the last pass on it was a person. Measured on the deliverable, textured
                        # (clothes-fit/build217/tex-final*/): both hands covered, no skin visible at any
                        # fingertip or knuckle on the male, and one 1-2 mm speck at her left wrist - against two
                        # exposed fingertips and a sliver at the knuckle in the pipeline's own 217 output.
                        # The step folder still records gate 7 as FAIL (`follows its rig`, the known false
                        # negative for gloves), and that is now a historical detail, not a blocker: the
                        # deliverable did not come from the gate.
                        # CONTENT CHECK of the file, so "completed set" is a reading and not a hope:
                        #   Weighted_Optimised_Clothes_Male   Swat_M: Armour 4056, Boots 514, Helmet 587,
                        #                                     Pants 1452, Gloves 953 (the PAIR in one object)
                        #   Weighted_Optimised_Clothes_Female Swat_F: Armour 3988, Boots 514, Helmet 587,
                        #                                     Pants 1504, Gloves 476 + 477 (the pair as TWO
                        #                                     objects: Swat_Gloves_F and Swat_Gloves_F.001)
                        # The female pair being two objects is the only thing in the file that would matter at
                        # an export: one UMA item is one object, so joining them is required if this set is
                        # ever published, and it does not change the hand edit (counts are 953 either way).
                        glove_offset=True, glove_offset_mm=2.0,
                        glove_standoff=0.003, glove_max_move=0.028, glove_register_gain=0.5, glove_girth=2.8,
                        glove_thumb=True),
    # A SECOND, UNSEEN PAIR - the generality test. Nothing here is measured against it: no frozen placement, no
    # stored field, no hand-tuned roll. It gets the pipeline's own defaults, so the result says what the fit does
    # for a new mesh - the question `Swat_Gloves` cannot answer after this many builds of hand-tuning. 522 verts
    # and 1,036 tris in the master, i.e. a PAIR, so the budget is per pair like the Swat gloves.
    #
    # `glove_fingers` is on because this pair is authored 22-91 mm SHORT of the hand (measured on the markers), so
    # the fit leaves the body's fingertips outside the cloth and the poke-through gate fails at 1.71 % against a
    # 1.0 % limit. That pass slides each finger's cloth along that finger only, fading to zero at the knuckle, so
    # the palm, cuff and back of the hand do not move. It is a property of the SOURCE, not tuning of the result.
    "Fire_Mans_Gloves": dict(slot="Hands", openings="none",  # pinned, not measured under the 2026-10-25 rule
                             median_allowed_m=0.060, shell_clear=False, poly_budget=1000,
                             fit_method={"M": ("bodyshell", ""), "F": ("bodyshell", "")},
                             glove_conform=True, source_method=False, glove_fingers=False, glove_slide=True,
                             # ONE INITIAL PLACEMENT, THEN EYES. `glove_placer="frames"` places each shell by
                             # matching an orthonormal frame built the same way on the glove and on the hand's
                             # bones: thumb side decides the hand, one rotation decides the pose, the hand's own
                             # middle finger decides the size, the cuff lands on the wrist. There is no roll
                             # sweep, no interpenetration score, no swap and no mirror - those are the four
                             # heuristics that each measured flat or wrong and are being removed.
                             glove_placer="frames", glove_register=True,
                        glove_xform="0.4; 140,-11,55; 0.68,0.01,1.14; 140,11,-55; -0.71,0.01,1.14",
                        glove_standoff=0.006, glove_max_move=0.028, glove_register_gain=0.5, glove_girth=1.0),
    # -----------------------------------------------------------------------------------------------------------
    # NEW SOURCES, 2026-10-25, added by hand to `Clothes Source` in build218.blend. Six imported shells (one
    # material, 2048 packed images, no rig), so they take the ordinary retopo -> re-UV -> bake -> pad -> cut
    # chain, not the hand-rebuild route.
    #
    # MEASURED ORIENTATION/SCALE/POSITION (artifacts/new-sources-218/REPORT.md) against the Police controls in
    # the same blend: all six have location (0,0,0), rotation 0 and scale 1, and their bbox centre is the world
    # origin, exactly like Police_Shirt / Police_Pants whose MESH data is centred and whose OBJECT sits at
    # +0.4787 m / +0.2599 m in X. No rotation or scale defect was measured; the odd proportions in the brief
    # are in the authored GEOMETRY, not in the object transform. Do not "fix" them here.
    #
    # 1000 QUADS FOR ALL SIX: the repo's shirt target is 1000-1500 (never 500), and the Chest/Legs slot defaults
    # are both 1000. `drop_invented` is AUTO True on all six (non-legwear): the remesher invents membranes across
    # the openings (measured on Police_Shirt), and every row below removes them rather than reporting only.
    #
    # EVERY FITTING FIELD IS COPIED FROM THE CLOSEST EXISTING ROW AND IS UNTESTED. This run stops at `cut`; the
    # copy only records where the fit would start from. The measured per-garment knobs of the Police rows
    # (`hem_to_waist`, `hem_blend_below`, `hem_island`, `place_lift_m`) are deliberately NOT copied, because each
    # is a number measured on the Police mesh and would reshape an unmeasured import with someone else's number.
    # `set_name` is left to the default ("General"): none of these names carries a maker prefix.
    # `conform=True` is NOT copied: selfcheck.py requires every conforming row to be listed in CONFORM_EXTRAS,
    # and this task's only permitted edit is appending these six rows, so the six rows leave conform at the
    # slot default (False) instead of shipping a registry that fails its own self-check.
    # MEASURED FIT, 2026-10-25 (artifacts/fit-new6/lab231): four configs per garment, winner by checks -> inside
    # -> score -> folds. `conform=True` on all six is the one change every winner shares; the two shirts also
    # take `shaped=True` because the White_Shirt best flag set (run with the final fit) is gated on it. The
    # trousers keep `pants=False` (the shape you would not measure on a 2x-scale import); Leather takes
    # `pants=True` + `place_lift_m=0.03` (the Police_Pants rise), which scored best of its four configs.
    "Button_Up_Shirt": dict(slot="Chest", poly_budget=1000,
                            conform=True, shaped=True,
                            # fit_method: both bodies are the posed fit adopted in BODY_PINS.
                            # build308 (M) / build309 (F), artifacts/posedshirts/v2; the posed fitter
                            # itself normalises weights, so staging copies them verbatim.
                            fit_method={"M": ("posed", ""), "F": ("posed", "")},
                            # strip_fins auto True: 4 remesh fins, 2 collapsible, none changes an opening loop (nearest rim 9.61 mm)
                            # fit_args: build 233 (its derived good build) ran the White_Shirt best set -
                            # artifacts/sleeve-waist/REPORT §3 passes the same flags to the all-six fit.
                            fit_args=WHITE_SHIRT_BEST_FIT_ARGS,
                            source_clean="rips"),  # DIFFERS: auto's stage value is "rips" (1 rip loop), but the registry default would become False and make retopo reuse STALE
    "Long_shirt":      dict(slot="Chest", poly_budget=1000,
                            conform=True, shaped=True,
                            size_from="openings",  # DIFFERS: auto "" (male collar x1.162 within 0.30 of bbox x1.457); pin keeps openings sizing
                            sleeve_drop_measured="centre",
                            # fit_method: cloth-drape v2 adopted in BODY_PINS. build314 (M) / build315 (F),
                            # artifacts/shirtdrape3; args are each stage.json fit_command minus the
                            # blend/outdir/item/race/output paths. Staging cleans deform-only groups,
                            # drops PIN, flood-fills zero sums + normalises, copies shading.
                            fit_method={"M": ("drape", "--preset shirt --variant A --placement v3 --v3-seat top --scale-basis collar"),
                                        "F": ("drape", "--preset shirt --variant A --placement v3 --v3-seat top --scale 1.1208")},
                            # LONG SLEEVES, MEASURED (artifacts/long-sleeves/lab/LAB.csv). The rigid path
                            # cannot fit this source: it runs after the conform has flattened the thin
                            # sleeve (cuff r 0.0346 -> 0.0103 m) and keeps only 2 bands (42.7 deg kink).
                            # `arm` place the sleeve before the conform: 20/22 vs 19/20, cuff -> wrist
                            # 0.004/0.020 m (base 0.30/0.45), male arm coverage 86.2% (base 15.0%).
                            # REMAINING: female arm coverage 7.5% (base 10.0%) - her thin sleeve is not
                            # carried outside the arm by this path; the F stand-off is the baseline's own
                            # failure. Reported as USABLE WITH ISSUES in the long-sleeves report.
                            sleeve_fit="arm",
                            # fit_args: build 240 shipped with the best set - artifacts/long-sleeves/make_lab.py
                            # BEST, and jacket-sleeve-2 §8 re-ran the build-240 spec with those flags.
                            fit_args=WHITE_SHIRT_BEST_FIT_ARGS,
                            source_clean="rips"),  # DIFFERS: auto False (0 rips, inert); pin keeps the rips clean explicit
    "Singlet_Shirt":   dict(slot="Chest", poly_budget=1000,
                            openings="singlet",  # a tank top's armholes are not a shirt's cuffs
                            conform=True, shaped=False,
                            # fit_method: build316 (M) is the cloth-drape adopted in BODY_PINS
                            # (artifacts/shirtdrape3); build311 (F) is the posed fit
                            # (artifacts/posedshirts/v2). The drape stage cleans deform-only groups,
                            # drops PIN, flood-fills zero sums + normalises, copies shading; the posed
                            # fit already normalises its own weights, so staging copies them verbatim.
                            fit_method={"M": ("drape", "--preset shirt --variant A --placement v3 --v3-seat top --scale-basis median"),
                                        "F": ("posed", "")},
                            # fit_args: build 233 (its derived good build) ran the White_Shirt best set -
                            # artifacts/sleeve-waist/REPORT §3.
                            fit_args=WHITE_SHIRT_BEST_FIT_ARGS,
                            source_clean="rips"),  # DIFFERS: auto False (0 rips, inert); pin keeps the rips clean explicit
    # SHORTS ARE TROUSERS, NOT SHIRTS. The row carried the SHIRT best-fit string as `fit_args`; those
    # flags are all gated on `shaped`, so the only live one was `--conform-iterations 24`, and 24
    # iterations of the conform family collapsed the two leg tubes toward the crotch (hem circularity
    # 0.53-0.65, radial stretch 5.2-6.6, anisotropy 2.5-4.1). The fix is the long-pants behaviour the
    # architect accepted: `pants=True` (the conform's boundary protection), the default 8 iterations,
    # and NO shirt string. `trouser_cuff_anchor` is deliberately absent: a short's hem belongs mid-thigh,
    # not on the ankle.
    "Denim_Shorts":    dict(slot="Legs", poly_budget=1000,
                            drop_invented=True,  # DIFFERS: auto False (legwear); pin keeps the shipped cut
                            conform=True, pants=True,
                            trouser_cuff_anchor="round",
                            # size_from auto "openings": male x0.684 / female x0.596 vs bbox x1.120 (0.436/0.524 > 0.30)
                            # strip_fins auto True: 2 collapsible fins, none changes an opening loop (nearest rim 29.93 mm); the thigh scuff is authored
                            source_clean="rips"),  # DIFFERS: auto False (0 rips, inert); pin keeps the rips clean explicit
    "Gym_Shorts":      dict(slot="Legs", poly_budget=1000,
                            drop_invented=True,  # DIFFERS: auto False (legwear); pin keeps the shipped cut
                            conform=True, pants=True,
                            trouser_cuff_anchor="round",
                            # NO place_lift: 0.10 was measured with the shirt-args skirt fit, and it
                            # put the waistband 151 mm above the hip on the male once the shorts took
                            # the trouser behaviour. The trouser placer's own seat is the body's waist.
                            # size_from auto "openings": male x0.708 / female x0.617 vs bbox x1.187 (0.479/0.570 > 0.30)
                            # strip_fins auto True: 6 collapsible fins, none changes an opening loop (nearest rim 261.88 mm); the black crotch fin
                            source_clean="rips"),  # DIFFERS: auto False (0 rips, inert); pin keeps the rips clean explicit
    "Leather_Pants":   dict(slot="Legs", poly_budget=1000,
                            drop_invented=True,  # DIFFERS: auto False (legwear); pin keeps the shipped cut
                            conform=True, pants=True, place_lift_m=0.03,
                            trouser_cuff_anchor="ankle",
                            # NO shirt `fit_args`: they were the White_Shirt best set, and the only live
                            # flag on a non-shaped row is `--conform-iterations 24`. A trouser takes the
                            # trouser behaviour the architect accepted (default 8 iterations, pants=True).
                            source_clean="rips"),  # DIFFERS: auto's stage value is "rips" (2 rip loops), but the registry default would become False and make retopo reuse STALE
    # -----------------------------------------------------------------------------------------------------------
    # NEW SOURCES 18, 2026-10-25, added by hand to `Clothes Source` in build218.blend: five glove pairs, five
    # footwear pairs, two trousers, six jackets. Measured (read-only) in `artifacts/new-sources-18/REPORT.md`:
    # every one has location (0,0,0), rotation 0 and scale 1, one material, and lives under `Clothes Source/<set>`;
    # the bbox centre is the world origin. The normalised ~0.95 m largest side is the AUTHORED size and is left
    # alone (the fit's opening-based sizing is a later stage).
    #
    # `source_clean` IS NOW AUTO where the rule reproduces the shipped "rips": every loop measured is either an
    # authored aperture or a decorative rim above the 10 mm rip threshold, and the rule returns "rips" only where
    # at least one rip exists. Rows the rule resolves to False (0 rips / 0 loops, inert) still pin "rips".
    # `drop_invented` is AUTO True on this non-legwear block: the remesher invents membranes across apertures
    # (measured on Police_Shirt and the six 2026-10-25 sources); the cut removes them rather than only reporting.
    # `source_method=False` on the five gloves: the Hands slot otherwise defaults to a per-body hand REBUILD.
    # These are imported pairs and the brief is explicit that the source must go through the ordinary chain.
    # Every fitting field is copied from the closest existing row and is UNTESTED - this task stops at `cut`.
    # No new row is added to EquipClothesOnUmaBody.py's PLACERS yet, so `registry invents no extra items` fails
    # by design until the fit is authorised.
    # -----------------------------------------------------------------------------------------------------------
    # gloves (pair). Budget 1000: the two existing glove rows both use 1000, so this is not a reduction.
    # Measured wrists: 4 of 5 sources are CLOSED shells (0 boundary loops) - Black_Tactical 0, Brown_Leather 0,
    # Rubber 0, Surgical 0 - so their wrists can only come from `cut`'s open_cuffs fallback. Boxing has 4 loops
    # (r 143.4-144.0 mm at z_frac 0.041/0.282), all on the two 61-vert THUMB tubes, not on the 335/333-vert hand
    # shells, so the classifier rejects them as wrists.
    "Black_Tactical_Gloves": dict(slot="Hands", poly_budget=1000, source_method=False,  # copied from Swat_Gloves, untested
                                  source_clean="rips", openings="gloves",  # DIFFERS: auto False (0 loops); pin keeps the rips clean explicit
                                  shell_clear=False, glove_conform=True,  # 0 loops: closed shell
                                  # ACCEPTED BODY-SHELL METHOD (artifacts/gloveshell2/REPORT.md):
                                  # the shape comes from the body's own hand, the look from this
                                  # build's own fitted authored glove.  The pipeline runs it last.
                                  fit_method={"M": ("bodyshell", ""), "F": ("bodyshell", "")}),
    "Brown_Leather_Gloves": dict(slot="Hands", poly_budget=1000, source_method=False,  # copied from Swat_Gloves, untested
                                 source_clean="rips", openings="gloves",  # DIFFERS: auto False (0 loops); pin keeps the rips clean explicit
                                 shell_clear=False, glove_conform=True,
                                 fit_method={"M": ("bodyshell", ""), "F": ("bodyshell", "")},
                                 # lab fit-new12: frames 19/20 vs legacy 18/20 (the only failure left is the
                                 # Female p95 0.0605 against 0.060); the frame match also halves the score.
                                 glove_placer="frames", glove_register=True,  # 0 loops: closed shell
                                 # build 242's remesh fused the pair into ONE island, both gloves on the left
                                 # hand; split per half -> build 260 22/22, pair on both hands M+F.
                                 remesh_split="x"),
    "Boxing_Gloves": dict(slot="Hands", poly_budget=1000, source_method=False,  # copied from Swat_Gloves, untested
                          source_clean="rips", openings="gloves",  # DIFFERS: auto False (0 rips, inert); pin keeps the rips clean explicit
                          shell_clear=False, glove_conform=True),  # 4 loops, all thumb tubes
    "Rubber_Gloves": dict(slot="Hands", poly_budget=1000, source_method=False,  # copied from Swat_Gloves, untested
                          source_clean="rips", openings="gloves",  # DIFFERS: auto False (0 loops); pin keeps the rips clean explicit
                          shell_clear=False, glove_conform=True,
                          fit_method={"M": ("bodyshell", ""), "F": ("bodyshell", "")},
                          # lab fit-new12: both 20/20, frames wins on score (118/135 vs 142/163) and folds
                          # (250/243 vs 295/270).
                          glove_placer="frames", glove_register=True),  # 0 loops: closed shell
    "Surgical_Gloves": dict(slot="Hands", poly_budget=1000, source_method=False,  # copied from Swat_Gloves, untested
                            source_clean="rips", openings="gloves",  # DIFFERS: auto False (0 loops); pin keeps the rips clean explicit
                            shell_clear=False, glove_conform=True,
                            fit_method={"M": ("bodyshell", ""), "F": ("bodyshell", "")},
                            # MEASURED 2026-10-26: the source's two hand islands (388 v / 387 v) are only
                            # 2.49 mm apart at centre X, and at 1000 quads with `--symmetry X` Quad Remesher
                            # bridged them into ONE 751-vert island spanning -0.4754..0.4754 plus a 17-vert
                            # centre scrap. The fit then wore the whole pair on one hand. Opt this row into
                            # the half-at-a-time remesh; every other glove already comes back 2 islands.
                            remesh_split="x"),  # 0 loops: closed shell
    # footwear (pair). Budget 500: the existing boot rows use 500, so it IS lower than 1000 and is used here.
    # Measured ankles: canvas 141.21/141.53 mm zhi 1.000/0.999; dress 99.80/159.30 zhi 0.999/1.000; joggers
    # 47.59/48.79 zhi 0.565/0.564; cowboy 134.22/145.65 zhi 0.984/0.989.
    "Black_Canvas_Shoes": dict(slot="Feet", poly_budget=500,  # copied from Swat Boots, untested
                               source_clean="rips", openings="footwear",  # DIFFERS: auto False (0 rips, inert); pin keeps the rips clean explicit
                               fit_method={"M": ("shoe_rigid", ""), "F": ("shoe_rigid", "")},
                               shoe_scale=dict(ease=1.06, widen=True, cap=1.08, collar=True,
                                               cover=False, enclose=False),
                               # SECOND PASS: the uniform rail read worse than shipped (GOOD -> GOOD on the
                               # scorecard but p95 66.5/64.2 -> 73.4/71.6 and sole 86/81 -> 110/108 mm), so
                               # the old plan-separate row is restored exactly from `1ab6548cc^`.
                               boot_fit=dict(plan_separate=True, height_follow="length", shaft_gain=0.0)),
    "Black_Dress_Shoes": dict(slot="Feet", poly_budget=500,  # copied from Swat Boots, untested
                              source_clean="rips", openings="footwear",  # DIFFERS: auto False (0 rips, inert); pin keeps the rips clean explicit
                              fit_method={"M": ("shoe_rigid", ""), "F": ("shoe_rigid", "")},
                              shoe_scale=dict(ease=1.06, widen=True, cap=1.08, collar=True,
                                         cover=False, enclose=False),
                         # SECOND PASS: kept new. It is the ONE shoe whose verdict improves (BAD -> CLOSE,
                         # foot/hand coverage 56.8/57.1 %) - shipped left the instep and side of the foot
                         # uncovered. The shoe is bulkier and crumplier; the trade is coverage over shape.
                         boot_fit=dict(plan_separate=False, shaft_gain=0.0,
                                       cover_faces=True)),
    # A flip-flop has no ankle aperture. Measured: one 11.75 mm loop at z_frac 0.238 (a strap/plug rim, and it
    # fails the z_hi >= 0.35 top test too). `none` means no gate, which is the correct expectation here.
    "Black_Thongs": dict(slot="Feet", poly_budget=500,  # copied from Swat Boots, untested
                         source_clean="rips", openings="none",  # DIFFERS: auto False (0 loops); pin keeps the rips clean explicit
                         fit_method={"M": ("shoe_rigid", ""), "F": ("shoe_rigid", "")},
                         # OPT-IN strap repair: the rigid placement fits the sole, but the authored
                         # thong band is built for a lower instep and ends up wholly inside the UMA
                         # foot (measured build 399: 970/970 strap vertices inside, median -21.9 mm).
                         # THONGSTRAP3: the band is 3.1x too low to be lifted into shape, so "yband"
                         # DELETES it and builds a clean swept Y-strap per foot (toe post -> junction
                         # over the instep -> both sole edges); the sole is rigid.
                         strap_conform="yband",
                         # A sandal has no collar: the highest "boundary" is the sole rim, not a shaft.
                         shoe_scale=dict(ease=1.06, widen=False, cap=1.08, collar=False,
                                         cover=False, enclose=False),
                         # SECOND PASS: restored. Both bodies were BAD before and after, and the uniform
                         # rail was worse on the numbers (p95 60.7/59.8 -> 63.5/59.7 M, 30.1/31.6 -> 33.9/58.4 F;
                         # sole 16.5/16.9 -> 23.8/24.1). Old row exactly from `1ab6548cc^`.
                         boot_fit=dict(plan_separate=True, height_follow="length", shaft_gain=0.0,
                                       rim_smooth=0)),
    # Running SHOES, not trousers (user confirmed): they live in `Clothes Source/Shoes`. The two loops are the
    # only apertures, 47.59/48.79 mm, one per foot. 500 quads lost the HEEL COLLAR: measured on build 235's
    # Red_Joggers_500 (`retopo-build235/work`), source top is 6 vertices at z 0.2092, y 0.1414-0.1443, x
    # +/-0.2161 and the retopo tops out at z 0.1840 (25.2 mm, 6.0% of the 0.4175 height) while zmin is identical
    # (-0.2083) - the sole and toe are kept, the upright collar is flattened by the retopo. 1000 is the existing
    # gloves/pants/jacket value; the boot rows' 500 is the budget that lost it.
    "Red_Joggers": dict(slot="Feet", poly_budget=1000,
                        source_clean="rips", openings="footwear",  # DIFFERS: auto False (0 rips, inert); pin keeps the rips clean explicit
                        fit_method={"M": ("shoe_rigid", ""), "F": ("shoe_rigid", "")},
                        shoe_scale=dict(ease=1.06, widen=True, cap=1.08, collar=True,
                                        cover=False, enclose=False),
                        # SECOND PASS: restored. Both bodies stay BAD (ship and new), the render of the
                        # uniform shoe is visibly larger with the instep still showing, and the M p95
                        # 86.0/83.0 -> 70.6/66.3 is the only number that improves. Old row exactly from
                        # `1ab6548cc^`.
                        boot_fit=dict(plan_separate=True, height_follow="length", shaft_gain=0.0,
                                      cover_faces=True)),
    "Brown_Cowboy_Boots": dict(slot="Feet", poly_budget=500,  # copied from Swat Boots, untested
                               source_clean="rips", openings="footwear",  # DIFFERS: auto False (0 rips, inert); pin keeps the rips clean explicit
                               fit_method={"M": ("shoe_rigid", ""), "F": ("shoe_rigid", "")},
                               shoe_scale=dict(ease=1.03, widen=True, cap=1.08, collar=True,
                                               cover=True, enclose=False),
                               # SECOND PASS: restored. Shipped was GOOD on both bodies and the uniform
                               # rail took both to BAD (skin outside the surface, 20.6/23.1 mm). Old row
                               # exactly from `1ab6548cc^`.
                               boot_fit=dict(plan_separate=True, height_follow="length")),
    # trousers. Budget 1000 (Legs slot default; the pants rows use 1000).
    "Hi_Vis_Pants": dict(slot="Legs", poly_budget=1000,  # copied from Leather_Pants, untested
                         drop_invented=True,  # DIFFERS: auto False (legwear); pin keeps the shipped cut
                         source_clean="rips", openings="legwear",  # DIFFERS: auto "all" (4 rips, missing waist/leg/leg); pin keeps the shipped rips clean
                         # basecolor_guard auto True: 5.66% wrong-surface hits in the 5.0-6.5% band (blotched the hi-vis)
                         conform=True,
                         trouser_cuff_anchor="ankle"),  # 1 loop: a 3.83 mm rip
    "Suit_Pants": dict(slot="Legs", poly_budget=1000,  # copied from Leather_Pants, untested
                       drop_invented=True,  # DIFFERS: auto False (legwear); pin keeps the shipped cut
                       source_clean="rips", openings="legwear",  # DIFFERS: auto False (0 rips, inert); pin keeps the rips clean explicit
                       # lab fit-new12: place_lift 0.03 is 20/20 with 0 inside; base was 19/20 (Male 5
                       # face centres through, deepest 0.0237 > 0.020).
                       conform=True, place_lift_m=0.03,
                       trouser_cuff_anchor="ankle"),  # waist + 2 legs
    # jackets. Chest is the registry's only upper-body layer: SLOT_DEFAULTS has no outer-layer slot
    # (Helmet/Chest/Legs/Feet/Hands/Cape/Underwear), so a jacket is a Chest item and the `jacket` openings kind
    # is the only thing that distinguishes it from a shirt. Budget 1000 (Chest default).
    "Brown_Leather_Jacket": dict(slot="Chest", poly_budget=1000,  # copied from Button_Up_Shirt, untested
                                 source_clean="rips", openings="jacket",  # DIFFERS: auto False (0 loops); pin keeps the rips clean explicit
                                 # fit_method: cloth-drape v3 adopted in BODY_PINS - build320 (M,
                                 # v3/shoulder/yoke) and build321 (F, v3/shoulder/top) from
                                 # artifacts/jacketdrape3. Stage: deform-only groups, drop PIN,
                                 # flood-fill zero sums + normalise, copy shading/custom normals.
                                 fit_method={"M": ("drape", "--variant v3 --placement v3 --scale-basis shoulder --v3-seat yoke --depth-fit --seat-mode radial --seat-cut 0.65 --seat-iters 3 --seat-blend 0.45 --seat-clearance 0.018 --pre-clear 0.004 --pre-settle 15 --cuff-reach 0.35 --cuff-target 1.10 --cuff-rule auto --front-pin keep --front-pin-stiffness 1.0 --front-pin-lower 0.30 --front-pin-width 0.06 --conform --conform-limit 0.040 --conform-target 0.028 --conform-step 0.012 --conform-max 0.050 --conform-rounds 5"),
                                             "F": ("drape", "--variant v3 --placement v3 --scale-basis shoulder --v3-seat top --depth-fit --seat-mode radial --seat-cut 0.65 --seat-iters 3 --seat-blend 0.45 --seat-clearance 0.018 --pre-clear 0.004 --pre-settle 15 --cuff-reach 0.35 --cuff-target 1.10 --cuff-rule auto --front-pin keep --front-pin-stiffness 1.0 --front-pin-lower 0.30 --front-pin-width 0.06 --conform --conform-limit 0.040 --conform-target 0.028 --conform-step 0.012 --conform-max 0.050 --conform-rounds 5")},
                                 # lab jacket-adopt: committed path 19/22, inside 3/6 > 0+5 on F; the targeted
                                 # point clearance makes it 20/22, inside 0/0, visible 71.2/65.0 %.
                                 # fit_args: build 253 shipped with the White_Shirt best set -
                                 # artifacts/jacket-adopt/lab/configs.json flags=BEST.
                                 fit_args=WHITE_SHIRT_BEST_FIT_ARGS,
                                 sleeve_fit="jacket", jacket_point_clear="normal"),  # 0 loops: closed
    "Denim_Jacket": dict(slot="Chest", poly_budget=1000,  # copied from Button_Up_Shirt, untested
                         source_clean="rips", openings="jacket",  # DIFFERS: auto's stage value is "rips" (2 rip loops), but the registry default would become False and make retopo reuse STALE
                         # fit_method: both bodies are cloth-drape v4b. F is build328 (artifacts/jacketdrape4);
                         # M is the adopted drape seed 06 (artifacts/drapeseed, artifacts/seedadopt): the v4
                         # recipe on build271's assembled blend after a +0.010 deg rotation about world x.
                         # The input is chaotic, so the pivot is the recorded one, not a re-derived value.
                         fit_method={"F": ("drape", "--variant v4b --placement v3 --scale-basis auto --v3-seat auto --depth-fit --seat-mode radial --seat-cut 0.65 --seat-iters 3 --seat-blend 0.45 --seat-clearance 0.018 --pre-clear 0.004 --pre-settle 15 --cuff-reach 0.35 --cuff-target 1.10 --cuff-rule auto --front-pin keep --front-pin-stiffness 1.0 --front-pin-lower 0.30 --front-pin-width 0.06 --conform --conform-limit 0.040 --conform-target 0.028 --conform-step 0.012 --conform-max 0.050 --conform-rounds 5 --clearance-last"),
                                     "M": ("drape", "--variant v4b --placement v3 --scale-basis auto --v3-seat auto --depth-fit --seat-mode radial --seat-cut 0.65 --seat-iters 3 --seat-blend 0.45 --seat-clearance 0.018 --pre-clear 0.004 --pre-settle 15 --cuff-reach 0.35 --cuff-target 1.10 --cuff-rule auto --front-pin keep --front-pin-stiffness 1.0 --front-pin-lower 0.30 --front-pin-width 0.06 --conform --conform-limit 0.040 --conform-target 0.028 --conform-step 0.012 --conform-max 0.050 --conform-rounds 5 --clearance-last --pre-clear 0 --input-xform=rot_x_deg=0.01;pivot=-0.016425728797912598,-0.043813787400722504,1.073248028755188")},
                         # lab jacket-adopt: committed path 18/22, inside 12/2 > 0+5 on M; the targeted point
                         # clearance makes it 20/22, inside 2/0, visible 76.2/70.0 % (authored ring map:
                         # 19/22, inside 11/2, visible 67.5/61.2 - rejected, worse on both gates).
                         # fit_args: build 253 shipped with the White_Shirt best set -
                         # artifacts/jacket-adopt/lab/configs.json flags=BEST.
                         fit_args=WHITE_SHIRT_BEST_FIT_ARGS,
                         strip_fins=False,  # DIFFERS: auto True (4 collapsible fins, nearest rim 21.55 mm); pin keeps build 266's shipped no-strip (the thigh scuff is authored)
                         sleeve_zip={"M": SLEEVE_ZIP_DENIM_M, "F": sleeve_zip_rows()["F"]},
                         sleeve_fit="jacket", jacket_point_clear="normal"),  # front loop only, no cuffs
    "Fur_Rimmed_Jacket": dict(slot="Chest", poly_budget=1000,  # copied from Button_Up_Shirt, untested
                              source_clean="rips", openings="jacket",  # DIFFERS: auto's stage value is "rips" (2 rip loops), but the registry default would become False and make retopo reuse STALE
                              # fit_method: `template`. Both bodies wear Brown_Leather_Jacket's fitted,
                              # weighted build-347 cell, dressed in Fur's authored atlas: the T5 chain
                              # (rims -> wrist cuffs -> FurUV -> olive tile -> clearance -> sliver pushes
                              # -> open collar -> dense push -> weight-defect fix) rebuilt from pinned
                              # inputs. Neither an artifact path nor a t5_* output is read.
                              fit_method={"F": ("template", ""), "M": ("template", "")},
                              template_source={"M": ("Brown_Leather_Jacket", 347),
                                               "F": ("Brown_Leather_Jacket", 347)},
                              # lab jacket-sleeve-2: 19/22, inside 5/6 <= 3/1+5, visible 75.0/73.8 %.
                              # fit_args: build 250 shipped with the White_Shirt best set -
                              # artifacts/jacket-sleeve-2/diag.ps1 $flags, build250 report signature.
                              # The equip pass is only the layout template now; the template method
                              # replaces the object on both bodies, so the drape-era flags (and their
                              # neck-levelling guard) are not part of this recipe.
                              fit_args="",
                                                             sleeve_fit="jacket"),  # collar only
    "Hi_Vis_Jacket": dict(slot="Chest", poly_budget=1000,  # copied from Button_Up_Shirt, untested
                          source_clean="rips", openings="jacket",  # DIFFERS: auto False (0 rips, inert); pin keeps the rips clean explicit
                          # fit_method: cloth-drape adopted in BODY_PINS - build326 (M, v4c1) and
                          # build325 (F, v3) from artifacts/jacketdrape3/4. Stage: deform-only groups,
                          # drop PIN, flood-fill zero sums + normalise, copy shading/custom normals.
                          fit_method={"M": ("drape", "--variant v4c1 --placement v3 --scale-basis auto --v3-seat auto --depth-fit --seat-mode radial --seat-cut 0.65 --seat-iters 3 --seat-blend 0.45 --seat-clearance 0.018 --pre-clear 0.004 --pre-settle 15 --cuff-reach 0.35 --cuff-target 1.10 --cuff-rule auto --front-pin keep --front-pin-stiffness 1.0 --front-pin-lower 0.30 --front-pin-width 0.06 --conform --conform-limit 0.040 --conform-target 0.028 --conform-step 0.012 --conform-max 0.050 --conform-rounds 5 --clearance-last --post-sim-hem --cuff-reach 0"),
                                      "F": ("drape", "--variant v3 --placement v3 --scale-basis auto --v3-seat auto --depth-fit --seat-mode radial --seat-cut 0.65 --seat-iters 3 --seat-blend 0.45 --seat-clearance 0.018 --pre-clear 0.004 --pre-settle 15 --cuff-reach 0.35 --cuff-target 1.10 --cuff-rule auto --front-pin keep --front-pin-stiffness 1.0 --front-pin-lower 0.30 --front-pin-width 0.06 --conform --conform-limit 0.040 --conform-target 0.028 --conform-step 0.012 --conform-max 0.050 --conform-rounds 5")},
                          # lab jacket-adopt: committed path 20/22, inside 6/2 > 0+5 on M; the targeted point
                          # clearance makes it 20/22, inside 0/0, visible 63.8/62.5 %.
                          # fit_args: build 253 shipped with the White_Shirt best set -
                          # artifacts/jacket-adopt/lab/configs.json flags=BEST.
                          fit_args=WHITE_SHIRT_BEST_FIT_ARGS,
                          sleeve_zip=sleeve_zip_rows(),
                           sleeve_fit="jacket", jacket_point_clear="normal"),  # hem+collar+2 cuffs
    "High_Collared_Jacket": dict(slot="Chest", poly_budget=1000,  # copied from Button_Up_Shirt, untested
                                  source_clean="rips", openings="jacket",  # DIFFERS: auto False (0 rips, inert); pin keeps the rips clean explicit
                                  # fit_method: cloth-drape adopted in BODY_PINS - build324 (F, v3) and
                                  # build327 (M, v4c2) from artifacts/jacketdrape3/4. Stage: deform-only
                                  # groups, drop PIN, flood-fill zero sums + normalise, copy shading.
                                  fit_method={"F": ("drape", "--variant v3 --placement v3 --scale-basis auto --v3-seat auto --depth-fit --seat-mode radial --seat-cut 0.65 --seat-iters 3 --seat-blend 0.45 --seat-clearance 0.018 --pre-clear 0.004 --pre-settle 15 --cuff-reach 0.35 --cuff-target 1.10 --cuff-rule auto --front-pin keep --front-pin-stiffness 1.0 --front-pin-lower 0.30 --front-pin-width 0.06 --conform --conform-limit 0.040 --conform-target 0.028 --conform-step 0.012 --conform-max 0.050 --conform-rounds 5"),
                                              "M": ("drape", "--variant v4c2 --placement v3 --scale-basis auto --v3-seat auto --depth-fit --seat-mode radial --seat-cut 0.65 --seat-iters 3 --seat-blend 0.45 --seat-clearance 0.018 --pre-clear 0.004 --pre-settle 15 --cuff-reach 0.35 --cuff-target 1.10 --cuff-rule auto --front-pin keep --front-pin-stiffness 1.0 --front-pin-lower 0.30 --front-pin-width 0.06 --conform --conform-limit 0.040 --conform-target 0.028 --conform-step 0.012 --conform-max 0.050 --conform-rounds 5 --clearance-last --cuff-target 1.02 --no-cuff-shorten")},
                                  # lab jacket-sleeve-2: 20/22, inside 7/0 <= 2/0+5, visible 71.2/68.8 %.
                                  # fit_args: build 250 shipped with the White_Shirt best set -
                                  # artifacts/jacket-sleeve-2/diag.ps1 $flags, build250 report signature.
                                  fit_args=WHITE_SHIRT_BEST_FIT_ARGS,
                                  sleeve_zip=sleeve_zip_rows(),
                                   sleeve_fit="jacket"),  # hem+collar+2 cuffs
    "Plaid_Jacket": dict(slot="Chest", poly_budget=1000,  # copied from Button_Up_Shirt, untested
                         source_clean="rips", openings="jacket",  # DIFFERS: auto's stage value is "rips" (1 rip loop), but the registry default would become False and make retopo reuse STALE
                         # fit_method: cloth-drape v3 adopted in BODY_PINS - build322 (M) / build323 (F),
                         # artifacts/jacketdrape3. Stage: deform-only groups, drop PIN, flood-fill zero
                         # sums + normalise, copy shading/custom normals.
                         fit_method={"M": ("drape", "--variant v3 --placement v3 --scale-basis auto --v3-seat auto --depth-fit --seat-mode radial --seat-cut 0.65 --seat-iters 3 --seat-blend 0.45 --seat-clearance 0.018 --pre-clear 0.004 --pre-settle 15 --cuff-reach 0.35 --cuff-target 1.10 --cuff-rule auto --front-pin keep --front-pin-stiffness 1.0 --front-pin-lower 0.30 --front-pin-width 0.06 --conform --conform-limit 0.040 --conform-target 0.028 --conform-step 0.012 --conform-max 0.050 --conform-rounds 5"),
                                     "F": ("drape", "--variant v3 --placement v3 --scale-basis auto --v3-seat auto --depth-fit --seat-mode radial --seat-cut 0.65 --seat-iters 3 --seat-blend 0.45 --seat-clearance 0.018 --pre-clear 0.004 --pre-settle 15 --cuff-reach 0.35 --cuff-target 1.10 --cuff-rule auto --front-pin keep --front-pin-stiffness 1.0 --front-pin-lower 0.30 --front-pin-width 0.06 --conform --conform-limit 0.040 --conform-target 0.028 --conform-step 0.012 --conform-max 0.050 --conform-rounds 5")},
                         # lab jacket-sleeve-2: 20/22, inside 5/7 <= 0/2+5, visible 68.8/76.2 %.
                         # fit_args: build 250 shipped with the White_Shirt best set -
                         # artifacts/jacket-sleeve-2/diag.ps1 $flags, build250 report signature.
                         fit_args=WHITE_SHIRT_BEST_FIT_ARGS,
                         sleeve_zip=sleeve_zip_rows(),
                          sleeve_fit="jacket"),  # front loop + 2 cuffs
}

# Fields a caller may override per run without editing this file.
OVERRIDABLE = ("median_allowed_m", "poly_budget", "skip_retopo", "requires_aperture",
               "jacket_ring_map", "jacket_point_clear", "fit_args")

# THE SWITCHES THAT NOW HAVE A MEASURED AUTO DEFAULT (phase 2b). A row that DECLARES one keeps it -
# `resolve()` records which keys the row itself wrote in `explicit_switches`, so the pipeline can print
# SWITCH_HAND and never overwrite it. A row that does not declare one is decided at the stage that uses
# the switch (`switch_auto.decide`), not here: `items.py` has no mesh and no bake.
AUTO_SWITCHES = ("drop_invented", "source_clean", "size_from", "strip_fins", "basecolor_guard")
# Today's behaviour for a row that sets nothing. The stage keeps this value when the measurement says
# the switch would be inert (it cannot change the mesh) or when the stage has no measurement yet.
OLD_SWITCH_DEFAULT = {"drop_invented": False, "source_clean": False, "size_from": "",
                      "strip_fins": False, "basecolor_guard": False}


class ItemError(Exception):
    """A row is missing, incomplete, or self-contradictory. Raised before any Blender work starts."""


def slug(source_object):
    """Artifact directory name for an item. The ONE place the third naming scheme is derived.

    It cannot be a generic rule - the existing artifacts are named after the garment NOUN ("baked-helmet"),
    and the shipped `Slug` in run_swat_build.ps1 hard-codes `^\\s*Swat\\s+`, which silently does nothing for any
    other item. So: strip a leading maker word if the item has one, otherwise use the whole name.
    """
    bare = source_object.strip()
    for prefix in ("Swat ", "Camo "):
        if bare.lower().startswith(prefix.lower()):
            bare = bare[len(prefix):]
            break
    return "".join(ch if ch.isalnum() else "-" for ch in bare.lower()).strip("-")


def resolve(source_object, overrides=None):
    """Merge slot defaults, the item row and any per-run overrides into one complete row.

    Raises ItemError with a message a human can act on: what is missing, and what the alternatives are.
    """
    row = ITEMS.get(source_object)
    if row is None and source_object in ALIASES:
        # The row is found under its old spelling; the requested name stays the item's name, so artifacts follow
        # whatever the blend calls the mesh today.
        row = ITEMS.get(ALIASES[source_object])
    if row is None:
        raise ItemError(
            "no registry row for %r. Add one to scripts/complete-asset/items.py:\n"
            "    %r: dict(slot=\"<wardrobe slot>\"),\n"
            "known items: %s" % (source_object, source_object, ", ".join(sorted(ITEMS))))
    slot = row.get("slot")
    if slot not in SLOT_DEFAULTS:
        raise ItemError("%r names wardrobe slot %r, which has no defaults. Known slots with defaults: %s"
                        % (source_object, slot, ", ".join(sorted(SLOT_DEFAULTS))))

    merged = dict(SLOT_DEFAULTS[slot])
    merged.update({k: v for k, v in row.items() if k != "slot"})
    merged["slot"] = slot
    # WHICH OF THE AUTO-DEFAULTED SWITCHES THIS ROW DECLARED ITSELF. Captured from the RAW row, before
    # any setdefault, because after the merge an explicit False and an absent key are identical - and
    # only the explicit one may override the stage's measured decision. A tuple of the keys present.
    merged["explicit_switches"] = dict((key, row[key]) for key in AUTO_SWITCHES if key in row)
    # THE APERTURES A GARMENT MUST STILL HAVE AFTER `cut`, as a KIND rather than a name. Defaulted from the
    # wardrobe slot so a new shirt or trouser row is gated without remembering the key; a tank top's armholes
    # are not a shirt's cuffs, so `Singlet_Shirt` overrides with `openings="singlet"`. `none` means no gate -
    # hats, boots, gloves and helmets keep their previous behaviour. The expected sets live in
    # `scripts/blender/garment_openings.py`.
    # Feet/Hands are gated by the paired rule added 2026-10-25 (`footwear`: one ankle per foot, `gloves`: one
    # wrist per hand). The four pre-existing Hands/Feet rows pin `openings="none"` in their own rows because
    # their cut output was never measured under the paired rule - a default must not silently re-gate them.
    merged.setdefault("openings", {"Chest": "shirt", "Legs": "legwear", "Feet": "footwear",
                                   "Hands": "gloves"}.get(slot, "none"))
    # A HANDS ITEM IS REAUTHORED FROM THE HAND BY DEFAULT. The imported glove cannot be fitted to this hand by
    # any placement: measured four ways (rigid placer, +45 deg roll, per-finger lengthening, and a by-eye hand
    # placement) it leaves 55-64 % of the hand skin outside the shell, because the authored fingers are 22-91 mm
    # short and spaced differently. So `Hands` defaults to the hand-rebuild source - generate the mesh from the
    # body, retopo it with knuckle loops, give it its own UV, and write the external-retexture kit. A row can
    # still opt out with `source_method=False` (use the imported mesh), which is what the pre-reauthor builds do.
    if merged.get("source_method") is None:
        merged["source_method"] = "hand-rebuild" if slot == "Hands" else False
    merged["source_object"] = source_object
    merged["item_name"] = merged.get("item_name") or (source_object + "_M")
    merged["slug"] = merged.get("slug") or slug(source_object)
    # The per-set sub-collection this item ships under. `set_name()` is the one default; a row overrides it.
    merged["set_name"] = merged.get("set_name") or set_name(source_object)
    for key in ("rotate_z", "shell_clear", "route_sleeves", "skip_retopo", "requires_aperture"):
        merged.setdefault(key, False)
    # `sleeve_fit` is a METHOD NAME, not a flag: False (the graded sleeve drop, the default) or "landmarks"
    # (the garment's own cuff->armhole walk). It is set per item rather than per slot because the drop is
    # correct for a T-posed source and wrong for an A-posed one, which is a property of the MESH.
    merged.setdefault("sleeve_fit", False)
    # OPT-IN jacket knobs (see JACKET_RING_MAPS / JACKET_POINT_CLEARS). Absent means the committed pass.
    merged.setdefault("jacket_ring_map", None)
    merged.setdefault("jacket_point_clear", None)
    # EXTRA COMMAND-LINE FLAGS THIS ITEM'S SHIPPED FIT RAN WITH. These are GLOBAL options of
    # `EquipClothesOnUmaBody.py`, so they cannot be expressed as a per-item key; the pipeline groups rows by
    # this string and runs one Equip invocation per distinct value. "" is the historical command, unchanged.
    # Recorded only where the build's own lab/log shows the flags, never inferred from a tag name.
    merged.setdefault("fit_args", "")
    # See CUFF_ANCHORS: "" is inert (every existing row); "ankle" is the measured correction for a
    # trouser whose hem the conform family lifted.
    merged.setdefault("trouser_cuff_anchor", "")
    # A boot may only read this trouser's leg for shaft clearance when the row says so. Default off:
    # both boot-side passes then skip, so no boot can move this garment.
    merged.setdefault("boot_ankle_clear", False)
    # A BOOT MAY READ THE FITTED TROUSER FOR ITS OWN SHAFT WIDTH (`widen_boot_shaft`) without the
    # trouser opting in. This is the shipped Swat Boots' own behaviour, restored per row: build 347's
    # boot widened to the fitted trouser and the second-pass plan-separate row no longer did, a
    # measured 32.8/38.6 mm of shaft. The pass only GROWS the boot; the trouser is not moved (the
    # `pants_ankle_taper` pass still needs `boot_ankle_clear` on the trouser).
    merged.setdefault("boot_shaft_from_trousers", False)
    # PER-BODY FIT METHOD. {} means EquipClothesOnUmaBody.py for both bodies (today's behaviour). A tag
    # maps to ("drape", "<fit_cloth_drape.py args>") or ("posed", "<fit_posed_garment.py args>"); the
    # pipeline runs that method on THIS build's assembled.blend and stages the result over the body's
    # equip object. `fit_args` above still governs the equip pass, so an equip body is unchanged.
    merged.setdefault("fit_method", {})
    # SHOE RIGID's two row values. ABSENT MEANS OFF: `shoe_scale=None` on every other row, and
    # `shoe_source` defaults to the row's own source object so only an alias (Swat Boots ->
    # Black_Boots) has to spell it out.
    merged.setdefault("shoe_scale", None)
    merged.setdefault("shoe_source", source_object)
    # OPT-IN STRAP REPAIR (`strap_conform`). False on every other row and therefore inert.
    #   True    - lift the AUTHORED band over the foot (THONGSTRAP2);
    #   "yband" - delete the authored band and build a fresh swept Y-strap (THONGSTRAP3).
    # The fit script reads it from this registry (`shoe_strap.mode`) and dispatches; nothing else
    # consumes it.
    merged.setdefault("strap_conform", False)
    # DETAIL BIND: a post-drape stage for a garment whose authored detail islands are separate from its
    # structural shell. True = weld the islands to the shell at three rim points before the drape, run
    # the drape on the shell alone, then carry every detail island onto the draped shell with one rigid
    # similarity (`detail_bind="weld"`). OFF on every other row, so an absent key changes nothing.
    merged.setdefault("detail_bind", False)
    # ATLAS FROM THE AUTHORED OBJECT. A delivered mesh can carry the AUTHORED UV set while its
    # material still points at a retopo-bake atlas keyed to a different mesh (Police_Shirt build
    # 363, Police_Hat build 347). This opt-in stage rebinds the four packed maps carried by the
    # authored object, so the map is the one those UVs actually index. It needs a post-drape bind
    # or a committed selection to have produced the delivered UVs in the first place.
    # ABSENT MEANS FALSE: every other row is inert and no staged read or write happens.
    merged.setdefault("atlas_from_authored", False)
    # EXPLICIT ATLAS SOURCE (`atlas_source`). Where `atlas_from_authored` reads whatever maps travel
    # with the committed selection, this names the blend/object that carries the map set the delivered
    # UVs actually index, plus each role's image and channel. Only consulted when `atlas_from_authored`
    # is true; absent means the old authored-object path, byte-for-byte.
    merged.setdefault("atlas_source", None)
    # STAGE THE COMMITTED SELECTION, do not re-fit: see KEEP_SELECTED. True = both bodies;
    # a set/dict names the body tags whose object is staged.
    if source_object in KEEP_SELECTED:
        merged["keep_selected"] = True
    elif source_object in KEEP_SELECTED_BODIES:
        merged["keep_selected"] = sorted(KEEP_SELECTED_BODIES[source_object])
    else:
        merged.setdefault("keep_selected", False)
    # Opening-based sizing. "" keeps the placer's bounding-box scale (every existing row). "openings"
    # sizes a source authored at the wrong scale from its waist/collar loop against the body's own
    # section (garment_sizing.py); it is set ONLY on the three rows measured to be mis-scaled.
    merged.setdefault("size_from", "")
    # NO DEFAULT for `sleeve_drop_measured`: an absent key must let the run's --sleeve-drop-measured
    # reach the placer, exactly as before. Long_shirt declares "centre" explicitly.
    # How far to pull the sleeve's radius onto the arm's own measured section, 0..1, on top of the faithful
    # scaling. 0.0 = keep the authored cross-section. None = take the run's flag.
    merged.setdefault("sleeve_wrap", None)
    # Metres of surface over which the landmark map's weight ramps 0 -> 1 from the armhole end. It is the knob
    # that controls TEARING: a graded map does not preserve edge length, so a short ramp puts a whole weight step
    # across the dense rows around the armhole. None = take the run's flag.
    merged.setdefault("sleeve_ramp_m", None)
    # Where the landmark map's destination path starts: "armhole" (the selected armhole ring's own centroid) or
    # "shoulder" (the shoulder joint). Measured, "shoulder" fits better and costs stretch: the armhole centroid
    # is 0.205 m down the arm, so anchoring there puts the top of the sleeve 20 cm below the shoulder AND leaves
    # the stations OFF the arm axis, where `wrap` cannot measure a section - it trusted 7 of 17 bands against 12
    # for "shoulder", so ten upper-sleeve rings kept their authored 0.196 m radius instead of the 1.85x-looseness
    # 0.116 m. "" = take the pass's own default.
    merged.setdefault("sleeve_anchor", "")
    # The SOURCE WAS GENERATED ON THIS BODY'S OWN MEASUREMENTS, so the fit must not rescale it.
    #
    # `place_shirt` sizes a garment by its collar-to-hem span against the body. That is right for an asset authored
    # at some other size and wrong for one swept onto this body: measured on the rebuilt armour, the rescale came
    # out at x1.1535 and pushed each sleeve's cuff **0.1095 m / 0.1098 m PAST the wrist** - undoing the one thing
    # the rebuilt tube was built to do. With this set, `place_shirt` keeps scale 1.0 and the cuff stays at the wrist.
    merged.setdefault("body_built", False)
    # Metres to raise this piece's hem, shortening the skirt and leaving the collar, shoulders and SLEEVES
    # where they are. Positive raises, negative lengthens. Unlike the shaped hem machinery this applies to a
    # rigid piece too, and its blend stops below the lowest mapped cuff instead of at spine1 - on an A-posed
    # garment the cuffs hang below spine1, and a plain lift would drag them off the wrists.
    merged.setdefault("hem_lift_m", 0.0)
    # Name of a body landmark whose HEIGHT the bottom opening is compressed up to, holding the sleeve vertices
    # still. "" = leave the hem alone. This is the right tool for a piece whose torso is too long but whose
    # sleeves already fit: it is a z-compression about the waist, so it cannot fold, and it does not drag the
    # cuffs because sleeve vertices are excluded by distance to the arm bones.
    merged.setdefault("torso_hem_bone", "")
    # Metres to raise this item's NECK opening. The shared --chest-lift (3.5 cm) is tuned for a shirt and is
    # gated on SHAPED_GARMENTS, so a rigid piece needs its own value. It is height-weighted, so the collar rim
    # moves by about 0.8 of this number: 0.099 m of lift moved the armour's neck opening from 1.6312 to
    # 1.7087 m, against the top of the Neck bone at 1.7096.
    merged.setdefault("collar_lift_m", 0.0)
    # Radius to set the collar opening to. 0 = leave the opening as authored. Measured warning: shrinking the
    # armour's opening to 0.070 put ~316 of 1564 vertices INSIDE the neck even with --collar-follow, because
    # the followed ring lands at 0.0913 m and the neck is narrower than that above the collar bone. Raising the
    # opening is safe; tightening it is not.
    merged.setdefault("collar_radius_m", 0.0)
    # Metres a neck ring may still sit below its own highest point. 0 = leave the opening exactly as authored,
    # which for the armour means a neckline that drops 17-24 cm from the nape to the sternum - read as "the neck
    # hem is pulling down the body". 0.04 raises each ring's low side to a shallow circle near the head and never
    # lowers its high side, so nothing is pushed into the shoulders. `set_collar_radius` only takes the HIGHEST
    # boundary ring, so it moved the collar rim and left the torso's own hole dipping 17 cm under it; this
    # treats every ring within 0.12 m of the neck axis.
    merged.setdefault("collar_dip_m", 0.0)
    # Add the deltoid cloth this garment does not have, as its own patch over each shoulder. Measured on the
    # armour: 57.1% / 58.4% of the upper arm has no cloth outside it, and 110-118 of the garment's shoulder
    # vertices sit UNDER the arm axis against 0-5 over it - already true before the sleeve map runs, so no fit
    # parameter can cover it. Own island, like the collar and the pouches the garment already ships.
    merged.setdefault("shoulder_pad", False)
    # `shaped` and `pants` select two families of passes, and they are the two flags a new item is most likely
    # to get wrong by omission. Declaring neither used to mean "no shirt passes and no trouser passes", which
    # is right for a rigid plate and wrong for a dropped-in shirt. So they default from the PLACER - the
    # pipeline literally calls them `place_shirt` and `place_pants` - and a rigid item overrides them (Swat
    # Armour sets shaped=False, Swat Pants sets pants=False, both of which build 24 confirms).
    merged.setdefault("shaped", merged["placer"] == "shirt" and merged["acceptance"] == "cloth")
    merged.setdefault("pants", merged["placer"] == "pants")
    merged.setdefault("apertures", None)
    merged.setdefault("islands_expected", None)
    # Remove retopo faces with no authored surface under them - a membrane the remesher stretched across an opening.
    # Off by default: the cut reports it for every item, and removal is a geometry decision taken per item.
    merged.setdefault("drop_invented", False)
    # Have the cut remove nothing it decides (seals, fills, bores, plugs) - for a shell worn closed, like a helmet.
    merged.setdefault("keep_closed", False)
    # Copied, never shared: the fit stores its own float copy, but a caller editing one resolved row must not move
    # every other helmet's seat with it.
    if merged["placer"] == "headwear_helmet":
        merged.setdefault("headwear_seat", dict(HEADWEAR_SEAT_DEFAULT))

    for key, value in (overrides or {}).items():
        if value is None:
            continue
        if key not in merged and key not in OVERRIDABLE:
            raise ItemError("cannot override %r - known fields are %s"
                            % (key, ", ".join(sorted(merged))))
        merged[key] = value
    # `source_clean` IS A MODE, not a flag: False = no clean, "rips" = fill only measured rips (the default for
    # a garment whose openings are authored), "all" = the old fill-every-hole clean, for a ripped import whose
    # build-218 output must be reproduced. `True` was the original spelling and is accepted as "rips".
    if merged.get("source_clean") is True:
        merged["source_clean"] = "rips"
    merged.setdefault("source_clean", False)
    # The pair is remeshed one half at a time so the engine cannot bridge the two hands. "" / False = the
    # ordinary single-object remesh, which is what every row that does not opt in must keep.
    merged.setdefault("remesh_split", False)
    # Bake-time texture fixes, opt-in per row (artifacts/fins-basecolor): collapse remesh fins before the bake,
    # and refill basecolor texels whose cage ray hit the wrong surface.
    merged.setdefault("strip_fins", False)
    merged.setdefault("basecolor_guard", False)
    validate(merged)
    return merged


def explicit_switches(name):
    """The auto-defaulted switches this row DECLARED, exactly as written (`{}` when it declared none).

    The bake (`scripts/blender/qr_bake_textures.py`) resolves the same way: a declared value wins and is
    logged SWITCH_HAND; an absent one is measured and logged SWITCH_AUTO. Reading the raw row rather than
    `resolve()` matters, because `resolve()` fills every switch with today's default and a filled default
    must never be mistaken for a decision.
    """
    row = ITEMS.get(name)
    if row is None and name in ALIASES:
        row = ITEMS.get(ALIASES[name])
    if row is None:
        return {}
    return dict((key, row[key]) for key in AUTO_SWITCHES if key in row)


def validate_headwear_seat(name, placer, row):
    """A seat is a helmet's rigid head-frame transform: refuse the old key, a seat on any other placer, and junk."""
    if "hat_seat" in row:
        raise ItemError("%r declares `hat_seat`, which was renamed `headwear_seat` - rename the key" % name)
    seat = row.get("headwear_seat")
    if seat is None:
        return
    if placer != "headwear_helmet":
        raise ItemError("%r declares headwear_seat but its placer is %r; a seat only means anything on "
                        "`headwear_helmet`" % (name, placer))
    if not isinstance(seat, dict):
        raise ItemError("%r has headwear_seat %r; must be a dict of %s"
                        % (name, seat, ", ".join(HEADWEAR_SEAT_KEYS)))
    unknown = sorted(set(seat) - set(HEADWEAR_SEAT_KEYS))
    if unknown:
        raise ItemError("%r has unknown headwear_seat keys %s; known are %s"
                        % (name, unknown, ", ".join(HEADWEAR_SEAT_KEYS)))
    for key, value in seat.items():
        if not isinstance(value, (int, float)) or isinstance(value, bool):
            raise ItemError("%r headwear_seat[%r] is %r; must be a number" % (name, key, value))


def validate_cap_front(name, placer, front):
    """`headwear_cap` needs its authored front; `headwear_helmet` may declare one (it then replaces the thin-end
    flip); nothing else may carry one, because nothing else reads it."""
    if placer == "headwear_cap" and front is None:
        raise ItemError("%r uses headwear_cap but declares no front_axis; read the peak's side off the source "
                        "(one of %s) - a cap's front is not guessed" % (name, ", ".join(CAP_FRONT_AXES)))
    if front is None:
        return
    if placer not in ("headwear_cap", "headwear_helmet"):
        raise ItemError("%r declares front_axis but its placer is %r; only the headwear placers read it"
                        % (name, placer))
    if front not in CAP_FRONT_AXES:
        raise ItemError("%r has front_axis %r; must be one of %s" % (name, front, ", ".join(CAP_FRONT_AXES)))


FIT_METHODS = ("drape", "posed", "bodyshell", "shoe_rigid", "template")
# The only method a `detail_bind` row may run: the bind reads a DRAPE output blend and the shell it
# was draped from. A posed/bodyshell output has no such pair, so it is refused rather than guessed.
DETAIL_BIND_METHODS = ("drape",)

# SLEEVE-ZIP FLAGS. The row value is a command line, so the registry holds it to a known vocabulary:
# a typo must fail here rather than run a pass that silently does nothing. Kept in step with
# `scripts/blender/sleeve_zip.py`; `selfcheck.py` asserts the two sets are equal.
SLEEVE_ZIP_FLAGS = frozenset({
    "--sleeve-zip", "--sleeve-zip-ease-mm", "--sleeve-zip-zip-ease-mm", "--sleeve-zip-frac",
    "--sleeve-zip-cap-s", "--sleeve-zip-cap-blend", "--sleeve-zip-theta-cut-deg",
    "--sleeve-zip-cut-mode", "--sleeve-zip-ring-s-cut", "--sleeve-zip-ring-s-penalty",
    "--sleeve-zip-s-cut-min", "--sleeve-zip-cuff-gap", "--sleeve-zip-s-top-m",
    "--sleeve-zip-cap-torso-s", "--sleeve-zip-cap-torso-ease-mm", "--sleeve-zip-cap-meet-s",
    "--sleeve-zip-cap-meet-mm", "--sleeve-zip-cap-meet-out-mm", "--sleeve-zip-cap-meet-up",
    "--sleeve-zip-yoke-mm", "--sleeve-zip-yoke-full-mm", "--sleeve-zip-yoke-thresh-mm",
    "--sleeve-zip-cap-smooth", "--sleeve-zip-smooth-lambda", "--sleeve-zip-smooth-step-mm",
    "--sleeve-zip-smooth-total-mm", "--sleeve-zip-smooth-s-min", "--sleeve-zip-spike-smooth",
    "--sleeve-zip-spike-dih-deg", "--sleeve-zip-spike-step-mm", "--sleeve-zip-spike-total-mm",
    "--sleeve-zip-fade-rows", "--sleeve-zip-fade-scale", "--sleeve-zip-fade-reach-mm",
    "--sleeve-zip-panel-pull-mm", "--sleeve-zip-panel-pull-full-mm", "--sleeve-zip-no-strip-pull",
    "--sleeve-zip-strip-target", "--sleeve-zip-no-panel-pull", "--sleeve-zip-short-weld-mm",
    "--sleeve-zip-weight-smooth", "--sleeve-zip-short-relax-mm", "--sleeve-zip-arm-s",
    "--sleeve-zip-body-clear-mm", "--sleeve-zip-seam-clear-mm", "--sleeve-zip-face-clear",
    "--sleeve-zip-face-clear-mm", "--sleeve-zip-face-clear-region-mm",
    "--sleeve-zip-post-smooth", "--sleeve-zip-post-step-mm", "--sleeve-zip-post-total-mm",
    "--sleeve-zip-post-region-mm", "--sleeve-zip-peak-cap-mm",
    "--sleeve-zip-shoulder-conform-mm", "--sleeve-zip-shoulder-conform-full-mm",
    "--sleeve-zip-shoulder-conform-ease-mm", "--sleeve-zip-region-smooth",
    "--sleeve-zip-region-step-mm", "--sleeve-zip-region-total-mm", "--sleeve-zip-region-mm",
    "--sleeve-zip-no-yoke", "--sleeve-zip-suffix",
})
SLEEVE_ZIP_BOOL_FLAGS = frozenset({
    "--sleeve-zip", "--sleeve-zip-no-strip-pull", "--sleeve-zip-no-panel-pull",
    "--sleeve-zip-cap-meet-up", "--sleeve-zip-no-yoke",
})


def validate_sleeve_zip(name, row):
    """`sleeve_zip` is absent (inert) or a per-body argv on a JACKET row.

    Refused: a non-dict, a non-M/F key, a multi-line/empty command, a command that does not enable the
    pass, an unknown flag, a valued flag with no value, and the key on any row that is not a Chest
    jacket. Every present tag must also own a `drape` cell, because the pass reads the drape output.
    """
    value = row.get("sleeve_zip")
    if value is None:
        return
    if not isinstance(value, dict):
        raise ItemError("%r has sleeve_zip %r; must be a dict keyed M/F" % (name, value))
    if not value:
        return
    if row.get("openings") != "jacket" or row.get("slot") != "Chest":
        raise ItemError("%r declares sleeve_zip but is not a Chest jacket (openings %r, slot %r); the "
                        "pass is jacket-only" % (name, row.get("openings"), row.get("slot")))
    methods = row.get("fit_method") or {}
    for tag, argv in value.items():
        if tag not in ("M", "F"):
            raise ItemError("%r has sleeve_zip key %r; known tags are M, F" % (name, tag))
        if not isinstance(argv, str) or "\n" in argv or "\r" in argv:
            raise ItemError("%r sleeve_zip[%r] must be a single-line string" % (name, tag))
        tokens = argv.split()
        if not tokens or tokens[0] != "--sleeve-zip":
            raise ItemError("%r sleeve_zip[%r] must start with --sleeve-zip (absent is the off switch)"
                            % (name, tag))
        expects = False
        for token in tokens:
            if token.startswith("--"):
                if token not in SLEEVE_ZIP_FLAGS:
                    raise ItemError("%r sleeve_zip[%r] has unknown flag %r; known flags are %s"
                                    % (name, tag, token, ", ".join(sorted(SLEEVE_ZIP_FLAGS))))
                expects = token not in SLEEVE_ZIP_BOOL_FLAGS
                continue
            if token.startswith("-") and not (token[1:2].isdigit() or token[1:2] == "."):
                raise ItemError("%r sleeve_zip[%r] has unknown flag %r" % (name, tag, token))
            if not expects:
                raise ItemError("%r sleeve_zip[%r] has stray value %r" % (name, tag, token))
            expects = False
        if expects:
            raise ItemError("%r sleeve_zip[%r] ends with %r, which needs a value"
                            % (name, tag, tokens[-1]))
        cell = methods.get(tag)
        if not isinstance(cell, (list, tuple)) or len(cell) != 2 or cell[0] != "drape":
            raise ItemError("%r declares sleeve_zip[%r] but has no drape fit_method cell; the pass "
                            "reads the drape's finished object" % (name, tag))


def validate_detail_bind(name, value, fit_method, keep_selected, fit_keep):
    """`detail_bind` is True/False; True needs a drape recipe and must not also stage a committed fit."""
    if not isinstance(value, bool):
        raise ItemError("%r has detail_bind %r; must be True or False" % (name, value))
    if not value:
        return
    if keep_selected or fit_keep:
        raise ItemError("%r asks detail_bind AND stages a committed fit; the bind needs a fresh drape"
                        % name)
    if not isinstance(fit_method, dict) or not fit_method:
        raise ItemError("%r sets detail_bind but declares no fit_method; the bind reads a drape output"
                        % name)
    bad = sorted(tag for tag, cell in fit_method.items()
                 if not isinstance(cell, (list, tuple)) or len(cell) != 2
                 or cell[0] not in DETAIL_BIND_METHODS)
    if bad:
        raise ItemError("%r sets detail_bind but its fit_method cells %s are not %s; the bind needs a "
                        "drape output and the pre-drape shell"
                        % (name, ", ".join(bad), " / ".join(DETAIL_BIND_METHODS)))


def validate_atlas_from_authored(name, value, detail_bind, keep_selected):
    """`atlas_from_authored` is True/False; True needs authored or committed UV provenance.

    A row with neither a detail bind nor a committed selection has no authored object to read on the
    delivered path, so the key is refused rather than silently doing nothing.
    """
    if not isinstance(value, bool):
        raise ItemError("%r has atlas_from_authored %r; must be True or False" % (name, value))
    if not value:
        return
    if not (detail_bind or keep_selected):
        raise ItemError("%r sets atlas_from_authored but has neither detail_bind nor keep_selected; "
                        "the stage needs an authored object on the delivered path" % name)


ATLAS_ROLES = ("basecolor", "normal", "roughness", "metallic")
ATLAS_CHANNELS = ("r", "g", "b", "a")


def validate_atlas_source(name, value, atlas_from_authored):
    """`atlas_source` names how `atlas_from_authored` gets the delivered-UV-keyed map set.

    Two shapes, both explicit and both absent by default:
      mode="maps": {"mode","blend","object","maps"} where maps is {role: "Image" or "Image:r|g|b|a"}.
      mode="bake": {"mode","authored_blend","authored_object","retopo_object"} transfer-bakes the
                   retopo object's atlas onto the delivered object's own UVs.
    """
    if value is None:
        return
    if not isinstance(value, dict):
        raise ItemError("%r has atlas_source %r; must be a dict or None" % (name, value))
    mode = value.get("mode")
    if mode == "maps":
        required = {"mode", "blend", "object", "maps"}
        if set(value) != required:
            raise ItemError("%r atlas_source keys are %s; mode='maps' needs %s"
                            % (name, ", ".join(sorted(value)), ", ".join(sorted(required))))
        for key in ("blend", "object"):
            if not isinstance(value[key], str) or not value[key].strip():
                raise ItemError("%r atlas_source[%r] is %r; must be a non-empty string"
                                % (name, key, value[key]))
        maps = value["maps"]
        if not isinstance(maps, dict) or set(maps) != set(ATLAS_ROLES):
            raise ItemError("%r atlas_source maps are %r; must be exactly %s"
                            % (name, maps, ", ".join(ATLAS_ROLES)))
        for role, spec in maps.items():
            if not isinstance(spec, str) or not spec.strip():
                raise ItemError("%r atlas_source map %r is %r; must be 'Image' or 'Image:channel'"
                                % (name, role, spec))
            image, sep, channel = spec.partition(":")
            if not image.strip():
                raise ItemError("%r atlas_source map %r names no image" % (name, role))
            if sep and channel.lower() not in ATLAS_CHANNELS:
                raise ItemError("%r atlas_source map %r has channel %r; known are %s"
                                % (name, role, channel, ", ".join(ATLAS_CHANNELS)))
    elif mode == "bake":
        required = {"mode", "authored_blend", "authored_object", "retopo_object"}
        if set(value) != required:
            raise ItemError("%r atlas_source keys are %s; mode='bake' needs %s"
                            % (name, ", ".join(sorted(value)), ", ".join(sorted(required))))
        for key in required - {"mode"}:
            if not isinstance(value[key], str) or not value[key].strip():
                raise ItemError("%r atlas_source[%r] is %r; must be a non-empty string"
                                % (name, key, value[key]))
    else:
        raise ItemError("%r atlas_source mode is %r; known are maps, bake" % (name, mode))
    if not atlas_from_authored:
        raise ItemError("%r sets atlas_source but not atlas_from_authored; atlas_source is the "
                        "explicit source for that stage, not a second stage" % name)


def validate_fit_method(name, value):
    """`fit_method` is `{}` or `{"M"|"F": (method, args_string)}`; refuse anything the pipeline cannot run."""
    if not isinstance(value, dict):
        raise ItemError("%r has fit_method %r; must be a dict keyed M/F" % (name, value))
    for tag, cell in value.items():
        if tag not in ("M", "F"):
            raise ItemError("%r has fit_method key %r; known tags are M, F" % (name, tag))
        if not isinstance(cell, (list, tuple)) or len(cell) != 2:
            raise ItemError("%r fit_method[%r] is %r; must be a (method, args) pair" % (name, tag, cell))
        method, args = cell
        if method not in FIT_METHODS:
            raise ItemError("%r fit_method[%r] names method %r; known are %s"
                            % (name, tag, method, ", ".join(FIT_METHODS)))
        if not isinstance(args, str) or "\n" in args or "\r" in args:
            raise ItemError("%r fit_method[%r] args must be a single-line string" % (name, tag))


TEMPLATE_SOURCE_ITEM = "Brown_Leather_Jacket"
TEMPLATE_SOURCE_BUILD = 347


def validate_template_source(name, value, fit_method):
    """A `template` cell declares its pinned geometry source: (item, build) per race.

    The method rebuilds Fur on Brown_Leather_Jacket's fitted, weighted build-347 cell.  The source is
    a property of the recipe, so it rides on the row (never on a build number or an artifact path) and
    every `template` tag must declare it.  Absent on a row with no template cell.
    """
    cells = {tag: cell for tag, cell in (fit_method or {}).items()
             if isinstance(cell, (list, tuple)) and cell and cell[0] == "template"}
    if value is None:
        if cells:
            raise ItemError("%r runs a template cell but declares no template_source; the pinned "
                            "geometry source is part of the recipe" % name)
        return
    if not isinstance(value, dict):
        raise ItemError("%r template_source is %r; must be a dict keyed M/F" % (name, value))
    if set(value) != set(cells):
        raise ItemError("%r template_source tags %s do not match its template cells %s"
                        % (name, sorted(value), sorted(cells)))
    for tag, source in value.items():
        if not isinstance(source, (list, tuple)) or len(source) != 2:
            raise ItemError("%r template_source[%r] is %r; must be an (item, build) pair"
                            % (name, tag, source))
        item, build = source
        if item != TEMPLATE_SOURCE_ITEM:
            raise ItemError("%r template_source[%r] names %r; the measured template is %r"
                            % (name, tag, item, TEMPLATE_SOURCE_ITEM))
        if not isinstance(build, int) or isinstance(build, bool) or build != TEMPLATE_SOURCE_BUILD:
            raise ItemError("%r template_source[%r] build is %r; the pinned build is %d"
                            % (name, tag, build, TEMPLATE_SOURCE_BUILD))


def validate_shoe_scale(name, row):
    """`shoe_scale` is `None` or the rigid-shoe numbers; it exists only on a shoe_rigid row.

    Absent/None is every other row and is inert. A present value must carry all four keys (no hidden
    defaults in the registry), be a real number where a number belongs, and the row's every cell must
    be `shoe_rigid` - mixing the authored-shoe recipe with a drape/posed cell on one row has no
    meaning and would silently run the wrong geometry on one body.
    """
    scale = row.get("shoe_scale")
    method = row.get("fit_method") or {}
    cells = [cell for cell in method.values()
             if isinstance(cell, (list, tuple)) and len(cell) == 2]
    shoe_cells = [cell for cell in cells if cell[0] == "shoe_rigid"]
    if scale is None:
        if shoe_cells:
            raise ItemError("%r runs a shoe_rigid cell but declares no shoe_scale; the recipe's numbers "
                            "are part of the row" % name)
        return
    if not shoe_cells or len(shoe_cells) != len(cells):
        raise ItemError("%r declares shoe_scale but its fit_method cells are %s; every cell on a "
                        "shoe_rigid row must be shoe_rigid"
                        % (name, [cell[0] for cell in cells]))
    if not isinstance(scale, dict):
        raise ItemError("%r has shoe_scale %r; must be an object of %s"
                        % (name, scale, ", ".join(SHOE_SCALE_KEYS)))
    unknown = sorted(set(scale) - set(SHOE_SCALE_KEYS))
    if unknown:
        raise ItemError("%r has unknown shoe_scale keys %s; known are %s"
                        % (name, unknown, ", ".join(SHOE_SCALE_KEYS)))
    missing = sorted(set(SHOE_SCALE_KEYS) - set(scale))
    if missing:
        raise ItemError("%r shoe_scale is missing %s; every key is part of the recipe"
                        % (name, ", ".join(missing)))
    for key in ("widen", "collar", "cover", "enclose"):
        if not isinstance(scale[key], bool):
            raise ItemError("%r shoe_scale[%r] is %r; must be True or False"
                            % (name, key, scale[key]))
    ease = scale["ease"]
    if not isinstance(ease, (int, float)) or isinstance(ease, bool) or not 0.90 <= ease <= 1.20:
        raise ItemError("%r shoe_scale['ease'] is %r; must be a number in [0.90, 1.20]" % (name, ease))
    cap = scale["cap"]
    if not isinstance(cap, (int, float)) or isinstance(cap, bool) or not 1.0 <= cap <= 1.50:
        raise ItemError("%r shoe_scale['cap'] is %r; must be a number in [1.0, 1.5]" % (name, cap))
    source = row.get("shoe_source")
    if not isinstance(source, str) or not source:
        raise ItemError("%r has shoe_source %r; must be the authored object's name" % (name, source))
    if row.get("placer") != "boots":
        raise ItemError("%r declares shoe_scale but its placer is %r; the rigid shoe fits a footwear row"
                        % (name, row.get("placer")))


def validate_strap_conform(name, row):
    """`strap_conform` is absent/False on every row but one; a mode needs a shoe_rigid footwear row.

    `True` lifts the authored band (THONGSTRAP2); `"yband"` deletes it and builds a fresh swept
    Y-strap (THONGSTRAP3). Both are meaningless on a drape or a non-footwear row, so those are
    refused rather than silently ignored.
    """
    value = row.get("strap_conform")
    if value is None or value is False:
        return
    if value not in (True, "yband"):
        raise ItemError("%r has strap_conform %r; must be False, True or 'yband'" % (name, value))
    cells = [cell for cell in (row.get("fit_method") or {}).values()
             if isinstance(cell, (list, tuple)) and len(cell) == 2]
    if not cells or any(cell[0] != "shoe_rigid" for cell in cells):
        raise ItemError("%r sets strap_conform but its fit_method cells are %s; the band conform is "
                        "part of the shoe_rigid recipe" % (name, [c[0] for c in cells]))
    if row.get("placer") != "boots":
        raise ItemError("%r sets strap_conform but its placer is %r; the band conform is footwear-only"
                        % (name, row.get("placer")))


def validate(row):
    """Structural checks only. The wardrobe-slot vocabulary belongs to Unity and is deliberately not copied."""
    name = row.get("source_object")
    placer = row.get("placer")
    validate_fit_method(name, row.get("fit_method", {}))
    validate_template_source(name, row.get("template_source"), row.get("fit_method", {}))
    validate_sleeve_zip(name, row)
    validate_shoe_scale(name, row)
    validate_strap_conform(name, row)
    validate_detail_bind(name, row.get("detail_bind", False), row.get("fit_method", {}),
                         row.get("keep_selected", False), row.get("fit_keep", False))
    validate_atlas_from_authored(name, row.get("atlas_from_authored", False),
                                 row.get("detail_bind", False), row.get("keep_selected", False))
    validate_atlas_source(name, row.get("atlas_source"),
                          row.get("atlas_from_authored", False))
    if not isinstance(row.get("fit_keep", False), bool):
        raise ItemError("%r has fit_keep %r; must be True or False" % (name, row.get("fit_keep")))
    keep_selected = row.get("keep_selected", False)
    if keep_selected not in (False, True) and not isinstance(keep_selected, (set, frozenset, dict, list)):
        raise ItemError("%r has keep_selected %r; must be True/False or a set of body tags"
                        % (name, keep_selected))
    if row.get("fit_keep") and keep_selected:
        raise ItemError("%r asks both fit_keep and keep_selected; they are one rule" % name)
    if row.get("fit_keep") and row.get("fit_method"):
        raise ItemError("%r asks to keep the base's fitted object AND to run a fit method; a kept row "
                        "has no fit step" % name)
    if placer is None:
        raise ItemError("%r has no placer yet, so it cannot be fitted. Its slot (%s) is declared with "
                        "placer=None on purpose: under-wear sits like a shirt or trousers and which one it "
                        "is has not been measured." % (name, row.get("slot")))
    if placer not in PLACER_NAMES:
        raise ItemError("%r names placer %r; the pipeline has %s"
                        % (name, placer, ", ".join(PLACER_NAMES)))
    validate_boot_fit(name, placer, row.get("boot_fit"))
    cuff_anchor = row.get("trouser_cuff_anchor") or ""
    if cuff_anchor not in CUFF_ANCHORS:
        raise ItemError("%r has trouser_cuff_anchor %r; known anchors are %s"
                        % (name, row.get("trouser_cuff_anchor"),
                           ", ".join(repr(a) for a in CUFF_ANCHORS)))
    if cuff_anchor and placer != "pants":
        raise ItemError("%r sets trouser_cuff_anchor but its placer is %r; only the trouser placer has legs to "
                        "anchor" % (name, placer))
    if not isinstance(row.get("boot_ankle_clear", False), bool):
        raise ItemError("%r has boot_ankle_clear %r; must be True or False"
                        % (name, row.get("boot_ankle_clear")))
    if row.get("boot_ankle_clear") and placer != "pants":
        raise ItemError("%r sets boot_ankle_clear but its placer is %r; only a trouser can be read by a boot"
                        % (name, placer))
    if not isinstance(row.get("boot_shaft_from_trousers", False), bool):
        raise ItemError("%r has boot_shaft_from_trousers %r; must be True or False"
                        % (name, row.get("boot_shaft_from_trousers")))
    if row.get("boot_shaft_from_trousers") and placer != "boots":
        raise ItemError("%r sets boot_shaft_from_trousers but its placer is %r; only a boot has a shaft to "
                        "widen" % (name, placer))
    validate_headwear_seat(name, placer, row)
    validate_cap_front(name, placer, row.get("front_axis"))
    if not isinstance(row.get("drop_invented", False), bool):
        raise ItemError("%r has drop_invented %r; must be True or False" % (name, row.get("drop_invented")))
    if not isinstance(row.get("keep_closed", False), bool):
        raise ItemError("%r has keep_closed %r; must be True or False" % (name, row.get("keep_closed")))
    if row.get("acceptance") not in ("cloth", "shell"):
        raise ItemError("%r has acceptance %r; must be 'cloth' or 'shell'" % (name, row.get("acceptance")))
    if row.get("openings", "none") not in ("shirt", "singlet", "legwear", "jacket", "gloves", "footwear",
                                           "none"):
        raise ItemError("%r has openings %r; must be one of shirt, singlet, legwear, jacket, gloves, footwear, "
                        "none" % (name, row.get("openings")))
    # `True` is accepted here too and means "rips", so a hand-built row (the self-check, a caller's override)
    # cannot smuggle a value that no mode reads.
    if row.get("source_clean", False) not in (False, True, "rips", "all"):
        raise ItemError("%r has source_clean %r; must be False, 'rips' (True is accepted as 'rips') or 'all'"
                        % (name, row.get("source_clean")))
    if row.get("remesh_split", False) not in (False, "x"):
        raise ItemError("%r has remesh_split %r; the only split rule is 'x' (or False for the ordinary remesh)"
                        % (name, row.get("remesh_split")))
    # A row's `fit_args` is a COMMAND LINE, not a label: it is split on whitespace and appended to the Equip
    # invocation, so a newline or a non-string would change or corrupt the command instead of the fit.
    fit_args = row.get("fit_args", "")
    if not isinstance(fit_args, str) or "\n" in fit_args or "\r" in fit_args:
        raise ItemError("%r has fit_args %r; must be a single-line string of EquipClothesOnUmaBody.py flags"
                        % (name, row.get("fit_args")))
    standoff = row.get("median_allowed_m")
    if not isinstance(standoff, (int, float)) or standoff <= 0.0:
        raise ItemError("%r has median_allowed_m %r; must be a positive number of metres"
                        % (name, standoff))
    if not isinstance(row.get("poly_budget"), int) or row["poly_budget"] <= 0:
        raise ItemError("%r has poly_budget %r; must be a positive integer" % (name, row.get("poly_budget")))
    _sleeve_method = row.get("sleeve_fit")
    if _sleeve_method is not False and _sleeve_method not in SLEEVE_FIT_METHODS:
        raise ItemError("%r has sleeve_fit %r; known methods are %s (or False for the graded sleeve drop)"
                        % (name, _sleeve_method, ", ".join(repr(m) for m in SLEEVE_FIT_METHODS)))
    if row.get("sleeve_fit") and row.get("route_sleeves"):
        raise ItemError("%r sets both sleeve_fit and route_sleeves; they are alternative answers to the same "
                        "question, and running one means skipping the other's drop" % name)
    _keep = row.get("sleeve_fit") == "keep"
    _rigid = row.get("sleeve_fit") == "rigid"
    _jacket = row.get("sleeve_fit") == "jacket"
    if _jacket and row.get("openings") != "jacket":
        raise ItemError("%r sets sleeve_fit='jacket' but openings %r; the bounded selector is jacket-only"
                        % (name, row.get("openings")))
    if _rigid and row.get("sleeve_wrap") is not None:
        raise ItemError("%r sets sleeve_wrap with sleeve_fit='rigid'; the rigid placement never scales a ring's "
                        "radius, so a wrap value would be read by nothing" % name)
    if _rigid and row.get("sleeve_anchor"):
        raise ItemError("%r sets sleeve_anchor with sleeve_fit='rigid'; the anchor is where the MAP's destination "
                        "path starts, and the rigid placement pivots on the shoulder joint alone" % name)
    if _keep and row.get("sleeve_wrap") is not None:
        raise ItemError("%r sets sleeve_wrap with sleeve_fit='keep'; wrap is a landmark-map knob and nothing reads "
                        "it when the sleeve is not re-placed" % name)
    if _keep and row.get("sleeve_ramp_m") is not None:
        raise ItemError("%r sets sleeve_ramp_m with sleeve_fit='keep'; the ramp only spreads the landmark map's "
                        "weight, which does not run" % name)
    if _keep and row.get("sleeve_anchor"):
        raise ItemError("%r sets sleeve_anchor with sleeve_fit='keep'; the anchor only positions the landmark map"
                        % name)
    wrap = row.get("sleeve_wrap")
    if wrap is not None and (not isinstance(wrap, (int, float)) or isinstance(wrap, bool)
                             or not 0.0 <= wrap <= 1.0):
        raise ItemError("%r has sleeve_wrap %r; must be None (use the run's flag) or a number in [0, 1]"
                        % (name, wrap))
    ramp = row.get("sleeve_ramp_m")
    if ramp is not None and (not isinstance(ramp, (int, float)) or isinstance(ramp, bool) or ramp <= 0.0):
        raise ItemError("%r has sleeve_ramp_m %r; must be None (use the run's flag) or a positive number of "
                        "metres" % (name, ramp))
    if ramp is not None and not row.get("sleeve_fit"):
        raise ItemError("%r sets sleeve_ramp_m but not sleeve_fit; the ramp only exists for the landmark pass, "
                        "and a value here that nothing reads is the drift this registry exists to stop" % name)
    anchor = row.get("sleeve_anchor") or ""
    if anchor and anchor not in SLEEVE_ANCHORS:
        raise ItemError("%r has sleeve_anchor %r; known anchors are %s (or \"\" for the pass default)"
                        % (name, row.get("sleeve_anchor"), ", ".join(repr(a) for a in SLEEVE_ANCHORS)))
    if anchor and not row.get("sleeve_fit"):
        raise ItemError("%r sets sleeve_anchor but not sleeve_fit; the anchor only exists for the landmark pass"
                        % name)
    ring_map = row.get("jacket_ring_map")
    if ring_map is not None and ring_map not in JACKET_RING_MAPS:
        raise ItemError("%r has jacket_ring_map %r; known maps are %s (or absent for the committed geodesic "
                        "mapping)" % (name, ring_map, ", ".join(repr(m) for m in JACKET_RING_MAPS)))
    if ring_map is not None and not _jacket:
        raise ItemError("%r sets jacket_ring_map but sleeve_fit is %r; the mapping only exists for the jacket "
                        "pass" % (name, row.get("sleeve_fit")))
    point_clear = row.get("jacket_point_clear")
    if point_clear is not None and point_clear not in JACKET_POINT_CLEARS:
        raise ItemError("%r has jacket_point_clear %r; known clearances are %s (or absent for the committed "
                        "pass)" % (name, point_clear, ", ".join(repr(p) for p in JACKET_POINT_CLEARS)))
    if point_clear is not None and not _jacket:
        raise ItemError("%r sets jacket_point_clear but sleeve_fit is %r; the clearance only exists for the "
                        "jacket pass" % (name, row.get("sleeve_fit")))
    # `or 0.0`: validate() is also called on rows built by hand, by the self-check and by callers that only
    # override a couple of fields, so a MISSING key has to mean "no lift" rather than a type error.
    lift = row.get("hem_lift_m")
    lift = 0.0 if lift is None else lift
    if not isinstance(lift, (int, float)) or isinstance(lift, bool) or abs(lift) > 0.30:
        raise ItemError("%r has hem_lift_m %r; must be a number of metres, positive to raise the hem, "
                        "within +/-0.30" % (name, row.get("hem_lift_m")))
    bone = row.get("torso_hem_bone") or ""
    if not isinstance(bone, str):
        raise ItemError("%r has torso_hem_bone %r; must be a landmark name or an empty string"
                        % (name, row.get("torso_hem_bone")))
    if bone and lift:
        # SEQUENTIAL, NOT ALTERNATIVE - build 112's vest is the seat PLUS a 42 mm skirt lift. `hem_lift_m` is
        # applied at the end of the build, after the seat and after the sleeve/hem compression, and it blends
        # from just below the lowest mapped cuff, so the anchor still holds the collar and the sleeves and only
        # the skirt rides up. Refusing the pair made "hem on the waist" (95) and "hem where the render wants it"
        # (112) mutually exclusive, which is why neither build could be reproduced from the registry.
        if abs(lift) > 0.12:
            raise ItemError("%r sets torso_hem_bone %r with hem_lift_m %r; a lift over 0.12 m on top of a seat "
                            "is a reseat, not a nudge - move the anchor instead" % (name, bone, lift))
    for field in ("collar_lift_m", "collar_radius_m", "collar_dip_m"):
        value = row.get(field)
        value = 0.0 if value is None else value
        if not isinstance(value, (int, float)) or isinstance(value, bool) or value < 0.0 or value > 0.25:
            raise ItemError("%r has %s %r; must be a non-negative number of metres within 0.25"
                            % (name, field, row.get(field)))


def to_spec(rows):
    """The JSON payload `EquipClothesOnUmaBody.py --spec` consumes. Kept separate from `resolve` so the
    pipeline's own flags stay readable in a log."""
    return [dict(row) for row in rows]


# -----------------------------------------------------------------------------------------------------------
# Advisory slot proposal. It never decides: `--slot` overrides, and a proposal further than NEAR_MATCH from
# every known item is refused rather than used.
#
# The ten known items are a labelled set, so this is nearest-neighbour over the normalised shape
# (extents sorted descending, divided by the largest). It is coarse by construction: a helmet and a pair of
# boots normalise to (1.00, 0.88, 0.81) and (1.00, 0.83, 0.68), which is why the result is only ever a
# PRE-SELECTION with its evidence printed.
# -----------------------------------------------------------------------------------------------------------
_KNOWN_SHAPES = [
    ("Swat Helmet", (0.952, 0.842, 0.771)),
    ("Swat Armour", (0.890, 0.957, 0.481)),
    ("Swat Pants", (0.949, 0.552, 0.287)),
    ("Swat Boots", (0.952, 0.790, 0.648)),
    ("Swat Gloves", (0.957, 0.700, 0.301)),
    ("White_Shirt", (0.953, 0.778, 0.368)),
]
NEAR_MATCH = 0.25


def _shape(extents):
    ordered = sorted((abs(float(e)) for e in extents), reverse=True)
    top = ordered[0] or 1.0
    return tuple(v / top for v in ordered)


def propose_slot(extents):
    """Nearest known item by normalised shape. Returns (slot, nearest, distance) or (None, nearest, distance).

    A distance above NEAR_MATCH means nothing in the registry looks like this mesh, and the caller must refuse
    rather than fit it as the nearest wrong thing.
    """
    here = _shape(extents)
    best = None
    for name, known in _KNOWN_SHAPES:
        there = _shape(known)
        dist = sum((a - b) ** 2 for a, b in zip(here, there)) ** 0.5
        if best is None or dist < best[2]:
            best = (name, ITEMS[name]["slot"], dist)
    nearest, slot, dist = best
    if dist > NEAR_MATCH:
        return None, nearest, dist
    return slot, nearest, dist

