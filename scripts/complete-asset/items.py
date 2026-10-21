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
    "Helmet": dict(placer="hat", acceptance="shell", conform=False, median_allowed_m=0.060,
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
PLACER_NAMES = ("shirt", "pants", "hat", "boots", "gloves", "backpack")

# Sleeve-placement methods. `False` (the default) is the graded sleeve drop, which rotates a T-posed sleeve
# down by the body's own arm angle; "landmarks" is `sleeve_landmark.py`, which walks inward from the cuff
# boundary loop and reparameterises the sleeve onto shoulder -> elbow -> wrist. They are alternatives, not
# stages: the landmark pass requires the drop to have been skipped, so a row may not ask for both.
SLEEVE_FIT_METHODS = ("landmarks",)
# Must match `sleeve_landmark.SLEEVE_ANCHORS`; kept here so the registry can refuse a typo at plan time rather
# than have the Blender pass refuse it mid-run.
SLEEVE_ANCHORS = ("armhole", "shoulder")

# -----------------------------------------------------------------------------------------------------------
# The ten known rows. THIS IS THE REPRODUCTION FIXTURE: declaring these ten must reproduce build 24's numbers
# for every one of them. Each value is what the fit hard-codes today, so a disagreement is a bug in this file.
#
# Only the fields that differ from the slot defaults are listed. Every stand-off is spelled out deliberately:
# rigidity does NOT predict it (Chest splits 2.4x, Legs and Feet and Helmet split 1.2x, and the Feet "pair" is
# two boots), and the Helmet slot alone needs two different values.
# -----------------------------------------------------------------------------------------------------------
ITEMS = {
    "White_Shirt":   dict(slot="Chest",  conform=True, shaped=True),
    "Camo_Pants":    dict(slot="Legs",   conform=True, pants=True),
    "Camo_Hat":      dict(slot="Helmet", median_allowed_m=0.050),
    "Camo_boots":    dict(slot="Feet",   median_allowed_m=0.075),
    # The backpack is authored in the Cape slot, not Shoulders - `scripts/blender/ExportOutfitSet.ps1:60,66`
    # is the project's own working manifest and it says Cape. Shoulders has no placer of its own.
    "Backpack":      dict(slot="Cape",   median_allowed_m=0.320),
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
    "Swat Armour":   dict(slot="Chest",  median_allowed_m=0.120, shell_clear=True, shaped=False,
                          sleeve_fit="landmarks", sleeve_wrap=0.7, sleeve_ramp_m=0.60, sleeve_anchor="shoulder",
                          torso_hem_bone="lower_back", collar_lift_m=0.099, collar_dip_m=0.040,
                          poly_budget=1500),
    "Swat Pants":    dict(slot="Legs",   median_allowed_m=0.060, shell_clear=True, pants=False,
                          poly_budget=1000),
    "Swat Boots":    dict(slot="Feet",   median_allowed_m=0.090, poly_budget=500),
    "Swat Helmet":   dict(slot="Helmet", median_allowed_m=0.060, rotate_z=True, poly_budget=500),
    # 500, not 1000: measured side by side, the 500-quad gloves are indistinguishable from the 1000 ones at
    # knuckle pad, palm pad, strap and all five fingers, and the atlas is no coarser - 1174 tex/m against 1188,
    # because half the mesh means less surface to pack (uv area 0.491 against 0.507). The cut also gets cheaper:
    # 14 quads sealed instead of 33 for the same two wrist openings.
    "Swat Gloves":   dict(slot="Hands",  median_allowed_m=0.060, shell_clear=True, poly_budget=500),
}

# Fields a caller may override per run without editing this file.
OVERRIDABLE = ("median_allowed_m", "poly_budget", "skip_retopo", "requires_aperture")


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
    merged["source_object"] = source_object
    merged["item_name"] = merged.get("item_name") or (source_object + "_M")
    merged["slug"] = merged.get("slug") or slug(source_object)
    for key in ("rotate_z", "shell_clear", "route_sleeves", "skip_retopo", "requires_aperture"):
        merged.setdefault(key, False)
    # `sleeve_fit` is a METHOD NAME, not a flag: False (the graded sleeve drop, the default) or "landmarks"
    # (the garment's own cuff->armhole walk). It is set per item rather than per slot because the drop is
    # correct for a T-posed source and wrong for an A-posed one, which is a property of the MESH.
    merged.setdefault("sleeve_fit", False)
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
    # `shaped` and `pants` select two families of passes, and they are the two flags a new item is most likely
    # to get wrong by omission. Declaring neither used to mean "no shirt passes and no trouser passes", which
    # is right for a rigid plate and wrong for a dropped-in shirt. So they default from the PLACER - the
    # pipeline literally calls them `place_shirt` and `place_pants` - and a rigid item overrides them (Swat
    # Armour sets shaped=False, Swat Pants sets pants=False, both of which build 24 confirms).
    merged.setdefault("shaped", merged["placer"] == "shirt" and merged["acceptance"] == "cloth")
    merged.setdefault("pants", merged["placer"] == "pants")
    merged.setdefault("apertures", None)
    merged.setdefault("islands_expected", None)

    for key, value in (overrides or {}).items():
        if value is None:
            continue
        if key not in merged and key not in OVERRIDABLE:
            raise ItemError("cannot override %r - known fields are %s"
                            % (key, ", ".join(sorted(merged))))
        merged[key] = value
    validate(merged)
    return merged


def validate(row):
    """Structural checks only. The wardrobe-slot vocabulary belongs to Unity and is deliberately not copied."""
    name = row.get("source_object")
    placer = row.get("placer")
    if placer is None:
        raise ItemError("%r has no placer yet, so it cannot be fitted. Its slot (%s) is declared with "
                        "placer=None on purpose: under-wear sits like a shirt or trousers and which one it "
                        "is has not been measured." % (name, row.get("slot")))
    if placer not in PLACER_NAMES:
        raise ItemError("%r names placer %r; the pipeline has %s"
                        % (name, placer, ", ".join(PLACER_NAMES)))
    if row.get("acceptance") not in ("cloth", "shell"):
        raise ItemError("%r has acceptance %r; must be 'cloth' or 'shell'" % (name, row.get("acceptance")))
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
    # `or 0.0`: validate() is also called on rows built by hand, by the self-check and by callers that only
    # override a couple of fields, so a MISSING key has to mean