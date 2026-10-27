"""Equip the master's `Clothes Source` garments onto both UMA bodies, with weights.

WHY THIS IS NOT "PARENT AND DONE"
---------------------------------
The five garments arrived from an asset pack and were normalised so that **each garment's longest
dimension is ~0.95 m** - measured: Backpack 0.9494 (Z), Camo_boots 0.9511 (Y), Camo_Hat 0.9483 (Y),
Camo_Pants 0.9505 (Z), White_Shirt 0.9529 (X). That is not a coincidence and it is not one scale error;
each garment needs its own factor derived from the body it goes on. Pants happen to read correctly
because a trouser's longest dimension really is ~0.95 m; the hat is ~3x oversized.

They are also in a display arrangement, not a worn one: `Camo_boots` is two boots laid out front-to-back
along local Y, and `Camo_Hat`'s long axis is front-to-back with the brim included.

Order per garment, and each step is there because skipping it fails:

  1. BAKE the object transform into the mesh, so every garment is in world metres.
  2. SCALE from a body landmark, never a hard-coded number - the same spec then works on both bodies.
  3. ORIENT only where a measurement says so (brim end, strap side, heel end).
  4. PLACE against the body's own bones (`LeftFoot`, `Head`, `LowerBack`, ...).
  5. CLEAR PENETRATION ONLY - vertices inside the body are pushed out along its normal. Deliberately
     NOT an inflate-to-a-shell pass: this repo measured that distorting 88 triangles at a collar.
  6. TRANSFER WEIGHTS from the body surface by nearest-face inverse-distance blending, pruned to 4
     influences and normalised. Bone-heat auto-weighting is documented here as failing one-sided on
     garments (left/right mass ratio 34.95); copying the body's own weights is what works.
  7. MATCH THE BODY'S OBJECT TRANSFORM exactly, then parent + armature modifier. A garment left at a
     different object scale than the body it is skinned to is the classic 100x blow-up - and the UMA
     rigs here carry an object scale of 0.0100 while world-space metres are 1.0.

Run (measure only, writes a report, never saves the blend):
  blender --background <master.blend> --python scripts/blender/EquipClothesOnUmaBody.py -- \
      --report A:\Zombera\clothes-fit\dry-run.txt --dry-run

Run (writes the equipped blend):
  blender --background <master.blend> --python scripts/blender/EquipClothesOnUmaBody.py -- \
      --output A:\Zombera\master-uma-export\Master_with_UMA_equipped.blend \
      --report A:\Zombera\clothes-fit\equip-report.txt
"""

import argparse
import collections
import heapq
import json
import math
import os
import sys

import bpy
from mathutils import Matrix, Quaternion, Vector
from mathutils.bvhtree import BVHTree

# `--stop-after <stage>`: leave the run the moment that stage has been written. Set once from the parsed options
# below (before any build starts); empty means run to the end. Declared up here because `dump_stage` reads it and
# `dump_stage` is called from deep inside a build.
_STOP_AFTER = [""]
# The item name currently being fitted. `place_gloves` is handed the OBJECT, whose name can be a suffixed copy, so
# it cannot look itself up in the registry sets (GLOVE_SWAP_GARMENTS, GLOVE_FINGER_GARMENTS) on its own.
_PLACING_ITEM = [""]

argv = sys.argv
_sep = argv.index("--") if "--" in argv else len(argv)
_p = argparse.ArgumentParser(prog="EquipClothesOnUmaBody")
_p.add_argument("--output", default=None, help="save the equipped blend here (omit to never save)")
_p.add_argument("--report", default=r"A:\Zombera\clothes-fit\equip-report.txt")
_p.add_argument("--render", default=None, help="directory for isolated proof renders")
_p.add_argument("--dry-run", action="store_true", help="measure and report only, never save")
_p.add_argument("--bodies", default="Male,Female")
_p.add_argument("--garments", default="White_Shirt,Camo_Pants,Camo_Hat,Camo_boots,Backpack")
_p.add_argument("--spec", default="",
               help="path to a JSON file of item rows written by scripts/complete-asset/pipeline.py from "
                    "items.py. When given, it OWNS every per-garment decision: PLACERS, ON_BODY_MEDIAN, "
                    "CRADLE_GARMENTS, SHAPED_GARMENTS, PANTS_GARMENTS and all four comma-list flags are rebuilt "
                    "from the rows, --garments becomes the row list, and a row that resolves to no object refuses "
                    "the run instead of being dropped. Without this, eleven decisions are keyed by name and a "
                    "new item silently loses every one of them")
_p.add_argument("--shell-clear-garments", default="",
               help="comma list of garment names that --shell-clear inside applies to. Empty means all, which is "
                    "the old behaviour. Needed once one shell must be cleared and another must not: raising a "
                    "CLOSED shell's inner wall onto the body is what collapsed the cap (6 self-intersections -> "
                    "449), while a vest or a pair of trousers needs exactly that to stop the body showing through it")
_p.add_argument("--glove-scale", type=float, default=1.06,
               help="multiplier on the body's measured HAND reach when sizing a glove. Above 1 leaves clearance "
                    "over the fingers; a glove sized to exactly the hand intersects it")
_p.add_argument("--glove-roll", type=float, default=0.0,
               help="degrees to roll each glove about the arm axis after it is pointed down the arm. The direction "
                    "solve leaves the roll arbitrary, so a glove whose palm faces the wrong way is one number, "
                    "mirrored between the hands")
_p.add_argument("--glove-swap", action="store_true",
               help="give each hand the OTHER cluster. A mirror-pair test cannot detect a swapped assignment "
                    "(two correct halves exchanged still mirror), so this exists to settle it by measurement")
_p.add_argument("--glove-no-mirror", action="store_true",
               help="do NOT reflect a glove that turns out to be the same hand twice. On by default, because no "
                    "rotation in this chain can put a right glove on a left hand; this exists only to A/B it")
_p.add_argument("--glove-fingers", action="store_true",
               help="slide each glove finger's cloth along its hand finger until the tube reaches the fingertip, "
                    "fading to zero at the knuckle. The authored fingers are 22-91 mm short, which no rigid "
                    "placement can close")
_p.add_argument("--glove-prefitted", action="store_true",
               help="the glove source is ALREADY on the hands (e.g. built from the hand's own surface), so skip "
                    "placement and only transfer weights and parent it. The placer cannot be run on a fitted "
                    "glove: it re-sizes and re-aims from the source geometry and would move it off the hand again")
_p.add_argument("--stop-before-weights", action="store_true",
               help="stop after the PLACEMENT and its geometry passes, before the weight transfer, the parenting "
                    "and the armature modifier, then write the placed objects and close-ups framed on them. "
                    "Weighting cannot move a vertex (it only assigns bone indices), so every visible defect in a "
                    "placement-only file is the placement's")
_p.add_argument("--rotate-z-garments", default="",
               help="comma list of garments to turn 180 degrees about their own vertical centre line after "
                    "placement. For a source authored facing the other way: the SWAT helmet's rear skirt was "
                    "measured protruding 0.23 m toward -Y, which is the body's FRONT, i.e. it was on backwards")
_p.add_argument("--route-sleeves-garments", default="",
               help="comma list of garments whose sleeves are bent onto their arm axis after placement, by the "
                    "GARMENT's own sleeve direction rather than by proximity to the body's arm. Needed when a "
                    "sleeve is authored pointing straight out: the far end of a T-posed sleeve is too far from the "
                    "diagonal arm axis to be weighted, so the drop never reaches it")
_p.add_argument("--route-sleeves-ramp", type=float, default=0.30,
               help="fraction of the sleeve over which the bend fades in from the shoulder, so it does not tear")
_p.add_argument("--route-sleeves-wrap", type=float, default=0.0,
               help="0..1. How far to wrap the sleeve ONTO the arm: each sleeve vertex is moved radially to the arm "
                    "own measured section plus a clearance, keeping its station and angle. A flat sleeve panel stays "
                    "flat when it is merely bent onto the arm axis, and hangs beside the arm with the body visible "
                    "inside it - which is exactly what the SWAT armour's sleeves did")
_p.add_argument("--route-sleeves-clear", type=float, default=0.010,
               help="metres of clearance held outside the arm when wrapping")
_p.add_argument("--route-sleeves-reach", type=float, default=0.0,
               help="0..1. How far to stretch the sleeve along the arm until its tip meets the wrist. 1 makes a "
                    "long-sleeved garment reach the hand; 0 leaves the sleeve its authored length")
_p.add_argument("--sleeve-fit-garments", default="",
               help="comma list of garments whose sleeves are placed by `sleeve_landmark.py` instead of the "
                    "graded sleeve drop. THE DROP IS THEN SKIPPED for them: it rotates a T-posed sleeve DOWN by "
                    "the body's arm angle (41.63 deg here) and the SWAT armour's sleeves are already authored at "
                    "62.4 deg, so the drop takes them to 104 deg - past vertical and across the torso - while its "
                    "proximity band reaches only 53 of 981 shell vertices. Reparameterising along the sleeve's own "
                    "length onto the arm's own stations fixes pose and length together")
_p.add_argument("--sleeve-wrap", type=float, default=0.0,
               help="0..1. OPTIONAL extra pull-in, on top of the faithful radius scaling. The default 0.0 keeps "
                    "the garment's authored bulk: the radius is already scaled by the same factor the sleeve is "
                    "shortened by, which is what makes the map locally a similarity. Measured prediction for the "
                    "armour: cuff 0.031-0.036 m against a ~0.030 m wrist, i.e. millimetres of natural clearance "
                    "with no tuning. Raise this only for a garment that should read as skin-tight")
_p.add_argument("--sleeve-ramp-m", type=float, default=0.20,
               help="metres of surface distance over which the map fades in from the armhole. w=0 AT the "
                    "armhole is what keeps it sewn to the torso - a vertex there does not move at all - and the "
                    "ramp is what has to carry the re-aiming, so it is measured in RINGS, not taste. Rings on "
                    "this mesh are ~0.045 m apart: 0.10 m put only 2-3 rings across the whole fade and measured "
                    "x9.4 and x16.4 edge stretch; 0.20 m spreads it over five")
_p.add_argument("--sleeve-tube-gain", type=float, default=2.8,
               help="a surface ring whose mean radius exceeds this multiple of the BODY's measured arm radius "
                    "is not sleeve. A BACKSTOP, not the primary test: on this loose vest the armhole ring "
                    "measures 0.17-0.20 m against an arm of 0.0718 m, so 1.9 cut the walk off mid-upper-arm and "
                    "left the shoulder cap bare. The primary test is 'nearer the arm's own segment than the "
                    "spine', which has no scale and needs no calibration")
_p.add_argument("--sleeve-roll", type=float, default=None,
               help="degrees to roll the sleeve about its own axis. UNSET by default, which means the frames are "
                    "parallel-transported from the cuff and the garment's own twist is carried across. Set a "
                    "number only when a fabric seam reads on the wrong side")
_p.add_argument("--sleeve-max-share", type=float, default=0.45,
               help="refuse a side whose selection takes more than this share of the garment's faces. This is "
                    "the guard against `route_sleeves`' failure mode, which selected the torso's side panels and "
                    "turned the flank into a sheet (placed 399 -> 814 self-intersections)")
_p.add_argument("--sleeve-measure", action="store_true", default=False,
               help="run the landmark pass in ANALYSE mode: print the band table and every measurement, change "
                    "no geometry. Use it on a new item before trusting the stop band")
_p.add_argument("--sleeve-dump", dest="sleeve_dump", default="",
               help="write every vertex the landmark sleeve pass mapped - band, t, weight k, position before "
                    "and after - as JSON. The pass reports ONE worst-stretch number for the whole sleeve, which "
                    "cannot say whether a tear is a fold, a crossed ring or the armhole seam, and the placer's "
                    "placement (1.38 m on the armour) makes a two-blend diff measure the placement instead")
_p.add_argument("--sleeve-anchor", dest="sleeve_anchor", default="armhole", choices=("armhole", "shoulder"),
               help="where the landmark map's destination path starts. `armhole` keeps the selected sleeve's own "
                    "armhole ring where it is, which makes the elbow and the wrist exact. `shoulder` starts it at "
                    "the shoulder joint so the top of the sleeve covers the deltoid - measured, the armhole ring's "
                    "centroid is 0.205 m down the arm, so `armhole` places the sleeve top there by construction")
_p.add_argument("--sleeve-blend", dest="sleeve_blend", default="ramp", choices=("ramp", "relaxed", "arm"),
               help="how the landmark map's weight is spread. `ramp` is a smoothstep over --sleeve-ramp-m of "
                    "surface distance. `relaxed` relaxes the target displacement over the whole mesh. `arm` "
                    "takes the weight from the BODY's own arm-bone share, so the seam lands on the deltoid "
                    "instead of at a geodesic distance up the sleeve - it answers 'is this sleeve or torso' "
                    "rather than 'how far up the sleeve is it', which is the conflation that makes the sleeve "
                    "drag the torso with it")
_p.add_argument("--sleeve-decay-m", dest="sleeve_decay_m", type=float, default=0.15,
               help="metres of surface either side of the selection boundary over which `relaxed` may bend the field")
_p.add_argument("--sleeve-relax-iters", dest="sleeve_relax_iters", type=int, default=80)
_p.add_argument("--sleeve-looseness", dest="sleeve_looseness", type=float, default=0.0,
               help="how many times the arm's own circumference this garment is DESIGNED to be, used as the "
                    "landmark map's radius target. 0 = measure it, which is the default and is what makes it "
                    "reproducible: the cuff boundary loop's perimeter over the body's wrist section gave 1.854 "
                    "and 1.843 on the two sides of the SWAT armour, and pulling toward the body's own section "
                    "instead asked for 1.0x, making a loose tactical sleeve skin-tight")
_p.add_argument("--sleeve-cap-reach", dest="sleeve_cap_reach", type=float, default=0.0,
               help="metres about the shoulder joint to take the SHOULDER CAP from; 0 disables it. The cap "
                    "cannot come from the walk - measured, raising --sleeve-tube-gain moved the armhole end "
                    "from 0.229 to 0.330 m AWAY from the joint because the wavefront crosses the chest - so the "
                    "cloth over the deltoid is selected geometrically and resized about the joint. Needs "
                    "--sleeve-blend relaxed so it joins the sleeve without a seam")
_p.add_argument("--sleeve-cap-over", dest="sleeve_cap_over", type=float, default=0.5,
               help="how far towards the NECK the cap may reach, as a share of the shoulder->neck distance. "
                    "This is what stops the cap eating the collar")
_p.add_argument("--sleeve-cap-clear", dest="sleeve_cap_clear", type=float, default=0.012,
               help="metres the resized cap stands off the body")
_p.add_argument("--sleeve-cap-shape", dest="sleeve_cap_shape", type=float, default=0.0,
               help="0 = resize the whole cap by ONE scale about the joint, which keeps an armour pad's shape "
                    "and volume; 1 = project every vertex onto the body, which flattens it to a shell")
_p.add_argument("--standoff", type=float, default=0.015,
               help="every garment vertex is held at least this far outside the body surface")
_p.add_argument("--max-influences", type=int, default=4)
_p.add_argument("--no-conform", dest="conform", action="store_false",
               help="disable the conform pass and fall back to pushing vertices out only")
_p.add_argument("--conform", action="store_true", default=True,
               help="run the conform pass (project + smooth offsets + relax + repair) instead of only "
                    "pushing vertices out; this is what makes the garment LIE on the body. ON by "
                    "default: it measured better on every metric on both bodies")
_p.add_argument("--conform-iterations", type=int, default=8)
_p.add_argument("--conform-smooth", type=int, default=5)
_p.add_argument("--conform-relax", type=int, default=12)
_p.add_argument("--conform-relax-strength", type=float, default=0.6,
               help="tangential relax strength per pass. 12 passes at 0.6 measured folds 5.9%% and "
                    "lumpiness 11.2%% on the female shirt, against 11.0%% and 21.2%% with no conform - "
                    "this is what irons out the wrinkles authored into the cloth")
_p.add_argument("--conform-taubin", action="store_true",
               help="replace the conform relax's plain neighbour-averaging with a Taubin lambda|mu "
                    "step, which does not shrink an open boundary (hem, cuffs, collar) on every pass. "
                    "OFF by default; with it off the relax is the original arithmetic. Measured against "
                    "the crop-top problem: 24 conform iterations without it pulled the hem to the ribs")
_p.add_argument("--conform-pin-boundary", type=int, default=0, metavar="RINGS",
               help="pin every vertex within RINGS graph rings of an open boundary (hem, cuffs, "
                    "collar) so the relax cannot move it; 0 pins nothing. Measured against the crop-top "
                    "problem, where repeated relax passes walked the hem 20+ cm up the torso")
_p.add_argument("--conform-stiffness", type=float, default=0.85)
_p.add_argument("--conform-max-move", type=float, default=0.06,
               help="metres a vertex may be displaced per conform iteration. The stage trace showed conform "
                    "taking the female shirt from 8 to 38 edges over 80 deg while settle and equidistribute "
                    "held it there, so projection is what makes the creases; a tighter cap stops one vertex "
                    "being flung across a curved shoulder while its neighbours stay put")
_p.add_argument("--conform-boundary", type=float, default=1.0,
               help="how much a boundary vertex (collar, hem, cuff) still projects; 0 would hold the "
                    "opening exactly where it was authored")
_p.add_argument("--conform-garments", default="White_Shirt,Camo_Pants",
               help="which garments get the conform family (conform + equidistribute + iron). Measured "
                    "per garment, this must be the DRAPED pieces only: the shirt and trousers come out at "
                    "0 self-intersecting face pairs, while a cap (697) and a pair of boots (473) are "
                    "destroyed by it, because a closed shell around a head or a foot is supposed to stand "
                    "off and projecting it collapses the shape")
# everything else is a shell: closed, shape-holding, expected to intersect the body with its inner wall
# THE POLICE SHIRT AND TROUSERS ARE CLOTH, not shells: they are a soft uniform over a body, and `--check` holds
# this set and the registry's `acceptance` to the same answer in both directions.
CRADLE_GARMENTS = {"White_Shirt", "Camo_Pants", "Swat Armour", "Swat Pants", "Swat_Gloves",
                   "Fire_Mans_Gloves", "Police_Shirt", "Police_Pants",
                   # The six 2026-10-25 imports accept as cloth (the slot default), and `selfcheck` holds this
                   # set to the registry's `acceptance` in both directions.
                   "Button_Up_Shirt", "Long_shirt", "Singlet_Shirt", "Denim_Shorts", "Gym_Shorts",
                   "Leather_Pants",
                   # The six jackets are Chest/cloth, so the registry resolves them `shaped`; both literals
                   # are what `selfcheck` compares the resolved row against, and every one of these is set
                   # by `apply_spec` in a spec run. They are a new ITEM here, not a new decision.
                   "Denim_Jacket", "Hi_Vis_Jacket", "High_Collared_Jacket", "Plaid_Jacket",
                   "Brown_Leather_Jacket", "Fur_Rimmed_Jacket",
                   # THE 12 REMAINING NEW GARMENTS (fit-new12). The five glove pairs and the two trousers
                   # resolve `acceptance="cloth"` from Hands/Legs, so `selfcheck` holds this set to that in
                   # both directions. Footwear is Feet -> `shell` and must NOT be here.
                   "Black_Tactical_Gloves", "Brown_Leather_Gloves", "Boxing_Gloves", "Rubber_Gloves",
                   "Surgical_Gloves", "Hi_Vis_Pants", "Suit_Pants"}
# Garments whose sleeves are mapped by `sleeve_landmark.py` from the garment's own natural points (cuff
# loop -> armhole walk -> elbow at half length, wrist at full length) instead of by the graded drop. The
# drop is SKIPPED for these, because the two are different answers to the same question and running both
# would re-rotate a sleeve that is about to be reparameterised.
#
# The registry is the only writer: `apply_spec` rebuilds this set from the item rows (`sleeve_fit`), which
# is why nothing here is keyed by name.
SLEEVE_LANDMARK_GARMENTS = set()
# Garments whose sleeve is NOT re-placed at all (`sleeve_fit="keep"`): the drop, the landmark map and the
# post-map trim are all skipped, so the sleeve ships exactly as the source authored it. This is for a source
# whose sleeve is already the tube that ships - a rebuilt shell swept along the bone path - where any map
# re-derives geometry that is already right. Rebuilt the same way: `apply_spec` is the only writer.
SLEEVE_KEEP_GARMENTS = set()
# Garments whose SOURCE was generated on this body's own measurements (`body_built` in the registry): the fit must
# not rescale them. `place_shirt` sizes a garment by its collar-to-hem span, which is right for an authored asset
# and wrong for a mesh swept onto the body - measured on the rebuilt armour, the rescale was x1.1535 and moved each
# sleeve's cuff 0.1095 / 0.1098 m PAST the wrist. `apply_spec` is the only writer, as above.
BODY_BUILT_GARMENTS = set()
# Garments whose fingers are LENGTHENED after placement (`glove_fingers` in the registry): each finger's cloth is
# slid along that hand finger until its tube reaches the fingertip. Off by default because it changes the authored
# mesh, and because an item fitted through a stored field must keep the input that field was captured from. It only
# ever lengthens (a finger already long enough is skipped), so it is safe for a short authored pair and pointless
# for a long one. `apply_spec` is the only writer.
GLOVE_FINGER_GARMENTS = set()
# Garments whose glove halves are a genuine LEFT/RIGHT pair assigned to the WRONG hands (`glove_swap` in the
# registry). The placer then gives each hand the farther cluster instead of the nearer one, and reflects nothing:
# reflecting one half of a real pair turns it into the other hand, so both will end up the same. `apply_spec` is the
# only writer, like the sets around it.
GLOVE_SWAP_GARMENTS = set()
# Garments where a specific hand's shell must be REFLECTED (`glove_reflect="L"`, `"R"` or `"LR"` in the registry),
# overriding the measurement. This exists because the measurement cannot settle it: the interpenetration score is
# flat on a glove whose silhouette is nearly symmetric, so it chose "as authored" for a shell that is visibly the
# wrong hand. A person looking at the placer decides it once, and it belongs next to the swap decision.
GLOVE_REFLECT = {}
# Garments whose sleeves are PLACED by the walk rather than REBUILT by the map (`sleeve_fit="rigid"`): the same
# selection, then a turn about the shoulder onto the arm's axis and an axial-only scale that stops the cuff on the
# wrist. Radii are never scaled, so the authored tube survives. `apply_spec` is the only writer.
SLEEVE_RIGID_GARMENTS = set()
# Garments whose long sleeve is placed BEFORE the conform by `garment_long_sleeve.py` (`sleeve_fit="arm"`):
# cuff -> armhole walk, then a bend at the elbow onto wrist -> elbow -> the sleeve's own armhole ring, with an
# axial-only scale. The conform has already flattened the thin Long_shirt sleeve by the time the rigid pass
# sees it (measured: cuff r 0.0346 -> 0.0103, 2 bands survived, 42.7 deg kink), which is why this one runs
# earlier. `apply_spec` is the only writer; empty means every other garment is byte-identical.
SLEEVE_ARM_GARMENTS = set()
# Garments whose hanging sleeve is placed by `garment_jacket_sleeve.py` (`sleeve_fit="jacket"`): the jacket-only
# bounded selector (cuff -> armhole, stopping before the hem/front boundary), a rigid turn about the shoulder
# with a 3-ring seam blend, then a per-band tube rebuild on the body's wrist->elbow->shoulder path. Runs before
# the conform like the arm path. `apply_spec` is the only writer; empty means every other garment is byte-identical.
SLEEVE_JACKET_GARMENTS = set()
# Per-row OPT-IN for the jacket pass, both empty/None by default so every row that does not set them is
# byte-identical to the committed fit. `jacket_ring_map="authored"` swaps the geodesic ring station for the
# authored-station mapping (garment_jacket_rings.py): it helped Denim/Hi_Vis/Brown but hurt the three
# adopted jackets, so it can only ever be set per row. `jacket_point_clear="normal"` adds the targeted
# face-centre clearance that removes the last 1-7 inside face centres on the committed path.
JACKET_RING_MAP = {}
JACKET_POINT_CLEAR = set()
_p.add_argument("--conform-sleeve", type=float, default=1.0,
               help="conform strength outboard of the shoulder joint. Projecting a sleeve as hard as the "
                    "torso collapses the sleeve tube into a flat shelf, so <1 is sometimes better")
_p.add_argument("--conform-shoulder", type=float, default=1.0,
               help="conform strength within --conform-shoulder-radius of a shoulder joint, blending back "
                    "to 1.0 further out. The stage trace showed conform creating 31 sharp edges on the "
                    "female shirt against 11 on the male, concentrated at the shoulders, so this is where "
                    "to give the projection less authority without weakening the whole fit")
_p.add_argument("--conform-shoulder-radius", type=float, default=0.13)
_p.add_argument("--sleeve-ramp", type=float, default=0.16,
               help="metres over which the sleeve-drop rotation reaches full angle. A rotation preserves "
                    "edge length, but a GRADED rotation does not: neighbours rotated by different amounts "
                    "stretch the edge between them. Measured on the shirt: 0.05 gave folds 12.1%% and "
                    "lumpiness 13.3%%, 0.16 gave 7.5%% and 9.1%% - a wider ramp is strictly better here")
_p.add_argument("--settle-passes", type=int, default=10,
               help="incremental stand-off passes (see garment_fit.settle); replaces the teleporting "
                    "clearance pass, which measured stretch x5-6 on the shirt")
_p.add_argument("--settle-step", type=float, default=0.008,
               help="metres a vertex may move per settle pass; small steps are what keep edges intact")
_p.add_argument("--shell-clear", choices=["none", "inside"], default="none",
               help="what to do about body penetration on a shell (cap, boots, backpack). 'inside' pushes "
                    "vertices out of the body, which is right for cloth and destructive for a closed shell: "
                    "a cap's inner wall is supposed to be inside the skull, and pushing it out took that "
                    "garment from 6 self-intersecting face pairs to 449")
_p.add_argument("--chord-passes", type=int, default=0,
               help="repair passes for facets that cut through the body between their corners. OFF by "
                    "default because it was measured not to pay: on the male shirt, 4 passes took chords "
                    "10 -> 6 but stand-off max 40 -> 83 mm and stretch x5.7 -> x8.4, i.e. it bought 4 "
                    "chords with a visible bulge. At 438 quads a chord through the bust cannot be cleared "
                    "by moving existing vertices - it needs a finer mesh, and subdividing would change the "
                    "vertex count and destroy the skin weights")
_p.add_argument("--equidistribute", type=int, default=12,
               help="passes that spread the cloth evenly over the BODY SURFACE. A garment carrying more "
                    "material than it needs lands several vertices on one spot, and that pile-up is the "
                    "crease: measured 16.8%% bunching with a peak of 11 vertices in one 2 cm body cell on "
                    "the creased female shirt, against 8-9%% and peak 7-8 elsewhere")
_p.add_argument("--equidistribute-strength", type=float, default=0.5)
_p.add_argument("--unfold", type=int, default=0,
               help="passes that push out triangles facing INTO the body. These are what a crease "
                    "actually is: 16 of them in one cluster on the female chest rendered as a single "
                    "hard-edged dark patch while every other metric said the shirt was fine")
_p.add_argument("--unfold-gain", type=float, default=0.6)
_p.add_argument("--flip-folded", action="store_true", default=False,
               help="re-orient facets whose lit side faces into the body. Cloth is two-sided, so which side "
                    "is front is arbitrary there; what is not arbitrary is that the renderer shows the inner "
                    "face and it reads as a dark tear")
_p.add_argument("--no-flip-folded", dest="flip_folded", action="store_false")
_p.add_argument("--subdivide", type=int, default=0,
               help="subdivide the garment before fitting (0 = off, 1 = quadruple the faces). A 438-quad "
                    "shirt cannot follow a shoulder's curvature without creasing, and the stage trace kept "
                    "blaming conform for creases it had no resolution to avoid. Safe here because weights are "
                    "transferred from the body AFTER geometry, so new vertices get correct weights")
_p.add_argument("--fill-dips", type=float, default=0.0,
               help="lift vertices that sit in a local dip behind their neighbours (the crevice that "
                    "self-shadows). 0 disables; 0.7 is a sensible gain")
_p.add_argument("--repair-folds", action="store_true", default=False,
               help="delete the doubled-back facets of a fold-over and refill the hole. The topology change "
                    "rounds 3-12 concluded was needed for the female shirt's slot; safe here because weights "
                    "are transferred afterwards, and guarded to refuse if more than 32 faces are implicated")
_p.add_argument("--stretch-cap", type=float, default=3.5,
               help="pull back authored edges that grew beyond this multiple. 0 disables. Measured: the "
                    "trousers, otherwise the best-fitting garments here, carry one edge at x8.4")
_p.add_argument("--final-relax", type=int, default=12,
               help="tangential ironing passes AFTER the stand-off is established. Order matters: relaxing "
                    "inside conform, before the cloth is on the surface, left a visible crease on the "
                    "female shirt while every metric stayed good")
_p.add_argument("--final-relax-strength", type=float, default=0.45)
_p.add_argument("--smooth-folds", type=int, default=30,
               help="passes that flatten tucks (surface turned back on itself). These are what a torn "
                    "dark patch actually is: you are seeing the inside of the cloth through the tuck")
_p.add_argument("--smooth-folds-strength", type=float, default=0.75)
_p.add_argument("--weight-smooth", type=int, default=14,
               help="passes of weight smoothing over the garment topology. Without it, weights come from the "
                    "nearest body point per vertex and adjacent vertices can bind to different bones; measured,"
                    " that stretched the shirt to x15.5 and the backpack to x49.7 their rest edge lengths "
                    "part-way through the existing animation, while the rest pose measured perfect")
_p.add_argument("--weight-smooth-shell", type=int, default=40,
               help="weight-smoothing passes for shells (cap, boots, backpack). A rigid object wants a flatter "
                    "field than cloth, so it gets more passes than --weight-smooth")
_p.add_argument("--sleeve-shorten", type=float, default=0.0,
               help="metres to pull the sleeve free end inboard along the arm. Different from --sleeve-trim, which "
                    "shrinks the RADIUS: 4 of the female shirt 5 folded faces touch a BOUNDARY vertex and those "
                    "loops are collar, hem and the two cuffs, so the fold is at the cuff edge on the upper arm")
_p.add_argument("--garment-scale", type=float, default=1.30,
               help="multiplier on the computed scale for the SHIRT placer only. `place_pants` sizes to its own "
                    "waist-to-ankle target and never reads this, so it does not tune a trouser. The hand-equipped "
                    "reference sheets put the shirt hem 29 cm lower than this pipeline does, so the scale is the "
                    "prime suspect for the placement difference; 1.0 = use the computed collar-to-hem target")
_p.add_argument("--hem-offset", type=float, default=0.0,
               help="metres added to the LowerBack hem target. Negative lengthens, positive shortens. The blend "
                    "starts at Spine1 so the taper sits in the mid torso")
_p.add_argument("--hem-below-hip", type=float, default=0.60,
               help="metres to push the hem BELOW the hip joint. 0 = at the hip. Only vertices below the waist "
                    "move, so sleeve rings and armholes keep the size the uniform scale gives them")
_p.add_argument("--torso-hem-bone", dest="torso_hem_bone", default="",
               help="name of a body landmark in the L dict ('lower_back', 'spine1', ...) whose HEIGHT the "
                    "garment's bottom opening is compressed up to, leaving the arm sleeves where they are. "
                    "This is not --hem-lift: measured on the armour the torso and BOTH sleeves are one shell of "
                    "981 verts, the cuffs hang at 1.2173 m and the lower back is at 1.2657 m, so any translation "
                    "of everything below the waist drags the cuffs off the wrists. A z-compression about the "
                    "blend, with the sleeve vertices held, is the only move that cannot do that")
_p.add_argument("--torso-hem-arm-clear", dest="torso_hem_arm_clear", type=float, default=0.10,
               help="metres from an arm bone within which vertices are treated as sleeve and held still")
_p.add_argument("--torso-hem-spread", dest="torso_hem_spread", type=float, default=0.10,
               help="metres of shell over which the compression blends into the held sleeve")
_p.add_argument("--hem-lift", dest="hem_lift", type=float, default=0.0,
               help="metres to raise the hem, shortening the skirt while leaving the collar and shoulders where "
                    "they are. Negative lengthens. Independent of SHAPED_GARMENTS, so a rigid piece can use it. "
                    "THE BLEND STOPS BELOW THE CUFFS: `set_hem` starts at spine1 by default, which is fine for a "
                    "T-posed shirt but on an A-posed garment the cuffs hang below that, and a plain lift would drag "
                    "them off the wrists - measured, 3 cm of lift moved the cuffs 1.26 cm")
_p.add_argument("--hem-to-waist", dest="hem_to_waist", type=float, default=0.0,
               help="metres BELOW the `lower_back` landmark to put the hem, solved per body. Alternative to "
                    "`--hem-lift`, which is ONE number for both races: the trousers sit 2-3.5 cm under "
                    "`lower_back` on both, so this lands the shirt on them on either body. Measured after a "
                    "-0.20 m lift: his hem 0.9774 against a 1.0388 waistband (correct), hers 1.0138 against "
                    "1.0963 (an 8.2 cm bare midriff).")
_p.add_argument("--hem-island", dest="hem_island", action="store_true", default=False,
               help="measure and move the hem on the garment's LARGEST CONNECTED ISLAND only - its fabric shell. "
                    "A fitted garment is many islands (the police shirt has 44 over 8 faces), so `min z` belongs "
                    "to whichever strap or pocket hangs lowest, and a hem solve that targets it stretches the "
                    "strap and leaves the shirt looking unchanged.")
_p.add_argument("--hem-blend-below", dest="hem_blend_below", type=float, default=0.0,
               help="metres above the hem where the hem move starts, instead of the default blend at spine1. "
                    "The default reaches the whole lower torso, which on a SHORT garment is most of it: measured "
                    "on the cropped police shirt, a -0.14 m lift blended from spine1 pulled the shoulder and "
                    "sleeve junctions down with the skirt and opened the hem corners. A local band keeps the "
                    "sleeves, shoulders and collar exactly where the placer put them.")
_p.add_argument("--hem-restore", action="store_true", default=False,
               help="AFTER the conform relax, put the hem back on the waist line (lower_back - 0.03 m) with the "
                    "same `set_hem` blend from spine1 the placer uses. The relax shrinks an open boundary, so the "
                    "hem climbs with iterations: measured on the male shirt 8 -> 0.993 m, 16 -> 1.094, 24 -> 1.164, "
                    "32 -> 1.217. Pinning the boundary holds the hem but freezes the COLLAR loop too high (it "
                    "flares over the face), so restoring afterwards is the move that touches only the skirt")
_p.add_argument("--hem-restore-offset", type=float, default=0.0,
               help="metres added to the `--hem-restore` target. Positive shortens, negative lengthens - the same "
                    "sign convention as `--hem-offset`. Only meaningful with `--hem-restore`")
SHAPED_GARMENTS = {"White_Shirt", "Button_Up_Shirt", "Long_shirt",
                   "Denim_Jacket", "Hi_Vis_Jacket", "High_Collared_Jacket", "Plaid_Jacket",
                   "Brown_Leather_Jacket", "Fur_Rimmed_Jacket"}
PANTS_GARMENTS = {"Camo_Pants", "Leather_Pants", "Hi_Vis_Pants", "Suit_Pants",
                  # The two shorts and the police trousers now ask for trouser behaviour explicitly
                  # (`pants=True` in items.py). The live effect is the conform's boundary protection.
                  "Denim_Shorts", "Gym_Shorts", "Police_Pants"}
# TROUSERS THAT OPT INTO THE BOOT'S SHAFT CLEARANCE. The boot placer's `pants_ankle_taper` and
# `widen_boot_shaft` passes read ANOTHER garment's fitted mesh, so they are only allowed for a
# trouser whose registry row says `boot_ankle_clear=True`. Empty (the default) skips BOTH passes:
# a boot then keeps its authored shaft and cannot move a trouser, which is the row rule for
# "no boot shares this trouser's fit context". See `items.BOOT_ANKLE_CLEAR`.
BOOT_ANKLE_GARMENTS = set()
# BOOTS THAT MAY READ A FITTED TROUSER FOR THEIR OWN SHAFT WIDTH. The shipped Swat Boots did this
# (`shaft_gain=0.5` widened it to the fitted trouser); the second-pass plan-separate row would not,
# which measured 32.8/38.6 mm of shaft. The read only GROWS the boot. The taper (which MOVES the
# trouser) still requires the trouser's own `boot_ankle_clear`, so no boot can move another item.
BOOT_SHAFT_SOURCE_GARMENTS = set()
# Row opt-in for the final cuff restore (items.CUFF_ANCHORS). "" = off.
CUFF_ANCHOR_GARMENTS = {}
# Pieces that accept a hand-sculpt field (--bake-field) WITHOUT being dragged into every SHAPED_GARMENTS gate.
# The field contract is index-based, so the only requirement is that the piece reaches the shoe by the same
# vertex order it was sculpted in - not that it is a draped shirt. Keeping this separate matters: adding a name
# to SHAPED_GARMENTS would also switch on the hem, collar, cuff and neck-lift steps, and `neck_lift` in
# particular is `chest_lift if src.name in SHAPED_GARMENTS`, so it would silently reshape the fit.
FIELDED_GARMENTS = {"Swat Armour"}
_p.add_argument("--cuff-round", type=int, default=0,
               help="rings of neighbours to blend when circularising the sleeve openings. 0 disables. The cuff "
                    "rings are boundary loops and every projection pulls them toward the nearest body surface, so "
                    "under the armpit they collapse into an ellipse")
_p.add_argument("--cuff-arm-gain", type=float, default=0.0,
               help="FLOOR the sleeve opening at this multiple of the ARM's own section, measured by rays from "
                    "the arm axis. 0 disables. The default formula takes the radius from the ring's own mean, "
                    "which is circular reasoning when the ring's size is what is wrong: a pinched opening stays "
                    "pinched at its own mean. Measured - male rings sit at 0.90-0.94x his arm section and read "
                    "clean; the female's sit at the same ratio but her ring is 40 percent tighter in absolute "
                    "fabric, and her sleeve folds")
_p.add_argument("--cuff-arm-clear", type=float, default=0.0,
               help="metres added to the arm section when flooring the cuff radius; used with --cuff-arm-gain")
_p.add_argument("--cuff-even", action="store_true", default=False,
               help="redistribute a cuff rim EVENLY around the arm when it covers less than 300 degrees. The "
                    "female's rims cover only 153 degrees - they are bunched on one side, which is what a "
                    "collapsed opening IS, and no radius formula can open a bunched rim because snapping a vertex "
                    "outward along its own direction leaves it at the same angle. OFF by default: on this mesh it "
                    "opens the rim but fans the sleeve into wings, because the fabric around the rim is a flap")
_p.add_argument("--cuff-arm-bodies", default="F",
               help="which body suffixes get the arm-driven cuff floor. Defaults to F so the male's approved cuff "
                    "is untouched; the floor only ever GROWS a ring, and his is already wider than it")
_p.add_argument("--sleeve-subdiv", type=int, default=0,
               help="subdivide ONLY the sleeve's faces this many times, on the worked topology and keeping loop "
                    "UVs. 0 disables. Different from --subdivide, which runs before fitting and quadrupoles the "
                    "whole garment, re-fitting the torso onto a different base. Use this to give a sculpt pass "
                    "vertices to work with where the sleeve is too coarse to hold a tube")
_p.add_argument("--sleeve-subdiv-bodies", default="F",
               help="which body suffixes get the sleeve subdivision. Defaults to F")
_p.add_argument("--sleeve-subdiv-reach", type=float, default=0.14,
               help="metres from the arm axis within which a face counts as sleeve for the subdivision")
_p.add_argument("--recut-cuff", action="store_true", default=False,
               help="RE-CUT the sleeve opening with a plane across the arm axis instead of re-shaping the existing "
                    "rim. A rim whose vertices are bunched on one arc cannot be opened by moving them - each leaves "
                    "its own angle unchanged - so the fold has to be cut off. Bisects the sleeve perpendicular to "
                    "the arm, discards the distal fold, and leaves the tube's own cross-section as the opening")
_p.add_argument("--sleeve-sweep", action="store_true", default=False,
               help="LINE UP THE SLEEVE'S RINGS: each cross-section becomes a circle about the arm axis with its "
                    "vertices evenly spaced around it, fading in from the sleeve head so it stays sewn to the torso. "
                    "The even ANGLES are the part that matters - pushing vertices outward keeps their angle, so a "
                    "ring covering 290 degrees stays covering 290 however round it gets, and that notch is what "
                    "reads as a collapsed cuff. Off by default")
_p.add_argument("--sleeve-sweep-bodies", default="F",
               help="which body suffixes get the ring sweep. Defaults to F so the male's approved sleeve is untouched")
_p.add_argument("--sleeve-sweep-rings", type=int, default=16,
               help="how many rings to grow inward from the rim. Each ring is one edge loop, so this is a ceiling "
                    "on how far up the sleeve the sweep reaches, not a spacing")
_p.add_argument("--sleeve-sweep-blend", type=float, default=0.6,
               help="fraction of the rings counted FROM THE RIM over which the sweep fades out. The innermost "
                    "rings are the sleeve head and stay sewn to the torso")
_p.add_argument("--sleeve-sweep-reach", type=float, default=0.16,
               help="metres from the arm axis within which a vertex counts as sleeve")
_p.add_argument("--sleeve-sweep-clear", type=float, default=0.0,
               help="metres the ring is kept outside the arm's own section, measured by rays from the axis")
_p.add_argument("--sleeve-sweep-gain", type=float, default=1.0,
               help="multiplier on each ring's own mean radius. The ring keeps the size the garment authored; only "
                    "the angles and the planarity are rebuilt")
_p.add_argument("--cuff-full-ring-bodies", default="F",
               help="which body suffixes snap the WHOLE cuff rim onto its circle instead of only the underarm arc. "
                    "Only correct after a re-cut: a cut rim is the tube's own cross-section, so its top is not "
                    "'already right' the way the authored rim's was. Defaults to F so the male's approved cuff keeps "
                    "its authored top arc")
_p.add_argument("--recut-cuff-bodies", default="F",
               help="which body suffixes get the re-cut. Defaults to F: the male's opening already covers 329 "
                    "degrees of the arm and looks through, so there is nothing to cut")
_p.add_argument("--recut-cuff-below", type=float, default=300.0,
               help="degrees. Only re-cut a rim whose angular coverage about the arm is BELOW this. A rim that "
                    "already wraps the arm is an opening, not a fold")
_p.add_argument("--recut-cuff-span", type=float, default=0.05,
               help="metres proximal of the rim to search for a station whose cross-section is worth keeping")
_p.add_argument("--recut-cuff-step", type=float, default=0.010,
               help="metres between candidate stations")
_p.add_argument("--recut-cuff-radius", type=float, default=0.12,
               help="metres from the arm axis within which a face counts as the sleeve end. Measured per station, "
                    "the folded flap is 9 faces and all of them sit inside 0.12; going to 0.16 adds 11 more distal "
                    "faces at the rim station and 0.20 adds 21, and those are torso, not sleeve")
_p.add_argument("--recut-cuff-trim", type=float, default=0.20,
               help="metres. Cloth further than this from the rim's own centre is never cut or discarded. Measured, "
                    "0.06 selects the 22 rim faces and nothing else, so the fold cannot be reached at all")
_p.add_argument("--recut-cuff-cover", type=float, default=200.0,
               help="degrees of cross-section coverage a station must reach to qualify, and it must also beat the "
                    "existing rim by 30 degrees. Measured, the folded rim covers 153 and her best station 237-293")
_p.add_argument("--recut-cuff-max-loss", type=float, default=0.60,
               help="the most of the sleeve's faces a cut may delete, as a fraction. A station that would take "
                    "most of the sleeve is not trimming a fold")
_p.add_argument("--sleeve-angle-gain", type=float, default=1.0,
               help="multiplier on the sleeve drop angle. >1 rotates the sleeve tube FURTHER toward the arm than "
                    "the measured A-pose angle. The cuff-opening rotation (--cuff-face) only tilts the hole, so if "
                    "the sleeve still reads as pointing up, this is the lever that moves the tube")
_p.add_argument("--gusset", action="store_true", default=False,
               help="insert a targeted ring of geometry across the crotch and project the new vertices "
                    "onto the body. Detected topologically: faces that contain both a left and a right "
                    "vertex, i.e. the ones spanning the two leg tubes")
_p.add_argument("--gusset-band", type=float, default=0.09,
               help="half-width of the NEUTRAL strip either side of centre. Wider means fewer faces count "
                    "as bridging, so a smaller, more central gusset")
_p.add_argument("--gusset-cuts", type=int, default=1)
_p.add_argument("--gusset-standoff", type=float, default=0.010)
_p.add_argument("--inseam-pinch", type=float, default=0.0,
               help="metres. Push each leg inner wall out to this distance from the centreline so the crotch "
                    "stops bridging the gap. Measured: the fitted trousers came within 8 mm of the centreline "
                    "where the body leaves 56 mm, and 10 faces spanned it - that sheet is the wingsuit")
_p.add_argument("--inseam-ramp", type=float, default=0.12,
               help="metres below the body crotch over which the pinch fades in")
_p.add_argument("--crotch-weld", type=float, default=0.0,
               help="metres. Weld each bridging crotch vertex onto the nearest vertex on its OWN leg, so the "
                    "faces that spanned the gap are removed instead of stretched. From a hand edit: knifing the "
                    "crotch and rejoining each side to its own leg")
_p.add_argument("--crotch-weld-reach", type=float, default=0.060,
               help="how far vertically a weld target may be")
_p.add_argument("--crotch-seam", type=float, default=0.0,
               help="metres of band below the leg split in which to cut a real rise seam. 0 disables. "
                    "Bisects the midline only in that band, so the front and back panels are joined by a "
                    "seam instead of a spanning sheet")
_p.add_argument("--crotch-seam-above", type=float, default=0.08)
_p.add_argument("--crotch-seam-cuts", type=int, default=1,
               help="subdivision cuts inside the seam band, for resolution enough to curve")
_p.add_argument("--inseam-cut", type=float, default=0.0,
               help="metres inside each leg innermost point at which to cut an INSEAM, one plane per leg, "
                    "below the leg split. 0 disables. This is the seam BETWEEN the legs - the rise-seam cut at "
                    "the midline only ever touched the waistband, because below the crotch the midline is empty")
_p.add_argument("--inseam-cut-cuts", type=int, default=1)
_p.add_argument("--crotch-raise", type=float, default=0.0,
               help="metres to RAISE the crotch region toward the body. Measured from a hand edit: 84 vertices "
                    "moved, all upward, max 241 mm, peaking at z 0.65 and fading out by the hip - the trousers "
                    "crotch hangs below the body crotch and this lifts it onto the body")
_p.add_argument("--crotch-raise-centre", default="0.0,-0.05,0.70")
_p.add_argument("--crotch-raise-radius", type=float, default=0.25)
_p.add_argument("--hat-scale", type=float, default=1.0,
               help="multiplier on the hat about its own centroid. Measured: crown width 0.241 m against a "
                    "0.219 m skull, so it sits about 10 percent loose")
_p.add_argument("--hat-drop", type=float, default=0.0,
               help="metres to lower the hat. Measured: the rim sits at z 1.822 while the skull spans "
                    "1.723-1.991, so the hat covers only the top third of the head")
_p.add_argument("--hat-shift-x", type=float, default=0.0,
               help="metres to move the hat in X")
_p.add_argument("--hat-shift-y", type=float, default=0.0,
               help="metres to move the hat in Y. Negative is forward (the body faces -Y)")
_p.add_argument("--hat-depth-scale", type=float, default=1.0,
               help="extra multiplier on the hat depth (Y) only. Measured: the lower crown is 0.32 m deep "
                    "against a 0.22 m skull, so it balloons around the ears")
_p.add_argument("--bake-field-hat", default=None,
               help="path to a JSON {vertex_index: [dx,dy,dz]} field applied to the HAT as the last geometry step")
_p.add_argument("--boot-yaw-gain", type=float, default=1.0,
               help="how much of the FOOT's own toe-out a boot turns to follow. 1.0 = the boot points where the "
                    "foot points; 0.0 leaves the boot at its authored heading inside an otherwise foot-aligned "
                    "placement, which is the control for how much the yaw alone matters. Measured with the old "
                    "world-axis placement: the boot's shaft landed 7 cm outboard of the shin and existed in only "
                    "18 of 48 directions around the leg")
_p.add_argument("--boot-length-gain", type=float, default=1.12,
               help="boot sole length as a multiple of the foot's footprint length along the foot's own axis. "
                    "Measured: at 1.06 the boot's sole plate reached 34 mm past the toe but its TOE CAP rose "
                    "above the body's flat toes, which showed as a pink sliver under each toe; 1.12 reaches "
                    "44 mm past and closes it")
_p.add_argument("--boot-width-gain", type=float, default=1.24,
               help="boot sole width as a multiple of the footprint width across the foot's own axis. Measured: "
                    "at the length-only scale of 1.06 the boot was NARROWER than the foot (15.6 cm against 17.5 cm "
                    "in X, 14.9 cm across its own axis), which is why the bare foot came out of the boot's inner "
                    "side; 1.24 leaves the foot 98.6%% / 97.1%% enclosed above the sole")
_p.add_argument("--boot-plan-separate", action="store_true",
               help="scale the boot's sole to the footprint in LENGTH and WIDTH independently instead of "
                    "with one uniform scale. Measured on Swat Boots: its authored sole is 0.953 x 0.303 m "
                    "(aspect 3.14) against a 0.319 x 0.150 m foot (aspect 2.13), so the width target alone "
                    "forces a uniform scale that leaves the sole 0.582 m long - 0.13 m past the toe AND the "
                    "heel. Separate scaling gives 0.357 x 0.186 m")
_p.add_argument("--boot-height-follow", choices=["width", "length", "mean"], default="width",
               help="which plan factor the boot's HEIGHT follows when --boot-plan-separate is on. The source "
                    "is stretched along its length only (0.953 x 0.303 x 0.648 m), so 'width' keeps the "
                    "authored height/length ratio (0.40 m shaft - mid-calf, needs a large trouser clearance), "
                    "'length' gives a 0.24 m combat boot above the ankle, and 'mean' is between the two")
_p.add_argument("--boot-shaft-gain", type=float, default=1.0,
               help="multiplier on the measured shaft widening. The shaft is widened until it stands "
                    "--boot-shaft-clear outside the fitted trousers; 0 disables, 1.0 is the measured minimum")
_p.add_argument("--boot-shaft-clear", type=float, default=0.010,
               help="metres the boot's shaft must stand outside the trouser leg. Measured: the trouser leg is "
                    "25-27 mm wider than the boot shaft between z 0.11 and 0.19, so the trousers covered the boot")
_p.add_argument("--boot-sink", type=float, default=0.012,
               help="metres to lower the boots below the body's own sole plane. A boot's sole is SPRUNG - it "
                    "curves up at the toe and lifts at the heel - while the body's foot is flat at z 0, so the "
                    "bare foot showed under the sole. Settling the sole (--boot-sole-follow) takes most of it; "
                    "this takes the last few millimetres, and 12 mm was measured as the value that closes the "
                    "sole line without visibly burying the boot")
_p.add_argument("--boot-sole-follow", action="store_true", default=True,
               help="settle the boot's sole down onto the foot so no bare skin shows under the sprung toe")
_p.add_argument("--no-boot-sole-follow", dest="boot_sole_follow", action="store_false")
_p.add_argument("--boot-sole-clear", type=float, default=0.004,
               help="metres the boot's sole must sit below the foot's own sole")
_p.add_argument("--boot-rim-smooth", type=int, default=6,
               help="Laplacian passes over the boot's top 55 mm. The rim is a wavy open edge in the source - "
                    "invisible while a trouser leg covered it, a crown of spikes once the boot is wide enough "
                    "that the rim is the top silhouette. 0 disables")
_p.add_argument("--boot-keep-authored", action="store_true",
               help="OPT-IN boot fit that preserves the AUTHORED silhouette: no sole squash, rim rounding "
                    "limited to the top 2 mm instead of 55 mm, and the sole seated on the foot plane +2 mm "
                    "instead of sunk 12 mm. Measured on Black_Dress_Shoes: the default rail costs 14.7 mm of "
                    "height and 4.4 mm of sole, seating the upper under the instep. Default off: every existing "
                    "row keeps today's behaviour byte-for-byte")
_p.add_argument("--boot-outer-sole", action="store_true",
               help="OPT-IN (implies --boot-keep-authored): keep the authored height and sole thickness and "
                    "put the OUTER sole bottom at body_sole_z - authored_sole_thickness + 1 mm, so the foot's "
                    "sole rests on the shoe's INSOLE instead of the shoe sole sitting inside the foot. The "
                    "authored thickness is measured with the same 1st->2nd upward ray as measure_fits.py. "
                    "Default off: no existing row changes")
_p.add_argument("--boot-enclose", action="store_true", default=True,
               help="after everything else, push the boot out wherever a vertex of the body's foot is still "
                    "outside it. Measured: 2 and 7 of 190 foot vertices were outside an otherwise good fit, and "
                    "one outside vertex drags a whole 3-4 cm face with it, which is what the pink patch is")
_p.add_argument("--no-boot-enclose", dest="boot_enclose", action="store_false")
_p.add_argument("--boot-cover-faces", action="store_true",
               help="push the boot out where a FACE of the body's foot is outside it, not just a vertex. "
                    "The body's foot is a coarse 3-4 cm mesh, so a face can bulge through a concave part of "
                    "the boot while every vertex is inside; measured on Swat Boots, 11 male face samples were "
                    "4.5-10.8 mm outside after --boot-enclose had reported the foot enclosed, and they are "
                    "the pink triangle at the arch in the render. Samples are face centroids and edge "
                    "midpoints, tested by signed distance to the boot surface, and the push is smoothed over "
                    "the boot's topology")
_p.add_argument("--boot-cover-reach", type=float, default=0.050,
               help="metres around each offending foot FACE SAMPLE that may move. Measured on Swat Boots: the "
                    "worst sample sits in the middle of a 4.5 cm boot face 22.5 mm from the nearest boot vertex, "
                    "so a reach under 0.025 hits nothing at all")
_p.add_argument("--boot-cover-cap", type=float, default=0.014,
               help="metres any one boot vertex may move in the face-cover pass. Measured: the Swat heel "
                    "under-cut lets the body's heel through by 9.7 mm, so the earlier cap of 0.008 could never "
                    "close it - the pass ran, reported 148 pushes, and the pink triangle stayed in the render")
_p.add_argument("--bake-field-pants", default=None,
               help="path to a JSON {vertex_index: [dx,dy,dz]} field applied to the TROUSERS as the last geometry "
                    "step. Separate from --bake-field, which is the shirt collar field; both can be used at once")
_p.add_argument("--set-pants-from", default=None,
               help="path to a JSON {vertex_index: [x,y,z]} of WORLD POSITIONS for the TROUSERS: they are SET to "
                    "them, not displaced, exactly like --set-boot-from. The tagged form ('M:path,F:path') picks a "
                    "body. Use this once a body's trousers are the authority rather than the pipeline's fit")
_p.add_argument("--bake-field-boot", default=None,
               help="path to a JSON {vertex_index: [dx,dy,dz]} field applied to the BOOTS as the last geometry "
                    "step, after every placement and shape pass. Measured by diffing a hand edit against an "
                    "untouched build, so it reproduces that edit to rounding")
_p.add_argument("--bake-field-boot-bodies", default="M,F",
               help="which body suffixes the boot field is applied to, e.g. 'M' for a male-only edit. A field is "
                    "index-based and belongs to the body it was measured on, so applying one to the other race "
                    "would corrupt it rather than share it")
_p.add_argument("--set-boot-from", default=None,
               help="path to a JSON {vertex_index: [x,y,z]} of WORLD POSITIONS: the boots are SET to them, not "
                    "displaced. Use this when the trousers were hand-edited in the same pass as the boots. The "
                    "boot's shaft widening is measured against the fitted trousers, so a trousers edit changes the "
                    "boot's base fit, and a relative field measured against the OLD base lands somewhere else "
                    "(measured: 422 of 517 vertices off, worst 133 mm). Absolute positions are immune to that, "
                    "which is what 'bake these' means once both garments have been shaped together")
_p.add_argument("--gusset-lift", type=float, default=0.0,
               help="metres to lift the new crotch vertices toward the crotch seam, weighted to peak at the "
                    "centre of the patch. Nearest-surface projection alone lands them on the inner thigh, "
                    "which is why 54 new vertices produced a crotch identical to the un-gusseted control")
_p.add_argument("--pants-stretch-cap", type=float, default=1.8,
               help="max edge length as a multiple of its pre-fit length for the trousers. Measured, the "
                    "crotch crease produced 4.47x stretch with 57 edges over 2x before this cap")
_p.add_argument("--pants-boundary", type=float, default=0.0,
               help="how much the trousers boundary rings (waist and both ankles) still project during "
                    "conform. 0 holds them where placement put them. Measured: with the shirt value of 1.0 the "
                    "waist ring was dragged from 1.073 m down to 0.811 m, which is what forced a 2.35x vertical "
                    "stretch afterwards and stretched the UVs with it")
_p.add_argument("--pants-ankle-taper", type=float, default=0.0,
               help="metres of clearance the TROUSER leg must sit inside the boot's shaft. Non-zero replaces the "
                    "boot widening: the boot keeps its authored size and the trouser hem is pulled in instead. "
                    "0 leaves the old behaviour - grow the boot - which is what changes its silhouette")
_p.add_argument("--trouser-cuff-anchor", choices=["", "ankle"], default="",
               help="final trouser geometry pass: put each leg's boundary ring back on the body's ankle plane "
                    "and back to a circle, blended up the leg. The conform/relax family lifts a loose trouser hem "
                    "(measured +50..+118 mm above the ankle) and spreads its ring (radial stretch 1.7-8.6) while "
                    "the trunk stays right. Empty = off, the previous behaviour for every other garment")
_p.add_argument("--pants-to-bones", action="store_true", default=False,
               help="put the waist ring on LowerBack and each ankle ring on its own foot bone. Measured, "
                    "the trousers shipped with the waist 26 cm below LowerBack and the ankles 29 cm above "
                    "the feet, at 0.441 m tall against a 0.951 m source")
_p.add_argument("--bake-field", default=None,
               help="path to a JSON {vertex_index: [dx,dy,dz]} displacement field, applied as the LAST geometry step. "
                    "This is the exact reproduction of a hand edit: the field was measured by diffing an edited copy "
                    "against an untouched one, residual movement only, so untouched vertices get zero")
_p.add_argument("--patch-lower", type=float, default=0.0,
               help="metres to lower a LOCAL patch of the shirt. Measured from a hand edit: 12 vertices on one side "
                    "moved down up to 44.9 mm and nothing else moved")
_p.add_argument("--patch-centre", default="-0.68,-0.02,1.68",
               help="patch centre in world metres, x,y,z")
_p.add_argument("--patch-radius", type=float, default=0.26)
_p.add_argument("--patch-mirror", action="store_true", default=False,
               help="also apply the patch mirrored across X, so both shoulders move together")
_p.add_argument("--collar-drop", type=float, default=0.0,
               help="metres to lower the collar ring, blending 2 rings into the shoulders. From a measured hand "
                    "edit: 13 collar vertices moved DOWN by up to 44.7 mm while the rest of the garment stayed put")
_p.add_argument("--collar-drop-rings", type=int, default=2)
_p.add_argument("--collar-smooth", type=int, default=0,
               help="Laplacian smoothing passes over the collar ring and its neighbourhood. 0 disables. Reproduces "
                    "a measured hand edit: 31 of 481 vertices moved toward their neighbours local average, 13 of them "
                    "on the collar ring by up to 44.7 mm, net direction downward")
_p.add_argument("--collar-smooth-rings", type=int, default=3)
_p.add_argument("--collar-smooth-strength", type=float, default=0.6)
_p.add_argument("--collar-smooth-step", type=float, default=0.004,
               help="cap on how far one smoothing pass may move a vertex, in metres")
_p.add_argument("--cuff-seat", type=float, default=0.0,
               help="metres off the body to SEAT the top/left/right of each sleeve opening onto the arm surface. "
                    "0 disables. The opposite mask to --cuff-round: the armpit side is held still and the upper arc "
                    "is pulled onto the mesh")
_p.add_argument("--cuff-seat-blend", type=int, default=2,
               help="rings of neighbours that follow when seating the cuff")
_p.add_argument("--cuff-face", type=float, default=0.0,
               help="0..1: rotate each sleeve opening so its plane faces ALONG the arm instead of upward. "
                    "Orientation, independent of radius - the radius fix holds the ring top still on purpose and "
                    "so cannot change the tilt")
_p.add_argument("--cuff-full-ring", dest="cuff_underarm_only", action="store_false",
               help="correct the whole cuff ring instead of the underside only. The full ring also drags the top "
                    "of the sleeve, which is already correct, so it repairs the armpit by breaking the upper arm")
_p.add_argument("--cuff-scale", type=float, default=1.0,
               help="multiplier on the ring mean radius when circularising a cuff")
_p.add_argument("--cuff-radius", type=float, default=0.0,
               help="fixed cuff radius in metres, overriding --cuff-scale. 0 = use the ring mean radius")
_p.add_argument("--cuff-radius-bodies", default="M,F",
               help="which body suffixes --cuff-radius applies to. Needed once one race's cuff is sized by hand: a "
                    "fixed radius is absolute, so applying it to both would resize the other race's approved cuff. "
                    "After a re-cut the ring MEAN is not a safe radius either - the cut cross-section averages in "
                    "the flattened side, so the circle comes out wider than the cloth can support and the sleeve "
                    "flanges outward at the shoulder")
_p.add_argument("--chest-lift", type=float, default=0.035,
               help="metres to raise the NECKLINE and upper chest, weighted by height above the mid torso and "
                    "confined to the torso column. Distinct from --shoulder-lift, which is weighted from the "
                    "shoulder joints and lifts the sleeve heads instead")
_p.add_argument("--shoulder-lift", type=float, default=0.0,
               help="metres to raise the cloth around the shoulder joints, so the shirt shoulders sit on the "
                    "body shoulders instead of below them. Falls off with distance from the joint and with "
                    "height, so hem, cuffs and mid torso do not move")
_p.add_argument("--collar-follow", action="store_true", default=True,
               help="snap the collar ring onto the body surface so the loop follows the chest at the front and "
                    "rides high at the back, instead of sitting flat around the axis")
_p.add_argument("--no-collar-follow", dest="collar_follow", action="store_false")
_p.add_argument("--collar-standoff", type=float, default=0.008,
               help="how far off the body the followed collar ring sits, in metres")
_p.add_argument("--collar-lift", dest="collar_lift", type=float, default=0.0,
               help="metres to raise this item's NECK opening. Per item, because the shared --chest-lift is "
                    "tuned at 3.5 cm for a shirt and is gated on SHAPED_GARMENTS, so a rigid piece has no way "
                    "to ask for its own. Measured on the armour: the neck opening sat at 1.5920-1.6312 m and "
                    "the top of the Neck bone is 1.7096 m")
_p.add_argument("--shoulder-pad", dest="shoulder_pad", action="store_true", default=False,
               help="add the deltoid cloth the garment does not have, as its own patch. Measured on the SWAT "
                    "armour: 57.1%%/58.4%% of the upper arm has no cloth outside it, and 110-118 of the garment's "
                    "shoulder vertices sit UNDER the arm against 0-5 over it - so no fit parameter can cover it")
_p.add_argument("--shoulder-pad-standoff", dest="shoulder_pad_standoff", type=float, default=0.012)
_p.add_argument("--bust-pad", dest="bust_pad", action="store_true", default=False,
               help="add the FEMALE bust as its own island, ray-cast onto the body - see `bust_pad.py` for why a per-vertex depth cannot shape a chest this coarse. Male bodies are untouched: the male chest is a slab and `--chest-volume` is what it needs")
_p.add_argument("--bust-pad-standoff", dest="bust_pad_standoff", type=float, default=0.014,
               help="metres the bust patch stands off the body")
_p.add_argument("--torso-girth", dest="torso_girth", action="store_true", default=False,
               help="match the torso CIRCUMFERENCE to the body, not just its height. The uniform collar-to-hem scale cannot: the two rigs are 0.08%% apart in height and 19%% apart around the chest. Male lands on x1.000 by construction - see `scale_torso_girth`")
_p.add_argument("--face-clearance", dest="face_clearance", action="store_true", default=False,
               help="ITERATION 14, default OFF. Push inside/under-standoff FACE CENTRES out along the body "
                    "normal, spreading the push over the face's vertices and half of it into their 1-ring. "
                    "Points only: vertex count, faces and UVs are unchanged (unlike --chest-conform).")
_p.add_argument("--face-clearance-standoff", dest="face_clearance_standoff", type=float, default=0.008,
               help="metres a face centre is held clear of the body; 0.008 (8 mm) is the default")
_p.add_argument("--face-clearance-passes", dest="face_clearance_passes", type=int, default=4,
               help="maximum face-centre clearance passes; stops early when no face centre is inside")
_p.add_argument("--chest-conform", dest="chest_conform", action="store_true", default=False,
               help="refine the chest band and place it ON the body instead of leaving the panel flat. Required to shape a bust: the body already has the form, and the panel needs vertices to carry it - see `conform_chest`")
_p.add_argument("--chest-levels", dest="chest_levels", type=int, default=1,
               help="subdivision levels applied to the chest band before conforming")
_p.add_argument("--chest-volume", dest="chest_volume_m", type=float, default=0.0,
               help="metres of extra depth the MALE chest gets over the body's own surface. The chest band is placed at the body surface plus this, so the shape follows the pecs; 0 disables it. See `expand_chest` for why a floor cannot do this")
_p.add_argument("--chest-volume-f", dest="chest_volume_f", type=float, default=0.0,
               help="the same for the FEMALE chest. Larger than the male value is what makes the bust read as breasts rather than as a slab, because the cloth is offset along the body's own breast normal")
_p.add_argument("--shoulder-pad-start", dest="shoulder_pad_start_m", type=float, default=-0.05,
               help="metres INBOARD of the shoulder joint where the deltoid patch starts. Negative is up over the shoulder, which is what makes the plate reach across the armpit; -0.05 is the measured default that gave 10.4%% / 9.1%% bare upper arm, and pushing it further in is the lever for the pit")
_p.add_argument("--shoulder-pad-reach", dest="shoulder_pad_reach_m", type=float, default=0.46,
               help="metres OUTBOARD of the shoulder joint where the patch ends")
_p.add_argument("--shoulder-pad-arc", dest="shoulder_pad_arc", type=float, default=310.0,
               help="degrees of the arm's circumference the pad covers, centred on the TOP of the arm. The "
                    "residual bare strip after 210 deg was at theta +139..+154 deg (front of the armpit) and "
                    "-160 deg (under it), so the arc has to reach past both")
_p.add_argument("--shoulder-pad-bias", dest="shoulder_pad_bias", type=float, default=-25.0,
               help="degrees to rotate the pad's arc off the top of the arm; POSITIVE is toward the FRONT of "
                    "the body (-Y), so a negative value seats the cloth further back over the upper back")
_p.add_argument("--pit-conform", dest="pit_conform", action="store_true", default=False,
               help="pull the TORSO side of the armpit onto the body. Measured: that panel stands 60 mm (male) "
                    "/ 83 mm (female) off the ribs and 33%% / 23%% of the body's own armpit crease has no cloth "
                    "within 20 mm, while the sleeve (15 mm) and the deltoid pad (12 mm) are already tight. No "
                    "other pass owns it - the chest band stops at 0.85 of the shoulder half-width and only takes "
                    "the front half. See `pit_conform`")
_p.add_argument("--pit-standoff", dest="pit_standoff", type=float, default=0.012,
               help="metres the armpit panel is placed off the ribs, matching the deltoid pad's own standoff")
_p.add_argument("--pit-wedge", dest="pit_wedge", type=float, default=115.0,
               help="degrees either side of the TOP of the arm at which the pit band starts. 115 keeps the "
                    "sleeve's own wrap (which reaches 1.32-1.34x the arm radius) out of the band")
_p.add_argument("--pit-along", dest="pit_along", default="0.02,0.17",
               help="metres from the shoulder joint: the along-arm extent of the pit band. The bare spots "
                    "measured at along 0.09-0.13, so this spans them with a ramp either side. A longer range "
                    "catches cloth that legitimately hangs beside the ribs: 0.03-0.26 (nearly the elbow) moved "
                    "one vertex 0.120 m and left 10 vertices inside the body")
_p.add_argument("--pit-levels", dest="pit_levels", type=int, default=1,
               help="subdivision levels applied to the pit band before conforming. The panel's faces there are "
                    "about 90 mm across and have to move up to 50 mm, so a flat quad cannot carry the shape")
_p.add_argument("--place-lift", dest="place_lift_m", type=float, default=0.0,
               help="metres to raise the placer's output, per item. SHIRT and TROUSERS only (on a trouser it is the "
                    "waist rise); a row that sets it on any other placer is refused. The placer lands a garment "
                    "from its own extents; where that is visibly wrong, the correction is measured by moving the "
                    "stage-01 dump by hand (AgentScripts/make_stage_blend.py, report_stage_move.py) and stored in "
                    "the registry")
_p.add_argument("--place-shift-y", dest="place_shift_y_m", type=float, default=0.0,
               help="metres to move the placer's output along Y. SHIRT only; a row that sets it on any other placer "
                    "is refused. Negative is toward the body's FRONT")
_p.add_argument("--place-shift-x", dest="place_shift_x_m", type=float, default=0.0,
               help="metres to move the placer's output along X, for a garment the placer centred wrongly. SHIRT "
                    "only; a row that sets it on any other placer is refused")
_p.add_argument("--place-pitch", dest="place_pitch_deg", type=float, default=0.0,
               help="degrees to pitch the placer's output about its OWN centre, about +X. SHIRT only; a row that "
                    "sets it on any other placer is refused. Positive tips the top of the garment toward +Y, which "
                    "is the body's back")
_p.add_argument("--size-from", dest="size_from", choices=["", "openings"], default="",
               help="'' (default) keeps the placer's bounding-box scale. 'openings' sizes the garment from a "
                    "measured opening against the body's own waist/neck section (garment_sizing.py). Set per "
                    "registry row, never for a garment whose scale is already right")
_p.add_argument("--seat-by", dest="seat_by", choices=["hem", "shoulders"], default="hem",
               help="what the placer seats the garment on. 'hem' (default) is the existing behaviour: the torso "
                    "hem is moved onto the waist line and the WHOLE garment follows, which lifts a top that was "
                    "already at `shoulder_top_z`. 'shoulders' skips that whole-garment move so the top stays where "
                    "the placer put it and the sleeve drop pivots on the body's shoulder joint; the hem passes "
                    "still set the length. SHAPED_GARMENTS only - ignored elsewhere")
_p.add_argument("--deltoid-conform", dest="deltoid_conform", action="store_true", default=False,
               help="cover the deltoid on the garment's OWN surface: subdivide the shoulder band and push "
                    "the cloth that is inside the body out to body+standoff. Replaces the separate shoulder-pad "
                    "island, which reads as the arm tube splitting. See `deltoid_conform`")
_p.add_argument("--deltoid-standoff", dest="deltoid_standoff", type=float, default=0.012,
               help="metres the deltoid band is placed off the body")
_p.add_argument("--deltoid-along", dest="deltoid_along", default="-0.15,0.25",
               help="metres from the shoulder joint: the along-arm extent of the deltoid band")
_p.add_argument("--deltoid-levels", dest="deltoid_levels", type=int, default=1,
               help="subdivision levels applied to the deltoid band before conforming")
_p.add_argument("--seat-conform", dest="seat_conform", action="store_true", default=False,
               help="push the SEAT of a trouser back out of the body: subdivide the band behind the hips and "
                    "lift the cloth that has sunk inside it to body+standoff. The fault is invisible to "
                    "`clear_penetration`, which only moves vertices that are inside, and every trouser vertex "
                    "is outside while the body pokes through between them. See `seat_conform`")
_p.add_argument("--seat-standoff", dest="seat_standoff", type=float, default=0.012,
               help="metres the seat band is placed off the body")
_p.add_argument("--seat-along", dest="seat_along", default="0.15,0.03",
               help="metres BELOW,ABOVE `lower_back` for the seat band, both positive")
_p.add_argument("--seat-levels", dest="seat_levels", type=int, default=1,
               help="subdivision levels applied to the seat band before conforming")
_p.add_argument("--glove-conform", dest="glove_conform", action="store_true", default=False,
               help="warp a glove FINGER BY FINGER onto the hand: one rigid transform per finger from that "
                    "finger's own bone chain, blended across the palm so the knuckles cannot tear, with the "
                    "cuff held still. See glove_conform.py")
_p.add_argument("--glove-register", dest="glove_register", action="store_true", default=False,
               help="slide each glove digit's TUBE sideways onto the hand's finger axis, faded to zero at the "
                    "knuckle. Closes the sideways gaps a conform cannot (it only pushes outward). See "
                    "glove_register.py")
_p.add_argument("--glove-register-knuckle", dest="glove_register_knuckle", type=float, default=0.0,
               help="fraction of the finger at which the lateral shift starts to fade in. 0.0 uses the module "
                    "default (0.15)")
_p.add_argument("--glove-register-sample", dest="glove_register_sample", type=float, default=0.0,
               help="fraction of the finger from which the tube's offset is measured. 0.0 uses the module "
                    "default (0.35)")
_p.add_argument("--glove-register-gain", dest="glove_register_gain", type=float, default=0.0,
               help="multiplier on the measured lateral offset, for dialling the correction back. 0.0 uses the "
                    "module default (1.0 = fully centred)")
_p.add_argument("--no-verify", dest="no_verify", action="store_true", default=False,
               help="skip the verification block entirely and save: the build is written, the gates are not "
                    "consulted. For a look-at-it run only")
_p.add_argument("--glove-points", dest="glove_points", default="",
               help="JSON of world points from the accepted glove chain (run_glove_chain.py). When given, the "
                    "pair is placed by those points - mapped onto this garment's vertices by nearest point - and "
                    "the pipeline's own xform/slide/registration/conform are skipped for the item: the geometry "
                    "IS the chain's, not a re-implementation of it")
_p.add_argument("--glove-slide", dest="glove_slide", action="store_true", default=False,
               help="stretch each cloth digit ALONG its own axis until it is as long as the hand's finger - the "
                    "pass the registered blend ran as step 4. See glove_register.slide_fingers")
_p.add_argument("--glove-girth", dest="glove_girth", type=float, default=0.0,
               help="cap on the radial widen of a glove digit's tube (1.0 = off). The registration measures the "
                    "hand's radius round each finger axis and scales the cloth tube out to it, up to this factor")
_p.add_argument("--glove-regirth", dest="glove_regirth", action="store_true", default=False,
                help="replay the per-digit girth widening AFTER the conform, so the conform cannot leave a digit "
                     "pinched between its neighbours. See the note at the pass")
_p.add_argument("--glove-offset", dest="glove_offset", action="store_true", default=False,
               help="set every digit's cloth to a constant distance from ITS OWN finger's surface, both ways "
                    "(in and out), instead of scaling the tube by one factor. Removes the clubbing: the scale "
                    "pass could only grow a tube, which measured 15-23 mm of radius on a 9-12 mm finger. "
                    "See glove_register.offset_digits")
_p.add_argument("--glove-offset-mm", dest="glove_offset_mm", type=float, default=0.0,
               help="the distance in mm for --glove-offset. Default 1.8: two tubes stay disjoint only if "
                    "2c <= the gap between the fingers, and the tightest gap is 4.7 mm (male little-ring)")
_p.add_argument("--glove-thumb", dest="glove_thumb", action="store_true", default=False,
                help="also register the THUMB (chain 05), which is skipped by default. It is the digit no other "
                     "pass touches, and on the female rig it is the one that stays exposed: her carried glove "
                     "thumb sits 28 mm from her own, because a rigid hand-frame carry cannot follow a thumb that "
                     "is abducted differently from the male's")
_p.add_argument("--glove-xform", dest="glove_xform", default="",
               help="'scale; rx,ry,rz; lx,ly,lz; rx,ry,rz; lx,ly,lz' - the FROZEN placement of a glove pair "
                    "(Euler XYZ in degrees, uniform scale, world location for the LEFT then the RIGHT hand). "
                    "Replaces the placer's seat; the female run carries the same pair onto her hands. See "
                    "glove_xform.py")
_p.add_argument("--glove-standoff", dest="glove_standoff", type=float, default=0.0,
               help="metres of clearance `--glove-conform` aims for between glove and skin. 0.0 uses the "
                    "module default (0.003). Per item, because the number that clears a palm is not the number "
                    "that keeps a finger tube off the nail")
_p.add_argument("--glove-max-move", dest="glove_max_move", type=float, default=0.0,
               help="metres: the cap on one vertex's conform move. 0.0 uses the module default (0.020). This "
                    "cap is what bounded the last run - it ended at exactly 0.0200 m - so it is the first knob "
                    "to test when face centres are still inside the body")
_p.add_argument("--glove-placer", dest="glove_placer", choices=("legacy", "frames"), default="legacy",
               help="which glove placer to run. 'frames' is the rewrite: assign each shell to the hand whose thumb "
                    "it lands on and place it by matching an orthonormal frame (no interpenetration score, no roll "
                    "sweep, no handedness guess). 'legacy' keeps the old path for comparison")
_p.add_argument("--glove-place", dest="glove_place", default="",
               help="explicit rigid placement correction for a glove, as 'ax,ay,az,deg,tx,ty,tz': rotate each "
                    "placed hand about its OWN centroid by (axis, degrees) then translate by (tx,ty,tz) metres. "
                    "Solved once from a hand-placed reference by AgentScripts/solve_glove_place.py and stored in "
                    "the item row, which is what makes the placement repeatable instead of retuned per build")
_p.add_argument("--glove-place-l", dest="glove_place_l", default="",
               help="the SAME correction form, for the BODY'S LEFT hand only. The placer treats the two hands as "
                    "mirror images of one rule, which cannot be true when the source halves are not perfect "
                    "mirrors: this lets one hand carry its own correction and the other stay exactly as it was")
_p.add_argument("--glove-place-r", dest="glove_place_r", default="",
               help="the SAME correction form, for the BODY'S RIGHT hand only")
_p.add_argument("--glove-roll-l", dest="glove_roll_l", type=float, default=None,
               help="roll in degrees for the BODY'S LEFT hand only, applied as given (no mirroring). Overrides "
                    "--glove-roll for that hand; 0.0 still means 'solve it'")
_p.add_argument("--glove-roll-r", dest="glove_roll_r", type=float, default=None,
               help="roll in degrees for the BODY'S RIGHT hand only, applied as given (no mirroring)")
_p.add_argument("--glove-scale-l", dest="glove_scale_l", type=float, default=None,
               help="size multiplier for the BODY'S LEFT hand only, overriding --glove-scale")
_p.add_argument("--glove-scale-r", dest="glove_scale_r", type=float, default=None,
               help="size multiplier for the BODY'S RIGHT hand only, overriding --glove-scale")
_p.add_argument("--glove-snap", dest="glove_snap", default="",
               help="'<blend>|<object>' of a reference glove. Every vertex of this item is moved onto that "
                    "reference's surface after the conform passes, with the displacement field smoothed, so the "
                    "result MATCHES the reference instead of approximating it. Used to adopt a hand-sculpted "
                    "glove as the target; the clearance checks still run afterwards")
_p.add_argument("--glove-field", dest="glove_field", default="",
               help="path to a glove field JSON captured by AgentScripts/emit_glove_field.py. Per-vertex "
                    "displacements reproduced on a mesh whose signature and anchors match the stored ones; a "
                    "mismatch is refused, never guessed at. Items with a field skip the conform, because the field "
                    "IS the correction they were captured against")
_p.add_argument("--glove-field-write", dest="glove_field_write", default="",
               help="capture a glove field to this path instead of applying one. Runs inside the fit so the "
                    "measurement uses the SAME point list the apply path will, which a saved fitted blend does not "
                    "provide - capturing from one read 6.44 %% where the same snap inside a fit read 2.73 %%")
_p.add_argument("--glove-reference", dest="glove_reference", default="",
               help="'<blend>|<object>' the reference glove for --glove-field-write")
_p.add_argument("--collar-dip", dest="collar_dip_m", type=float, default=0.0,
               help="metres: how far below its own highest point a neck ring may still sit. The SWAT armour's "
                    "three neck rings drop 17-24 cm from the back of the neck to the front, which reads as the "
                    "neckline pulling the body down; 0.04 raises the low side to a shallow circle near the head "
                    "and never lowers the high side. Per item, like --collar-lift")
_p.add_argument("--collar-radius-m", dest="collar_radius_m", type=float, default=0.0,
               help="radius to set this item's collar opening to, per item for the same reason as "
                    "--collar-lift. The shared default is 0.110 m, which is a shirt collar: the neck itself "
                    "measures about 0.06 m, and an 0.11 m hole is what leaves the neck exposed")
_p.add_argument("--stage-dir", dest="stage_dir", default="",
               help="write the garment as EACH geometry pass leaves it into this folder, so a run can be looked "
                    "at step by step instead of only at the end - see `dump_stage` and "
                    "AgentScripts/render_stage_dump.py. Off by default: it costs a few MB per garment per stage")
_p.add_argument("--stop-after", dest="stop_after", default="",
               help="STOP the run as soon as this stage has been dumped, and save nothing. For looking at one "
                    "pass (e.g. `--stop-after placer`) without paying for the conform, the skinning and a 330 MB "
                    "save each time. Requires --stage-dir. Exits 0 with 'STOPPED_AFTER <name>' on stdout")
_p.add_argument("--collar-radius", type=float, default=0.110,
               help="metres: set the collar opening to this radius about the neck axis, AFTER every projection "
                    "stage. Placement-time collar shaping does not survive - measured, the finished ring stayed "
                    "at 0.202-0.208 m across a 0.00-1.00 sweep of the rings own scale")
_p.add_argument("--collar-scale", type=float, default=1.0,
               help="multiply the collar ring radius by this. The collar is the highest boundary ring and only "
                    "its own 16 vertices move, so sleeve rings and armholes are untouched. A direct multiplier "
                    "rather than a fitted one because the body here measures 0.13 m across the neck column, "
                    "which is the shoulders, so a derived target produced a 27 cm collar")
_p.add_argument("--collar-margin", type=float, default=0.0,
               help="fit the collar ring radius to the measured neck radius times this. 0 disables. The collar "
                    "is the highest boundary ring; only its own vertices move, so the sleeve rings are untouched")
_p.add_argument("--hem-to-hips", action="store_true",
               help="extend the hem down to the hip joint, blending in from the waist. Only vertices below the "
                    "waist move, so the sleeve rings and armholes keep the size a uniform scale gives them")
_p.add_argument("--garment-stretch-z", type=float, default=1.0,
               help="multiplier on garment LENGTH only, applied about the collar/waist. Widths measure as a match "
                    "to the body, so lengthening must not widen; the hand-equipped reference puts the hem a long "
                    "way lower than the computed collar-to-hem target")
_p.add_argument("--shoulder-squeeze", type=float, default=0.0,
               help="fraction of the horizontal radius to pull in across a band around the shoulders. Folding "
                    "needs surplus cloth, and measured, the female shirt carries 13.5%% more convex-hull "
                    "perimeter than her body slice at shoulder height against 5.2%% on the male. 0 disables")
_p.add_argument("--weight-smooth-spatial", type=int, default=0,
               help="passes of weight blending with all vertices within --weight-smooth-radius, ignoring mesh "
                    "connectivity. Topological smoothing cannot cross a seam between disconnected islands, and "
                    "the backpack is one: 40 topological passes left its 14 over-stretched edges unchanged")
_p.add_argument("--weight-smooth-radius", type=float, default=0.02)
_p.add_argument("--smooth-cycles", type=int, default=3,
               help="how many smooth-then-re-project cycles to run on the tucks. More than one ALTERNATES the "
                    "two constraints (smoothing pulls cloth off the body, projection pushes it back and can "
                    "recreate the crease) instead of smoothing once and hoping")
_p.add_argument("--sleeve-drop-measured", dest="sleeve_drop_measured",
               choices=["off", "centre", "normal"], default="off",
               help="OFF by default. Measure the garment's AUTHORED sleeve angle per side (garment_pose.py) "
                    "and subtract it from the body's arm angle, so the drop corrects from the pose the "
                    "source is actually in instead of assuming a T-pose. 'centre' = cuff centre relative to "
                    "the sleeve's cross-section just outboard of the torso's lateral end; 'normal' = the "
                    "cuff plane normal. The drop may be NEGATIVE when the sleeve is authored steeper than "
                    "the body's arm. Same pivot, weighting and gain as before - only the angle changes")
_p.add_argument("--sleeve-weights", choices=["field", "auto", "axis", "x"], default="axis",
               help="how the sleeve-drop rotation is weighted. 'field' builds a per-vertex rotation weight "
                    "and DIFFUSES it over the mesh graph, so neighbouring cloth is always rotated by nearly "
                    "the same amount and there is no seam to crease at; 'axis' fades by distance from the "
                    "arm's axis; 'x' is the old ramp along the body. 'auto' scores placement tucks, which "
                    "measured non-predictive")
_p.add_argument("--sleeve-diffuse", type=int, default=8,
               help="Laplacian passes applied to the rotation weight field (see --sleeve-weights field)")
_p.add_argument("--sleeve-axis-gain", type=float, default=1.25,
               help="how far out from the arm axis the sleeve-drop rotation stays at full strength, as a "
                    "multiple of the measured arm radius. 1.25 leaves the armpit web alone but can leave "
                    "the lower sleeve behind; raising it makes more of the sleeve follow the arm")
_p.add_argument("--sleeve-trim", type=float, default=1.9,
               help="cap the sleeve's radius at this multiple of the measured arm radius, pulling surplus "
                    "circumference onto the limb before conforming. 0 disables it. This is what removes "
                    "surplus cloth rather than relocating it")
_p.add_argument("--sleeve-trim-strength", type=float, default=0.85)
_p.add_argument("--sleeve-trim-start", dest="sleeve_trim_start", type=float, default=0.12,
               help="how far along the arm (t, 0 at the shoulder joint) the trim begins. TESTED BOTH WAYS, "
                    "and the old value wins: at 0.12 the ramp gives 0%% at t=0.12 and 17%% at t=0.15, and "
                    "every remaining tuck on the female shirt sat at t 0.11-0.15, so moving it to 0.05 "
                    "looked right. Measured on White_Shirt / female, 0.05 pulled 116 vertices instead of "
                    "102 and made the final state WORSE: self-intersections 7 -> 9, sharp edges 22 -> 23, "
                    "and the conform peak 64 -> 74, with tucks unchanged at 7. Trimming cloth in at the "
                    "seam fights the clearance that conform is doing there")
_p.add_argument("--sleeve-size", action="store_true", default=False,
               help="ITERATION 18, default OFF. Size each sleeve ring from the arm's own section BEFORE conform: "
                    "recentre every ring on the shoulder->elbow axis (weight 1 on the cuff, fading to 0 at "
                    "--sleeve-size-rings) and grow it to arm section + standoff + clear, never shrinking. "
                    "Measured on the female: her sleeve enters the conform 0.089 m off the arm axis, so the "
                    "projection pushes the opening to one side and bunches it (radius 0.031 m against a 0.063 m "
                    "arm); recentred it lands at 0.061 m. On the male it raised folds 14 -> 63, so the shirt "
                    "build applies it to F only")
_p.add_argument("--sleeve-size-clear", type=float, default=0.012,
               help="metres of extra clearance over arm section + standoff when growing a sleeve ring")
_p.add_argument("--sleeve-size-rings", type=int, default=10,
               help="graph rings from each cuff loop treated as sleeve; the recentre/grow weight fades to 0 here")
_p.add_argument("--sleeve-size-bodies", default="M,F",
               help="which body suffixes --sleeve-size applies to, same parsing as --cuff-radius-bodies")
_p.add_argument("--sleeve-fade-gain", type=float, default=2.5,
               help="how many arm radii the sleeve-drop rotation takes to fade out. This band IS the seam "
                    "between the sleeve and the torso: measured, every remaining tuck on the female shirt "
                    "sat at t 0.11-0.15 along the arm (the seam), 4 on one side and 5 on the other, and "
                    "the old 1.35 is only ~8 cm for a 42 deg rotation, which is a sharp seam")
_p.add_argument("--shirt-flip", action="store_true", help="turn the shirt 180 deg about Z")
_p.add_argument("--hat-flip", choices=["auto", "yes", "no"], default="auto")
_p.add_argument("--hat-width-margin", type=float, default=1.06,
               help="the cap must clear the skull in WIDTH, not only in front-back depth. Sizing on depth "
                    "alone gave a 0.186 m cap on a 0.219 m skull, which sank the crown inside the head")
_p.add_argument("--cap-brow-above-eye", type=float, default=0.025,
               help="metres above the eye line where a headwear_cap's PEAK has its lowest point - the brow. "
                    "The eye bones are at the eyeball centre and the brow ridge is roughly 2-3 cm above it; this "
                    "is the seat that keeps the peak off the eyes, so check it against the front render")
_p.add_argument("--helmet-side-floor", type=float, default=0.050,
               help="metres above the eye line where a front-declared helmet's coverage zone starts at the SIDES "
                    "and BACK; the front starts at --cap-brow-above-eye. Above the temple band a brim sits over "
                    "(measured 27-48 mm on the fire helmet), see `_helmet_zone`")
_p.add_argument("--cap-band-pitch", type=float, default=0.0,
               help="degrees the headwear_cap's head opening is pitched front-DOWN after levelling it in the head "
                    "frame. 0 = level. The police source's opening is authored -11.3 deg (front high), and seated as "
                    "authored its low back drove the crown 72 mm into the back of the skull")
_p.add_argument("--cap-band-height", type=float, default=0.06,
               help="metres above the head opening that count as a headwear_cap's BAND - the part that rests on the "
                    "head and is the only part its stand-off is gated on. The brim and the crown flare stand off by "
                    "design and are reported, not gated")
_p.add_argument("--hat-enclosure", action="store_true", default=True,
               help="choose the cap's scale and height by MEASURING how many skull points sit outside it, "
                    "taking the smallest combination with none. Replaces sizing by eye, which left a sliver "
                    "of scalp at the rear crown through every hand-tried size")
_p.add_argument("--no-hat-enclosure", dest="hat_enclosure", action="store_false")
_p.add_argument("--backpack-flip", choices=["auto", "yes", "no"], default="yes")
_argv_tail = argv[_sep + 1:] if _sep < len(argv) else []
if __name__ == "__main__":
    opts = _p.parse_args(_argv_tail)
else:
    # Imported as a module (e.g. by a parameter sweep that reuses measure_body / PLACERS).
    # Defaults only - never consume the caller's argv.
    opts = _p.parse_args([])
# `--stop-after` is read by `dump_stage`, which is called from deep inside a build and has no access to `opts`.
# Assigned here, once, so there is a single place that decides whether a run ends early.
_STOP_AFTER[0] = getattr(opts, "stop_after", "") or ""
if _STOP_AFTER[0] and not getattr(opts, "stage_dir", ""):
    raise SystemExit("--stop-after %r needs --stage-dir: there would be nothing to look at" % _STOP_AFTER[0])

# the conform algorithm lives in its own pure-geometry module beside this script
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
try:
    import garment_fit
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    garment_fit = None
    _conform_import_error = exc
try:
    import garment_pose
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    garment_pose = None
try:
    import garment_sizing
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    garment_sizing = None
    _sizing_import_error = exc
try:
    import sleeve_landmark
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    sleeve_landmark = None
try:
    import garment_long_sleeve
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    garment_long_sleeve = None
try:
    import garment_sleeve_ring
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    garment_sleeve_ring = None
try:
    import garment_jacket_sleeve
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    garment_jacket_sleeve = None
try:
    import bust_pad
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    bust_pad = None
try:
    import shoulder_pad
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    shoulder_pad = None
    _sleeve_import_error = exc
try:
    import pit_conform
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    pit_conform = None
try:
    import glove_snap
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    glove_snap = None
try:
    import glove_field
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    glove_field = None
try:
    # THE REWRITTEN PLACER (frames, not scores). Imported separately so the legacy path stays runnable and the
    # two can be compared on the same build with --glove-placer legacy|frames.
    import glove_place_v2
except ImportError as exc:                       # pragma: no cover
    glove_place_v2 = None
    print("glove_place_v2 unavailable: %s" % exc)
try:
    import deltoid_conform
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    deltoid_conform = None
try:
    import seat_conform
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    seat_conform = None
try:
    import glove_conform
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    glove_conform = None
try:
    import glove_register
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    glove_register = None
try:
    import glove_xform
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    glove_xform = None
try:
    # Iteration 14: face-centre clearance, default OFF (see --face-clearance). Points only, no topology change.
    import garment_clearance
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    garment_clearance = None

# THE PAIR CHECK'S TWO SOURCES OF TRUTH, both outside this file: the registry says which items are
# paired (and on which bodies' bones), and `gates.pair_island_verdict` is the pure measurement the
# self-check drives synthetically. Imported here rather than duplicated so the fit and the gate cannot
# disagree about a Hands/Feet row.
sys.path.insert(0, os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)),
                                                "..", "complete-asset")))
try:
    import gates as complete_gates
    import items as item_registry
except ImportError as exc:                       # pragma: no cover - a bare checkout still fits
    complete_gates = None
    item_registry = None
    print("pair check unavailable: %s" % exc)

# -----------------------------------------------------------------------------------------------------------
# Per-item values for the options the passes read off `opts`.
#
# THE BUG THIS EXISTS FOR. `--spec` used to collapse any value that differed between items into ONE `opts` value
# per run, on the reasoning that "the placer takes one value per run" - and every pass that reads `opts` then
# applied that value to EVERY garment in the run. Measured on a five-item SWAT run (build 69): the armour's
# `torso_hem_bone` (the `lower_back` landmark, 1.0732 m) compressed the PANTS from z 0.0835 to 1.0732 with
# scale 0.273, and the armour's `collar_lift_m` (0.099 m) raised the HELMET by 9.9 cm. Both garments were
# correct when fitted on their own, which is why every single-item check passed and the defect only appeared
# when the whole set was fitted in one run.
#
# So a row's values are carried PER ITEM here, and `apply_item_options` puts the current garment's row onto
# `opts` before it is built. A row that does not declare a value falls back to the command-line value, so a
# single-item run and a run with no `--spec` behave exactly as they did.
# Per-item BOOT-FIT overrides, carried through `--spec` exactly like `headwear_seat`. The registry is the owner:
# a value in `items.py` replaces the command-line flag for that ONE garment, and a key the row does not
# declare falls back to the flag. A boot's plan-form is a property of the MESH: the SWAT sole is 3.14:1
# against a 2.13:1 foot, the Camo sole 2.18:1, and one uniform scale cannot fit both.
# MUST MATCH `scripts/complete-asset/items.py`; `selfcheck.py` compares the key sets so they cannot drift.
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

PER_ITEM_OPTS = ("collar_lift", "collar_radius_m", "collar_dip_m", "torso_hem_bone", "hem_lift", "hem_to_waist",
                 "hem_blend_below", "hem_island",
                 "garment_stretch_z",
                 "size_from", "sleeve_drop_measured",
                 "place_lift_m", "place_shift_y_m", "place_shift_x_m", "place_pitch_deg",
                 "sleeve_wrap", "sleeve_ramp_m", "sleeve_anchor", "glove_roll",
                 "shoulder_pad_arc", "shoulder_pad_bias",
                 "shoulder_pad_start_m", "shoulder_pad_reach_m",
                 "chest_volume_m", "chest_volume_f",
                 "bust_pad", "bust_pad_standoff",
                 "chest_conform", "chest_levels", "torso_girth",
                 "pit_conform", "pit_standoff", "pit_wedge", "pit_along", "pit_levels",
                 "deltoid_conform", "deltoid_standoff", "deltoid_along", "deltoid_levels",
                 "seat_conform", "seat_standoff", "seat_along", "seat_levels",
                 "pants_ankle_taper", "trouser_cuff_anchor",
                 "glove_conform", "glove_standoff", "glove_max_move", "glove_place", "glove_snap",
                 "glove_register", "glove_register_knuckle", "glove_register_sample", "glove_register_gain",
                 "glove_xform", "glove_girth", "glove_thumb", "glove_regirth",
                 "glove_offset", "glove_offset_mm", "glove_slide", "glove_points",
                 "glove_field", "glove_place_l", "glove_place_r", "glove_roll_l", "glove_roll_r",
                 "glove_scale_l", "glove_scale_r", "glove_placer") + tuple(
                     "boot_" + key for key in BOOT_FIT_KEYS)
PER_ITEM = {key: {} for key in PER_ITEM_OPTS}
_OPTS_DEFAULT = {key: getattr(opts, key) for key in PER_ITEM_OPTS}


def apply_item_options(name):
    """Put THIS garment's per-item values onto `opts`, falling back to the command-line value.

    Called at the top of `build_garment`, so the item being built is the only one whose row is in effect.
    """
    for key in PER_ITEM_OPTS:
        setattr(opts, key, PER_ITEM[key].get(name, _OPTS_DEFAULT.get(key)))


def loop_uvs(obj, tris, uvs_in=None):
    """The per-loop UV list a topology-adding pass needs, taken from the OBJECT when the caller has none.

    Every conform threads one list forward and the mesh rebuild consumes the last one, so a pass that is handed
    `None` refuses to run - which is what protects the atlas. But the list is only CREATED by the shirt passes
    (`conform_chest`, the gusset), so a trouser reaching its first subdividing pass has none at all and the pass
    skipped: measured on build 113, `seat conform SKIPPED: no matching UV list (none vs 4196 loops)`. The object
    still has the authored layer, so take it from there - and only when it provably describes this topology.
    """
    need = sum(len(face) for face in tris)
    if uvs_in is not None and len(uvs_in) == need:
        return uvs_in
    layer = getattr(obj.data, "uv_layers", None)
    layer = layer.active if layer is not None else None
    if layer is None:
        return uvs_in
    if [tuple(p.vertices) for p in obj.data.polygons] != [tuple(t) for t in tris]:
        return uvs_in                       # the object is not this topology: do not guess an order
    if len(layer.data) != need:
        return uvs_in
    return [tuple(d.uv) for d in layer.data]


def prefitted_glove(name):
    """True when THIS garment is a pre-fitted glove - never when the run merely CONTAINS one.

    `--glove-prefitted` is a RUN flag: the pipeline sets it whenever any row in the spec is a hand-rebuilt
    glove, because `place_gloves` must not re-aim a glove whose geometry IS its fit. Read as a per-run switch
    it also silenced the shell clearance, the deltoid patch, the chest conform, the pit conform and the bust
    pad for EVERY OTHER garment in a mixed run. Measured on build 111, the first five-item run: the SWAT
    armour logged "shell: pre-fitted glove, clearance left as built" and shipped 119 of 1,564 vertices inside
    the body (105 face centres, 6.9 %) against 0 on build 109, which fitted the same armour ALONE. The same
    five sites are the whole difference - the armour's registry row is identical in both spec files.

    The passes never meant to ask "does this run include a glove", they meant "is the thing I am holding a
    glove", so they ask that, per item, from the placer this file already registered for it.
    """
    if not getattr(opts, "glove_prefitted", False):
        return False
    return PLACERS.get(name) is place_gloves


REPORT = os.path.abspath(opts.report)
_lines = []


def log(msg=""):
    """Write the report on EVERY line. A report assembled at the end is missing exactly when a run
    dies - which is when it is needed."""
    print(msg, flush=True)
    _lines.append(msg)
    try:
        os.makedirs(os.path.dirname(REPORT), exist_ok=True)
        with open(REPORT, "w", encoding="utf-8") as handle:
            handle.write("\n".join(_lines) + "\n")
    except OSError:
        pass


BODIES = {
    "Male": {"mesh": "UMA_Human_Male", "rig": "Hips",
             "collection": "Weighted_Optimised_Clothes_Male", "suffix": "_M"},
    "Female": {"mesh": "UMA_Human_Female", "rig": "Hips_Female",
               "collection": "Weighted_Optimised_Clothes_Female", "suffix": "_F"},
}
SOURCE_COLLECTION = "Clothes Source"

# -----------------------------------------------------------------------------------------------------------
# THE SET A GARMENT SHIPS IN. Builds are read one outfit at a time, and a flat list of twenty garments in a fit
# collection makes that a hunting exercise: the five SWAT pieces, the four camo pieces and the two general ones
# are all siblings. Each fit collection therefore gets one child per set - `Weighted_Optimised_Clothes_Male/Swat`,
# `/Camo`, `/General` - and every fitted object is linked into its own set's child.
#
# The set is a REGISTRY fact (`items.py` carries `set_name` and the spec passes it through), because it is a fact
# about the item and not something a name parser should own. `garment_set_name` falls back to the maker word for
# a hand-built spec that does not declare one, so a run without `--spec` still groups correctly.
SET_MAKERS = {"swat": "Swat", "camo": "Camo"}
SET_FALLBACK = "General"
ITEM_SETS = {}


def garment_set_name(source_name):
    """'Swat' for `Swat Armour`, 'Camo' for `Camo_Pants`, `General` for `White_Shirt` and `Backpack`."""
    declared = ITEM_SETS.get(source_name)
    if declared:
        return declared
    parts = [t for t in source_name.replace("_", " ").split() if t]
    if not parts:
        return SET_FALLBACK
    return SET_MAKERS.get(parts[0].lower(), SET_FALLBACK)


def set_collection(parent, set_name):
    """`parent/<set_name>`, created on demand. One call site, so the naming cannot drift between builds.

    THE NAME MUST BE UNIQUE FILE-WIDE, not just under its parent: `bpy.data.collections` is one namespace, so a
    second collection called `Swat` becomes `Swat.001`. The first attempt named both races' children `Swat` and
    got FIVE of them for the female (`Swat.001` .. `Swat.005`, one per garment), because each new call could not
    find a child called `Swat` under that parent. The race suffix is therefore part of the name:
    `Weighted_Optimised_Clothes_Male/Swat_M` and `Weighted_Optimised_Clothes_Female/Swat_F`.
    """
    child = parent.children.get(set_name)
    if child is None:
        child = bpy.data.collections.new(set_name)
        parent.children.link(child)
    return child


def regroup_fitted(measured):
    """Move every garment already in a fit collection into its per-set child.

    An incremental run rebuilds only the items it was asked for, so everything else a build carries stays where
    the OLD build put it. Measured on the first per-set build: `Weighted_Optimised_Clothes_Male` held five direct
    members (the camo set, the shirt and the backpack) beside a `Swat_M` child holding the five rebuilt pieces.
    The tree is a property of the BUILD, not of the run that happened to touch it, so it is repaired on every fit.
    """
    moved = {}
    for _tag, _rig, _body, _L, spec in measured:
        col = bpy.data.collections.get(spec["collection"])
        if col is None:
            continue
        suffix = spec["suffix"]
        for ob in list(col.objects):
            if not ob.name.endswith(suffix):
                continue
            target = set_collection(col, garment_set_name(ob.name[:-len(suffix)]) + suffix)
            if target.objects.get(ob.name) is None:
                target.objects.link(ob)
            col.objects.unlink(ob)
            moved[target.name] = moved.get(target.name, 0) + 1
    return moved


def gather_source_objects(names):
    """Put a genuinely LOOSE source object back in `Clothes Source`, and leave an organised one alone.

    The assembler appends each baked garment to the scene's ROOT collection, so a build ended up with the five
    SWAT sources loose beside the bodies while `Camo_Pants`, `White_Shirt` and `Backpack` sat in `Clothes Source`
    - measured on build 72: "ROOT loose objects: ['Swat Helmet', 'Swat Armour', 'Swat Pants', 'Swat Boots',
    'Swat Gloves']". The authored set is one thing and belongs in one place, which is also the collection the
    deliverable view hides.

    THE SLOT SUB-COLLECTIONS ARE PART OF THAT STRUCTURE. On 2026-10-24 the sources were reorganised into
    `Clothes Source/Shirts`, `/Pants`, `/Hats/Helmets`, `/Armour`, `/Gloves`, `/Boots`, `/Backpacks`, so a piece
    can be found by what it is rather than by reading twenty names. The first version of this function unlinked
    anything that was not IN the top-level collection, which would have flattened that on the very next fit. So
    the test is now "is it anywhere under `Clothes Source`", and only an object that is nowhere in the tree is
    re-homed. Measured on the police sources, which sit in `/Shirts`, `/Pants` and `/Hats/Helmets`.
    """
    col = bpy.data.collections.get(SOURCE_COLLECTION)
    if col is None:
        col = bpy.data.collections.new(SOURCE_COLLECTION)
        bpy.context.scene.collection.children.link(col)
    tree = {col} | set(col.children_recursive)
    moved = []
    for name in names:
        ob = bpy.data.objects.get(name)
        if ob is None:
            continue
        if any(other in tree for other in ob.users_collection):
            continue
        col.objects.link(ob)
        moved.append(name)
        for other in list(ob.users_collection):
            if other is not col:
                other.objects.unlink(ob)
    return moved


# ----------------------------------------------------------------------------- geometry helpers


def evaluated_world_points(obj):
    """World positions of the ARMATURE-EVALUATED mesh.

    `obj.data.vertices` is the base mesh and ignores the armature modifier - documented in this repo
    as why a pose test once reported 0.000 m for every body.

    An EXCLUDED layer collection has the same effect: the depsgraph skips the object and `evaluated_get()`
    returns the un-deformed mesh. That is handled by `reopen_view_layer()` at the top of `verify()`, because
    `prepare_deliverable_view` runs BEFORE verification and hides what it does not need.
    """
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    data = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in data.vertices]
    ev.to_mesh_clear()
    return pts


def evaluated_world_mesh(obj):
    """`evaluated_world_points` PLUS the face list, because two of the checks need faces, not points.

    The vertex-only checks below cannot see either defect they are here to catch: orientation is a property
    of the winding (which vertex positions do not carry), and a garment face 5-19 cm across can have the body
    outside the cloth in its MIDDLE while all three corners are verifiably outside.
    """
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    data = ev.to_mesh()
    mw = obj.matrix_world
    verts = [mw @ v.co for v in data.vertices]
    tris = [tuple(ply.vertices) for ply in data.polygons]
    ev.to_mesh_clear()
    return verts, tris


def mesh_island_volumes(verts, tris, reference, min_faces=8, own_reference=False):
    """Signed volume of every connected surface island, about a point INSIDE the body.

    Positive means the island wraps `reference` with its front faces outward; negative means it is inside-out.
    This is the measurement that tells a two-walled shell apart from a reversed one, which no nearest-point
    distance can: measured on clothes-fit/build95.blend it read +0.0695 m3 for the authored source,
    +0.0679 for the female garment and **-0.0877 for the male** - the male jacket was wound inside-out and
    every existing gate passed it, because a back-facing triangle under backface culling is not a dark fold,
    it is a HOLE with the body behind it.

    A volume about a point on the surface is not translation-invariant for an OPEN surface, so the reference
    has to be inside the body: the body's own vertex centroid, which the caller supplies.

    Islands under `min_faces` are skipped - their sign is numerical noise, not a claim about winding.

    `own_reference` applies the SAME garment-level decision `orient_islands_outward` makes: when the
    garment does not enclose `reference` (a shoe, glove or hat), each island is measured about its own
    vertex centroid. This is what the `surface faces outward` check needs - a correctly wound shoe has a
    negative volume about a point above it, so the body reference failed every good shoe.
    """
    parent = list(range(len(verts)))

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

    # The own-centroid reference is the unweighted mean of the island's VERTICES (not its face corners),
    # matching `measure_fits`' audit criterion. Collected only when the caller asked for it, so the
    # enclosing-garment path runs exactly the arithmetic it always did.
    centres = {}
    if own_reference:
        members = {}
        for tri in tris:
            members.setdefault(find(tri[0]), set()).update(tri)
        for root, ids in members.items():
            acc = Vector((0.0, 0.0, 0.0))
            for i in ids:
                acc += verts[i]
            centres[root] = acc / len(ids)

    totals = {}
    for tri in tris:
        root = find(tri[0])
        ref = centres[root] if own_reference else reference
        acc = totals.get(root)
        if acc is None:
            acc = [0.0, 0]
            totals[root] = acc
        a = verts[tri[0]] - ref
        for k in range(1, len(tri) - 1):
            b = verts[tri[k]] - ref
            c = verts[tri[k + 1]] - ref
            acc[0] += a.dot(b.cross(c)) / 6.0
        acc[1] += 1
    return [(v, n) for v, n in totals.values() if n >= min_faces]


def island_reference(lo, hi, reference, eps=1e-6):
    """Which sign reference a garment's winding must be measured about.

    PURE, so `selfcheck.py` can exec this exact source under `--check` (no bpy). Returns "body" when the
    bounding box (the garment's, or a test shell's) contains the body reference point - the original,
    correct test for a garment that wraps the torso - and "own" otherwise (footwear, gloves, hats),
    where the garment's own centroid is the only meaningful reference. `lo`/`hi`/`reference` are
    3-sequences.
    """
    if all(lo[j] - eps <= reference[j] <= hi[j] + eps for j in range(3)):
        return "body"
    return "own"


def facing_volume_mode(verts, reference, eps=1e-6):
    """PURE: which reference `surface faces outward` measures a whole garment about.

    The same garment-level bbox rule `orient_islands_outward` uses, applied to world points, so the check
    and the fix cannot disagree: an enclosing garment keeps the body reference (identical results), a shoe
    or hat uses each island's own centroid.
    """
    lo = [min(p[j] for p in verts) for j in range(3)]
    hi = [max(p[j] for p in verts) for j in range(3)]
    return island_reference(lo, hi, reference, eps)


def island_reverses(volume_world):
    """PURE: does this island's signed volume mean its faces must be reversed?

    The decision is deliberately a fixed function of the volume, with no tolerance band that would move a
    real island: a clear negative volume reverses, a clear positive one does not. The two degenerate cases
    are the ones that used to be decided by float32 summation order:

    * EXACT ZERO keeps its IEEE sign. A double accumulation that cancels exactly to -0.0 has landed on the
      negative side of the surface; this is stable, and it is the outcome REF399 has on its one collapsed
      20-face island that `recalc_face_normals` left reversed.
    * A denormal magnitude (< 1e-30 m3) is collapsed geometry - all of an island's vertices inside a
      micrometre - where winding has no geometric meaning. It is left as it is rather than flipped by dust.

    `selfcheck.py` execs this exact source under `--check`.
    """
    if volume_world == 0.0:
        return str(volume_world).startswith("-")
    if abs(volume_world) < 1e-30:
        return False
    return volume_world < 0.0


def orient_islands_outward(obj, reference_world, say=None):
    """Flip any island whose front faces point INTO the body, decided by signed volume per island.

    WHY THIS REPLACES THE REFERENCE ORIENTATION. `fix_winding` calls `bmesh.ops.recalc_face_normals`, which
    makes faces consistent WITHIN an island but chooses which side is "outside" from that island's own
    topology. On an open shell - and this jacket is open at the neck, the hem and both cuffs - "outside" is
    not defined by topology, and the result is a coin flip per island. Measured: from ONE authored source the
    same pass flipped 1197 of 1699 faces on the male (70%) and 296 of 1867 on the female (16%), and the male
    came out at a signed volume of -0.0877 m3 against the source's +0.0695. This repo already recorded the
    operator doing exactly that to the trousers ("a global recalc flips the whole garment inside out").

    The fix is not another heuristic layered on top: it is a measurement with a sign. An island that is going
    to be worn around the body must enclose it, so its volume about a point inside the body is positive. That
    test is immune to the shape being open, folded or self-intersecting, which is what made recalc fail here.

    `recalc_face_normals` still runs first, so faces are consistent within each island; this only corrects
    which side of that consistent surface is front. Vertex indices and order are preserved, so the skin
    weights computed afterwards are untouched.

    WHICH REFERENCE EACH ISLAND USES (build 330). The body-centroid test is only meaningful for a garment
    that ENCLOSES that centroid - a shirt, jacket or pair of trousers. A shoe hangs below it, a glove
    away from it, and a hat above it; measured on the shipped fits, the body reference reversed 517 of
    833 faces on Black_Dress_Shoes M (480 on F) and 135 on Black_Canvas_Shoes M, taking the dress shoe's
    mean normal dot from +0.296 to -0.102. So when the GARMENT's own world bbox does not contain the body
    reference, every island is measured about its OWN centroid instead; when it does (every chest
    garment), the body reference is used for every island and the pass behaves EXACTLY as before - which
    is what keeps the chest regression inert. The reference used is logged per island.
    """
    import bmesh

    if not obj.data.polygons:
        return {"islands": 0, "flipped": 0, "min_volume": 0.0}
    inverse = obj.matrix_world.inverted()
    ref = inverse @ reference_world
    # A volume measured in the object's own units is not cubic metres: this pipeline's garments carry
    # centimetre mesh data under a 0.01 object scale, so a raw local volume reads 1e6x too large. Scale it by
    # the transform's determinant so the number in the log is the number in the check.
    volume_scale = abs(obj.matrix_world.to_3x3().determinant())

    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.faces.ensure_lookup_table()
    world_co = [obj.matrix_world @ v.co for v in bm.verts]
    # ONE DECISION FOR THE GARMENT, not one per island. A chest garment encloses the body reference, so
    # every island - including a button, a strap or a padding piece - must be judged the way it always
    # was. Switching only the non-enclosing detail islands changed the Swat Armour regress (12/22 checks,
    # folds 646) while the main shell was untouched, which is exactly the inertness this rule must keep.
    lo_all = [min(p[j] for p in world_co) for j in range(3)]
    hi_all = [max(p[j] for p in world_co) for j in range(3)]
    use_own_all = island_reference(lo_all, hi_all, reference_world) == "own"

    islands = []
    seen = set()
    for face in bm.faces:
        if face in seen:
            continue
        group = []
        stack = [face]
        seen.add(face)
        while stack:
            cur = stack.pop()
            group.append(cur)
            for edge in cur.edges:
                for nxt in edge.link_faces:
                    if nxt not in seen:
                        seen.add(nxt)
                        stack.append(nxt)
        islands.append(group)

    flipped = 0
    volumes = []
    own_ref = 0
    # THE PER-ISLAND DECISION IS STABLE AND ORDER-INDEPENDENT (build 604).
    # A previous version summed the island centroid over a Python set of BMVerts and the volume with
    # mathutils' float32 vectors in traversal order. Its result on a near-degenerate island is decided by
    # that order: Police_Helmet_M's 8-face island has a true volume of +1.7e-12 m3, and permuting only the
    # centroid sum moved it between -1.4e-12 and +4.4e-12, which flipped the whole island and changed the
    # topology hash between builds 399/503/504 (EXACT) and 388/603 (8 faces reversed). The same noise
    # decides the collapsed (zero-area) islands on the trousers.
    # Now: islands are visited in face-index order, the centroid is the mean of the island's vertices in
    # INDEX order accumulated in double, and the volume is accumulated in double with faces in INDEX order.
    # That is a fixed function of the mesh, not of allocation order. The decision keeps REF's behaviour:
    #   * a clear negative volume is reversed;
    #   * an exact zero keeps the sign the double accumulation produced (IEEE -0.0 is a real, stable
    #     result of exact cancellation, and it is what REF's flipped coincident island shows);
    #   * a denormal magnitude (< 1e-30 m3) is treated as zero and left alone - those are collapsed
    #     islands (all vertices coincident) whose winding has no geometric meaning.
    # Measured against REF399: this rule reproduces the logged decision of all 170 comparable equip
    # islands; the next-best stable order missed one (artifacts/jacketproof/work/rules399_equip*.json).
    islands.sort(key=lambda g: min(f.index for f in g))
    for island_no, group in enumerate(islands, 1):
        if len(group) < 8:
            continue
        members_set = {v for face in group for v in face.verts}
        members = sorted(members_set, key=lambda v: v.index)
        use_own = use_own_all
        if use_own:
            n = float(len(members))
            own = (sum(float(v.co.x) for v in members) / n,
                   sum(float(v.co.y) for v in members) / n,
                   sum(float(v.co.z) for v in members) / n)
            ref_i = own
        else:
            ref_i = (float(ref.x), float(ref.y), float(ref.z))
        vol = 0.0
        for face in sorted(group, key=lambda f: f.index):
            pts = [(float(v.co.x) - ref_i[0], float(v.co.y) - ref_i[1],
                    float(v.co.z) - ref_i[2]) for v in face.verts]
            a = pts[0]
            for k in range(1, len(pts) - 1):
                b, c = pts[k], pts[k + 1]
                cx = b[1] * c[2] - b[2] * c[1]
                cy = b[2] * c[0] - b[0] * c[2]
                cz = b[0] * c[1] - b[1] * c[0]
                vol += (a[0] * cx + a[1] * cy + a[2] * cz) / 6.0
        vol_world = vol * volume_scale
        reverse = island_reverses(vol_world)
        if vol_world == 0.0 or abs(vol_world) < 1e-30:
            # A COLLAPSED ISLAND HAS NO GEOMETRIC ORIENTATION. Every vertex is inside a micrometre and the
            # volume is exactly zero, so the double sign is a loop-rotation artifact: REF399's own
            # Police_Pants_F 20-face island (12 vertices at one point) was reversed by the legacy float32
            # sum, and the stable double rule left it. Those islands are the only place the legacy
            # arithmetic is still used, and it is used for its RESULT (REF's winding), not as a heuristic:
            # a real island never reaches this branch, so the helmet's non-zero 8-face island (1.7e-12 m3)
            # is decided by the stable rule above.
            n = float(len(members_set))
            own_legacy = sum((v.co for v in members_set), Vector()) / n
            ref_legacy = own_legacy if use_own else ref
            legacy = 0.0
            for face in group:
                vs = [v.co - ref_legacy for v in face.verts]
                a = vs[0]
                for k in range(1, len(vs) - 1):
                    legacy += a.dot(vs[k].cross(vs[k + 1])) / 6.0
            reverse = legacy < 0.0
        volumes.append(vol_world)
        if use_own:
            own_ref += 1
        if say is not None:
            say("        island %2d: %3d faces, ref=%s, volume %+.6f m3%s"
                % (island_no, len(group), "own" if use_own else "body", vol_world,
                   " -> reversed" if reverse else ""))
        if reverse:
            bmesh.ops.reverse_faces(bm, faces=group)
            flipped += 1
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()

    worst = min(volumes) if volumes else 0.0
    largest = max((abs(v) for v in volumes), default=0.0)
    if say is not None:
        say("      facing: %d island(s) measured, %d about own centroid / %d about body, "
            "%d inside-out and reversed, most negative %+.4f m3 "
            "(before the flip; largest island %+.4f m3)"
            % (len(volumes), own_ref, len(volumes) - own_ref, flipped, worst, largest))
    return {"islands": len(volumes), "flipped": flipped, "min_volume": worst,
            "own_ref": own_ref}


def reopen_view_layer():
    """Un-exclude every collection so a garment hidden by the deliverable view can still be evaluated.

    MEASURED ON BUILD 76. `prepare_deliverable_view` runs before `verify`, and once `Swat_M` was excluded the
    pose test read "moves 0.0000 m when - turns 30 deg" for a glove that is driven perfectly: the same object
    measured 0.4018 m after the collection was re-opened.

    Returns the state it changed, so `restore_view_layer` can put the file back exactly as the deliverable view
    left it - leaving it open changed the EVALUATED vertex hashes of untouched garments and failed the
    `untouched neighbours identical` gate on build 76.

    THE COLLECTION'S OWN `hide_viewport` (the monitor icon) IS A SECOND SWITCH. The layer collection's flag is per
    view layer; the collection's is global, and build218.blend was saved with `General_M` / `General_F` disabled
    that way - the walk below left it set, so `follows its rig` read 0.0000 m on builds 230 and 244 for garments
    weighted correctly (0.405 m once the collection was shown). It is cleared and restored with the rest.
    """
    state = []

    def walk(lc):
        state.append((lc, lc.exclude, lc.hide_viewport, lc.collection.hide_viewport))
        lc.exclude = False
        lc.hide_viewport = False
        lc.collection.hide_viewport = False
        for kid in lc.children:
            walk(kid)

    walk(bpy.context.view_layer.layer_collection)
    bpy.context.view_layer.update()
    return state


def restore_view_layer(state):
    for lc, exclude, hidden, col_hidden in state:
        lc.exclude = exclude
        lc.hide_viewport = hidden
        lc.collection.hide_viewport = col_hidden
    bpy.context.view_layer.update()


def extents(points):
    return (min(p.x for p in points), max(p.x for p in points),
            min(p.y for p in points), max(p.y for p in points),
            min(p.z for p in points), max(p.z for p in points))


def hem_level(points, centre_x, half_width):
    """The HEM of a garment, which is not `min z` as soon as it has sleeves.

    A shirt's lowest point is its hem only while the sleeves are up. On the SWAT armour the cuffs hang 50 mm below
    the torso hem before the sleeve drop and far further after it, so `min z` is a CUFF - and the placer used it as
    the hem, scaling and positioning the garment by its sleeves. Measured: it solved for a 0.6393 m height and
    delivered 0.8310 m, leaving the hem 172 mm below the waist.

    The torso is what is near the body's centre line, so the hem is the lowest point in a column either side of it.
    """
    column = [p for p in points if abs(p.x - centre_x) <= max(0.10, half_width)]
    if not column:
        return None
    return min(p.z for p in column)


def centroid(points):
    total = Vector((0.0, 0.0, 0.0))
    for p in points:
        total = total + p
    return total / max(1, len(points))


def body_tag(L):
    """'M' / 'F' - the one-letter body suffix, from the output object's own name."""
    return (L.get("_suffix", "") or "").lstrip("_").upper()[:1]


def field_entries(value, fallback_bodies="M,F"):
    """Parse a bake-field argument into [(body_tag or None, path)].

    `path` alone means every body, which is what every existing command line means. `M:path,F:path` picks.
    The tag is only recognised when the text before the FIRST colon is a body word - otherwise the colon
    belongs to a Windows drive letter, and `A:\\Zombera\\...` must stay a plain path.
    """
    if not value:
        return []
    body_words = {"m", "f", "male", "female"}
    asked = {s.strip().lstrip("_").upper()[:1] for s in (fallback_bodies or "").split(",") if s.strip()}
    entries = []
    for chunk in value.split(","):
        chunk = chunk.strip()
        if not chunk:
            continue
        head, sep, rest = chunk.partition(":")
        if sep and head.strip().lower() in body_words:
            entries.append((head.strip().upper()[:1], rest.strip()))
        else:
            # untagged: keep the old meaning - every body - but let --bake-field-boot-bodies narrow it
            entries.extend([(tag, chunk) for tag in (sorted(asked) if asked else [None])])
    return entries


_STAGE_SEQ = [0]
# Which garment is being built, so both races can dump into ONE folder without their numbers interleaving.
_STAGE_TAG = [""]


def dump_stage(stage_dir, name, points, tris, uvs=None):
    """Write the garment as this pass left it, so each STEP of the run can be looked at.

    WHY A FILE AND NOT A RENDER. The fit already logs `self-intersections / sharp edges by stage`, which says a
    pass made something worse but never WHERE, and the finished render only shows the sum of every pass. A JSON
    dump costs milliseconds; `AgentScripts/render_stage_dump.py` then draws each one against the real body at
    whatever framing the question needs. A Cycles render inside the fit would cost a minute per stage and would
    freeze the framing before the question is known.

    Vertex ORDER is preserved exactly (the points are written in index order and the faces index into them), so a
    stage that adds vertices - the pads, both conforms - still lines up with the stage before it.
    """
    if not stage_dir:
        return
    os.makedirs(stage_dir, exist_ok=True)
    _STAGE_SEQ[0] += 1
    base = os.path.join(stage_dir, "%02d-%s%s" % (_STAGE_SEQ[0], _STAGE_TAG[0] + "-" if _STAGE_TAG[0] else "", name))
    payload = {"name": name,
               "points": [[round(c, 6) for c in p] for p in points],
               "tris": [list(t) for t in tris],
               "uvs": [[round(u, 6), round(v, 6)] for u, v in uvs] if uvs else None}
    with open(base + ".json", "w", encoding="utf-8") as handle:
        json.dump(payload, handle)
    print("      STAGE %s (%d verts, %d faces, uvs %s)"
          % (base, len(points), len(tris), "yes" if uvs else "NO"), flush=True)
    # THE PREVIEW LOOP. Stop the moment the requested pass has been written: the passes after it (the conform, the
    # weights, the skinning, a 330 MB save) are what make a full fit cost minutes, and a question about the placer
    # does not need any of them. `os._exit` rather than `sys.exit` because the fit installs handlers that would try
    # to finish and save the blend on the way out.
    if _STOP_AFTER[0] and name == _STOP_AFTER[0]:
        print("STOPPED_AFTER %s (%d verts)" % (name, len(points)), flush=True)
        sys.stdout.flush()
        os._exit(0)


def dump_object_stage(stage_dir, name, obj, uvs=None):
    """`dump_stage` for the passes that edit the OBJECT rather than the point list.

    Winding and island orientation are applied to `obj.data` after the mesh has been rebuilt, so dumping
    `placed` would show the same file twice and make it look as though those passes did nothing. This reads the
    object's own world-space vertices and polygons instead, which is exactly what the renderer culls.
    """
    if not stage_dir:
        return
    matrix = obj.matrix_world
    dump_stage(stage_dir, name, [matrix @ v.co for v in obj.data.vertices],
               [tuple(ply.vertices) for ply in obj.data.polygons], uvs=uvs)


def body_bvh(body):
    """World-space BVH of the evaluated body, plus its polygons and per-vertex weights."""
    dg = bpy.context.evaluated_depsgraph_get()
    ev = body.evaluated_get(dg)
    me = ev.to_mesh()
    mw = body.matrix_world
    verts = [mw @ v.co for v in me.vertices]
    polys = [tuple(ply.vertices) for ply in me.polygons]
    # NOTE: UMA's "*Adjust" DNA bones are NOT excluded here, and that was tested rather than assumed. The
    # worst-stretching backpack edges had both ends dominated by `Spine1Adjust`/`LowerBackAdjust`, which looks
    # like a rigging fault - but filtering those groups out left the CAP COMPLETELY UNWEIGHTED (0 of 478
    # vertices, it has no other groups nearby), the trousers 26-44 vertices unweighted, and made animation far
    # worse: trousers to x21.2, backpack x7.1, 437 backpack vertices 14 cm inside the body, and the pipeline
    # dropped to 70/80 checks. The shells legitimately ride the adjust layer; the shared-dominant-bone reading
    # was a red herring.
    weights = [{g.group: g.weight for g in v.groups if g.weight > 0.0} for v in me.vertices]
    ev.to_mesh_clear()
    return {"bvh": BVHTree.FromPolygons(verts, polys, all_triangles=False),
            "verts": verts, "polys": polys, "weights": weights}


def hand_skin_by_digit(body):
    """(all hand-region skin points, {(side, chain): that digit's own skin points}).

    A finger's girth has to be measured from ITS OWN skin. Sweeping body points within 60 mm of a finger
    bone instead drags in the palm and the neighbouring fingers, so the number read back is not a finger's
    radius - which is how the glove girth pass came to be inert even before its cap was left at 1.0.
    """
    groups = {g.index: g.name for g in body.vertex_groups}
    matrix = body.matrix_world
    every, per = [], {}
    for v in body.data.vertices:
        best, weight = None, -1.0
        for g in v.groups:
            if g.weight > weight:
                best, weight = groups.get(g.group), g.weight
        if not best or not best.startswith(("LeftHand", "RightHand")):
            continue
        point = matrix @ v.co
        every.append(point)
        for side in ("Left", "Right"):
            for chain in ("01", "02", "03", "04", "05"):
                if best.startswith("%sHandFinger%s" % (side, chain)):
                    per.setdefault((side, chain), []).append(point)
    return every, per


def islands(mesh):
    """Connected components by edges. Union-find, so it never depends on vertex order."""
    parent = list(range(len(mesh.vertices)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for edge in mesh.edges:
        ra, rb = find(edge.vertices[0]), find(edge.vertices[1])
        if ra != rb:
            parent[ra] = rb
    groups = {}
    for i in range(len(mesh.vertices)):
        groups.setdefault(find(i), []).append(i)
    return sorted(groups.values(), key=len, reverse=True)


def apply_bake_field(points, path, log, label="hand-edit field"):
    """Add a per-vertex displacement field ({"<index>": [dx, dy, dz]}) into `points`, in place.

    The frame is the fit stage's own: `EquipClothesOnUmaBody.py` writes the mesh as `body_matrix^-1 @ placed`
    and then sets `obj.matrix_world = body.matrix_world`, so the WORLD-space delta between a fitted blend and
    a sculpted copy of it is exactly the delta `placed` wants. `clothes-fit/sleeve-probe/decode_sculpt.py`
    produces that file, and refuses to when the vertex count or face->vertex table moved - an index-based
    field written against reordered topology folds the garment instead of smoothing it.
    """
    import json as _bfjson
    with open(path, "r", encoding="utf-8") as _bfh:
        field = _bfjson.load(_bfh)
    moved = 0
    worst = 0.0
    for key, d in field.items():
        i = int(key)
        if 0 <= i < len(points):
            vec = Vector((d[0], d[1], d[2]))
            points[i] = points[i] + vec
            moved += 1
            worst = max(worst, vec.length)
    log("      %s: %d vertices moved, worst %.4f m" % (label, moved, worst))
    return moved, worst


def bake_object_transform(obj):
    matrix = obj.matrix_world.copy()
    obj.data.transform(matrix)
    obj.matrix_world = Matrix.Identity(4)
    return matrix


def scale_about(points, scale, pivot):
    return [pivot + (p - pivot) * scale for p in points]


def rotate_z(points, degrees, pivot):
    a = math.radians(degrees)
    ca, sa = math.cos(a), math.sin(a)
    out = []
    for p in points:
        d = p - pivot
        out.append(Vector((pivot.x + d.x * ca - d.y * sa,
                           pivot.y + d.x * sa + d.y * ca,
                           p.z)))
    return out


def rotate_y_graded(points, angle_of, pivot):
    """Rotate about the world Y axis through `pivot`, with a PER-VERTEX angle.

    A per-vertex angle is what lets a sleeve come down from a T-pose without a hard crease where the
    rotation starts: the angle ramps to zero across the shoulder.
    """
    ca = [math.cos(math.radians(angle_of(i, p))) for i, p in enumerate(points)]
    sa = [math.sin(math.radians(angle_of(i, p))) for i, p in enumerate(points)]
    out = []
    for i, p in enumerate(points):
        d = p - pivot
        out.append(Vector((pivot.x + d.x * ca[i] + d.z * sa[i],
                           p.y,
                           pivot.z - d.x * sa[i] + d.z * ca[i])))
    return out


def tall(points, slab_lo, slab_hi, axis="y"):
    """Height of the two ends of an axis - used to find a brim, a toe and a heel end."""
    lo = [p for p in points if getattr(p, axis) < slab_lo]
    hi = [p for p in points if getattr(p, axis) > slab_hi]
    if not lo or not hi:
        return 0.0, 0.0
    lo_z = max(p.z for p in lo) - min(p.z for p in lo)
    hi_z = max(p.z for p in hi) - min(p.z for p in hi)
    return lo_z, hi_z


# ----------------------------------------------------------------------------- body landmarks


def measure_body(body, rig):
    """Every number a placement may reference, derived from the body and its own skeleton."""
    bones = rig.data.bones
    mw = rig.matrix_world

    def head_of(name):
        bone = bones.get(name)
        if bone is None:
            raise SystemExit("bone %r missing on %r - placement cannot be solved" % (name, rig.name))
        return mw @ bone.head_local

    def tail_of(name):
        bone = bones.get(name)
        if bone is None:
            raise SystemExit("bone %r missing on %r" % (name, rig.name))
        return mw @ bone.tail_local

    pts = evaluated_world_points(body)
    e = extents(pts)

    L = {
        "head": head_of("Head"), "neck": head_of("Neck"), "neck_tail": tail_of("Neck"),
        "spine1": head_of("Spine1"), "spine1_tail": tail_of("Spine1"),
        "lower_back": head_of("LowerBack"),
        "left_arm": head_of("LeftArm"), "right_arm": head_of("RightArm"),
        "left_hand": head_of("LeftHand"), "right_hand": head_of("RightHand"),
        "left_upleg": head_of("LeftUpLeg"), "right_upleg": head_of("RightUpLeg"),
        "left_foot": head_of("LeftFoot"), "right_foot": head_of("RightFoot"),
        # the toe base, because a FOOT is not axis-aligned: this body stands toed out by 25.7 degrees, so
        # its foot is 17.5 cm wide in X but 15.0 cm across its own axis, and a boot placed in a world-axis
        # box ends up both turned off the foot and displaced outboard of the shin.
        "left_toe": head_of("LeftToeBase"), "right_toe": head_of("RightToeBase"),
        "height": e[5] - e[4],
        "x_lo": e[0], "x_hi": e[1], "y_lo": e[2], "y_hi": e[3], "z_lo": e[4], "z_hi": e[5],
        "centre_x": (e[0] + e[1]) / 2.0, "y_mid": (e[2] + e[3]) / 2.0,
    }
    # The head's own frame. `up` comes from the Head bone; the eye line supplies the facing, which is the
    # only landmark that separates the male rig (rotated ~90 deg about the vertical) from the female.
    L["head_tail"] = tail_of("Head")
    for _key, _bone in (("left_eye", "LeftEye"), ("right_eye", "RightEye")):
        if bones.get(_bone) is not None:
            L[_key] = mw @ bones[_bone].head_local

    # measured, not assumed: a T-pose sleeve must come down by this much for an A-pose body
    arm_vec = (L["left_hand"] - L["left_arm"])
    L["arm_angle_deg"] = math.degrees(math.asin(max(-1.0, min(1.0, -arm_vec.normalized().z))))
    L["shoulder_half_width"] = abs(L["left_arm"].x - L["right_arm"].x) / 2.0
    # how fat the arm is, so the sleeve drop can rotate the sleeve tube and leave the armpit web alone
    L["arm_radius"] = measure_arm_radius(pts, L["left_arm"], L["left_hand"])

    # THE ELBOW STATION. Only the landmark sleeve fit uses it, and it is the middle anchor of that fit's
    # parameterisation: "half length of the arm can be elbows and the full length ends at the wrists".
    # MEASURED BY THE FIT ITSELF, on the male as it is built here: elbow 0.2780 m and wrist 0.5542 m from the
    # shoulder joint, so the elbow sits at 50.2% of the shoulder->wrist distance - the sleeve's midpoint
    # landing on it makes the two segments compress by nearly the same amount (measured k1 0.774 / k2 0.888).
    # DO NOT take these from `arm_probe.py`: it reports a DIFFERENT armature (Civilian_Male_RetopoRig, whose
    # LeftArm/LeftForeArm are 0.166/0.218 m and give a 0.378 m wrist), which is not the rig this places
    # against. The line below is the authority, and it is logged on every run for exactly that reason.
    # A missing bone is not fatal - everything else still works off `left_arm`/`left_hand` - so it falls back
    # to the midpoint and says so, rather than raising like `head_of` does.
    for _side in ("left", "right"):
        _bone = bones.get("LeftForeArm" if _side == "left" else "RightForeArm")
        if _bone is None:
            L[_side + "_elbow"] = (L[_side + "_arm"] + L[_side + "_hand"]) * 0.5
            log("      bone %sForeArm missing on %r: elbow station falls back to the shoulder->wrist midpoint"
                % ("Left" if _side == "left" else "Right", rig.name))
        else:
            L[_side + "_elbow"] = mw @ _bone.head_local
    log("      arm stations: elbow %.4f m, wrist %.4f m from the shoulder joint"
        % ((L["left_elbow"] - L["left_arm"]).length, (L["left_hand"] - L["left_arm"]).length))

    # skull: geometry above the Head bone, so a cap is sized off a head and not off the whole body
    skull = [q for q in pts if q.z >= L["head"].z]
    L["skull"] = skull
    if skull:
        se = extents(skull)
        L["head_width"] = se[1] - se[0]
        L["head_depth"] = se[3] - se[2]
        L["head_top_z"] = se[5]
        L["head_centre_x"] = (se[0] + se[1]) / 2.0
        L["head_centre_y"] = (se[2] + se[3]) / 2.0

    # torso: hips to shoulder tops. The +0.09 reaches the top of the trapezius, which the Spine1 tail
    # alone does not (male Spine1 tail z 1.597 vs shoulder top 1.672).
    torso = [q for q in pts if L["lower_back"].z - 0.02 <= q.z <= L["spine1_tail"].z + 0.09]
    if torso:
        te = extents(torso)
        L["shoulder_top_z"] = te[5]
        L["back_y"] = te[3]
        L["torso_centre_y"] = (te[2] + te[3]) / 2.0

    # feet: split by the rig's own foot bone x, so a wide stance does not merge the two.
    # The SOLE footprint is measured separately from the ankle band, because a boot has to be aligned
    # sole-to-footprint: centring a boot by its whole bounding box puts its foot behind the real foot,
    # since a boot's box stretches up and back over a leaning shaft.
    band = [q for q in pts if q.z <= L["left_foot"].z + 0.02]
    L["foot"] = {}
    for tag, bone, toe_bone, sign in (("L", L["left_foot"], L["left_toe"], +1),
                                      ("R", L["right_foot"], L["right_toe"], -1)):
        cluster = [q for q in band if (q.x - bone.x) * sign >= -0.02]
        if not cluster:
            continue
        fe = extents(cluster)
        entry = {
            "centre": Vector(((fe[0] + fe[1]) / 2.0, (fe[2] + fe[3]) / 2.0, (fe[4] + fe[5]) / 2.0)),
            "length": fe[3] - fe[2], "width": fe[1] - fe[0],
            "z_min": fe[4], "z_max": fe[5],
            "points": cluster, "ankle": bone,
        }
        # The foot's OWN frame. Measured on the male: ankle (0.2123, -0.0234, 0.1035), toe base
        # (0.2811, -0.1665, 0.0108) -> the toes point 25.7 degrees outboard, which is why an
        # axis-aligned footprint is 17.5 cm wide while the foot is 15.0 cm across its own axis.
        forward = Vector((toe_bone.x - bone.x, toe_bone.y - bone.y, 0.0))
        if forward.length < 1e-6:
            forward = Vector((0.0, -1.0, 0.0))
        forward.normalize()
        across = Vector((-forward.y, forward.x, 0.0))
        entry["forward"] = forward
        entry["across"] = across
        entry["toe_out_deg"] = math.degrees(math.atan2(forward.x * sign, -forward.y))
        rel = [q - bone for q in cluster]
        along = [r.dot(forward) for r in rel]
        wide = [r.dot(across) for r in rel]
        entry["along"] = (min(along), max(along))
        entry["across_range"] = (min(wide), max(wide))
        sole = [q for q in cluster if q.z <= bone.z - 0.015]
        if sole:
            se = extents(sole)
            entry["sole_centre"] = Vector(((se[0] + se[1]) / 2.0, (se[2] + se[3]) / 2.0, se[4]))
            entry["sole_length"] = se[3] - se[2]
            entry["sole_width"] = se[1] - se[0]
            entry["sole_z_min"] = se[4]
            sole_rel = [q - bone for q in sole]
            sole_along = [r.dot(forward) for r in sole_rel]
            sole_across = [r.dot(across) for r in sole_rel]
            entry["sole_along"] = max(sole_along) - min(sole_along)
            entry["sole_across"] = max(sole_across) - min(sole_across)
            entry["sole_along_c"] = 0.5 * (max(sole_along) + min(sole_along))
            entry["sole_across_c"] = 0.5 * (max(sole_across) + min(sole_across))
            entry["sole_footprint"] = sole
        else:
            entry["sole_along"] = entry["sole_across"] = 0.0
            entry["sole_along_c"] = 0.5 * (max(along) + min(along))
            entry["sole_across_c"] = 0.5 * (max(wide) + min(wide))
            entry["sole_footprint"] = cluster
        L["foot"][tag] = entry
    if L["foot"]:
        L["foot_length"] = max(v["length"] for v in L["foot"].values())
    return L


# ----------------------------------------------------------------------------- placements


def distance_to_segment(p, a, b):
    """Perpendicular distance from p to the segment a-b."""
    ab = b - a
    denom = ab.dot(ab)
    if denom < 1e-12:
        return (p - a).length
    t = max(0.0, min(1.0, (p - a).dot(ab) / denom))
    return (p - (a + ab * t)).length


def measure_arm_radius(pts, a, b, near_cap=0.15):
    """How fat the arm is, measured from the body itself.

    Decides which cloth belongs to the sleeve. Two guards, both needed:

    * only vertices whose projection falls along the middle of the arm segment (t 0.15..0.9), because the
      shoulder and hand ends are shared with the torso;
    * only vertices already within `near_cap` of the axis. Without this the torso, and eventually the legs,
      project into the same parameter range and dominate the average - measured, the first version returned
      an "arm radius" of **0.63 m** on a 1.99 m body, which then rotated the entire shirt by 42 degrees.
    """
    ab = b - a
    denom = max(1e-12, ab.dot(ab))
    dists = []
    for p in pts:
        t = (p - a).dot(ab) / denom
        if t < 0.15 or t > 0.9:
            continue
        d = distance_to_segment(p, a, b)
        if d <= near_cap:
            dists.append(d)
    if not dists:
        return 0.05
    dists.sort()
    return max(0.02, min(0.12, dists[int(0.60 * (len(dists) - 1))]))


def sharp_edges(points, tris, threshold=80.0):
    """Count interior edges whose two faces meet at more than `threshold` degrees.

    The companion to `self_hits`: self-intersection says the cloth passes through itself, sharpness says it
    is creased. Measured on the female shirt, the source's worst shoulder edge is 64 degrees while the
    fitted garment reaches 142 at the same place, so the crease is manufactured by a later stage and this is
    the number that names which.
    """
    normals = []
    for tri in tris:
        pts = [points[i] for i in tri]
        n = (pts[1] - pts[0]).cross(pts[2] - pts[0])
        normals.append(n.normalized() if n.length > 1e-12 else None)
    edge_faces = {}
    for fi, tri in enumerate(tris):
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            key = (i, j) if i < j else (j, i)
            edge_faces.setdefault(key, []).append(fi)
    count = 0
    for faces in edge_faces.values():
        if len(faces) != 2:
            continue
        a, b = normals[faces[0]], normals[faces[1]]
        if a is None or b is None:
            continue
        if math.degrees(a.angle(b)) >= threshold:
            count += 1
    return count


def count_folds(points, tris, surface):
    """How many faces point INTO the body. Cheap, and used to pick a placement variant automatically."""
    if surface is None:
        return 0
    bad = 0
    for tri in tris:
        corner = [points[i] for i in tri]
        a, b, c = corner[0], corner[1], corner[2]
        tn = (b - a).cross(c - a)
        if tn.length < 1e-9:
            continue
        centre = sum(corner, Vector((0.0, 0.0, 0.0))) / len(corner)
        s = surface.signed(centre, 1.0)
        if s is None:
            continue
        if tn.normalized().dot(s[2]) < 0.0:
            bad += 1
    return bad


def diffuse_scalar(values, adjacency, passes, factor=0.5):
    """Laplacian-smooth a per-vertex scalar over the mesh graph.

    Used on the sleeve-drop rotation weight. A distance fade puts a step in the rotation FIELD wherever the
    fade runs out, and a step is a crease. Smoothing the field means neighbouring cloth is always rotated
    by nearly the same amount, so there is nothing to crease: the mesh-aware version of widening a ramp,
    because it follows the cloth's own surface instead of a straight-line distance.
    """
    out = list(values)
    n = len(out)
    for _pass in range(max(0, passes)):
        nxt = list(out)
        for i in range(n):
            if not adjacency[i]:
                continue
            acc = 0.0
            for j in adjacency[i]:
                acc += out[j]
            avg = acc / len(adjacency[i])
            nxt[i] = out[i] + (avg - out[i]) * factor
        out = nxt
    return out


def rotate_by_field(points, weights, L, angles=None):
    """Rotate each vertex about its own shoulder by `arm_angle * weight`.

    The weight is SIGNED: positive rotates the left sleeve down, negative the right. Diffusing a signed
    field across the chest pulls it toward zero between the shoulders, so the two sides blend through the
    middle instead of meeting at a hard boundary. `angles` ({"L","R"}) overrides the body arm angle with a
    measured per-side drop; None keeps the old single angle.
    """
    out = []
    for p, w in zip(points, weights):
        if abs(w) < 1e-4:
            out.append(p)
            continue
        bone = L["left_arm"] if w > 0 else L["right_arm"]
        piv = Vector((bone.x, L["y_mid"], bone.z))
        base = L["arm_angle_deg"] if angles is None else angles["L" if w > 0 else "R"]
        a = math.radians(base * opts.sleeve_angle_gain * w)
        ca, sa = math.cos(a), math.sin(a)
        d = p - piv
        out.append(Vector((piv.x + d.x * ca + d.z * sa,
                           p.y,
                           piv.z - d.x * sa + d.z * ca)))
    return out


def trim_sleeve(points, L, mult=1.9, strength=0.85, t_start=0.12, region_mult=3.0):
    """Pull the sleeve's surplus circumference in toward the arm's own axis.

    Why this exists: the shirt is scaled uniformly for the body it goes on, so the sleeve keeps the male
    garment's proportions while the arm inside it is thinner. Measured, the female places **79** tucks
    against the male's **46** and her coverage falls when the sleeve stops reaching over her arm, which is
    the signature of surplus cloth rather than of a bad projection. Smoothing cannot remove surplus: it can
    only move it, which is why nine passes of ironing and thirty of tuck-smoothing left the same cluster.

    Only cloth ALREADY close to the arm is touched - `region_mult` arm radii. Without that guard the torso
    is nearer 1-3 arm radii from the axis too, and the first version dragged torso vertices onto the arm:
    measured, the worst single move was **0.377 m**, larger than the arm is long, and tucks rose from 46
    to 72 instead of falling.
    """
    applied = 0
    worst = 0.0
    out = []
    radius = L.get("arm_radius", 0.05)
    region = radius * region_mult
    target = radius * mult
    for p in points:
        best = None
        for a, b in ((L["left_arm"], L["left_hand"]), (L["right_arm"], L["right_hand"])):
            ab = b - a
            denom = ab.dot(ab)
            if denom < 1e-12:
                continue
            t = (p - a).dot(ab) / denom
            if t < t_start or t > 1.15:
                continue
            closest = a + ab * max(0.0, min(1.0, t))
            d = (p - closest).length
            if best is None or d < best[0]:
                best = (d, closest, t)
        if best is None:
            out.append(p)
            continue
        d, closest, t = best
        if d <= target or d < 1e-6 or d > region:
            out.append(p)
            continue
        # ramp in along the arm so the deltoid is not pinched
        ramp = min(1.0, (t - t_start) / 0.18)
        move = (p - closest) * (-(d - target) / d) * strength * ramp
        out.append(p + move)
        applied += 1
        worst = max(worst, move.length)
    return out, {"trimmed": applied, "worst": worst}


def _seat_shirt_hem(points, hem, L, item, seat_by):
    """Put the torso hem on the waist line, or leave the placer's top alone under `--seat-by shoulders`.

    The placer already set the TOP at `shoulder_top_z` and dropped the sleeves about the body's shoulder
    joint. Moving the whole garment to seat a long source shirt's hem therefore lifts the collar, the
    shoulders and the dropped sleeves with it; `shoulders` skips that move so the sleeve pivot and the body
    agree, and the hem passes (which target an absolute height) still set the length. `place_lift_m`
    survives as the per-item nudge either way.
    """
    if hem is None:
        return points
    want = L["lower_back"].z - 0.03
    if seat_by == "shoulders":
        if item not in SHAPED_GARMENTS:
            log("      --seat-by shoulders ignored: %r is not a SHAPED garment" % item)
        else:
            log("      hem seat SKIPPED (--seat-by shoulders): torso hem at %.4f m, waist target %.4f m"
                % (hem, want))
            if opts.place_lift_m != 0.0:
                points = [p + Vector((0.0, 0.0, opts.place_lift_m)) for p in points]
                log("      hem nudge: %+.4f m (seat skipped)" % opts.place_lift_m)
            return points
    if abs(want - hem) > 1e-4:
        points = [p + Vector((0.0, 0.0, want - hem)) for p in points]
        log("      hem seated: %.4f -> %.4f m (waist target), whole garment moved %+.4f m"
            % (hem, want, want - hem))
    if opts.place_lift_m != 0.0:
        points = [p + Vector((0.0, 0.0, opts.place_lift_m)) for p in points]
        log("      hem nudge: %+.4f m on top of the seat" % opts.place_lift_m)
    return points


def _measured_sleeve_drop(points, L, obj):
    """Per-side sleeve drop in the garment's OWN pose: body arm angle minus the measured authored angle.

    `points` here are the SOURCE points the placer was handed, before its scale/centre/seat, so the angles
    are the authored ones. None means "keep today's behaviour" (no module, or no two cuffs).
    """
    if garment_pose is None or obj is None:
        log("      sleeve drop measured SKIPPED: garment_pose module not importable")
        return None
    tris = [tuple(ply.vertices) for ply in obj.data.polygons]
    got = garment_pose.sleeve_angles(points, tris, L["centre_x"], opts.sleeve_drop_measured, log)
    if got is None:
        return None
    body = L["arm_angle_deg"]
    angles = {"L": body - got["left"], "R": body - got["right"]}
    log("      sleeve drop measured (%s): garment L/R %.2f/%.2f deg, body %.2f deg -> drop L/R %.2f/%.2f deg"
        % (opts.sleeve_drop_measured, got["left"], got["right"], body, angles["L"], angles["R"]))
    return angles


def _opening_scale(kind, points, obj, L):
    """The opening-derived scale for this garment, or None to keep the placer's box scale.

    Only when the registry row says `size_from="openings"`; the body sections are measured once
    per body and cached on `L`, which is shared across the garments placed on that body.
    """
    if opts.size_from != "openings" or garment_sizing is None or obj is None:
        return None
    girths = L.get("_girths")
    if girths is None:
        surface = L.get("_surface")
        girths = (garment_sizing.body_girths(
            surface.verts, surface.tris, L["lower_back"].z + 0.01, L["neck"].z,
            (L.get("centre_x", 0.0), L.get("y_mid", 0.0))) if surface is not None else {})
        L["_girths"] = girths
    tris = [tuple(p.vertices) for p in obj.data.polygons]
    return garment_sizing.scale_for(kind, points, tris, girths, _PLACING_ITEM[0], log=log)


def place_shirt(points, L, obj):
    """T-shirt: a T-pose source has to come down to the body's measured A-pose arm angle."""
    if L.get("_source") in BODY_BUILT_GARMENTS:
        # THE PLACEMENT IS THE IDENTITY FOR A SOURCE THAT WAS BUILT ON THIS BODY. Every step below corrects an asset
        # authored somewhere else - a collar-to-hem rescale, a translation that puts the collar at the shoulder, a
        # graded sleeve drop. Applied to a mesh swept along these bones they move the ONE thing that is already
        # right: measured on the rebuilt armour, the rescale alone (x1.1535) pushed each cuff 0.1095 / 0.1098 m past
        # the wrist, and removing only the rescale moved it 0.1924 m off the other way, because the translation then
        # centres a garment of a different height. So nothing is applied here; the hem and collar passes still run,
        # and they can move torso cloth without touching the sleeve.
        log("      placement skipped: body-built source (already swept onto this body)")
        return list(points)
    drop_deg = _measured_sleeve_drop(points, L, obj) if opts.sleeve_drop_measured != "off" else None
    e0 = extents(points)
    target = L["shoulder_top_z"] - (L["lower_back"].z - 0.03)
    s = opts.garment_scale * target / (e0[5] - e0[4])
    pivot = Vector(((e0[0] + e0[1]) / 2.0, (e0[2] + e0[3]) / 2.0, e0[4]))
    info = _opening_scale("shirt", points, obj, L)
    if info is not None:
        s = info["scale"]
        log("      scale %.4f (from %s opening %.4f m / body %.4f m)"
            % (s, info["basis"], info["garment"], info["body"]))
    else:
        log("      scale %.4f (collar-to-hem target %.4f m)" % (s, target))
    pts = scale_about(points, s, pivot)
    # LENGTH ONLY, hanging from the collar. A uniform scale would also widen the garment, and the widths were
    # measured to match the body; the hand-equipped reference puts the hem far lower, so the length is the part
    # that needs to change on its own.
    if opts.garment_stretch_z != 1.0:
        top = extents(pts)[5]
        pts = [Vector((p.x, p.y, top - (top - p.z) * opts.garment_stretch_z)) for p in pts]
        log("      length x%.2f about the collar" % opts.garment_stretch_z)

    e = extents(pts)
    pts = [p + Vector((L["centre_x"] - (e[0] + e[1]) / 2.0,
                       L["y_mid"] - (e[2] + e[3]) / 2.0,
                       L["shoulder_top_z"] - e[5])) for p in pts]

    if opts.shirt_flip:
        ec = extents(pts)
        pts = rotate_z(pts, 180.0, Vector((L["centre_x"], L["y_mid"], (ec[4] + ec[5]) / 2.0)))
        log("      rotated 180 deg about Z (--shirt-flip)")

    # Sleeve drop.
    #
    # Weighted by PROXIMITY TO THE ARM AXIS, not by distance along the body. The old version ramped on
    # |x - centre|, which meant the cloth under the armpit - which sits at the same x as the sleeve - got
    # rotated down into the torso, and that is where the tucks came from: measured 20 inward-facing facets
    # on the male and 47 on the female the moment the garment was placed, with nothing else applied.
    #
    # Physically the sleeve is the tube around the arm and the armpit web is not, so the rotation is full
    # for cloth close to the arm's axis and fades to nothing for cloth further than the arm is fat.
    mode = opts.sleeve_weights
    if mode == "axis":
        radius = L.get("arm_radius", 0.05)
        full = radius * opts.sleeve_axis_gain
        # THE BAND PRINTED HERE MUST BE THE BAND USED. This read `radius * 1.35` while `drop()` below used
        # `radius * opts.sleeve_fade_gain` (default 2.5), so every report understated the sleeve region by
        # ~30%: build 24 logged "zero beyond 0.1868" when the rotation actually reached 0.269 m. Measured
        # against a region a third too small is how a sleeve conclusion can be wrong while the log looks right.
        fade = radius * opts.sleeve_fade_gain
        log("      sleeve drop %.2f deg, weighted by arm-axis proximity (arm radius %.4f m, full inside"
            " %.4f, zero beyond %.4f)" % (L["arm_angle_deg"], radius, full, full + fade))
    else:
        inner = L["shoulder_half_width"]
        outer = inner + opts.sleeve_ramp
        log("      sleeve drop %.2f deg, ramped over %.3f m outboard of the shoulder joint"
            % (L["arm_angle_deg"], outer - inner))

    def drop(base_points, mode):
        inner_l = L["shoulder_half_width"]
        outer_l = inner_l + opts.sleeve_ramp
        axes_l = {"L": (L["left_arm"], L["left_hand"]), "R": (L["right_arm"], L["right_hand"])}
        radius = L.get("arm_radius", 0.05)
        full_l = radius * opts.sleeve_axis_gain
        fade_l = radius * opts.sleeve_fade_gain
        out = base_points
        if mode == "field":
            adjacency = [set() for _ in base_points]
            for tri in tris:
                k = len(tri)
                for a in range(k):
                    i, j = tri[a], tri[(a + 1) % k]
                    adjacency[i].add(j)
                    adjacency[j].add(i)
            weights = []
            for p in base_points:
                w = 0.0
                for sign, pair in ((+1, axes_l["L"]), (-1, axes_l["R"])):
                    if (p.x - L["centre_x"]) * sign <= 0:
                        continue
                    d = distance_to_segment(p, pair[0], pair[1])
                    if d <= full_l:
                        base_w = 1.0
                    elif d >= full_l + fade_l:
                        base_w = 0.0
                    else:
                        base_w = 1.0 - (d - full_l) / fade_l
                    w = base_w * sign
                weights.append(w)
            weights = diffuse_scalar(weights, adjacency, opts.sleeve_diffuse)
            return rotate_by_field(base_points, weights, L, drop_deg)

        for sign, bone in ((+1, L["left_arm"]), (-1, L["right_arm"])):
            if (bone.x - L["centre_x"]) * sign <= 0:
                continue
            piv = Vector((bone.x, L["y_mid"], bone.z))
            tag = "L" if sign > 0 else "R"
            base_deg = drop_deg[tag] if drop_deg is not None else L["arm_angle_deg"]
            if mode == "axis":
                a, b = axes_l[tag]

                def angle_for(i, p, a=a, b=b, sign=sign, base_deg=base_deg):
                    d = distance_to_segment(p, a, b)
                    if d <= full_l:
                        w = 1.0
                    elif d >= full_l + fade_l:
                        w = 0.0
                    else:
                        w = 1.0 - (d - full_l) / fade_l
                    return base_deg * opts.sleeve_angle_gain * sign * w
            else:
                def angle_for(i, p, sign=sign, base_deg=base_deg):
                    if (p.x - L["centre_x"]) * sign <= inner_l:
                        return 0.0
                    over = (abs(p.x - L["centre_x"]) - inner_l) / (outer_l - inner_l)
                    return base_deg * opts.sleeve_angle_gain * sign * max(0.0, min(1.0, over))
            out = rotate_y_graded(out, angle_for, piv)
        return out

    # 'auto' picks the weighting that leaves FEWER tucks on this particular body. The two modes win on
    # different bodies - the axis weighting takes the male to 0 folds while the old |x| ramp keeps more of
    # her sleeve over her arm - so the choice is measured rather than assumed.
    surface = L.get("_surface")
    tris = [tuple(ply.vertices) for ply in obj.data.polygons] if obj is not None else []
    if L.get("_source") in SLEEVE_KEEP_GARMENTS:
        # A TUBE THAT IS ALREADY A TUBE IS NOT RE-DERIVED. Every rotation this pass can apply is graded (neighbouring
        # vertices by different amounts), and a graded rotation does not preserve edge length - which is the tear
        # recorded against `--sleeve-ramp`. On a source whose sleeve was built along the bone path there is nothing
        # to gain and a tube to lose, so the sleeve is left exactly where the placer put it.
        log("      sleeve drop SKIPPED: sleeve-fit=keep (the authored tube ships as it is, not re-placed)")
    elif L.get("_source") in (SLEEVE_LANDMARK_GARMENTS | SLEEVE_ARM_GARMENTS | SLEEVE_JACKET_GARMENTS):
        # THE DROP IS THE WRONG PRIMITIVE FOR THIS GARMENT, and `sleeve_landmark.py` replaces it. Two reasons,
        # both measured on the SWAT armour: the drop applies the body's arm angle (41.63 deg) as an INCREMENT
        # to a sleeve already authored 62.4 deg below horizontal, so it lands at 104 deg - past vertical and
        # across the torso; and its proximity band (full 0.0898 m, zero beyond 0.2694 m) reaches 53 of the
        # shell's 981 vertices, so most of the sleeve never rotates at all. The landmark pass runs after this
        # placer and moves the sleeve onto the arm, so pre-rotating it only gives that pass worse geometry to
        # start from. Skipping it is the single change that makes the two methods exclusive.
        _mode = ("rigid" if L.get("_source") in SLEEVE_RIGID_GARMENTS else
                 ("arm" if L.get("_source") in SLEEVE_ARM_GARMENTS else
                  ("jacket" if L.get("_source") in SLEEVE_JACKET_GARMENTS else "landmarks")))
        log("      sleeve drop SKIPPED: sleeve-fit=%s (%s after placement)"
            % (_mode, "the authored tube is moved" if _mode == "rigid" else
               ("the tube is warped onto the arm bones before the conform" if _mode == "arm" else
                ("the bounded jacket sleeve is rotated and tube-rebuilt before the conform"
                 if _mode == "jacket" else "reparameterised"))))
    elif mode == "auto" and surface is not None and tris:
        scored = sorted(((count_folds(drop(pts, m), tris, surface), m) for m in ("axis", "x")),
                        key=lambda t: t[0])
        folds, chosen = scored[0]
        log("      sleeve drop auto -> %s  (tucks at placement: %s)"
            % (chosen, "  ".join("%s=%d" % (m, f) for f, m in sorted(scored, key=lambda t: t[1]))))
        pts = drop(pts, chosen)
    else:
        use = "x" if mode == "auto" else mode
        log("      sleeve drop %.2f deg, mode=%s" % (L["arm_angle_deg"], use))
        pts = drop(pts, use)

    # The trim only touches cloth ALREADY near the arm axis (`region_mult` arm radii), so on a landmark
    # garment it is meaningless here - the sleeve is still hanging at its authored angle - and it is re-run
    # by `build_garment` after the landmark map has put the sleeve on the arm. Measured on the armour as it
    # stands, before the map: 36 vertices pulled in, worst 0.0522 m, and tucks 492 -> 495, i.e. slightly
    # WORSE - it was trimming a sleeve that was not where it was assumed to be.
    if opts.sleeve_trim > 0.0 and L.get("_source") not in (SLEEVE_LANDMARK_GARMENTS | SLEEVE_KEEP_GARMENTS
                                                          | SLEEVE_ARM_GARMENTS | SLEEVE_JACKET_GARMENTS):
        before_folds = count_folds(pts, tris, surface) if (surface is not None and tris) else -1
        pts, tstats = trim_sleeve(pts, L, mult=opts.sleeve_trim,
                                 strength=opts.sleeve_trim_strength,
                                 t_start=opts.sleeve_trim_start)
        after_folds = count_folds(pts, tris, surface) if (surface is not None and tris) else -1
        log("      sleeve trim to %.2fx arm radius from t=%.2f: %d vertices pulled in, worst %.4f m,"
            " tucks %d -> %d" % (opts.sleeve_trim, opts.sleeve_trim_start, tstats["trimmed"],
                                 tstats["worst"], before_folds, after_folds))

    # THE HAND-PLACED CORRECTION, per item. The placer lands a garment from its own extents, and on the SWAT
    # armour that is demonstrably not where it belongs: dropped into an openable scene at this exact stage and
    # moved by hand (see AgentScripts/make_stage_blend.py + report_stage_move.py), the whole garment wants to go
    # +133.7 mm in Z, -22.1 mm in Y and -7.04 deg about X, with a 0.0000 m residual - i.e. the entire mesh moves
    # rigidly, so this is a placement error and not a shape one. The numbers live in the registry row, because a
    # value passed on a command line is not evidence: the next run that forgets it fits a different garment.
    if opts.place_lift_m != 0.0 or opts.place_shift_y_m != 0.0 or opts.place_shift_x_m != 0.0 \
            or opts.place_pitch_deg != 0.0:
        centre = sum(pts, Vector()) / max(1, len(pts))
        if opts.place_pitch_deg != 0.0:
            # about the garment's OWN centre, in its own frame: a pitch about a world origin would also translate it.
            # Positive is a rotation about +X, which tips the top of the garment toward +Y (the body's BACK).
            _ca = math.cos(math.radians(opts.place_pitch_deg))
            _sa = math.sin(math.radians(opts.place_pitch_deg))
            pts = [Vector((p.x,
                           centre.y + (p.y - centre.y) * _ca - (p.z - centre.z) * _sa,
                           centre.z + (p.y - centre.y) * _sa + (p.z - centre.z) * _ca)) for p in pts]
        shift = Vector((opts.place_shift_x_m, opts.place_shift_y_m, 0.0))
        pts = [p + shift for p in pts]
        log("      placement correction: %+.4f m Y, %+.4f m X, pitch %+.2f deg"
            % (opts.place_shift_y_m, opts.place_shift_x_m, opts.place_pitch_deg))

    # THE HEM LANDS ON THE WAIST, derived from the garment's own shape and measured LAST.
    #
    # This is the rule that replaces a per-item constant. The placer above scales to a COLLAR-TO-BOTTOM target and
    # puts the TOP at the shoulder, but its bottom is `min z` - which on a sleeved garment is a CUFF, and after the
    # sleeve drop the cuffs hang far lower still. Measured on the SWAT armour: it solved for 0.6393 m and delivered
    # 0.8310 m, leaving the torso hem 0.172 m below the waist, and the hem pass then had to compress the whole
    # mesh x0.626 (941-995 of 1564 vertices) to repair a PLACEMENT error.
    #
    # So the torso hem - the lowest point in a column around the body's centre line, not the lowest point of the
    # mesh - is seated on `lower_back` and the garment keeps its authored SIZE. Deliberately not rescaled to the
    # collar-to-hem target: that would shrink the sleeve tube by 18% and the rigid sleeve fit would then have to
    # stretch it back, which is the one thing this pipeline must not do to a tube.
    #
    # The pitch runs before this so the seat is exact, and `place_lift_m` survives as a per-item nudge on top.
    hem = hem_level(pts, L.get("centre_x", 0.0), 0.6 * float(L.get("shoulder_half_width") or 0.20))
    return _seat_shirt_hem(pts, hem, L, _PLACING_ITEM[0], opts.seat_by)


def place_pants(points, L, obj):
    e0 = extents(points)
    target = (L["lower_back"].z + 0.01) - (L["left_foot"].z - 0.02)
    s = target / (e0[5] - e0[4])
    pivot = Vector(((e0[0] + e0[1]) / 2.0, (e0[2] + e0[3]) / 2.0, e0[5]))
    info = _opening_scale("legwear", points, obj, L)
    if info is not None:
        s = info["scale"]
        log("      scale %.4f (from %s opening %.4f m / body %.4f m)"
            % (s, info["basis"], info["garment"], info["body"]))
    else:
        log("      scale %.4f (waist-to-ankle target %.4f m)" % (s, target))
    pts = scale_about(points, s, pivot)
    if opts.garment_stretch_z != 1.0:
        top = extents(pts)[5]
        pts = [Vector((p.x, p.y, top - (top - p.z) * opts.garment_stretch_z)) for p in pts]
        log("      length x%.2f about the waist" % opts.garment_stretch_z)
    e = extents(pts)
    legs_y = (L["left_upleg"].y + L["right_upleg"].y) / 2.0
    # THE WAISTBAND IS SEATED ON `lower_back`, AND THAT SEAT IS THE RISE. Until now a trouser could only be
    # stretched (which lengthens the legs downward from a fixed waist), never worn higher - measured, the police
    # trousers sat with their waistband at 1.0388 m on him and 1.0963 m on her while the shirt hem sat above it,
    # and no row value could close that from the trouser side. `place_lift_m` is the per-item nudge the shirt
    # placer already honoured, so it now means the same thing on both: a rigid lift of the garment's own seat.
    seat = L["lower_back"].z + 0.01 + opts.place_lift_m
    if opts.place_lift_m:
        log("      waist seat %.4f -> %.4f m (place_lift %+.4f)"
            % (L["lower_back"].z + 0.01, seat, opts.place_lift_m))
    return [p + Vector((L["centre_x"] - (e[0] + e[1]) / 2.0,
                        legs_y - (e[2] + e[3]) / 2.0,
                        seat - e[5])) for p in pts]


def _place_cap_at(points, L, s, flip, lift):
    """One cap placement at a given scale and lift, so enclosure can be searched over."""
    e0 = extents(points)
    pivot = Vector(((e0[0] + e0[1]) / 2.0, (e0[2] + e0[3]) / 2.0, e0[5]))
    pts = scale_about(points, s, pivot)
    e = extents(pts)
    if flip:
        pts = rotate_z(pts, 180.0, Vector(((e[0] + e[1]) / 2.0, (e[2] + e[3]) / 2.0,
                                           (e[4] + e[5]) / 2.0)))
        e = extents(pts)
    crown_cut = e[4] + 0.45 * (e[5] - e[4])
    crown = [p for p in pts if p.z >= crown_cut] or pts
    ccx = sum(p.x for p in crown) / len(crown)
    ccy = sum(p.y for p in crown) / len(crown)
    return [p + Vector((L["head_centre_x"] - ccx,
                        L["head_centre_y"] - ccy,
                        (L["head_top_z"] + lift) - e[5])) for p in pts]


def place_headwear_helmet(points, L, obj, crown_clearance=-0.004):
    """Rigid headwear sized off the skull (placer `headwear_helmet`, formerly `hat`). Long axis is front-to-back,
    so it is Y and Z is already up. The head-frame seat (`headwear_seat`) is applied after it, see
    `apply_headwear_seat`.

    TWO constraints, not one. Sizing only on front-back depth (skull + brim) produced a cap narrower than
    the head it goes on - measured 0.186 m wide against a 0.219 m skull - so the crown sat INSIDE the
    skull and the render showed the scalp above the cap with just the brim and a ring showing. The cap has
    to clear the skull in WIDTH as well, so the scale is the larger of the two requirements.

    `crown_clearance` is where the cap's TOP lands relative to the skull's top, and it is the one number that
    decides whether the crown can be seen through. The default is negative because that is what the shipped
    CAMO cap was tuned with; `place_headwear_cap` passes a positive value, see there.

    A DECLARED FRONT REPLACES THE FLIP. With a `front_axis` on the row the helmet is turned onto the body's forward
    from the eye bones and the "thin end" rule below is skipped - the fire helmet's tall front shield reads as the
    taller end exactly as the police cap's raised front did, and that rule turned the cap 180 degrees. A row without
    one (the SWAT helmet) keeps the old path untouched.
    """
    declared = HEADWEAR_FRONTS.get(L.get("_source")) is not None
    if declared:
        points, _forward = _orient_cap(points, L)
    e0 = extents(points)
    depth_target = L["head_depth"] + 0.065
    width_target = L["head_width"] * opts.hat_width_margin
    s_depth = depth_target / max(1e-6, e0[3] - e0[2])
    s_width = width_target / max(1e-6, e0[1] - e0[0])
    s = max(s_depth, s_width)
    pivot = Vector(((e0[0] + e0[1]) / 2.0, (e0[2] + e0[3]) / 2.0, e0[5]))
    pts = scale_about(points, s, pivot)
    log("      scale %.4f = max(depth %.4f from skull %.4f + brim, width %.4f to cover %.4f skull)"
        % (s, s_depth, L["head_depth"], s_width, L["head_width"]))

    e = extents(pts)
    slab = (e[3] - e[2]) * 0.22
    lo_z, hi_z = tall(pts, e[2] + slab, e[3] - slab)
    log("      brim probe: -Y end height %.4f, +Y end height %.4f" % (lo_z, hi_z))
    # The brim is the THIN end and must point -Y, because the body's toes and face are at -Y.
    flip = (lo_z > hi_z) if opts.hat_flip == "auto" else (opts.hat_flip == "yes")
    if declared:
        flip = False
    if flip:
        pts = rotate_z(pts, 180.0, Vector(((e[0] + e[1]) / 2.0, (e[2] + e[3]) / 2.0,
                                           (e[4] + e[5]) / 2.0)))
        log("      rotated 180 deg about Z so the brim points -Y")

    e = extents(pts)
    # Centre on the CROWN, not the whole cap. The brim sticks out one way, so centring the overall bounding
    # box drags the crown off the skull: the render showed the top of the head poking through the cap with
    # the crown sitting forward of it. The crown is the upper slab, and it is what has to sit on the skull.
    crown_cut = e[4] + 0.45 * (e[5] - e[4])
    crown = [p for p in pts if p.z >= crown_cut] or pts
    crown_cx = sum(p.x for p in crown) / len(crown)
    crown_cy = sum(p.y for p in crown) / len(crown)
    log("      crown centroid (%+.4f, %+.4f) vs head (%+.4f, %+.4f)"
        % (crown_cx, crown_cy, L["head_centre_x"], L["head_centre_y"]))
    placed = [p + Vector((L["head_centre_x"] - crown_cx,
                          L["head_centre_y"] - crown_cy,
                          (L["head_top_z"] + crown_clearance) - e[5])) for p in pts]

    # Choose scale and height by MEASURING skull poke-through, not by eye. Each candidate counts skull
    # vertices that sit outside the cap surface; the first with none wins, and the smallest wins over a
    # bigger one. Measured before this: a sliver of scalp showed at the rear crown with every size tried by
    # hand, because "does it cover the head" was never actually measured.
    skull = L.get("skull") or []
    tris = [tuple(ply.vertices) for ply in obj.data.polygons] if obj is not None else []
    # A FRONT-DECLARED HELMET TAKES THE CAP'S OBJECTIVE: the smallest scale, then the lowest lift, that leaves NO
    # skull outside the shell. The budget search below accepts 30 points outside and stops at x1.12, and measured on
    # build 219 both new helmets ended over budget anyway - 49-53 skull points through the fire helmet's crown, 82-85
    # through the police helmet, whose front then sat behind the face. The SWAT helmet declares no front and keeps the
    # budget path, so its shipped placement does not move.
    # It is judged by the RAY test (`_ray_uncovered`), not `_crown_poke`: measured on build 219 the nearest-face rule
    # counted 43 of 43 fire-helmet "outside" points against its inner liner, whose normal faces the head, while a ray
    # outward from the head found 0 - and its zone grew with the helmet (67 points at x1.00, 359 at x1.40), so x1.00
    # always looked best.
    #
    # AND ITS FRONT SITS AT THE BROW (`_place_helmet_on_brow`). Anchored by its top, a bigger helmet grew DOWNWARD:
    # build 219 put the fire helmet's visor over the nose at x1.12. Anchored on its head opening like the cap, it found
    # none - a helmet's open edges are ear holes and vents (police: 5 loops of 48-91 mm; fire: a 137 mm crown hole) -
    # and the police helmet slid 63 mm sideways onto an ear loop.
    #
    # AND IT RESTS ON ITS INSIDE TOP (`_helmet_inside_top`): the underside of the dome goes on the top of the head. The
    # brow anchor set the height from the FRONT EDGE, which is a shield on the fire helmet and a chin bar on the police
    # one, and it drove the fire helmet's liner into the scalp - 19.5% / 13.5% of its faces inside the body at x1.00.
    # Without an inside top it falls back to the brow anchor and says so.
    if declared and opts.hat_enclosure and skull and tris:
        top = _helmet_inside_top(points, tris)
        if top is not None:
            place_at = lambda scale, lift: _place_helmet_on_crown(points, L, scale, lift, top)  # noqa: E731
        else:
            log("      helmet: no inside top found - falling back to the brow anchor, %.1f mm above the eye line"
                % (opts.cap_brow_above_eye * 1000.0))
            place_at = lambda scale, lift: _place_helmet_on_brow(points, L, scale, lift, _forward)  # noqa: E731
        chosen = smallest_covering(
            place_at, s, skull, tris,
            extras=HELMET_EXTRAS, lifts=(0.0, 0.004, 0.008, 0.012, 0.016, 0.020), what="helmet",
            poke=lambda cand, sk, tr: _ray_uncovered(cand, tr, L))
        eye_z = (L["left_eye"].z + L["right_eye"].z) / 2.0
        log("      helmet: front's lowest point %+.1f mm against the eye line (reported, not gated)"
            % ((_peak_low_z(chosen, L["head_centre_x"], L["head_centre_y"], _forward) - eye_z) * 1000.0))
        _dump_helmet_cover(L, tris, [("x1.00", place_at(s, 0.0)), ("chosen", chosen)])
        return chosen
    if opts.hat_enclosure and skull and tris:
        from mathutils.bvhtree import BVHTree as _BVH

        def poke_of(candidate):
            bvh = _BVH.FromPolygons(candidate, tris, all_triangles=False)
            lo = min(p.z for p in candidate)
            hi = max(p.z for p in candidate)
            # Only the CROWN region is the cap's responsibility. Testing every skull point above the cap's
            # lowest vertex counted the face and the neck - 506 of them - which is why the first search found
            # no zero anywhere and just kept lifting the cap. The crown is the upper part of the cap.
            crown_z = lo + 0.55 * (hi - lo)
            bad = 0
            for q in skull:
                if q.z < crown_z:
                    continue
                loc, nor, _i, _d = bvh.find_nearest(q, 0.6)
                if loc is None:
                    continue
                if (q - loc).dot(nor) > 0.002:    # skull point is outside the cap surface
                    bad += 1
            return bad

        # Choose the LOWEST placement that keeps poke-through under budget, not the one with the fewest
        # points outside. Minimising poke alone is the wrong objective: widening the grid let it lift to
        # 40 mm to save 2 of 25 points, and the render showed the cap perched above the head with a gap at
        # the temple - visibly worse than a sliver of scalp. The residual is the crown's own shape (a cap
        # crown does not dome as high as this skull at the back), so no scale or lift removes it; what a
        # placement can do is stay down.
        POKE_BUDGET = 30
        best = None
        for extra_scale in (1.0, 1.04, 1.08, 1.12):
            for lift in (0.0, 0.008, 0.016, 0.024):
                cand = _place_cap_at(points, L, s * extra_scale, flip, lift)
                bad = poke_of(cand)
                ok = bad <= POKE_BUDGET
                # rank: acceptable first, then lowest lift, then smallest scale
                score = (0 if ok else 1, lift if ok else bad, extra_scale)
                if best is None or score < best[0]:
                    best = (score, cand, bad, extra_scale, lift)
        log("      enclosure: scale x%.2f lift %.3f -> %d skull points outside the crown (budget %d)"
            % (best[3], best[4], best[2], POKE_BUDGET))
        placed = best[1]
    return placed


def _crown_poke(candidate, skull, tris):
    """How many SKULL vertices the candidate cap leaves outside its crown. Zero is a covering cap."""
    from mathutils.bvhtree import BVHTree as _BVH
    bvh = _BVH.FromPolygons(candidate, tris, all_triangles=False)
    lo = min(p.z for p in candidate)
    hi = max(p.z for p in candidate)
    # Only the CROWN region is the cap's responsibility. Testing every skull point above the cap's lowest
    # vertex counted the face and the neck - 506 of them - which is why the first search found no zero
    # anywhere and just kept lifting the cap.
    crown_z = lo + 0.55 * (hi - lo)
    bad = 0
    for q in skull:
        if q.z < crown_z:
            continue
        loc, nor, _i, _d = bvh.find_nearest(q, 0.6)
        if loc is None:
            continue
        if (q - loc).dot(nor) > 0.002:    # skull point is outside the cap surface
            bad += 1
    return bad


# The scale grid for a front-declared helmet. Wider than the cap's: the police helmet left 85 skull points outside at
# x1.00 (build 219), and a rigid shell has no other way to get bigger.
HELMET_EXTRAS = (1.00, 1.04, 1.08, 1.12, 1.16, 1.20, 1.24, 1.28, 1.32, 1.36, 1.40)
CAP_EXTRAS = (1.00, 1.04, 1.08, 1.12, 1.16, 1.20, 1.24)


def _helmet_zone(L):
    """The skull a helmet must cover, FIXED BY THE HEAD: (origin, points), or None without eye landmarks.

    Seen from the head's centre at eye height. Unlike `_crown_poke`'s zone it does not depend on the candidate, so every
    scale is judged on the same skull.

    THE FLOOR FOLLOWS THE HELMET LINE: the brow (eye line + `--cap-brow-above-eye`) straight ahead, rising to eye line +
    `--helmet-side-floor` at the sides and back as floor = brow + (side - brow) * (1 - cos^2), cos taken from the face
    direction and clamped at 0 behind the ears. A level floor at the brow counted the temples under the side brim:
    measured on the fire helmet (build 219, `AgentScripts/render_helmet_cover.py`), every uncovered point sat 27-48 mm
    above the eye line beside the ears, so no size covered them and the search inflated it to x1.32 / x1.20. The ear
    tops (`AgentScripts/probe_ear_profile.py`, +22 / +28 mm) were below that band, so they could not be the floor.
    """
    eye_l, eye_r = L.get("left_eye"), L.get("right_eye")
    frame = head_frame(L)
    if not (eye_l and eye_r and L.get("skull") and frame):
        return None
    forward = frame[3]
    eye_z = (eye_l.z + eye_r.z) / 2.0
    origin = Vector((L["head_centre_x"], L["head_centre_y"], eye_z))
    brow, side = opts.cap_brow_above_eye, opts.helmet_side_floor
    zone = []
    for q in L["skull"]:
        flat = Vector((q.x - origin.x, q.y - origin.y, 0.0))
        c = max(0.0, flat.normalized().dot(Vector((forward.x, forward.y, 0.0)).normalized())) if flat.length else 1.0
        if q.z >= eye_z + brow + (side - brow) * (1.0 - c * c):
            zone.append(q)
    return origin, zone


def _ray_uncovered(candidate, tris, L):
    """How many head-fixed skull points (`_helmet_zone`) see NO helmet face along the ray outward from the head.

    Indifferent to winding and to an inner liner: a point is covered when any shell surface lies beyond it.
    """
    return len(_ray_uncovered_points(candidate, tris, L))


def _ray_uncovered_points(candidate, tris, L):
    """The zone points `_ray_uncovered` counts, so a probe can show WHERE the helmet leaves skull exposed."""
    zone = _helmet_zone(L)
    if zone is None:
        return []
    from mathutils.bvhtree import BVHTree as _BVH
    bvh = _BVH.FromPolygons(candidate, tris, all_triangles=False)
    origin, pts = zone
    bad = []
    for q in pts:
        d = q - origin
        if d.length < 1e-6:
            continue
        d.normalize()
        if bvh.ray_cast(q + d * 0.001, d, 0.3)[0] is None:
            bad.append(q)
    return bad


def _dump_helmet_cover(L, tris, states):
    """Opt-in evidence for a front-declared helmet's search: `ZOMBERA_HELMET_COVER_DUMP=<dir>` writes
    `<dir>/<item>-<race>.json` with the head-fixed zone, and per labelled candidate its vertices and uncovered points.
    Read by `AgentScripts/render_helmet_cover.py`. Off unless the variable is set; never changes the placement.
    """
    out_dir = os.environ.get("ZOMBERA_HELMET_COVER_DUMP")
    zone = _helmet_zone(L)
    if not out_dir or zone is None:
        return
    os.makedirs(out_dir, exist_ok=True)
    origin, pts = zone
    rig = L.get("_rig")
    race = "F" if rig is not None and "Female" in rig.name else "M"
    data = {"item": L.get("_source"), "origin": list(origin), "zone": [list(q) for q in pts], "tris": tris,
            "states": {label: {"verts": [list(p) for p in cand],
                               "uncovered": [list(q) for q in _ray_uncovered_points(cand, tris, L)]}
                       for label, cand in states}}
    path = os.path.join(out_dir, "%s-%s.json" % (str(L.get("_source")).replace(" ", "_"), race))
    with open(path, "w", encoding="utf-8") as handle:
        json.dump(data, handle)
    log("      helmet cover dump -> %s" % path)


def smallest_covering(place_at, s, skull, tris, extras, lifts, what, poke=_crown_poke):
    """The SMALLEST scale, then the LOWEST lift, that leaves no skull point outside; else the fewest left outside.

    `place_at(scale, lift)` returns one candidate placement. Scales are tried smallest first and lifts lowest first
    within each, so the first zero found is the answer. Logs which it found, and how many points remain if none
    covers the skull - a residual is a number in the log, never a silent pass. `poke(candidate, skull, tris)` counts
    the points outside; the caps keep `_crown_poke`, a front-declared helmet passes the ray test.
    """
    best = None
    for extra in extras:
        for lift in lifts:
            cand = place_at(s * extra, lift)
            bad = poke(cand, skull, tris)
            if bad == 0:
                log("      %s: scale x%.2f lift %.3f covers the skull completely (%d tris)"
                    % (what, extra, lift, len(tris)))
                return cand
            if best is None or bad < best[3]:
                best = (extra, lift, cand, bad)
    extra, lift, cand, residual = best
    log("      %s: scale x%.2f lift %.3f leaves %d skull point(s) outside - no size covers this dome"
        % (what, extra, lift, residual))
    return cand


def place_headwear_cap(points, L, obj):
    """A SOFT CAP (placer `headwear_cap`, formerly `cap`), which is a different question from a hard helmet - and
    the answer is a SCALE, not a lift.

    The split is by KIND, not by hand:
      * a HELMET is a rigid shell whose shape is the shape of the thing it is. It has to be pitched and
        offset in the head frame - `headwear_seat`, which defaults to the SWAT helmet's measured seat.
      * a CAP is a surface that rests on the skull. Its requirement is "the skull is inside the crown", and a
        cap can meet that by being a little bigger, so the solve is the SMALLEST scale that covers the skull
        at the LOWEST lift.

    WHY `place_headwear_helmet` CANNOT DO IT. Its enclosure search accepts up to 30 skull points outside the crown and
    then prefers the lowest lift (deliberately: minimising poke instead lifted the camo cap 40 mm and perched
    it). For the camo cap that budget is the right trade. For this police cap it was not: measured 232 of 580
    face centres inside the body (40 %) and a pink disc at the crown in the render, and the hand fix that came
    next (`hat_seat dz=+0.018`) cleared his crown and floated the cap above HER skull - one number cannot be
    right for two heads. A scale solved per body can: it is derived from the skull it is put on.

    The depth/width sizing and the crown-centred anchoring are inherited from `place_headwear_helmet`, which measured
    both; only the objective changes.

    THE PEAK IS TURNED ONTO THE FACE, NOT GUESSED. The row declares which source axis the peak is on (`front_axis`)
    and the cap is turned about the vertical so that axis lands on the body's forward from the eye bones. The old
    "the brim is the thin end" rule turned the police cap 180 degrees: its raised front reads TALLER than its back.
    `--hat-flip` therefore no longer applies to a cap.
    """
    points, forward = _orient_cap(points, L)

    e0 = extents(points)
    s_depth = (L["head_depth"] + 0.065) / max(1e-6, e0[3] - e0[2])
    s_width = (L["head_width"] * opts.hat_width_margin) / max(1e-6, e0[1] - e0[0])
    s = max(s_depth, s_width)
    log("      cap: scale %.4f from (depth %.4f, width %.4f)" % (s, s_depth, s_width))

    skull = L.get("skull") or []
    tris = [tuple(ply.vertices) for ply in obj.data.polygons] if obj is not None else []
    # A CAP IS WORN BY ITS OPENING. With a head opening the ring is the anchor and the lift is measured up from the
    # brow; a closed shell (no boundary loop) keeps the crown anchor, whose lift is measured from the skull's top.
    ring = _head_opening(obj)
    if ring:
        points = _level_cap(points, ring, forward)
        lifts = (0.0, 0.004, 0.008, 0.012, 0.016, 0.020)
        place_at = lambda scale, lift: _place_cap_on_opening(points, L, scale, lift, ring, forward)  # noqa: E731
        log("      cap: centred on its head opening (%d-vertex ring), peak's lowest point at the brow, %.1f mm above"
            " the eye line" % (len(ring), opts.cap_brow_above_eye * 1000.0))
    else:
        lifts = (0.004, 0.008, 0.012, 0.016, 0.020, 0.028)
        place_at = lambda scale, lift: _place_cap_at(points, L, scale, False, lift)  # noqa: E731
        log("      cap: closed shell, no head opening - anchored on its crown")
    if not (opts.hat_enclosure and skull and tris):
        placed = place_at(s, 0.006 if not ring else 0.0)
        _log_cap_front(placed, L, forward)
        return placed

    cand = smallest_covering(place_at, s, skull, tris, extras=CAP_EXTRAS, lifts=lifts, what="cap")
    _log_cap_front(cand, L, forward)
    return cand


def _head_opening(obj):
    """Vertex indices of the cap's HEAD OPENING - its largest boundary loop - or None for a closed shell."""
    if obj is None:
        return None
    uses = {}
    for poly in obj.data.polygons:
        for key in poly.edge_keys:
            uses[key] = uses.get(key, 0) + 1
    adjacent = {}
    for (a, b), count in uses.items():
        if count == 1:
            adjacent.setdefault(a, []).append(b)
            adjacent.setdefault(b, []).append(a)
    seen = set()
    best = None
    for start in adjacent:
        if start in seen:
            continue
        loop, current = [start], start
        seen.add(start)
        while True:
            nxt = [n for n in adjacent[current] if n not in seen]
            if not nxt:
                break
            current = nxt[0]
            seen.add(current)
            loop.append(current)
        if best is None or len(loop) > len(best):
            best = loop
    return best if best and len(best) >= 6 else None


def _ring_pitch(pts, ring, forward):
    """Front-to-back pitch of the head opening in degrees: positive when the FRONT half sits LOWER than the back."""
    rim = [pts[i] for i in ring]
    rx = sum(p.x for p in rim) / len(rim)
    ry = sum(p.y for p in rim) / len(rim)
    along = [((p.x - rx) * forward.x + (p.y - ry) * forward.y, p.z) for p in rim]
    front = [(a, z) for a, z in along if a > 0.0]
    back = [(a, z) for a, z in along if a <= 0.0]
    if not front or not back:
        return 0.0
    fa = sum(a for a, _z in front) / len(front)
    fz = sum(z for _a, z in front) / len(front)
    ba = sum(a for a, _z in back) / len(back)
    bz = sum(z for _a, z in back) / len(back)
    return math.degrees(math.atan2(bz - fz, fa - ba))


def _level_cap(points, ring, forward):
    """Tilt the WHOLE cap about the ear-to-ear axis so its head opening sits at `--cap-band-pitch` (0 = level).

    The cap's own shape - the peak's angle to the crown - is untouched; only the cap as a whole turns. Re-measured
    after the turn and logged, so a sign error shows up as a number rather than as a cap dug into the nape.
    """
    from mathutils import Matrix
    before = _ring_pitch(points, ring, forward)
    turn = math.radians(opts.cap_band_pitch - before)
    axis = Vector((-forward.y, forward.x, 0.0)).normalized()
    rim = [points[i] for i in ring]
    centre = sum(rim, Vector()) / len(rim)
    rot = Matrix.Rotation(turn, 3, axis)
    levelled = [centre + rot @ (p - centre) for p in points]
    after = _ring_pitch(levelled, ring, forward)
    if abs(after - opts.cap_band_pitch) > 0.5:
        levelled = [centre + Matrix.Rotation(-turn, 3, axis) @ (p - centre) for p in points]
        after = _ring_pitch(levelled, ring, forward)
    log("      cap: head opening pitched %+.1f deg as authored, turned to %+.1f deg (target %+.1f)"
        % (before, after, opts.cap_band_pitch))
    return levelled


def _peak_low_z(pts, rx, ry, forward):
    """Lowest point of the cap's FRONT - the peak - measured from the ring centre along the face direction."""
    along = [((p.x - rx) * forward.x + (p.y - ry) * forward.y, p.z) for p in pts]
    reach = max(a for a, _z in along)
    return min(z for a, z in along if a >= 0.7 * reach)


def _place_cap_on_opening(points, L, s, lift, ring, forward):
    """One cap placement anchored on its HEAD OPENING rather than its crown.

    The ring's centre goes over the head's centre, and the PEAK's lowest point goes to the brow
    (`--cap-brow-above-eye` over the eye line), plus `lift`. Two anchors were measured first, each wrong:
      * crown centred on the skull: the police cap's crown is authored raised and forward of its band, so the band
        slid back and the face came through it (cap front 90 mm forward of the crown centre, 257 mm back);
      * ring FRONT at the brow: this peak slopes ~67 mm below the ring, so it hung -42 / -50 mm under the eye line
        and the whole cap sat so low that the skull came out through the crown (59 / 70 skull points outside).
    """
    e0 = extents(points)
    pivot = Vector(((e0[0] + e0[1]) / 2.0, (e0[2] + e0[3]) / 2.0, e0[5]))
    pts = scale_about(points, s, pivot)
    rim = [pts[i] for i in ring]
    rx = sum(p.x for p in rim) / len(rim)
    ry = sum(p.y for p in rim) / len(rim)
    eye_z = (L["left_eye"].z + L["right_eye"].z) / 2.0
    target_z = eye_z + opts.cap_brow_above_eye + lift
    dz = target_z - _peak_low_z(pts, rx, ry, forward)
    return [p + Vector((L["head_centre_x"] - rx, L["head_centre_y"] - ry, dz)) for p in pts]


def _helmet_inside_top(points, tris):
    """The helmet's INSIDE TOP - the underside of its dome, the point that rests on the scalp - or None.

    Three vertical rays go up through the crown (the upper 55% slab's centroid, as `_place_cap_at` measures it): one on
    the centre line and one each side at 5% of the helmet's width. The DOME is the island the side rays hit first - a
    comb or spike sits on the centre line only. The inside top is the centre ray's LOWEST hit on the dome inside the
    crown slab; a shell with no thickness has one hit, and it is both. Measured (`AgentScripts/probe_helmet_inside_top.py`,
    police-iter/15-inside-top): the fire helmet's comb is its own island reaching 86 mm down the centre line, so "the
    next hit below the top" picked the comb; this rule picks the shell underside 13.9 mm under the dome, the police
    helmet's padded underside 36.7 mm under it, and the SWAT shell itself.
    """
    parent = list(range(len(points)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for face in tris:
        for v in face[1:]:
            ra, rb = find(face[0]), find(v)
            if ra != rb:
                parent[ra] = rb
    island = [find(face[0]) for face in tris]
    e = extents(points)
    crown_floor = e[4] + 0.45 * (e[5] - e[4])
    crown = [p for p in points if p.z >= crown_floor] or points
    cx = sum(p.x for p in crown) / len(crown)
    cy = sum(p.y for p in crown) / len(crown)
    offset = 0.05 * (e[1] - e[0])
    bvh = BVHTree.FromPolygons(points, tris, all_triangles=False)

    def column(dx):
        hits, pos = [], Vector((cx + dx, cy, e[4] - 0.05))
        for _ in range(64):
            loc, _nor, idx, _d = bvh.ray_cast(pos, Vector((0.0, 0.0, 1.0)), 10.0)
            if loc is None:
                break
            hits.append((loc.copy(), island[idx]))
            pos = loc + Vector((0.0, 0.0, 1e-4))
        return sorted(hits, key=lambda h: -h[0].z)

    sides = [c[0][1] for c in (column(-offset), column(offset)) if c]
    if not sides:
        log("      helmet: inside top - the side rays hit nothing")
        return None
    dome = max(set(sides), key=sides.count)
    on_dome = [h[0] for h in column(0.0) if h[1] == dome and h[0].z >= crown_floor]
    if not on_dome:
        log("      helmet: inside top - the centre ray never meets the dome")
        return None
    top = min(on_dome, key=lambda p: p.z)
    log("      helmet: inside top %.1f%% of the helmet's height under the dome's outer surface (%d dome hit(s) on the "
        "centre line)" % (100.0 * (max(p.z for p in on_dome) - top.z) / max(1e-6, e[5] - e[4]), len(on_dome)))
    return top


def _place_helmet_on_crown(points, L, s, lift, top):
    """One helmet placement: scaled about its INSIDE TOP, which then goes on the top of the head plus `lift`."""
    pts = scale_about(points, s, top)
    return [p + Vector((L["head_centre_x"] - top.x, L["head_centre_y"] - top.y, L["head_top_z"] + lift - top.z))
            for p in pts]


def _place_helmet_on_brow(points, L, s, lift, forward):
    """One helmet placement: its CROWN centred over the head and its FRONT's lowest point at the brow.

    The crown is the upper slab (as `_place_cap_at` measures it), so a brim or shield does not drag the centre; the
    front is `_peak_low_z` along the face direction from that centre, put `--cap-brow-above-eye` over the eye line,
    plus `lift`. The authored pitch is kept - there is no opening to level.
    """
    e0 = extents(points)
    pivot = Vector(((e0[0] + e0[1]) / 2.0, (e0[2] + e0[3]) / 2.0, e0[5]))
    pts = scale_about(points, s, pivot)
    e = extents(pts)
    crown_cut = e[4] + 0.45 * (e[5] - e[4])
    crown = [p for p in pts if p.z >= crown_cut] or pts
    cx = sum(p.x for p in crown) / len(crown)
    cy = sum(p.y for p in crown) / len(crown)
    eye_z = (L["left_eye"].z + L["right_eye"].z) / 2.0
    dz = (eye_z + opts.cap_brow_above_eye + lift) - _peak_low_z(pts, cx, cy, forward)
    return [p + Vector((L["head_centre_x"] - cx, L["head_centre_y"] - cy, dz)) for p in pts]


def cap_parts(pts, polys):
    """Split a fitted cap's vertices into "band", "brim" and "crown" by its head opening, or None without one.

    The opening is the mesh's largest boundary loop. The BAND is the cylinder over it, from just under the ring to
    `--cap-band-height` above its top; outside that cylinder at band height or below is the BRIM (the peak, the
    side buttons); everything above the band is the CROWN flare. Measured on the final mesh rather than carried from
    placement, because passes after the placer may renumber vertices.
    """
    uses = {}
    for poly in polys:
        for k in range(len(poly)):
            a, b = poly[k], poly[(k + 1) % len(poly)]
            key = (a, b) if a < b else (b, a)
            uses[key] = uses.get(key, 0) + 1
    adjacent = {}
    for (a, b), count in uses.items():
        if count == 1:
            adjacent.setdefault(a, []).append(b)
            adjacent.setdefault(b, []).append(a)
    seen, ring = set(), []
    for start in adjacent:
        if start in seen:
            continue
        loop, current = [start], start
        seen.add(start)
        while True:
            nxt = [n for n in adjacent[current] if n not in seen]
            if not nxt:
                break
            current = nxt[0]
            seen.add(current)
            loop.append(current)
        if len(loop) > len(ring):
            ring = loop
    if len(ring) < 6:
        return None
    rim = [pts[i] for i in ring]
    cx = sum(p.x for p in rim) / len(rim)
    cy = sum(p.y for p in rim) / len(rim)
    radius = max(math.hypot(p.x - cx, p.y - cy) for p in rim) * 1.08
    z_low = min(p.z for p in rim) - 0.01
    z_top = max(p.z for p in rim) + opts.cap_band_height
    parts = []
    for p in pts:
        if p.z > z_top:
            parts.append("crown")
        elif math.hypot(p.x - cx, p.y - cy) <= radius and p.z >= z_low:
            parts.append("band")
        else:
            parts.append("brim")
    return parts


def _tail(values):
    """(median, p95, max) of a sorted list."""
    return values[len(values) // 2], values[min(len(values) - 1, int(0.95 * len(values)))], values[-1]


def check_standoff(check, label, source, allowed, dists, per_vertex, pts, polys):
    """The `stand-off as designed` check: median, p95 AND max, because a jacket tenting 16 cm off the chest once
    passed on a 4 cm median while p95 and max were only printed.

    A `headwear_cap` is judged on its BAND alone - the part that rests on the head. Its brim and crown flare stand off
    by design (the police cap's peak and wide top put the whole-cap median at 64 mm once it was seated right, with
    nothing inside the head), so they are measured and logged, never gated. A cap with no opening falls back to the
    whole mesh, and says so.
    """
    scope = "whole mesh"
    gated = dists
    if PLACERS.get(source) is place_headwear_cap:
        parts = cap_parts(pts, polys)
        if parts is None:
            scope = "whole mesh - no head opening to find the band by"
        else:
            groups = {"band": [], "brim": [], "crown": []}
            for part, dist in zip(parts, per_vertex):
                groups[part].append(dist)
            for part in ("brim", "crown"):
                values = sorted(groups[part])
                if values:
                    log("  %-44s       %d verts, median %.4f, p95 %.4f, max %.4f m (reported, not gated)"
                        % ("%s: stand-off %s" % (label, part), len(values), *_tail(values)))
            if groups["band"]:
                gated = sorted(groups["band"])
                scope = "band, %d of %d verts" % (len(gated), len(per_vertex))
            else:
                scope = "whole mesh - the band selected no vertices"
    med, p95, top = _tail(gated)
    check("%s: stand-off as designed" % label,
          med <= allowed and p95 <= allowed and top <= allowed * ON_BODY_MAX_FACTOR,
          "median %.4f, p95 %.4f (<= %.3f for a %s), max %.4f (<= %.3f) m - %s"
          % (med, p95, allowed, source, top, allowed * ON_BODY_MAX_FACTOR, scope))


def _orient_cap(points, L):
    """Turn the cap about the vertical so its declared front lands on the body's forward. Returns (points, forward).

    Refuses rather than guessing when the front is undeclared or the head frame is missing, and checks the forward
    against an ASYMMETRIC landmark - the eyes sit in front of the Head bone - because a forward with the wrong sign
    would put the peak on the nape with every number looking fine.
    """
    name = L.get("_source", "?")
    front = HEADWEAR_FRONTS.get(name)
    if front is None:
        raise SystemExit("%s: headwear needs a front_axis from the registry to be turned; none reached the fit" % name)
    frame = head_frame(L)
    if frame is None:
        raise SystemExit("%s: headwear_cap needs Head/LeftEye/RightEye to find the face" % name)
    head, _up, _right, forward = frame
    eye_mid = (L["left_eye"] + L["right_eye"]) / 2.0
    ahead = (eye_mid - head).dot(forward)
    if ahead <= 0.0:
        raise SystemExit("%s: the head frame's forward puts the eyes %.1f mm BEHIND the Head bone - the face "
                         "direction is wrong, refusing to seat a peak on it" % (name, -ahead * 1000.0))
    fx, fy = HEADWEAR_FRONT_VECTORS[front]
    bx, by = forward.x, forward.y
    norm = math.hypot(bx, by)
    bx, by = bx / norm, by / norm
    angle = math.degrees(math.atan2(fx * by - fy * bx, fx * bx + fy * by))
    e = extents(points)
    turned = rotate_z(points, angle, Vector(((e[0] + e[1]) / 2.0, (e[2] + e[3]) / 2.0, 0.0)))
    log("      cap: authored front %s, body forward (%+.3f, %+.3f) from the eyes (%.1f mm ahead of the Head bone),"
        " turned %+.1f deg" % (front, bx, by, ahead * 1000.0, angle))
    return turned, Vector((bx, by, 0.0))


def _log_cap_front(placed, L, forward):
    """Report where the peak ended up: its reach along the face, and its lowest point against the eye line."""
    crown_z = min(p.z for p in placed) + 0.55 * (max(p.z for p in placed) - min(p.z for p in placed))
    crown = [p for p in placed if p.z >= crown_z] or placed
    cx = sum(p.x for p in crown) / len(crown)
    cy = sum(p.y for p in crown) / len(crown)
    along = [((p.x - cx) * forward.x + (p.y - cy) * forward.y, p) for p in placed]
    reach = max(a for a, _p in along)
    back = -min(a for a, _p in along)
    front_pts = [p for a, p in along if a >= 0.7 * reach]
    eye_z = (L["left_eye"].z + L["right_eye"].z) / 2.0
    log("      cap front: reaches %.1f mm forward of the crown centre (%.1f mm back); its lowest point is %+.1f mm"
        " against the eye line" % (reach * 1000.0, back * 1000.0, (min(p.z for p in front_pts) - eye_z) * 1000.0))


def head_frame(L):
    """The BODY'S HEAD FRAME, or None when the rig lacks the landmarks: (head, up, right, forward).

    up = the Head bone, right = the eye line made perpendicular to it, forward = right x up - the face. The eye
    bones are what make the two rigs agree: a yaw expressed in world axes is wrong for the male UMA rig, which is
    rotated ~90 degrees about the vertical relative to the female. Shared by the helmet seat and the cap placer
    so both read the same forward.
    """
    head = L.get("head")
    head_tail = L.get("head_tail")
    eye_l = L.get("left_eye")
    eye_r = L.get("right_eye")
    if not (head and head_tail and eye_l and eye_r):
        return None
    up = (head_tail - head).normalized()
    right = eye_l - eye_r
    right = (right - up * right.dot(up)).normalized()
    forward = right.cross(up).normalized()
    return head, up, right, forward


def apply_headwear_seat(points, L, seat):
    """Rigidly re-seat a helmet in the BODY'S HEAD FRAME (see `head_frame`).

    x = right (the eye line), y = forward (the face), z = up (the Head bone). `pitch_deg` positive lifts the
    front bottom and drops the rear top - the direction that closes a nape gap without driving a chin
    edge into the neck. `scale` is about the head's centre, not the helmet object's origin.
    """
    frame = head_frame(L)
    if frame is None:
        log("      headwear seat SKIPPED: this rig does not expose Head/LeftEye/RightEye landmarks")
        return points
    head, up, right, forward = frame
    origin = head + up * 0.10
    scale = float(seat.get("scale", 1.0))
    pitch = math.radians(float(seat.get("pitch_deg", 0.0)))
    dy = float(seat.get("dy", 0.0))
    dz = float(seat.get("dz", 0.0))
    cos_p, sin_p = math.cos(pitch), math.sin(pitch)
    out = []
    for p in points:
        d = p - origin
        x, y, z = d.dot(right) * scale, d.dot(forward) * scale, d.dot(up) * scale
        y, z = y * cos_p - z * sin_p, y * sin_p + z * cos_p
        out.append(origin + right * (x + float(seat.get("dx", 0.0)))
                   + forward * (y + dy) + up * (z + dz))
    return out


def principal_axis_2d(points, centre):
    """Long axis of a flat point set in the XY plane, as a unit vector."""
    n = max(1, len(points))
    sxx = sxy = syy = 0.0
    for p in points:
        dx, dy = p.x - centre.x, p.y - centre.y
        sxx += dx * dx
        sxy += dx * dy
        syy += dy * dy
    sxx /= n
    sxy /= n
    syy /= n
    tr = sxx + syy
    det = sxx * syy - sxy * sxy
    lam = 0.5 * (tr + math.sqrt(max(0.0, tr * tr - 4.0 * det)))
    if abs(sxy) < 1e-12:
        return Vector((1.0, 0.0, 0.0)) if sxx >= syy else Vector((0.0, 1.0, 0.0))
    v = Vector((sxy, lam - sxx, 0.0))
    if v.length < 1e-12:
        v = Vector((lam - syy, sxy, 0.0))
    if v.length < 1e-12:
        return Vector((0.0, -1.0, 0.0))
    return v.normalized()


def boot_sole_frame(points):
    """A boot's own frame, taken from its SOLE: sole centroid, shaft centroid and toe direction.

    The sole is the only part whose long axis is unambiguous, and the toe has to be decided per boot:
    this pair is displayed front to back, so one of them is turned 180 degrees. The toe is the end of the
    sole FURTHER from the shaft - which is what the old "which end is taller" test was approximating, and
    that test needed the boots to be the right way up in the first place.
    """
    e = extents(points)
    h = max(e[5] - e[4], 1e-6)
    sole = [p for p in points if p.z <= e[4] + 0.14 * h] or list(points)
    shaft = [p for p in points if p.z >= e[4] + 0.55 * h] or list(points)
    sole_c = centroid(sole)
    shaft_c = centroid(shaft)
    u = principal_axis_2d(sole, sole_c)
    proj = [(p - sole_c).dot(u) for p in sole]
    s_shaft = (shaft_c - sole_c).dot(u)
    toe_dir = -u if abs(min(proj) - s_shaft) > abs(max(proj) - s_shaft) else u
    return {"sole_centre": sole_c, "shaft_centre": shaft_c, "toe_dir": toe_dir,
            "sole_length": max(proj) - min(proj)}


def widen_boot_shaft(points, adj, axis_x, axis_y, hidden, clear, gain, band=0.025, passes=8):
    """Widen a boot's shaft until the trouser leg is inside it at every height.

    What has to be true is only that: the trousers must be behind the boot's OUTER wall. Where the boot's
    inner wall ends up does not matter, because anything between the two walls is hidden by opaque cloth.

    So the requirement is a CIRCLE per height - the trouser leg's own centre and radius - and every shaft
    vertex is pushed out until it is `clear` outside that circle. Measured from the trouser's own axis, not
    from a vertical line through the ankle: the shin LEANS inboard going up, and measuring about the ankle
    line overstated the requirement by 30 mm (0.146 m against 0.116 m), which alone made the boots bucket
    shaped.

    Two things this deliberately does NOT do, both measured:

    1. It is not a per-direction maximum. That put a step in the push between adjacent vertices whose
       direction happened to fall inside or outside a sampling window, and it rendered as pleats around
       the shaft. The trouser leg is near-circular, so one circle per height is the honest model.
    2. It is not a uniform rescale of each cross-section. At ankle height the section is the SHOE - an
       elongated footprint 20 cm fore-aft - and scaling that section up to clear a 7.8 cm trouser hem put
       the toe 35 cm in front of the heel.

    Additive per-vertex, then: because every vertex inside the circle is lifted exactly to it, the whole
    cross-section ends up at or outside the trousers, not merely its widest point.

    Measured on the male before this pass: the trouser leg was 25-27 mm wider than the boot shaft between
    z 0.11 and 0.19, and the boot's shaft was missing in 27-34 of 48 directions around the leg.
    """
    n = len(points)
    if n == 0 or not hidden:
        return points, {"pushed": 0, "worst": 0.0, "want": 0.0, "drift": 0.0}
    z_lo = min(p.z for p in points)
    z_hi = max(p.z for p in points)
    # ONLY THE TROUSER LEG THIS BOOT BELONGS TO, AND ONLY NEAR IT. The caller filters by side, but a garment
    # whose object transform is wrong arrives with its vertices in CENTIMETRES: measured on the female, the
    # fitted trousers' world points spanned x -100..6.6, which produced a 41.68 m "trouser radius" and an
    # 80.72 m axis, and 243 shaft vertices were pushed up to 0.87 m - the boot rendered as flat blades off the
    # shin. A trouser leg is within ~0.15 m of the ankle axis, so anything past 0.30 m is not this leg and must
    # not be allowed to set the requirement.
    hidden = [q for q in hidden
              if math.hypot(q.x - axis_x, q.y - axis_y) <= 0.30]
    if not hidden:
        return points, {"pushed": 0, "worst": 0.0, "want": 0.0, "drift": 0.0}
    # Only the trousers BELOW the boot's own rim have to fit inside it. Above the rim they are visible by
    # design - that is the boot's cuff.
    hidden = [q for q in hidden if q.z <= z_hi - 0.002]
    if not hidden:
        return points, {"pushed": 0, "worst": 0.0, "want": 0.0, "drift": 0.0}
    step = 0.010
    steps = max(2, int((z_hi - z_lo) / step) + 1)
    ladder = [z_lo + (z_hi - z_lo) * i / (steps - 1) for i in range(steps)]
    centres, radii = [], []
    for z in ladder:
        near = [q for q in hidden if abs(q.z - z) <= band]
        if not near:
            centres.append(None)
            radii.append(0.0)
            continue
        cx = 0.5 * (min(q.x for q in near) + max(q.x for q in near))
        cy = 0.5 * (min(q.y for q in near) + max(q.y for q in near))
        centres.append(Vector((cx, cy, z)))
        radii.append(max(math.hypot(q.x - cx, q.y - cy) for q in near) + clear)
    # smooth the circle along z so the flare is a curve rather than a stack of rings
    for _ in range(3):
        nr = list(radii)
        for i in range(1, len(radii) - 1):
            nr[i] = (radii[i - 1] + 2.0 * radii[i] + radii[i + 1]) / 4.0
        radii = nr
        nc = list(centres)
        for i in range(1, len(centres) - 1):
            if centres[i - 1] is not None and centres[i] is not None and centres[i + 1] is not None:
                nc[i] = Vector(((centres[i - 1].x + 2.0 * centres[i].x + centres[i + 1].x) / 4.0,
                                (centres[i - 1].y + 2.0 * centres[i].y + centres[i + 1].y) / 4.0,
                                centres[i].z))
        centres = nc
    for i in range(1, len(centres)):
        if centres[i] is None:
            centres[i] = centres[i - 1]
        elif centres[i - 1] is None:
            centres[i - 1] = centres[i]

    def circle_at(z):
        t = (z - z_lo) / max(z_hi - z_lo, 1e-6) * (len(radii) - 1)
        i = max(0, min(len(radii) - 2, int(t)))
        f = t - i
        if centres[i] is None or centres[i + 1] is None:
            return None, 0.0
        c = centres[i] * (1.0 - f) + centres[i + 1] * f
        return c, radii[i] * (1.0 - f) + radii[i + 1] * f

    short = [0.0] * n
    drift = 0.0
    for i, p in enumerate(points):
        c, r = circle_at(p.z)
        if c is None or r <= 0.0:
            continue
        short[i] = max(0.0, r - math.hypot(p.x - c.x, p.y - c.y))
        drift = max(drift, math.hypot(c.x - axis_x, c.y - axis_y))
    # Smooth over the boot's OWN topology, and do NOT clamp back to the raw requirement afterwards.
    # Clamping looks like it only restores a measurement, but the raw push is `r(z) - d_i` and `d_i` varies
    # around the ring, so the clamp re-imposes exactly the per-vertex variation the smoothing removed. That
    # was worth 118 and 146 self-intersecting face pairs (from 3 and 4) as the inner wall overtook the
    # outer one.
    for _ in range(passes):
        ns = list(short)
        for i in range(n):
            if not adj[i]:
                continue
            avg = sum(short[k] for k in adj[i]) / len(adj[i])
            ns[i] = 0.4 * short[i] + 0.6 * avg
        short = ns
    # SPATIAL pass as well as the topological one. This boot is four islands - a shell per boot plus a
    # small pull-tab on each heel - and a tab smooths only against its own 15-24 vertices, so it took a
    # different push from the shaft it sits on and the two crossed. Measured: that alone was most of the
    # self-intersections the widening added.
    for _ in range(3):
        ns = list(short)
        for i in range(n):
            near = [short[k] for k in range(n)
                    if k != i and abs(points[k].z - points[i].z) <= 0.03
                    and abs(points[k].x - points[i].x) <= 0.05
                    and abs(points[k].y - points[i].y) <= 0.05]
            if near:
                ns[i] = 0.45 * short[i] + 0.55 * sum(near) / len(near)
        short = ns
    # Smoothing can leave a ring slightly inside the trousers, so the residual is paid back as ONE offset
    # per height, smoothed along the ladder. A constant per ring cannot fold a ring.
    residual = []
    for z in ladder:
        idx = [i for i in range(n) if abs(points[i].z - z) <= band]
        c, r = circle_at(z)
        if not idx or c is None or r <= 0.0:
            residual.append(0.0)
            continue
        worst = min(math.hypot(points[i].x - c.x, points[i].y - c.y) + short[i] for i in idx)
        residual.append(max(0.0, r - worst))
    for _ in range(3):
        residual = ([residual[0]]
                    + [(residual[i - 1] + 2.0 * residual[i] + residual[i + 1]) / 4.0
                       for i in range(1, len(residual) - 1)]
                    + [residual[-1]])

    def residual_at(z):
        t = (z - z_lo) / max(z_hi - z_lo, 1e-6) * (len(residual) - 1)
        i = max(0, min(len(residual) - 2, int(t)))
        f = t - i
        return residual[i] * (1.0 - f) + residual[i + 1] * f

    out = list(points)
    worst = 0.0
    for i, p in enumerate(points):
        c, _r = circle_at(p.z)
        if c is None:
            continue
        d = math.hypot(p.x - c.x, p.y - c.y)
        push = (short[i] + residual_at(p.z)) * gain
        if push > worst:
            worst = push
        if push <= 1e-6 or d <= 1e-9:
            continue
        k = (d + push) / d
        out[i] = Vector((c.x + (p.x - c.x) * k, c.y + (p.y - c.y) * k, p.z))
    pushed = sum(1 for i, v in enumerate(short) if v + residual_at(points[i].z) > 5e-4)
    return out, {"pushed": pushed, "worst": worst, "want": max(radii), "drift": drift}


def taper_trouser_into_boot(pants, boot_points, ankle, trouser_points, clear,
                            band=0.020, step=0.010, say=None):
    """Pull a trouser leg INSIDE the boot's shaft, so the boot does not have to grow to clear it.

    The mirror image of `widen_boot_shaft`, and the reason it exists: that pass solves the same collision by
    pushing the BOOT out, which changes the boot's silhouette. When the boot must keep its authored size, the
    trouser hem is the thing that has to move.

    The requirement is a circle per height measured on the BOOT's own vertices - the boot is the fixed thing -
    and every trouser vertex below the boot's rim is pulled radially in until it is `clear` inside that circle.
    Vertices above the rim are untouched: above the boot they are meant to be visible.

    Writes back through the object's inverse matrix as a DELTA, so the centimetre-scale mesh data and a
    non-identity parent do not matter - only the world-space movement does.

    Returns {"moved", "considered", "worst"} or None when there is nothing to act on.
    """
    if pants is None or not trouser_points or not boot_points:
        return None
    z_lo = min(p.z for p in boot_points)
    z_hi = max(p.z for p in boot_points)
    if z_hi - z_lo < 0.02:
        return None

    steps = max(2, int((z_hi - z_lo) / step) + 1)
    ladder = [z_lo + (z_hi - z_lo) * i / (steps - 1) for i in range(steps)]
    circles = []
    for z in ladder:
        near = [q for q in boot_points if abs(q.z - z) <= band]
        if not near:
            circles.append(None)
            continue
        cx = 0.5 * (min(q.x for q in near) + max(q.x for q in near))
        cy = 0.5 * (min(q.y for q in near) + max(q.y for q in near))
        radius = max(math.hypot(q.x - cx, q.y - cy) for q in near)
        circles.append((Vector((cx, cy, z)), radius))

    # Smooth the radius along z, exactly as the widening does, so the taper is a curve and not a stack of rings.
    radii = [(c[1] if c else 0.0) for c in circles]
    for _ in range(3):
        smoothed = list(radii)
        for i in range(1, len(radii) - 1):
            if radii[i - 1] > 0.0 and radii[i + 1] > 0.0:
                smoothed[i] = (radii[i - 1] + 2.0 * radii[i] + radii[i + 1]) / 4.0
        radii = smoothed

    def at(z):
        if z < z_lo or z > z_hi:
            return None, 0.0
        t = (z - z_lo) / max(z_hi - z_lo, 1e-6) * (len(radii) - 1)
        i = max(0, min(len(radii) - 2, int(t)))
        f = t - i
        a, b = circles[i], circles[i + 1]
        if a is None or b is None or radii[i] <= 0.0:
            return None, 0.0
        centre = a[0] * (1.0 - f) + b[0] * f
        return centre, radii[i] * (1.0 - f) + radii[i + 1] * f

    inverse = pants.matrix_world.inverted().to_3x3()
    moved, considered, worst = 0, 0, 0.0
    vertices = pants.data.vertices

    # COLLECT THE PULL FIRST, THEN SMOOTH IT, THEN APPLY IT. Pushing each vertex straight to the constraint
    # creases the hem: neighbouring vertices sit at slightly different radii, so the pull differs vertex to
    # vertex and the hem renders as angular folds at the boot mouth. The displacement is what has to be smooth,
    # not the resulting radius - averaging radii would move vertices that were already inside the shaft.
    deltas = [Vector((0.0, 0.0, 0.0)) for _ in range(len(vertices))]
    fade = 0.030
    for index, point in enumerate(trouser_points):
        if index >= len(vertices):
            break
        centre, radius = at(point.z)
        if centre is None:
            continue
        considered += 1
        d = math.hypot(point.x - centre.x, point.y - centre.y)
        allowed = radius - clear
        if allowed <= 1e-4 or d <= allowed:
            continue
        scale = allowed / d
        new_world = Vector((centre.x + (point.x - centre.x) * scale,
                            centre.y + (point.y - centre.y) * scale,
                            point.z))
        # Fade the pull out as it approaches the boot rim, so the taper blends into the leg above the boot
        # instead of ending in a step at the rim.
        weight = min(1.0, max(0.0, (z_hi - point.z) / fade))
        deltas[index] = (new_world - point) * weight

    neighbours = [[] for _ in range(len(vertices))]
    for edge in pants.data.edges:
        a, b = edge.vertices
        if a < len(neighbours) and b < len(neighbours):
            neighbours[a].append(b)
            neighbours[b].append(a)

    for _ in range(4):
        smoothed = list(deltas)
        for index, adjacent in enumerate(neighbours):
            if not adjacent or deltas[index].length < 1e-9:
                continue
            average = Vector((0.0, 0.0, 0.0))
            for other in adjacent:
                average += deltas[other]
            average /= float(len(adjacent))
            smoothed[index] = deltas[index] * 0.5 + average * 0.5
        deltas = smoothed

    for index, delta in enumerate(deltas):
        if delta.length < 1e-6:
            continue
        vertices[index].co = vertices[index].co + inverse @ delta
        moved += 1
        worst = max(worst, delta.length)
    if moved:
        pants.data.update()
        if say is not None:
            say("      trouser taper: %d of %d vertices pulled in, worst %.4f m, inside the boot by %.0f mm"
                % (moved, considered, worst, clear * 1000.0))
    return {"moved": moved, "considered": considered, "worst": worst}


def smooth_boot_rim(points, adj, z_from, passes=6, strength=0.5):
    """Round off the boot's top rim.

    The rim of this pair is a wavy open edge in the source - fine when a trouser leg covered it, a crown of
    spikes once the boot is wide enough that the rim is the top silhouette. Plain Laplacian smoothing on
    the ring only: vertices below `z_from` are used as the average's neighbours but never move, so the
    smoothing has an anchor and cannot shrink the whole shaft.
    """
    n = len(points)
    moving = [i for i in range(n) if points[i].z >= z_from]
    if not moving or len(moving) >= n:
        return points
    pts = list(points)
    for _ in range(passes):
        moved = list(pts)
        for i in moving:
            if not adj[i]:
                continue
            avg = Vector((0.0, 0.0, 0.0))
            for k in adj[i]:
                avg = avg + pts[k]
            avg = avg / len(adj[i])
            moved[i] = pts[i] + (avg - pts[i]) * strength
        pts = moved
    return pts


def settle_boot_sole(points, adj, foot_pts, clear=0.004, reach=0.050, passes=4):
    """Push the boot's sole down until no part of the foot is below it.

    The body's foot is a flat block at z 0 while the boot's sole is SPRUNG - it curves up at the toe AND
    lifts at the heel - so the bare foot showed under the sole as pink wedges. Sinking the whole boot far
    enough to hide that would bury it 2.5 cm; instead each foot vertex over the boot's footprint drags the
    boot's sole under it down to `clear` below itself. That settles the spring into a sole that hugs the
    foot, which is what a worn boot's sole actually is.

    Only vertices within `reach` of a foot vertex horizontally, and no more than 50 mm above it, can move -
    so the shaft above the foot is untouched.
    """
    n = len(points)
    if n == 0 or not foot_pts:
        return points, {"moved": 0, "worst": 0.0}
    sole = [q for q in foot_pts if q.z <= 0.06]
    if not sole:
        return points, {"moved": 0, "worst": 0.0}
    drops = [0.0] * n
    for q in sole:
        want = q.z - clear
        best = -1
        best_d = reach
        for i, p in enumerate(points):
            # A boot vertex only counts as "the sole under this foot vertex" if it is not far ABOVE it.
            # Without that test the boot's ANKLE - a few centimetres above the foot's sole edge but
            # horizontally close to it - was dragged 90 mm down onto the sole.
            if p.z > q.z + 0.02 or p.z > 0.10:
                continue
            d = math.hypot(p.x - q.x, p.y - q.y)
            if d < best_d:
                best_d = d
                best = i
        if best >= 0 and points[best].z - want > drops[best]:
            drops[best] = min(points[best].z - want, 0.040)
    worst = max(drops) if drops else 0.0
    if worst <= 1e-6:
        return points, {"moved": 0, "worst": 0.0}
    for _ in range(passes):
        nd = list(drops)
        for i in range(n):
            if drops[i] <= 0.0 or not adj[i]:
                continue
            near = [drops[k] for k in adj[i] if drops[k] > 0.0]
            if near:
                nd[i] = max(drops[i], 0.5 * drops[i] + 0.5 * sum(near) / len(near))
        drops = nd
    out = [Vector((p.x, p.y, p.z - drops[i])) for i, p in enumerate(points)]
    moved = sum(1 for d in drops if d > 5e-4)
    return out, {"moved": moved, "worst": max(drops)}


def boot_sole_thickness(points, tris, sole_ids, grid=(9, 17)):
    """Median 1st->2nd upward hit over the sole footprint: the AUTHORED sole thickness.

    The "bottom 14% of the height" band used to seat the boot is a placement proxy, not a sole: on the
    dress shoe it spans 19 mm while the measured sole is 12.8 mm. A physical placement needs the real
    number, so this is the same measurement `measure_fits.py` reports as `sole`: cast up from below the
    footprint, take the first surface (outer sole) and the next one above it (insole), and use the median.
    """
    if not points or not tris or not sole_ids:
        return None
    try:
        bvh = BVHTree.FromPolygons([tuple(p) for p in points], [list(t) for t in tris],
                                   all_triangles=False)
    except (ValueError, RuntimeError):
        return None
    footprint = [points[i] for i in sole_ids]
    x0, x1 = min(p.x for p in footprint), max(p.x for p in footprint)
    y0, y1 = min(p.y for p in footprint), max(p.y for p in footprint)
    z0 = min(p.z for p in footprint)
    height = max(p.z for p in footprint) - z0
    if x1 - x0 <= 1e-6 or y1 - y0 <= 1e-6 or height <= 1e-6:
        return None
    up = Vector((0.0, 0.0, 1.0))
    values = []
    for ix in range(grid[0]):
        for iy in range(grid[1]):
            x = x0 + (x1 - x0) * (ix + 0.5) / grid[0]
            y = y0 + (y1 - y0) * (iy + 0.5) / grid[1]
            first = bvh.ray_cast(Vector((x, y, z0 - 0.02)), up, height + 0.10)
            if first[0] is None or (first[0].z - z0) > 0.30 * height:
                continue
            second = bvh.ray_cast(first[0] + up * 1e-5, up, height + 0.10)
            if second[0] is None:
                continue
            values.append(second[0].z - first[0].z)
    if not values:
        return None
    values.sort()
    return values[len(values) // 2]


def enclose_foot(points, adj, tris, foot_pts, clear=0.003, reach=0.055, rounds=4):
    """Push the boot out until no vertex of the body's foot is left outside it.

    Measured on a boot that was otherwise a good fit: **2 and 7 of 190 foot vertices** were outside it, and
    because the body's foot is a coarse mesh, one outside vertex drags a whole 3-4 cm face out with it -
    which is how two vertices become the pink patch in the render. Inflating the whole boot far enough to
    fetch them (30 percent wider) bought **1-2 vertices** for a visibly chunkier boot; pushing only the
    boot's own surface near each offender costs nothing anywhere else.

    The test per round is a ray from the foot's horizontal centre through the foot vertex: if the boot is
    met beyond the vertex, that vertex is inside. The push goes radially from the same centre, and it is
    smoothed over the boot's topology so the local bulge is a curve.
    """
    n = len(points)
    if n == 0 or not foot_pts or not tris:
        return points, {"pushed": 0, "rounds": 0}
    cx = 0.5 * (min(q.x for q in foot_pts) + max(q.x for q in foot_pts))
    cy = 0.5 * (min(q.y for q in foot_pts) + max(q.y for q in foot_pts))
    pts = list(points)
    total = 0
    used = 0
    for rnd in range(rounds):
        bvh = BVHTree.FromPolygons(pts, tris, all_triangles=False)
        uncovered = []
        for q in foot_pts:
            d = Vector((q.x - cx, q.y - cy, 0.0))
            if d.length < 1e-6:
                continue
            d.normalize()
            if bvh.ray_cast(Vector((q.x, q.y, q.z)) + d * 0.0015, d, 0.25)[0] is None:
                uncovered.append((q, d))
        if not uncovered:
            break
        used = rnd + 1
        push = [0.0] * n
        for q, d in uncovered:
            target = (q.x - cx) * d.x + (q.y - cy) * d.y + clear
            for i, p in enumerate(pts):
                if p.z > q.z + 0.06 or p.z > 0.16:
                    continue
                if math.hypot(p.x - q.x, p.y - q.y) > reach:
                    continue
                need = target - ((p.x - cx) * d.x + (p.y - cy) * d.y)
                if need > push[i]:
                    push[i] = need
        for _ in range(3):
            ns = list(push)
            for i in range(n):
                if not adj[i]:
                    continue
                avg = sum(push[k] for k in adj[i]) / len(adj[i])
                ns[i] = 0.5 * push[i] + 0.5 * avg
            push = ns
        moved = 0
        for i, p in enumerate(pts):
            if push[i] <= 1e-5:
                continue
            d = Vector((p.x - cx, p.y - cy, 0.0))
            if d.length < 1e-6:
                continue
            d.normalize()
            pts[i] = Vector((p.x + d.x * push[i], p.y + d.y * push[i], p.z))
            moved += 1
        total += moved
    return pts, {"pushed": total, "rounds": used}


def foot_face_samples(surface, foot_pts, centre_x, sign, z_max=0.16, reach=0.24):
    """Centroids and edge midpoints of the body faces that make up one foot.

    `enclose_foot` tests VERTICES. A 3-4 cm body face can bulge through a concave boot wall while all
    three of its vertices are inside the boot, which is exactly the pink triangle the render shows at
    the arch. These samples are the same surface, one level denser, so the enclosure test can see it.
    """
    if not surface or not foot_pts:
        return []
    fx = 0.5 * (min(q.x for q in foot_pts) + max(q.x for q in foot_pts))
    fy = 0.5 * (min(q.y for q in foot_pts) + max(q.y for q in foot_pts))
    verts = getattr(surface, "verts", None) or []
    tris = getattr(surface, "tris", None) or getattr(surface, "polys", None) or []
    samples = []
    for tri in tris:
        qs = [verts[i] for i in tri if i < len(verts)]
        if len(qs) != len(tri) or not qs:
            continue
        if max(q.z for q in qs) > z_max:
            continue
        if any((q.x - centre_x) * sign < -0.02 for q in qs):
            continue
        c = sum(qs, Vector()) / len(qs)
        if math.hypot(c.x - fx, c.y - fy) > reach:
            continue
        samples.append(c)
        for a in range(len(qs)):
            samples.append((qs[a] + qs[(a + 1) % len(qs)]) * 0.5)
    return samples


def cover_foot_faces(points, adj, tris, samples, axis_x, axis_y, clear=0.003, reach=0.075,
                     rounds=3, cap=0.030):
    """Push the boot out where a body-foot FACE SAMPLE is outside its surface.

    The test is the signed distance to the boot itself, not a ray: a ray from the foot's centre can
    be met by the far wall in a concave notch while the sample is in front of the near wall. The push
    is smoothed over the boot's topology, so the local bulge is a curve rather than one displaced vertex.

    THE PUSH DIRECTION IS RADIAL, and that is measured rather than assumed. The Swat boot has a deep
    crease at the back of the heel whose inner wall passes behind the body's heel; a 10x zoom of the
    render shows the pink foot through it with a black shadowed rim. Pushing along the boot's own
    surface NORMAL was tried and made it worse - 858 pink pixels against 169 for the radial push on the
    same build, because the normal at the bottom of the crease points into the crease and inflating its
    floor widens the opening. Moving the wall sideways out over the foot is what closes it.
    """
    n = len(points)
    if n == 0 or not samples or not tris:
        return points, {"pushed": 0, "rounds": 0, "worst": 0.0}
    pts = list(points)
    total = 0
    used = 0
    worst = 0.0
    for rnd in range(rounds):
        bvh = BVHTree.FromPolygons(pts, tris, all_triangles=False)
        bad = []
        for q in samples:
            loc, nor, _idx, _dist = bvh.find_nearest(q, 0.30)
            if loc is None:
                continue
            sd = (q - loc).dot(nor)
            # TRIGGER on `-clear`, not `+clear`: a sample sitting exactly on the boot surface, or a
            # millimetre inside it, still renders skin at a grazing angle because the renderer sees the
            # body in front of the boot's own surface normal. Push it out to `+clear` so the wall is
            # genuinely in front of the sample.
            if sd > -clear:
                bad.append((q, sd))
        if not bad:
            break
        used = rnd + 1
        vec = [Vector((0.0, 0.0, 0.0)) for _ in range(n)]
        for q, sd in bad:
            d = Vector((q.x - axis_x, q.y - axis_y, 0.0))
            if d.length < 1e-6:
                continue
            d.normalize()
            target = ((q.x - axis_x) * d.x + (q.y - axis_y) * d.y) + max(sd, 0.0) + clear
            for i, p in enumerate(pts):
                if abs(p.z - q.z) > 0.06:
                    continue
                if math.hypot(p.x - q.x, p.y - q.y) > reach:
                    continue
                need = target - ((p.x - axis_x) * d.x + (p.y - axis_y) * d.y)
                if need > vec[i].length:
                    vec[i] = d * min(need, cap)
        for _ in range(3):
            ns = [v.copy() for v in vec]
            for i in range(n):
                if not adj[i]:
                    continue
                near = [vec[k] for k in adj[i] if vec[k].length > 0.0]
                if near:
                    avg = sum(near, Vector()) / len(near)
                    ns[i] = (vec[i] * 0.5) + (avg * 0.5)
            vec = ns
        moved = 0
        for i, p in enumerate(pts):
            if vec[i].length <= 1e-5:
                continue
            step = min(vec[i].length, cap)
            pts[i] = p + vec[i].normalized() * step
            worst = max(worst, step)
            moved += 1
        total += moved
    return pts, {"pushed": total, "rounds": used, "worst": worst}


def place_boots(points, L, obj):
    """Two boots in a front-to-back display lineup -> one boot per foot, one rigid transform per boot.

    Placed in the FOOT'S OWN FRAME. This body stands toed out by 25.7 degrees, so its foot is 17.5 cm wide
    in X but 15.0 cm across its own axis, while the boot's sole is 15.6 cm wide at the scale that matches
    the foot's length. Aligning axis-aligned boxes therefore turned every boot 25.7 degrees off its foot
    AND left its shaft about 7 cm outboard of the shin - measured, the boot's shaft existed in only 18 of
    48 directions around the leg, and the render showed the bare foot coming out of the boot's inner side
    with the boot's toe pointing away from the foot's.

    Sole-to-footprint is still the alignment (a boot centred by its whole box lands behind the foot, since
    the box stretches back over a leaning shaft), but the footprint is now measured along the foot's own
    axes, and the length and the width are matched SEPARATELY so the boot is wider than the foot in both.

    Then three shape passes, each one aimed at a measured defect: the rim is rounded off, the shaft is
    widened until the trouser leg is inside it (`widen_boot_shaft`), and the sole is settled onto the foot
    so no bare skin shows under it (`settle_boot_sole`).
    """
    groups = islands(obj.data)
    anchors = [centroid([points[i] for i in grp]) for grp in groups[:2]]
    owner = {}
    for gi, grp in enumerate(groups):
        c = centroid([points[i] for i in grp])
        owner[gi] = min(range(len(anchors)), key=lambda bi: (c - anchors[bi]).length)

    hidden = None
    if L.get("_pants") is not None:
        hidden = evaluated_world_points(L["_pants"])
        if not hidden:
            hidden = None

    out = list(points)
    for bi, tag in enumerate(("L", "R")):
        members = [i for gi, g in enumerate(groups) if owner[gi] == bi for i in g]
        foot = L["foot"].get(tag) if L.get("foot") else None
        ankle = L["left_foot"] if tag == "L" else L["right_foot"]
        toe_base = L["left_toe"] if tag == "L" else L["right_toe"]
        if not members or foot is None:
            log("      boot%d: nothing to place for the %s foot" % (bi, tag))
            continue

        fwd, acr = foot["forward"], foot["across"]
        pts = [out[i] for i in members]
        frame = boot_sole_frame(pts)
        z_lo = min(p.z for p in pts)
        z_hi = max(p.z for p in pts)
        sole_ids = [k for k, p in enumerate(pts) if p.z <= z_lo + 0.14 * (z_hi - z_lo)]
        if not sole_ids:
            sole_ids = list(range(len(pts)))

        # 1. turn the boot so its toe follows the foot. `--boot-yaw-gain 0` reproduces the old
        #    axis-aligned placement, which is the control for how much this matters.
        ang = math.degrees(math.atan2(frame["toe_dir"].x * fwd.y - frame["toe_dir"].y * fwd.x,
                                      frame["toe_dir"].dot(fwd))) * opts.boot_yaw_gain
        if abs(ang) > 1e-3:
            pts = rotate_z(pts, ang, frame["sole_centre"])
        log("      boot%d: toe %+.2f deg to follow the %s foot (toe-out %.2f deg, boot turned %+.2f)"
            % (bi, math.degrees(math.atan2(fwd.x, -fwd.y)), tag, foot.get("toe_out_deg", 0.0), ang))

        # 2. scale so the sole is bigger than the footprint in BOTH of the foot's own directions
        along = [(pts[k] - ankle).dot(fwd) for k in sole_ids]
        wide = [(pts[k] - ankle).dot(acr) for k in sole_ids]
        boot_len = max(along) - min(along)
        boot_wid = max(wide) - min(wide)
        want_len = foot["sole_along"] * opts.boot_length_gain
        want_wid = foot["sole_across"] * opts.boot_width_gain
        s_len = want_len / max(boot_len, 1e-6)
        s_wid = want_wid / max(boot_wid, 1e-6)
        if opts.boot_plan_separate:
            # A UNIFORM scale cannot satisfy both targets when the authored plan-form disagrees with the
            # foot's. `max()` then picks the more demanding axis and the other overshoots: on Swat Boots the
            # width target chose s=0.61, which left the sole 0.582 m long against a 0.319 m sole (0.13 m past
            # the toe and 0.13 m past the heel - a boot that reads as a clown shoe). Scale each footprint axis
            # by its own factor about the sole centroid, so both targets are met exactly and the sole stays
            # centred on the footprint.
            #
            # HEIGHT IS A SEPARATE DECISION. The source is stretched along its length only (0.953 x 0.303 x
            # 0.648 m), so 'width' keeps the authored height/length ratio (0.40 m shaft, mid-calf, needs a
            # large trouser clearance), 'length' gives a 0.24 m combat boot above the ankle, and 'mean' is
            # between. `width` is the default because it is the height the uniform fit produced: enabling
            # --boot-plan-separate changes the PLAN only unless the caller also picks a shorter shaft.
            c = centroid([pts[k] for k in sole_ids])
            s_z = {"width": s_wid, "length": s_len,
                   "mean": math.sqrt(s_len * s_wid)}[opts.boot_height_follow]
            for i, p in enumerate(pts):
                q = p - c
                qa = q.dot(fwd) * s_len
                qw = q.dot(acr) * s_wid
                pts[i] = c + fwd * qa + acr * qw + Vector((0.0, 0.0, q.z * s_z))
            s = s_len
            log("      boot%d: plan scale along %.4f across %.4f height %.4f (%s) -> sole %.4f x %.4f m on a "
                "%.4f x %.4f footprint (+%.0f%% len, +%.0f%% wid)"
                % (bi, s_len, s_wid, s_z, opts.boot_height_follow, boot_len * s_len, boot_wid * s_wid,
                   foot["sole_along"], foot["sole_across"],
                   100.0 * (opts.boot_length_gain - 1.0), 100.0 * (opts.boot_width_gain - 1.0)))
        else:
            s = max(s_len, s_wid)
            pts = scale_about(pts, s, centroid([pts[k] for k in sole_ids]))
            log("      boot%d: scale %.4f -> sole %.4f x %.4f m on a %.4f x %.4f footprint (+%.0f%% len, +%.0f%% wid)"
                % (bi, s, boot_len * s, boot_wid * s, foot["sole_along"], foot["sole_across"],
                   100.0 * (opts.boot_length_gain - 1.0), 100.0 * (opts.boot_width_gain - 1.0)))

        # 3. put the scaled sole on the footprint and on the floor
        along = [(pts[k] - ankle).dot(fwd) for k in sole_ids]
        wide = [(pts[k] - ankle).dot(acr) for k in sole_ids]
        keep_authored = opts.boot_keep_authored or opts.boot_outer_sole
        if opts.boot_outer_sole:
            # (c) A PHYSICAL SHOE. The outer sole goes UNDER the body's sole by the authored sole thickness,
            # +1 mm, so the shoe's INSOLE sits 1 mm above the foot's own sole plane: the foot rests ON the
            # shoe instead of the shoe sole sitting inside the foot. The +2 mm keep-authored rail above is a
            # different placement and is left byte-for-byte alone.
            remap0 = {g: k for k, g in enumerate(members)}
            boot_tris = []
            for ply in obj.data.polygons:
                tri = [remap0[k] for k in ply.vertices if k in remap0]
                if len(tri) == len(ply.vertices):
                    boot_tris.append(tuple(tri))
            thickness = boot_sole_thickness(pts, boot_tris, sole_ids)
            if thickness is None:
                raise SystemExit("boot%d: --boot-outer-sole could not measure the authored sole thickness "
                                 "(no 1st->2nd upward ray over the footprint)" % bi)
            sole_lift = (foot["sole_z_min"] - thickness + 0.001
                         - min(pts[k].z for k in sole_ids))
            log("      boot%d: OUTER sole at body_sole_z - authored sole %.4f m + 0.001 -> sole bottom %+.4f "
                "m vs the foot plane, insole +0.0010 m above it, sole z %.4f..%.4f"
                % (bi, thickness, -thickness + 0.001,
                   min(pts[k].z for k in sole_ids) + sole_lift,
                   max(pts[k].z for k in sole_ids) + sole_lift))
        elif opts.boot_keep_authored:
            # SEAT THE AUTHORED SOLE ON THE FOOT PLANE, +2 mm. The default rail lowers the whole boot by
            # `--boot-sink` (12 mm) so the sprung sole cannot show bare skin under it; on a dress shoe that
            # puts the upper below the instep and the foot pokes through. Opt-in keeps the authored sole.
            sole_lift = foot["sole_z_min"] + 0.002 - min(pts[k].z for k in sole_ids)
            log("      boot%d: authored sole seated on the foot plane +0.0020 m (no --boot-sink), "
                "sole z %.4f..%.4f" % (bi, min(pts[k].z for k in sole_ids) + sole_lift,
                                       max(pts[k].z for k in sole_ids) + sole_lift))
        else:
            sole_lift = foot["sole_z_min"] - min(pts[k].z for k in sole_ids) - opts.boot_sink
        delta = (fwd * (foot["sole_along_c"] - 0.5 * (max(along) + min(along)))
                 + acr * (foot["sole_across_c"] - 0.5 * (max(wide) + min(wide)))
                 + Vector((0.0, 0.0, sole_lift)))
        pts = [p + delta for p in pts]
        # How much of the boot's sole hangs past the foot at each end, measured on the SAME slab on both
        # sides. This is the number that says whether the toe cap is past the toes or behind them.
        along = [(pts[k] - ankle).dot(fwd) for k in sole_ids]
        wide = [(pts[k] - ankle).dot(acr) for k in sole_ids]
        log("      boot%d: sole spans %.4f..%.4f along the foot, which spans %.4f..%.4f"
            " (%.4f m past the toe, %.4f m past the heel)"
            % (bi, min(along), max(along), foot["along"][0], foot["along"][1],
               max(along) - foot["along"][1], foot["along"][0] - min(along)))

        # 4. the boot's own topology, so the shape passes can smooth along it
        remap = {g: k for k, g in enumerate(members)}
        adj = [[] for _ in members]
        for edge in obj.data.edges:
            a, b = edge.vertices
            ka, kb = remap.get(a), remap.get(b)
            if ka is not None and kb is not None:
                adj[ka].append(kb)
                adj[kb].append(ka)

        # a boot is a closed shell, so its own faces must not cross each other; radial pushes are exactly
        # what can make the inner wall overtake the outer one. Counted per pass because the total alone
        # cannot say which pass spent it.
        remap2 = {g: k for k, g in enumerate(members)}
        _sub = []
        for ply in obj.data.polygons:
            tri = [remap2[k] for k in ply.vertices if k in remap2]
            if len(tri) == len(ply.vertices):
                _sub.append(tuple(tri))
        _trace = [("placed", self_hits(pts, _sub) if _sub else -1)]

        # 5. round off the wavy top rim
        if opts.boot_rim_smooth > 0:
            z_hi_now = max(p.z for p in pts)
            # KEEP-AUTHORED LIMITS THE BAND TO THE TOP 2 mm. The default 55 mm band is what pulled the dress
            # shoe's ankle rim down and cost most of its 14.7 mm of height.
            rim_band = 0.002 if keep_authored else 0.055
            pts = smooth_boot_rim(pts, adj, z_hi_now - rim_band,
                                  passes=opts.boot_rim_smooth, strength=0.5)
            # THE BAND IS `z_from`..THE TOP: clamp its bottom to the boot's own lowest point with `max`, so a
            # boot taller than the band does not report its whole height as the band that was smoothed.
            log("      boot%d: rim rounded over its top %.3f m, %d passes"
                % (bi, z_hi_now - max(z_hi_now - rim_band, min(p.z for p in pts)), opts.boot_rim_smooth))
            _trace.append(("rim", self_hits(pts, _sub) if _sub else -1))

        # 6. make the two fit, one way or the other. DEFAULT: widen the boot until the trousers are inside it.
        #    `--pants-ankle-taper`: keep the boot exactly as it is and pull the TROUSER leg inside instead.
        #    The taper is measured from the trouser's own axis per height for the same reason the widening is -
        #    the shin leans, so a vertical line through the ankle overstates the requirement by 30 mm.
        if opts.pants_ankle_taper > 0.0 and hidden is not None and L.get("_pants_taper", False):
            mine = [q for q in hidden if (q.x - L["centre_x"]) * (1.0 if tag == "L" else -1.0) >= 0.0]
            tstats = taper_trouser_into_boot(L.get("_pants"), pts, ankle, mine,
                                             opts.pants_ankle_taper, say=log)
            if tstats is not None:
                log("      boot%d: trouser leg tapered on %d of %d vertices, worst %+.4f m, "
                    "to sit %.0f mm inside the shaft"
                    % (bi, tstats["moved"], tstats["considered"], tstats["worst"],
                       opts.pants_ankle_taper * 1000.0))
                _trace.append(("taper", self_hits(pts, _sub) if _sub else -1))
                # The widening below reads the trousers again, so it must see the tapered mesh: leaving the
                # stale sample in place made it widen for a leg that no longer exists there.
                hidden = evaluated_world_points(L["_pants"])

        # The boot still has to clear the ANKLE, which is narrower than the shaft only by accident: with the
        # widening off, 80 of 501 boot faces measured inside the leg. So the taper does not replace it.
        if opts.boot_shaft_gain > 0.0 and hidden is not None:
            mine = [q for q in hidden if (q.x - L["centre_x"]) * (1.0 if tag == "L" else -1.0) >= 0.0]
            pts, wstats = widen_boot_shaft(pts, adj, ankle.x, ankle.y, mine,
                                           opts.boot_shaft_clear, opts.boot_shaft_gain)
            log("      boot%d: shaft widened on %d of %d vertices, worst %+.4f m, to a %.4f m trouser "
                "radius (+%.0f mm), trouser axis %.4f m from the ankle"
                % (bi, wstats["pushed"], len(members), wstats["worst"], wstats["want"],
                   opts.boot_shaft_clear * 1000.0, wstats["drift"]))
            _trace.append(("widen", self_hits(pts, _sub) if _sub else -1))
        elif hidden is None:
            log("      boot%d: no fitted trousers in the collection - shaft left at its authored width" % bi)

        # 7. settle the sole onto the foot, so no bare skin shows under the sprung toe
        if opts.boot_sole_follow and not keep_authored:
            pts, sstats = settle_boot_sole(pts, adj, foot.get("points") or [],
                                           clear=opts.boot_sole_clear)
            log("      boot%d: sole settled onto the foot, %d vertices down, worst %+.4f m"
                % (bi, sstats["moved"], sstats["worst"]))
            _trace.append(("sole", self_hits(pts, _sub) if _sub else -1))
        elif keep_authored:
            log("      boot%d: sole kept AUTHORED (no squash), height and thickness preserved%s"
                % (bi, ", OUTER sole placed under the foot" if opts.boot_outer_sole else ""))

        # 8. last, push the boot out wherever a vertex of the body's foot is still outside it
        if opts.boot_enclose:
            pts, estats = enclose_foot(pts, adj, _sub, foot.get("points") or [])
            log("      boot%d: foot enclosed - %d vertex pushes over %d round(s)"
                % (bi, estats["pushed"], estats["rounds"]))
            _trace.append(("foot", self_hits(pts, _sub) if _sub else -1))

        # 9. and where a FACE of the foot is outside it. The vertex test above cannot see a coarse
        #    3-4 cm body face bulging through a concave part of the boot - which is the pink triangle at
        #    the arch (measured: 11 male face samples 4.5-10.8 mm outside after `foot enclosed` said OK).
        if opts.boot_cover_faces and _sub and L.get("_surface") is not None:
            fp = foot.get("points") or []
            if fp:
                samples = foot_face_samples(L["_surface"], fp, L["centre_x"],
                                            1.0 if tag == "L" else -1.0)
                cx = 0.5 * (min(q.x for q in fp) + max(q.x for q in fp))
                cy = 0.5 * (min(q.y for q in fp) + max(q.y for q in fp))
                pts, cstats = cover_foot_faces(pts, adj, _sub, samples, cx, cy,
                                               clear=0.001, reach=opts.boot_cover_reach,
                                               cap=opts.boot_cover_cap)
                log("      boot%d: foot faces covered - %d pushes over %d round(s), worst %+.4f m, "
                    "%d sample(s)" % (bi, cstats["pushed"], cstats["rounds"], cstats["worst"], len(samples)))
                _trace.append(("faces", self_hits(pts, _sub) if _sub else -1))

        log("      boot%d: self-intersections by pass: %s"
            % (bi, "  ".join("%s=%d" % (k, v) for k, v in _trace)))

        for k, gi in enumerate(members):
            out[gi] = pts[k]

    # The hand-edit field goes on LAST, over the whole garment, after every placement and shape pass. It is
    # (edited - fitted) per vertex, so applying it to the finished boots reproduces the edit to rounding -
    # but only on the body it was measured on. The field is index-based and metres-based, and the two boots
    # are placed from the same source at different scales, so the same indices on the female body are NOT
    # the same points.
    for _btag, _bpath in field_entries(opts.bake_field_boot, opts.bake_field_boot_bodies):
        if _btag is not None and _btag != body_tag(L):
            continue
        import json as _bjson
        with open(_bpath, "r", encoding="utf-8") as _bfh:
            _bfield = _bjson.load(_bfh)
        _bbaked = 0
        _bworst = 0.0
        for _bk, _bd in _bfield.items():
            _bi = int(_bk)
            if 0 <= _bi < len(out):
                _bvec = Vector((_bd[0], _bd[1], _bd[2]))
                out[_bi] = out[_bi] + _bvec
                _bbaked += 1
                _bworst = max(_bworst, _bvec.length)
        log("      baked boot edit field %s (%s): %d vertices moved, worst %.4f m"
            % (_bpath.rsplit("\\", 1)[-1].rsplit("/", 1)[-1], body_tag(L), _bbaked, _bworst))

    # Absolute positions beat a relative field when the TROUSERS were edited in the same pass: the shaft
    # widening is measured against the fitted trousers, so their shape moves the boot's base fit, and a
    # field measured against the old base no longer lands on the edit. Setting the vertices cannot drift.
    for _stag, _spath in field_entries(opts.set_boot_from, opts.bake_field_boot_bodies):
        if _stag is not None and _stag != body_tag(L):
            continue
        import json as _sjson
        with open(_spath, "r", encoding="utf-8") as _sfh:
            _spos = _sjson.load(_sfh)
        _sset = 0
        _sworst = 0.0
        for _sk, _sd in _spos.items():
            _si = int(_sk)
            if 0 <= _si < len(out):
                _sworst = max(_sworst, (Vector((_sd[0], _sd[1], _sd[2])) - out[_si]).length)
                out[_si] = Vector((_sd[0], _sd[1], _sd[2]))
                _sset += 1
        log("      boots SET from %s (%s): %d vertices, largest correction to the fitted shape %.4f m"
            % (_spath.rsplit("\\", 1)[-1].rsplit("/", 1)[-1], body_tag(L), _sset, _sworst))
    return out


def place_backpack(points, L, obj):
    """Rucksack on the back. Its shoulder straps are the islands at local +Y, so the pack is turned
    180 deg about Z to bring them against the body (the body's back surface is +Y)."""
    e0 = extents(points)
    target = (L["spine1_tail"].z + 0.02) - (L["lower_back"].z + 0.05)
    s = target / (e0[5] - e0[4])
    pivot = Vector(((e0[0] + e0[1]) / 2.0, (e0[2] + e0[3]) / 2.0, e0[5]))
    pts = scale_about(points, s, pivot)
    log("      scale %.4f (back span %.4f m)" % (s, target))

    if opts.backpack_flip == "yes":
        e = extents(pts)
        pts = rotate_z(pts, 180.0, Vector(((e[0] + e[1]) / 2.0, (e[2] + e[3]) / 2.0,
                                           (e[4] + e[5]) / 2.0)))
        log("      rotated 180 deg about Z so the straps face the body (-Y)")

    e = extents(pts)
    return [p + Vector((L["centre_x"] - (e[0] + e[1]) / 2.0,
                        (L["back_y"] + 0.02) - e[2],
                        ((L["lower_back"].z + 0.05) + target / 2.0) - (e[4] + e[5]) / 2.0))
            for p in pts]


def apply_glove_field(points, tris, path, say=None):
    """Move the glove by a stored per-vertex field, per island, with the identity checks in `glove_field`.

    THE ORDER IS THE CONTRACT. Capture wrote the deltas against the island's vertices in the mesh's own index
    order, with faces re-indexed into that order; this rebuilds exactly that list, so the signature computed here
    is the one the capture stored and a delta lands on the vertex it was measured on. Getting this wrong is the
    failure that shredded a glove (236 of 521 pairs more than 20 mm apart), so a refusal is preferred to a guess.
    """
    stats = {"applied": 0, "islands": 0, "why": "", "moved": 0, "worst": 0.0}
    if not os.path.isabs(path):
        # items.py carries a repo-relative path so it stays portable; the fit may run from anywhere, so both the
        # working directory and the repo root are tried before giving up and reporting the path it looked for.
        for base in (os.getcwd(), os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)),
                                                              "..", ".."))):
            candidate = os.path.join(base, path)
            if os.path.exists(candidate):
                path = candidate
                break
    try:
        document = glove_field.load_field(path)
    except Exception as exc:
        stats["why"] = "cannot read %s: %s" % (path, exc)
        if say is not None:
            say("      glove field SKIPPED: %s" % stats["why"])
        return points, stats

    adj = collections.defaultdict(set)
    for face in tris:
        for k in range(len(face)):
            a, b = face[k], face[(k + 1) % len(face)]
            adj[a].add(b)
            adj[b].add(a)
    seen, islands = set(), []
    for start in adj:
        if start in seen:
            continue
        stack, comp = [start], []
        seen.add(start)
        while stack:
            v = stack.pop()
            comp.append(v)
            for u in adj[v]:
                if u not in seen:
                    seen.add(u)
                    stack.append(u)
        islands.append(comp)

    out = list(points)
    failures = []
    for n, island in enumerate(sorted(islands, key=len, reverse=True), start=1):
        order = sorted(island)
        rank_of = {g: r for r, g in enumerate(order)}
        mine = [points[i] for i in order]
        mine_tris = sorted(tuple(sorted(rank_of[i] for i in face))
                           for face in tris if all(i in rank_of for i in face))
        moved, fdstats = glove_field.apply_field(mine, mine_tris, document)
        if not fdstats["ok"]:
            failures.append("island %d: %s" % (n, fdstats["why"]))
            continue
        for rank, i in enumerate(order):
            out[i] = Vector(moved[rank])
        stats["applied"] += 1
        stats["moved"] += fdstats["moved"]
        stats["worst"] = max(stats["worst"], fdstats["worst"])
        if say is not None:
            say("      glove field: island %d took %d vertex/vertices, worst %.1f mm, signature %s"
                % (n, fdstats["moved"], fdstats["worst"] * 1000.0, fdstats["signature"]))
    stats["islands"] = len(islands)
    if failures and say is not None:
        for line in failures:
            say("      glove field NOT applied - %s" % line)
    stats["why"] = "; ".join(failures)
    return out, stats


def capture_glove_field(points, tris, reference_spec, item, race, out_path, say=None):
    """Measure a field from a reference glove IN THE FRAME THE FIT WILL APPLY IT.

    WHY INSIDE THE FIT. Capturing from a saved fitted blend was measured to be wrong: that file's glove is parented
    to the rig and evaluated through an armature, so its vertices are not the same list the fit holds before
    skinning. The field applied from such a capture read 6.44 % of face centres where the same snap inside a fit
    read 2.73 % - the deltas were right in shape and wrong in frame. Measuring here removes the frame question by
    construction: capture and apply see the identical `placed` list.

    Refuses to write unless the re-indexed face lists prove the reference is the same shell, for the same reason
    `apply_glove_field` refuses to apply across mismatched topology.
    """
    import numpy as np
    stats = {"written": "", "why": "", "count": 0, "rms": 0.0}
    try:
        rpts, rpolys = glove_snap._load_reference(reference_spec)
    except Exception as exc:
        stats["why"] = str(exc)
        if say is not None:
            say("      glove field capture SKIPPED: %s" % exc)
        return stats

    import collections as _c
    adj = _c.defaultdict(set)
    for face in tris:
        for k in range(len(face)):
            a, b = face[k], face[(k + 1) % len(face)]
            adj[a].add(b)
            adj[b].add(a)
    seen, islands = set(), []
    for start in adj:
        if start in seen:
            continue
        stack, comp = [start], []
        seen.add(start)
        while stack:
            v = stack.pop()
            comp.append(v)
            for u in adj[v]:
                if u not in seen:
                    seen.add(u)
                    stack.append(u)
        islands.append(comp)
    ref_ctr = Vector((sum(p.x for p in rpts) / len(rpts), sum(p.y for p in rpts) / len(rpts),
                      sum(p.z for p in rpts) / len(rpts)))
    use = min(islands, key=lambda c: ((sum((points[i] for i in c), Vector()) / len(c)) - ref_ctr).length)
    order = sorted(use)
    rank_of = {g: r for r, g in enumerate(order)}
    mine = [points[i] for i in order]
    mine_tris = sorted(tuple(sorted(rank_of[i] for i in face)) for face in tris if all(i in rank_of for i in face))
    their_tris = sorted(tuple(sorted(face)) for face in rpolys)
    if mine_tris != their_tris or len(mine) != len(rpts):
        stats["why"] = ("topology differs (%d faces against %d, %d verts against %d) - refusing to write a field "
                        "that would be applied to the wrong vertices"
                        % (len(mine_tris), len(their_tris), len(mine), len(rpts)))
        if say is not None:
            say("      glove field capture REFUSED: %s" % stats["why"])
        return stats

    src = np.array([[p[0], p[1], p[2]] for p in mine])
    ref = np.array([[p.x, p.y, p.z] for p in rpts])
    r_tot, t_tot = np.eye(3), ref.mean(axis=0) - src.mean(axis=0)
    for _round in range(10):
        moved = src @ r_tot.T + t_tot
        near = np.empty_like(moved)
        for i, p in enumerate(moved):
            near[i] = ref[np.argmin(((ref - p) ** 2).sum(axis=1))]
        r_inc, t_inc = glove_snap._kabsch(moved, near)
        r_tot = r_inc @ r_tot
        t_tot = r_inc @ t_tot + t_inc
    # STORE THE TOTAL DISPLACEMENT, not the post-alignment remainder. Measured: storing `ref - aligned` and adding
    # it to the UNALIGNED points dropped the ICP transform on the floor and read 6.44 % of face centres, where the
    # in-fit snap that produced the same reference positions read 2.73 %. The apply path adds the field to `points`,
    # so the field must be `ref - points`; the ICP below is kept only to report how far apart the two meshes start.
    deltas = ref - src
    aligned = src @ r_tot.T + t_tot
    resid = float(np.sqrt(((ref - aligned) ** 2).sum(axis=1).mean()))
    doc = glove_field.make_field(
        item, race, [tuple(p) for p in mine], [tuple(int(i) for i in f) for f in mine_tris],
        [tuple(float(c) for c in d) for d in deltas],
        provenance={"reference": reference_spec, "captured_in": "fit", "blend": bpy.data.filepath,
                    "topology": "identical", "icp_rms_m": round(resid, 6)})
    glove_field.save_field(out_path, doc)
    stats.update({"written": out_path, "count": doc["count"], "rms": resid})
    if say is not None:
        say("      glove field CAPTURED %s: %d vertex/vertices, signature %s, %.3f mm rms"
            % (out_path, doc["count"], doc["signature"], resid * 1000.0))
    return stats


def parse_glove_place(text):
    """`'ax,ay,az,deg,tx,ty,tz'` -> (Quaternion, Vector). Empty or unparsable means no correction."""
    parts = [p for p in str(text or "").replace(";", ",").split(",") if p.strip()]
    if len(parts) != 7:
        return None, None
    try:
        ax, ay, az, deg, tx, ty, tz = (float(p) for p in parts)
    except ValueError:
        return None, None
    axis = Vector((ax, ay, az))
    if axis.length < 1e-9:
        return None, None
    return Quaternion(axis.normalized(), math.radians(deg)), Vector((tx, ty, tz))


def _glove_shells(points, tris):
    """Connected shells of the glove pair, each with its boundary loop and its face indices.

    Kept separate from `glove_clusters` because handedness needs the BOUNDARY LOOP (the cuff) and the face list as
    well as the vertex set, and the placer only ever needed the vertex set.
    """
    n = len(points)
    adj = collections.defaultdict(set)
    use = collections.Counter()
    for face in tris:
        for k in range(len(face)):
            a, b = face[k], face[(k + 1) % len(face)]
            if a >= n or b >= n:
                continue
            use[(a, b) if a < b else (b, a)] += 1
            adj[a].add(b)
            adj[b].add(a)
    seen, comps = set(), []
    for start in range(n):
        if start in seen or start not in adj:
            continue
        stack, comp = [start], []
        seen.add(start)
        while stack:
            v = stack.pop()
            comp.append(v)
            for u in adj[v]:
                if u not in seen:
                    seen.add(u)
                    stack.append(u)
        comps.append(comp)
    comps.sort(key=len, reverse=True)
    shells = []
    for comp in comps:
        cset = set(comp)
        loop = [v for v in comp
                if any(use[(min(v, u), max(v, u))] == 1 for u in adj[v])]
        faces = [fi for fi, face in enumerate(tris) if all(i in cset for i in face)]
        shells.append({"verts": comp, "set": cset, "loop": loop, "faces": faces, "adj": adj})
    return shells


def _glove_tips(points, shell, merge=0.015):
    """The digit tips: local maxima of geodesic distance from the cuff, deduplicated.

    Geodesic, not Euclidean - a thumb tip is closer to the cuff in a straight line than a middle fingertip is, so a
    radius from the cuff alone cannot tell the digits apart.
    """
    adj, loop, comp = shell["adj"], shell["loop"], shell["verts"]
    if len(loop) < 8:
        return []
    dist = {v: 0.0 for v in loop}
    heap = [(0.0, v) for v in loop]
    heapq.heapify(heap)
    while heap:
        d, v = heapq.heappop(heap)
        if d > dist.get(v, 1e30) + 1e-12:
            continue
        for u in adj[v]:
            nd = d + (points[v] - points[u]).length
            if nd < dist.get(u, 1e30):
                dist[u] = nd
                heapq.heappush(heap, (nd, u))
    if not dist:
        return []
    gmax = max(dist.values())
    raw = [v for v in comp
           if dist.get(v, 0.0) >= 0.60 * gmax
           and all(dist.get(u, 0.0) <= dist.get(v, 0.0) + 1e-9 for u in adj[v])]
    raw.sort(key=lambda v: -dist.get(v, 0.0))
    tips = []
    for v in raw:
        if all((points[v] - points[r]).length > merge for r in tips):
            tips.append(v)
    return tips


def _glove_handedness(points, tris, shell):
    """Which hand this shell is: the sign of ((middle-cuff) x (thumb-cuff)) . palm_normal.

    A triple product is a PSEUDO-scalar, so a reflection flips its sign while a rotation cannot - which is the whole
    property needed here. The earlier test in this repo compared each shell's thumb LEAN and was wrong: a duplicate
    laid out as a pair, turned 180 degrees, leans the other way too. That is why this uses the triple product.
    """
    if len(shell["loop"]) < 8:
        return None
    tips = _glove_tips(points, shell)
    if len(tips) < 3:
        return None
    cuff = sum((points[v] for v in shell["loop"]), Vector()) / len(shell["loop"])
    dirs = [(points[t] - cuff).normalized() for t in tips]
    mean_dir = sum(dirs, Vector()) / len(dirs)
    thumb = tips[max(range(len(tips)), key=lambda k: (dirs[k] - mean_dir).length)]
    middle = max(tips, key=lambda t: (points[t] - cuff).length)
    normal = Vector((0.0, 0.0, 0.0))
    for fi in shell["faces"]:
        face = tris[fi]
        if len(face) < 3:
            continue
        a, b, c = points[face[0]], points[face[1]], points[face[2]]
        normal += (b - a).cross(c - a)
    if normal.length < 1e-9:
        return None
    normal.normalize()
    sign = (points[middle] - cuff).cross(points[thumb] - cuff).dot(normal)
    return {"sign": sign, "cuff": cuff, "normal": normal, "thumb": thumb, "middle": middle,
            "tips": len(tips)}


def across_palm(points, idx, seat, direction):
    """The axis ACROSS the palm - thumb side to pinky side - from shape alone.

    Reflecting a glove through a plane with this normal swaps thumb for pinky, which is what turns one hand into the
    other. The summed face normals cannot supply it: they cancel over a shell and leave a vector along the FINGERS
    (measured (0.00, 0.00, 1.00) on BOTH halves of Fire_Mans_Gloves), so the old construction mirrored end-for-end
    and left a right glove on the left hand. The widest point perpendicular to the fingers is a digit on the thumb
    or the pinky side, and the direction to it is across the palm either way.
    """
    best, reach = None, -1.0
    for i in idx:
        rel = points[i] - seat
        perp = rel - direction * rel.dot(direction)
        if perp.length > reach:
            best, reach = perp, perp.length
    return best.normalized() if best is not None and reach > 1e-9 else None


def glove_clusters(points, obj):
    """Split the glove source into PER-HAND clusters by CONNECTED ISLAND, never by a coordinate median.

    This used to sort every vertex on X and cut at the median. That is only sound when the two gloves are separated
    along X with a gap at the median - and it fails silently when a single island straddles it. Measured on
    Fire_Mans_Gloves (522 verts, islands of 263 and 259): **2 vertices** of the 263-vertex island sit just below the
    global median X, so `order[:half]` took them out of their own island and handed them to the other glove. The
    placer then moved those two vertices 1.3 m across the body and dragged the 12 faces that reference them into a
    ribbon between the hands - which reads as "the whole glove is stretching" and was first blamed on the cut. The
    source shell is clean (worst edge 244.9 mm, 5.0x its median, zero boundary edges); only the split was wrong.

    An island-based split cannot sever a glove by construction. More than two islands (fingers modelled apart, or a
    stray shell) are grouped WHOLE into two hands at the widest gap between island centroids, so grouping cannot cut
    one either.
    """
    n = len(points)
    if obj is None or obj.type != "MESH" or len(obj.data.edges) == 0:
        order = sorted(range(n), key=lambda i: points[i].x)
        return [order[:n // 2], order[n // 2:]], 0
    adj = collections.defaultdict(set)
    for edge in obj.data.edges:
        a, b = edge.vertices
        if a < n and b < n:
            adj[a].add(b)
            adj[b].add(a)
    seen, islands = set(), []
    for start in range(n):
        if start in seen or start not in adj:
            continue
        stack, comp = [start], []
        seen.add(start)
        while stack:
            v = stack.pop()
            comp.append(v)
            for u in adj[v]:
                if u not in seen:
                    seen.add(u)
                    stack.append(u)
        islands.append(sorted(comp))
    orphans = [i for i in range(n) if i not in seen]
    if orphans:
        islands.append(orphans)
    islands = [c for c in islands if len(c) >= 8]
    if len(islands) <= 1:
        return (islands or [list(range(n))]), len(islands)
    islands.sort(key=lambda c: sum(points[i].x for i in c) / len(c))
    if len(islands) == 2:
        return islands, len(islands)
    centres = [sum(points[i].x for i in c) / len(c) for c in islands]
    _gap, at = max((centres[k + 1] - centres[k], k) for k in range(len(islands) - 1))
    return ([sorted(i for c in islands[:at + 1] for i in c),
             sorted(i for c in islands[at + 1:] for i in c)], len(islands))


def aim_glove_roll(points, idx, seat, wrist, scale, quat, axis, surface, step_deg=15.0):
    """Choose the roll about the arm axis by MEASURING the placed shell against the body.

    The roll has been the open defect since build 76: `place_gloves` aligns one direction (cuff to fingertips) and
    leaves the rotation about it free, so the palm can face anywhere. Two landmark attempts were tried and both were
    unsound - the farthest-radial vertex is the cuff's corner, not the thumb, and the glove's tube-deviation thumb
    disagreed with the render. So this does not guess a landmark at all: it sweeps the one free parameter and keeps
    the angle whose placed shell has the FEWEST of its vertices inside the body, then the smallest mean gap. That is
    the same quantity the fit gate measures, evaluated before the conform pass instead of after it.

    `rel` is each vertex's already-placed offset from the wrist, so a candidate angle is a rotation of that offset
    about `axis` - cheap enough to try 24 of them per hand (about 11k nearest-point queries). The arm axis is also
    the glove's own axis here: the aim maps one onto the other, so the two are the same rotation (see `compute`).
    """
    if surface is None or len(idx) < 8:
        return 0.0, None
    rel = [quat @ ((points[i] - seat) * scale) for i in idx]
    best = (0.0, None)
    for deg in range(-180, 180, max(1, int(step_deg))):
        roll = Quaternion(axis, math.radians(float(deg)))
        inside, spread, got = 0, 0.0, 0
        for offset in rel:
            got_signed = surface.signed(wrist + (roll @ offset))
            if got_signed is None:
                continue
            got += 1
            spread += abs(got_signed[0])
            if got_signed[0] < 0.0:
                inside += 1
        if not got:
            continue
        score = (inside, spread / got)
        if best[1] is None or score < best[1]:
            best = (float(deg), score)
    return best


def place_gloves(points, L, obj):
    """Gloves: a PAIR of shells, one per hand, or a SINGLE glove placed on one hand only.

    The first version of this was wrong in three ways at once, and each had its own cause:

      * "facing the wrong way" - it aligned the glove with `rotation_difference`, the MINIMAL rotation between two
        vectors. That fixes the direction but leaves the roll about that direction completely arbitrary, so the
        palm could end up facing anywhere. `--glove-roll` now turns it about the arm axis, per side with the sign
        mirrored, so a wrong palm is one number to fix instead of an unexplained shape.
      * "wrong side" - it seated the cluster's extreme point on the wrist plane, which put the glove on whichever
        side that extreme happened to be. It now seats the WRIST end (the end nearest the body's own wrist) and
        extends the glove away from it along the arm.
      * "deformed" - it scaled by the cluster's longest direction, which for a glove with a cuff is the forearm
        axis, so the hand got shrunk to fit a whole gauntlet. It now scales by the hand reach measured from the
        BODY, and only along the arm.

    A single-glove source is placed on whichever hand its centroid is nearer; the OTHER hand is left bare, and the
    log says so. It cannot be mirrored into a pair here - a reflection needs a second shell to reflect, and this
    stage only moves the vertices it is given - so a pair has to be welded into the source.
    """
    if getattr(opts, "glove_prefitted", False):
        # ALREADY ON THE HANDS. A glove rebuilt from the hand's own surface is fitted before it arrives here;
        # running the placer on it would re-size and re-aim it from the source geometry and move it off again.
        log("      gloves are PRE-FITTED (built on the hand): placement skipped, weights and parenting still run")
        return points
    if not points:
        return points
    # ---- V2: MATCH FRAMES, DO NOT SCORE. Everything below this branch is the legacy placer, kept runnable so the
    # two can be compared on one build; `glove_placer="frames"` in the row (or --glove-placer frames) selects it.
    if getattr(opts, "glove_placer", "legacy") == "frames" and glove_place_v2 is not None \
            and L.get("_rig") is not None and obj is not None and obj.type == "MESH":
        tris = [tuple(poly.vertices) for poly in obj.data.polygons]
        placed, stats = glove_place_v2.place(points, tris, L["_rig"], obj=obj, log=log)
        if stats.get("ok"):
            return placed
        log("      glove frames placer could not place (%s) - falling back to the legacy placer"
            % stats.get("why"))
    clusters, n_islands = glove_clusters(points, obj)
    single = len(clusters) < 2 or min(len(c) for c in clusters) < 8
    if not single:
        # a pair whose halves are wildly different in size is one glove plus noise: treat it as single
        ratio = len(clusters[0]) / max(1, len(clusters[1]))
        single = ratio < 0.6 or ratio > 1.67
    log("      glove split: %d connected island(s) -> %d hand cluster(s) of %s vertices (island-based: a "
        "coordinate median cut 2 vertices out of an island here and stretched 1.3 m of ribbon between the hands)"
        % (n_islands, len(clusters), "/".join(str(len(c)) for c in clusters)))
    hand_verts = getattr(L.get("_surface"), "verts", None)

    # THE CUFF RIM IS THE WRIST. The old rule was "the source vertex nearest the body's wrist", and the authored
    # pair is laid out with its FINGERTIPS nearer that point than the cuff - so the glove was seated backwards and
    # the cuff ended up over the knuckles (documented on build 27, and still visible in build 75's fitted glove).
    # A glove shell has exactly two open boundary loops; those are its cuffs, and the loop's centroid is a seat
    # that cannot be confused with a finger.
    rim_vertices = set()
    if obj is not None and obj.type == "MESH":
        edge_faces = {}
        for poly in obj.data.polygons:
            for key in poly.edge_keys:
                edge_faces[key] = edge_faces.get(key, 0) + 1
        for edge in obj.data.edges:
            key = tuple(sorted(edge.vertices))
            if edge_faces.get(key, 0) == 1:
                rim_vertices.update(key)

    def hand_reach(wrist, axis):
        best = 0.0
        if hand_verts:
            for q in hand_verts:
                rel = q - wrist
                if rel.length > 0.22:
                    continue
                along = rel.dot(axis)
                if along > best:
                    best = along
        return best if best > 0.0 else L.get("arm_radius", 0.05) * 3.0

    out = list(points)
    placed_side = None
    used = set()
    mirror_islands = []
    for label, a, b, sign in (("L", L["left_arm"], L["left_hand"], +1.0),
                              ("R", L["right_arm"], L["right_hand"], -1.0)):
        axis = (b - a).normalized()
        wrist = b
        arm_x = (a.x + b.x) * 0.5
        # PER-HAND OVERRIDES, resolved ONCE for this hand: `compute` is a closure, and the correction below runs
        # outside it, so a value read only inside the closure is invisible to the code that applies it.
        hand_place = getattr(opts, "glove_place_%s" % label.lower(), "")
        hand_roll = getattr(opts, "glove_roll_%s" % label.lower(), None)
        hand_scale = getattr(opts, "glove_scale_%s" % label.lower(), None)
        explicit = hand_roll is not None
        roll_here = hand_roll if explicit else opts.glove_roll

        def score(idx):
            if not idx:
                return 1e9
            return abs(sum(points[i].x for i in idx) / len(idx) - arm_x)

        # GREEDY, and a cluster may only be taken once. Without the `used` guard both hands could pick the same
        # cluster, which leaves the other one sitting at the garment's SOURCE position - measured on the female,
        # that put half her gloves 1.4-1.9 m from the body and 133 vertices came out unweighted.
        choices = [k for k in range(len(clusters)) if k not in used and clusters[k]]
        if not choices:
            break
        # `--glove-swap` gives each hand the FARTHEST cluster instead of the nearest. The nearest-by-x rule is a
        # guess: the source pair is laid out side by side with no record of which half is the left glove, and a
        # mirror-pair test cannot tell a correct assignment from a swapped one. Measured on build 76 with the
        # flag: see the log line below - whichever assignment pokes through less is the right one.
        picker = max if (getattr(opts, "glove_swap", False) or _PLACING_ITEM[0] in GLOVE_SWAP_GARMENTS) else min
        pick = picker(choices, key=lambda k: score(clusters[k]))
        used.add(pick)
        idx = list(clusters[pick])
        if len(idx) < 8:
            continue
        if single and placed_side is not None:
            break                                   # one cluster, one transform, mirrored below

        # HANDEDNESS IS DECIDED HERE, PER HAND, BY MEASUREMENT - not once for the pair by a landmark test. The
        # distinction is not academic: on the unseen pair the shells measure as the same hand (the pseudo-scalar
        # agrees on both), yet reflecting the pair globally put a correct left glove on the left hand and left a
        # LEFT glove on the right one, because the two shells are not symmetric in the sense a single global
        # decision assumes. So each hand tries BOTH its shell and the reflection of that shell about the plane
        # across its own cuff, places each, and keeps whichever sits in the body less. Same measure as the roll
        # sweep, so it cannot be fooled by a landmark, and it costs one extra placement per hand.
        # (`island_normal` used to live here and summed face normals; it produced a vector along the FINGERS and
        # made the reflection end-for-end. The plane comes from `across_palm` now - see its docstring.)
        def hand_score(pts_map, idx):
            surface = L.get("_surface")
            if surface is None:
                return (0, 0.0)
            inside, spread, got = 0, 0.0, 0
            for i in idx:
                got_signed = surface.signed(pts_map[i])
                if got_signed is None:
                    continue
                got += 1
                spread += abs(got_signed[0])
                if got_signed[0] < 0.0:
                    inside += 1
            return (inside, spread / max(1, got))

        def compute(idx, src):
            rim_local = [i for i in idx if i in rim_vertices]
            if len(rim_local) >= 4:
                seat = sum((src[i] for i in rim_local), Vector()) / len(rim_local)
                seat_rule = "cuff rim %d v" % len(rim_local)
            else:
                seat = src[min(idx, key=lambda i: (src[i] - wrist).length)]
                seat_rule = "nearest vertex"
            far = max(idx, key=lambda i: (src[i] - seat).length)
            direction = (src[far] - seat)
            if direction.length < 1e-6:
                return None
            direction.normalize()
            reach = hand_reach(wrist, axis)
            extent = max((src[i] - seat).dot(direction) for i in idx)
            # PER-HAND SIZE, because the uniform basis sizes a gauntlet from ONE extreme point and the two halves
            # are not identical meshes (477 v vs 476 v): the hand whose thumb tube comes up short needs a bigger
            # shell, and enlarging the hand that is already right would only break it.
            size = hand_scale if hand_scale is not None else opts.glove_scale
            s = (reach * size) / max(1e-6, extent)
            quat = direction.rotation_difference(axis)
            roll = None
            # PER-HAND ROLL FIRST, then the item value. The two hands are mirror images of ONE rule here, which is
            # only correct when the source halves are mirrors of each other; a per-hand value lets one hand be
            # solved on its own while the other keeps exactly what it had.
            # ROLLING ABOUT THE ARM AXIS IS ROLLING ABOUT THE GLOVE'S OWN AXIS: the aim maps `direction` onto
            # `axis`, and `q R_d(t) q^-1 = R_q(d)(t)`, so the two frames give the same rotation (measured - do not
            # "fix" a roll by changing the axis).
            if roll_here != 0.0:
                spin = math.radians(roll_here) * (1.0 if explicit else sign)
                quat = Quaternion(axis, spin) @ quat
            elif not hand_place and not getattr(opts, "glove_place", ""):
                roll, _ = aim_glove_roll(src, idx, seat, wrist, s, quat, axis, L.get("_surface"))
                quat = Quaternion(axis, math.radians(roll)) @ quat
            pts_map = {}
            for i in idx:
                rel = (src[i] - seat) * s
                rel.rotate(quat)
                pts_map[i] = wrist + rel
            return {"pts": pts_map, "seat": seat, "seat_rule": seat_rule, "reach": reach,
                    "extent": extent, "s": s, "roll": roll, "direction": direction.copy(),
                    "quat": quat.copy(), "score": hand_score(pts_map, idx), "mirrored": False}

        best = compute(idx, points)
        if best is None:
            continue
        # A ROW THAT NAMES THE HAND WINS. `glove_reflect="L"` means the shell that lands on the body's left must be
        # the reflection, whatever the interpenetration score says about it; "R" means the other way round. Without
        # such a row the decision is measured, and it is suppressed entirely when the pair is being swapped: a
        # reflection applied to one half of a genuine pair turns it into the other hand, which is how both hands
        # once ended up holding right gloves.
        forced = GLOVE_REFLECT.get(_PLACING_ITEM[0], ())
        if forced:
            reflect_here = label in forced
        else:
            reflect_here = not getattr(opts, "glove_no_mirror", False) \
                and not (getattr(opts, "glove_swap", False) or _PLACING_ITEM[0] in GLOVE_SWAP_GARMENTS)
        if reflect_here:
            # THE PLANE MUST SWAP THUMB FOR PINKY, and `island_normal` cannot name it: it sums face normals, which
            # on a glove shell cancel and leave a vector along the FINGERS - measured (0, 0, 1.00) on BOTH halves of
            # this pair. The old plane was therefore perpendicular to the fingers and flipped the glove
            # end-for-end (149.6 mm median movement), leaving a right glove on the left hand and making every
            # "reflect it" attempt look like a new bug. The across-palm axis comes from SHAPE: it is the
            # perpendicular from the cuff to the widest point. Reflecting through that gives the other hand.
            normal = across_palm(points, idx, best["seat"], best["direction"])
            if normal is not None:
                nrm = normal
                c0 = best["seat"]
                flipped = list(points)
                for i in idx:
                    p = points[i]
                    flipped[i] = p - nrm * (2.0 * (p - c0).dot(nrm))
                cand = compute(idx, flipped)
                # HOW FAR THE MIRROR ACTUALLY MOVED THE SHELL. "REFLECTED" only claims a reflection RAN, not that
                # it changed the glove's handedness: reflecting across a plane that is nearly a symmetry flips the
                # winding and leaves the same hand. On a flat glove the palm plane is exactly that kind of symmetry
                # (handoff §5.2), so this number is the difference between a fix and a no-op.
                if cand is not None:
                    moved = sorted((flipped[i] - points[i]).length for i in idx)
                    cand["mirror_move"] = (moved[len(moved) // 2] * 1000.0, moved[-1] * 1000.0)
                    # A forced hand takes the reflection even when the score likes it less - the score is flat on
                    # this shell and the eye is not.
                    if forced or cand["score"] < best["score"]:
                        cand["mirrored"] = True
                        cand["score_unmirrored"] = best["score"]
                        best = cand
                        mirror_islands.append(idx)
        for i in idx:
            out[i] = best["pts"][i]
        seat, seat_rule = best["seat"], best["seat_rule"]
        reach, extent, s, auto_roll = best["reach"], best["extent"], best["s"], best["roll"]
        if hand_place or getattr(opts, "glove_place", ""):
            quat_c, shift_c = parse_glove_place(hand_place or opts.glove_place)
            if quat_c is not None:
                centre = sum((out[i] for i in idx), Vector()) / len(idx)
                for i in idx:
                    out[i] = centre + (quat_c @ (out[i] - centre)) + shift_c
                log("      glove %s: placement correction %.1f deg about (%.2f, %.2f, %.2f), then "
                    "(%+.1f, %+.1f, %+.1f) mm%s"
                    % (label, math.degrees(quat_c.angle), quat_c.axis.x, quat_c.axis.y, quat_c.axis.z,
                       shift_c.x * 1000, shift_c.y * 1000, shift_c.z * 1000,
                       "  (per-hand key)" if hand_place else ""))
        mirror_note = ""
        if best["mirrored"] and "mirror_move" in best:
            mirror_note = ", mirror moved median %.1f / max %.1f mm" % best["mirror_move"]
        # REPORT THE ROLL THIS HAND ACTUALLY USED: an explicit per-hand value is not `opts.glove_roll`, and after a
        # placement correction the auto roll did not run at all, so neither is the truth on its own.
        roll_shown = auto_roll if auto_roll is not None else (roll_here if explicit else opts.glove_roll)
        log("      glove %s: %d verts, seat=%s, hand reach %.4f m, source extent %.4f m, scale %.4f, "
            "roll %+.0f deg%s, handedness %s (inside %d)%s%s"
            % (label, len(idx), seat_rule, reach, extent, s,
               roll_shown,
               " (per-hand)" if explicit else "",
               "REFLECTED" if best["mirrored"] else "as authored",
               best["score"][0],
               " (single)" if single else "",
               mirror_note))
        placed_side = (label, sign, axis, wrist, best["quat"], s, seat, idx)
        if single:
            break

    # A REFLECTED ISLAND HAS ITS FACES REWOUND, or it renders inside out. Done once, after both hands, because a
    # reflection inverts every face in the island and the winding is what the `surface faces outward` check reads.
    if mirror_islands and obj is not None and obj.type == "MESH":
        import bmesh as _bmesh
        cset = set()
        for idx in mirror_islands:
            cset.update(idx)
        _bm = _bmesh.new()
        _bm.from_mesh(obj.data)
        _bm.faces.ensure_lookup_table()
        _faces = [f for f in _bm.faces if all(v.index in cset for v in f.verts)]
        _bmesh.ops.reverse_faces(_bm, faces=_faces)
        _bm.to_mesh(obj.data)
        _bm.free()
        obj.data.update()
        log("      glove handedness: %d shell(s) reflected, %d face(s) rewound"
            % (len(mirror_islands), len(_faces)))

    if single and placed_side is not None:
        # A SINGLE glove cannot become a PAIR here: doubling it needs vertices, and this stage only moves the ones
        # it is given. So it is placed on the hand it belongs to and the other hand is reported bare, rather than
        # silently stretching one glove across both.
        log("      glove: ONE glove in the source - placed on the %s hand, the other hand is bare. Weld a mirrored"
            " copy into the source to cover both." % placed_side[0])
    return out


def lengthen_glove_fingers(points, rig):
    """Slide each glove finger's cloth along that hand finger until its tube reaches the fingertip.

    A rigid placement cannot fix these gloves: the authored pair's fingers are 22-91 mm short of this hand's and
    spaced differently, so every roll trades the back of the hand against the fingers (measured across the whole
    circle). This keeps the authored mesh and moves only the cloth that belongs to a finger:

      * a vertex belongs to the finger whose bone polyline is nearest, and only within 45 mm of it, so the palm,
        the cuff and the back of the hand are untouched;
      * the shift is ALONG the finger, never across it, so the tube cannot collapse onto the knuckle - that is
        what killed the conform experiments;
      * it fades to zero at the knuckle, so nothing tears at the web.

    Returns the moved points and a per-finger record for the report.
    """
    chains = []
    for side, prefix in (("L", "Left"), ("R", "Right")):
        for idx in range(1, 6):
            names = ["%sHandFinger%02d_%02d" % (prefix, idx, j) for j in (1, 2, 3)]
            pbs = [rig.pose.bones.get(n) for n in names]
            if any(pb is None for pb in pbs):
                continue
            path = [rig.matrix_world @ pb.head for pb in pbs] + [rig.matrix_world @ pbs[-1].tail]
            axis = (path[-1] - path[0])
            length = axis.length
            if length < 1e-6:
                continue
            chains.append({"side": side, "index": idx, "path": path, "axis": axis.normalized(),
                           "base": path[0], "tip": path[-1], "length": length,
                           "verts": [], "t": {}})
    if not chains:
        return points, {"ok": False, "reason": "no finger chains on the rig"}

    def polyline_distance(p, path):
        best = 9.9
        for a, b in zip(path[:-1], path[1:]):
            ab = b - a
            denom = ab.length_squared
            t = 0.0 if denom < 1e-12 else max(0.0, min(1.0, (p - a).dot(ab) / denom))
            best = min(best, (p - (a + ab * t)).length)
        return best

    for i, p in enumerate(points):
        best, bestd = None, 9.9
        for chain in chains:
            d = polyline_distance(p, chain["path"])
            if d < bestd:
                best, bestd = chain, d
        if best is None or bestd > 0.045:
            continue
        t = (p - best["base"]).dot(best["axis"]) / max(1e-6, best["length"])
        best["verts"].append((i, t))

    moved = list(points)
    info = {"ok": True, "fingers": []}
    for chain in chains:
        if len(chain["verts"]) < 6:
            continue
        gtip = max(((i, t) for i, t in chain["verts"]), key=lambda it: it[1])
        glove_tip = points[gtip[0]]
        reach = (chain["tip"] - glove_tip).dot(chain["axis"])
        if reach <= 0.002:
            info["fingers"].append({"finger": "%s%02d" % (chain["side"], chain["index"]),
                                    "verts": len(chain["verts"]), "shift": round(reach, 4)})
            continue
        for i, t in chain["verts"]:
            w = (t - 0.25) / 0.60
            w = 0.0 if w <= 0.0 else (1.0 if w >= 1.0 else w * w * (3.0 - 2.0 * w))
            if w <= 0.0:
                continue
            moved[i] = points[i] + chain["axis"] * (reach * w)
        info["fingers"].append({"finger": "%s%02d" % (chain["side"], chain["index"]),
                                "verts": len(chain["verts"]), "shift": round(reach, 4)})
    log("      glove fingers: %s"
        % ", ".join("%s %+.0f mm on %d v" % (f["finger"], f["shift"] * 1000.0, f["verts"])
                    for f in info["fingers"]))
    return moved, info


def route_sleeves(points, L, body_bvh=None, ramp=0.30, reach=0.0, wrap=0.0, wrap_clear=0.010):
    """Bend each sleeve onto its arm, lengthen it to the wrist, and WRAP it round the arm.

    `place_shirt` drops sleeves by weighting on proximity to the BODY's arm axis. That works when the garment's
    sleeve already lies near that axis - the white shirt's does - and fails when it points straight out sideways:
    the far end of a T-posed sleeve is nowhere near the diagonal arm axis, so its weight is ~0 and it never rotates.
    Measured on the SWAT armour, the sleeve tips stopped at |x| ~0.45 while the hands are at |x| ~0.62, and 50 of
    its 528 vertices sit beyond |x| 0.40, so most of the sleeve was outside the band that gets weighted.

    Here the weight comes from the GARMENT's own geometry instead. For each side, the cloth beyond the shoulder is
    the sleeve; the vector from its shoulder end to its far end is its axis; and every sleeve vertex is rotated
    about the shoulder joint by the rotation that maps that axis onto the body's arm axis, ramped along the sleeve
    so the shoulder end does not tear off the torso.

    `reach` > 0 additionally stretches the sleeve along the arm axis until its tip meets the wrist, which is what
    "a long shirt needs to flow to the hands" asks for. Skipped per side when the sleeve is too small to judge.
    """
    out = list(points)
    moved = 0
    report = []
    centre_x = L["centre_x"]
    shoulder = L["shoulder_half_width"]
    for sign, a, b in ((+1.0, L["left_arm"], L["left_hand"]), (-1.0, L["right_arm"], L["right_hand"])):
        arm_axis = (b - a).normalized()
        sleeve = [i for i, p in enumerate(points) if (p.x - centre_x) * sign > shoulder * 0.85]
        if len(sleeve) < 8:
            continue
        near = min(sleeve, key=lambda i: abs((points[i].x - centre_x) * sign))
        tip = max(sleeve, key=lambda i: (points[i] - points[near]).length)
        sleeve_axis = (points[tip] - points[near])
        if sleeve_axis.length < 1e-6:
            continue
        sleeve_axis.normalize()
        # ORIENT IT OUTWARD. Picking "nearest the torso" and "farthest from that" is not enough: when a shoulder
        # pad reaches further inboard than the sleeve's own tip, the two swap and the axis points INWARD - the
        # rotation then swings the whole sleeve in over the chest. Measured on the SWAT armour's right side: the
        # tip landed 0.076 m along a 0.554 m arm and the reach stretch came out at x7.3. The outward direction is
        # unambiguous, so the axis is flipped to agree with it.
        outward = Vector((sign, 0.0, 0.0))
        if sleeve_axis.dot(outward) < 0.0:
            sleeve_axis = -sleeve_axis
            near, tip = tip, near
        rot = sleeve_axis.rotation_difference(arm_axis)
        length = max(1e-6, (points[tip] - points[near]).length)
        # PIVOT ON THE ATTACHMENT RING, not the shoulder joint. The sleeve is sewn to the torso at the ring of
        # vertices nearest the body, and rotating about a joint that sits somewhere else swings the whole tube off
        # that ring - measured on the SWAT armour, the sleeves came away as two detached sausages hanging beside the
        # elbows. The ring's own centroid is the point that has to stay put.
        pivot = a                                   # the shoulder joint, used only if no ring can be found
        _ring = [i for i in sleeve if (points[i] - points[near]).length <= 0.06]
        if len(_ring) >= 3:
            pivot = sum((points[i] for i in _ring), Vector()) / len(_ring)
        rest = Quaternion((1.0, 0.0, 0.0, 0.0))
        # how far each sleeve vertex would have to swing, ramped so the shoulder end stays sewn to the torso
        for i in sleeve:
            t = min(1.0, max(0.0, (points[i] - points[near]).dot(sleeve_axis) / length))
            w = min(1.0, t / max(1e-6, ramp))
            w = w * w * (3.0 - 2.0 * w)
            q = rest.slerp(rot, w)
            rel = points[i] - pivot
            rel.rotate(q)
            out[i] = pivot + rel
            moved += 1
        # REACH MEASURED FROM THE SLEEVE'S OWN INBOARD END, not from the shoulder joint. The armour's shoulder sits
        # well inboard and above the body's shoulder joint, so the first version measured the tip as 0.076 m along a
        # 0.554 m arm and asked for a x7.3 stretch. What matters is only: how much sleeve is there (e0 -> e1), and
        # how much is needed to reach the wrist from e0.
        e0 = out[near]
        e1 = out[tip]
        have = (e1 - e0).dot(arm_axis)
        need = (b - e0).dot(arm_axis)
        tipd = (e1 - a).dot(arm_axis)
        scale = 1.0
        if reach > 0.0 and have > 1e-6 and need > have:
            scale = 1.0 + (need / have - 1.0) * reach
            # CAPPED. An inverted axis once produced x7.3 here, which turns a sleeve into a tent; a sleeve that
            # needs more than half again its length is not being fitted, it is being mis-measured.
            if scale > 1.5:
                log("      sleeve %s: reaching the wrist would need x%.2f, capped at x1.5"
                    % (("left" if sign > 0 else "right"), scale))
                scale = 1.5
            for i in sleeve:
                rel = out[i] - e0
                along = rel.dot(arm_axis)
                out[i] = e0 + rel + arm_axis * (along * (scale - 1.0))
        report.append((("left" if sign > 0 else "right"), len(sleeve), length, tipd, scale))

    for i, p in enumerate(out):
        pass
    if wrap > 0.0 and body_bvh is not None:
        # WRAP ROUND THE ARM. Bending a sleeve onto the arm axis only points it the right way; if the source sleeve
        # is a flat panel it stays a flat panel, hanging beside the arm with the body visible inside it - which is
        # exactly what the SWAT armour looked like after the bend alone. Setting each sleeve vertex's RADIAL
        # distance to the arm's own section plus a clearance turns the panel into a tube around the arm, keeping
        # each vertex's station and its angle, so the cloth is not scrambled.
        wrapped = 0
        for sign, a, b in ((+1.0, L["left_arm"], L["left_hand"]), (-1.0, L["right_arm"], L["right_hand"])):
            arm_axis = (b - a).normalized()
            helper = Vector((0.0, 0.0, 1.0)) if abs(arm_axis.z) < 0.9 else Vector((1.0, 0.0, 0.0))
            e1 = arm_axis.cross(helper).normalized()
            e2 = e1.cross(arm_axis).normalized()
            sleeve = [k for k, q in enumerate(out) if (q.x - L["centre_x"]) * sign > L["shoulder_half_width"] * 0.85]
            if len(sleeve) < 8:
                continue
            for k in sleeve:
                rel = out[k] - a
                t = rel.dot(arm_axis)
                if t <= 0.0:
                    continue
                perp = rel - arm_axis * t
                r = perp.length
                if r < 1e-6:
                    continue
                origin = a + arm_axis * t
                arm_r = 0.0
                for s in range(24):
                    ang = 2.0 * math.pi * s / 24.0
                    d = (e1 * math.cos(ang) + e2 * math.sin(ang)).normalized()
                    hit = body_bvh.ray_cast(origin, d, 0.30)
                    if hit[0] is not None and hit[3] > arm_r:
                        arm_r = hit[3]
                if arm_r <= 0.0:
                    continue
                target = arm_r + wrap_clear
                newr = r + (target - r) * wrap
                out[k] = origin + perp.normalized() * newr
                wrapped += 1
        report.append(("wrap", wrapped, 0.0, 0.0, 1.0))
    return out, report


def flip_about_z(points, L):
    """Turn a garment 180 degrees about its own vertical centre line."""
    e = extents(points)
    return rotate_z(points, 180.0, Vector(((e[0] + e[1]) / 2.0, (e[2] + e[3]) / 2.0, (e[4] + e[5]) / 2.0)))


PLACERS = {
    "White_Shirt": place_shirt,
    "Camo_Pants": place_pants,
    "Camo_Hat": place_headwear_cap,
    "Camo_boots": place_boots,
    "Backpack": place_backpack,
    # The SWAT set arrived authored in the same convention as the rest (longest dimension ~1, one UV layer, no
    # vertex groups), so four of the five reuse an existing strategy. Gloves have no equivalent and use their own.
    "Swat Armour": place_shirt,
    "Swat Pants": place_pants,
    "Swat Boots": place_boots,
    "Swat Helmet": place_headwear_helmet,
    "Swat_Gloves": place_gloves,
    # A SECOND GLOVE, registered here so the registry can be compared against the fit that must actually support
    # it - `--check` fails on an item the fit has no placer for. It shares `place_gloves` and nothing else: no
    # frozen `glove_place`, no stored field, so it exercises the default path end to end.
    "Fire_Mans_Gloves": place_gloves,
    # THE POLICE UNIFORM, added 2026-10-24. An imported shell in the same convention as everything else (longest
    # dimension ~1, one UV layer, no vertex groups), so each piece reuses the strategy its slot already has.
    "Police_Shirt": place_shirt,
    "Police_Pants": place_pants,
    "Police_Hat": place_headwear_cap,
    # HEADWEAR TEST SET, added 2026-10-24 so the two headwear placers are proven on more than one shape each: a fire
    # helmet (front shield + long tail brim) and a full-face police helmet on `headwear_helmet`, beside the SWAT control.
    "Fire_Man_Helmet": place_headwear_helmet,
    "Police_Helmet": place_headwear_helmet,
    # THE SIX 2026-10-25 IMPORTS (build 228's padded+cut sources). Imported shells in the same convention as
    # every other row here (longest dimension ~1, one UV layer, no vertex groups), so each reuses the strategy
    # its wardrobe slot already has: a shirt/singlet is `place_shirt`, legwear is `place_pants`.
    "Button_Up_Shirt": place_shirt,
    "Long_shirt": place_shirt,
    "Singlet_Shirt": place_shirt,
    "Denim_Shorts": place_pants,
    "Gym_Shorts": place_pants,
    "Leather_Pants": place_pants,
    # THE SIX JACKETS (builds 236 / 238 cut blends). A jacket is a Chest item - SLOT_DEFAULTS has no outer
    # layer - and its opening gate is `openings="jacket"`, so it shares the shirt placer exactly as the
    # shirts do. Registered here because `pipeline.py --check` fails on a registry row this fit cannot place
    # ("registry invents no extra items"); the sleeves themselves are unchanged until a row opts into
    # `sleeve_fit="arm"`.
    "Denim_Jacket": place_shirt,
    "Hi_Vis_Jacket": place_shirt,
    "High_Collared_Jacket": place_shirt,
    "Plaid_Jacket": place_shirt,
    "Brown_Leather_Jacket": place_shirt,
    "Fur_Rimmed_Jacket": place_shirt,
    # THE 12 REMAINING NEW GARMENTS (builds 234/235/236/238 cut sources). A glove pair takes the glove placer,
    # each footwear pair the boot placer, each trousers row the pants placer - the same strategy its wardrobe
    # slot already has. Registered because `pipeline.py --check` fails on a row this fit cannot place.
    "Black_Tactical_Gloves": place_gloves,
    "Brown_Leather_Gloves": place_gloves,
    "Boxing_Gloves": place_gloves,
    "Rubber_Gloves": place_gloves,
    "Surgical_Gloves": place_gloves,
    "Black_Canvas_Shoes": place_boots,
    "Black_Dress_Shoes": place_boots,
    "Black_Thongs": place_boots,
    "Red_Joggers": place_boots,
    "Brown_Cowboy_Boots": place_boots,
    "Hi_Vis_Pants": place_pants,
    "Suit_Pants": place_pants,
}

# Per-item SEATS for the `headwear_helmet` placer, keyed by source object name. The SWAT helmet is not a cap:
# its skirt has to close over the nape and its mask has to sit at the face, and the cap placer's "centre the
# crown, then search a lift" leaves it 4-6 cm forward/off the head. A seat is a rigid transform in the
# BODY'S HEAD FRAME (eye line + Head bone), so the same numbers reproduce on the male rig, which sits
# rotated ~90 degrees about the vertical relative to the female. Filled from `--spec` by `apply_spec`. The
# registry (`items.py`) gives every `headwear_helmet` row the SWAT seat by default, so a helmet arrives here
# with one unless its row opts out with an empty seat.
HEADWEAR_SEATS = {}
HEADWEAR_SEAT_KEYS = ("scale", "pitch_deg", "dx", "dy", "dz")

# Per-item AUTHORED FRONT for headwear: the source axis the face side points along. Declared in the registry because
# both geometric rules tried on the police cap were fooled by its raised, tilted crown - see `CAP_FRONT_AXES` in
# items.py. Required for `headwear_cap`; optional for `headwear_helmet`, where it replaces the "thin end" flip (the
# fire helmet's tall front shield is the same trap). Filled from `--spec` by `apply_spec`.
HEADWEAR_FRONTS = {}
HEADWEAR_FRONT_VECTORS = {"-Y": (0.0, -1.0), "+Y": (0.0, 1.0), "-X": (-1.0, 0.0), "+X": (1.0, 0.0)}


def apply_boot_fit(name, placer, fit):
    """Validate one row's `boot_fit` and put it on `PER_ITEM`; clear a previous run's values first.

    The fit is a long-lived process under the Blender panel, so a second spec must not inherit the first
    spec's boot values for the same garment. Every key is cleared, then the declared ones are set.
    """
    for key in BOOT_FIT_KEYS:
        PER_ITEM["boot_" + key].pop(name, None)
    if not fit:
        return
    if placer != "boots":
        raise SystemExit("%r declares boot_fit but its placer is %r; boot_fit only means anything on a boot"
                         % (name, placer))
    if not isinstance(fit, dict):
        raise SystemExit("%r has boot_fit %r; must be an object of %s"
                         % (name, fit, ", ".join(BOOT_FIT_KEYS)))
    unknown = sorted(set(fit) - set(BOOT_FIT_KEYS))
    if unknown:
        raise SystemExit("%r has unknown boot_fit keys %s; known are %s"
                         % (name, unknown, ", ".join(BOOT_FIT_KEYS)))
    for key, value in fit.items():
        if key in BOOT_FIT_BOOLS:
            if not isinstance(value, bool):
                raise SystemExit("%r boot_fit[%r] is %r; must be True or False" % (name, key, value))
        elif key in BOOT_FIT_CHOICES:
            if value not in BOOT_FIT_CHOICES[key]:
                raise SystemExit("%r boot_fit[%r] is %r; must be one of %s"
                                 % (name, key, value, ", ".join(repr(v) for v in BOOT_FIT_CHOICES[key])))
        elif key in BOOT_FIT_INTS:
            lo, hi = BOOT_FIT_INTS[key]
            if isinstance(value, bool) or not isinstance(value, int) or not lo <= value <= hi:
                raise SystemExit("%r boot_fit[%r] is %r; must be an integer in [%d, %d]"
                                 % (name, key, value, lo, hi))
        else:
            lo, hi = BOOT_FIT_NUMBERS[key]
            if isinstance(value, bool) or not isinstance(value, (int, float)) or not lo <= value <= hi:
                raise SystemExit("%r boot_fit[%r] is %r; must be a number in [%s, %s]"
                                 % (name, key, value, lo, hi))
        PER_ITEM["boot_" + key][name] = value


def _shell_clear_applies(name):
    """Does --shell-clear inside apply to this garment? Empty list means every garment, as it always did."""
    names = {n.strip() for n in opts.shell_clear_garments.split(",") if n.strip()}
    return not names or name in names

# How far a garment is ALLOWED to stand off the body surface, by design. A shirt, trouser or cap is a
# skin-tight shell and should read a few millimetres; a boot is a shell over a foot and reads 1-4 cm;
# a rucksack stands a hand's width behind the back. One shared threshold would either fail the pack or
# hide a garment floating off the body, so each garment declares its own.
ON_BODY_MEDIAN = {
    "White_Shirt": 0.050,
    "Camo_Pants": 0.050,
    "Camo_Hat": 0.050,
    "Camo_boots": 0.075,
    "Backpack": 0.320,
    # The SWAT set: body armour is a rigid plate shell over a padded torso so it reads further off than cloth;
    # trousers and gloves are skin-tight; boots and the helmet are hard shells with their own thickness.
    "Swat Armour": 0.120,
    "Swat Pants": 0.060,
    "Swat Boots": 0.090,
    "Swat Helmet": 0.060,
    "Swat_Gloves": 0.060,
    "Fire_Mans_Gloves": 0.060,
    # The police uniform is ordinary cloth: the same 50 mm the other shirts and trousers are allowed.
    "Police_Shirt": 0.050,
    "Police_Pants": 0.050,
    "Police_Hat": 0.050,
    # The headwear test set takes the Helmet slot default, the same 60 mm the SWAT helmet is held to.
    "Fire_Man_Helmet": 0.060,
    "Police_Helmet": 0.060,
    # The six 2026-10-25 imports are ordinary cloth over a body: the same 50 mm White_Shirt/Camo_Pants declare.
    "Button_Up_Shirt": 0.050,
    "Long_shirt": 0.050,
    "Singlet_Shirt": 0.050,
    "Denim_Shorts": 0.050,
    "Gym_Shorts": 0.050,
    "Leather_Pants": 0.050,
    # The six jackets are ordinary cloth over a body: the same 50 mm the shirts declare (the value the
    # registry gives each row via `median_allowed_m`), not an outerwear allowance - the row does not declare
    # a different number, and inventing one here would make the fit and the registry disagree.
    "Denim_Jacket": 0.050,
    "Hi_Vis_Jacket": 0.050,
    "High_Collared_Jacket": 0.050,
    "Plaid_Jacket": 0.050,
    "Brown_Leather_Jacket": 0.050,
    "Fur_Rimmed_Jacket": 0.050,
    # The 12 remaining new garments take their slot's own allowance, not a new one: the five gloves 0.060
    # (Swat_Gloves/Fire_Mans_Gloves), the five footwear pairs 0.075 (Feet shell), the two trousers 0.050.
    "Black_Tactical_Gloves": 0.060,
    "Brown_Leather_Gloves": 0.060,
    "Boxing_Gloves": 0.060,
    "Rubber_Gloves": 0.060,
    "Surgical_Gloves": 0.060,
    "Black_Canvas_Shoes": 0.075,
    "Black_Dress_Shoes": 0.075,
    "Black_Thongs": 0.075,
    "Red_Joggers": 0.075,
    "Brown_Cowboy_Boots": 0.075,
    "Hi_Vis_Pants": 0.050,
    "Suit_Pants": 0.050,
}
# Whatever the garment's design stand-off, SOME part of it must be close to the body, or it is not worn.
ON_BODY_NEAREST = 0.045

# How many checks `verify()` records per garment per body. Kept as one named number because the count is the
# gate: `gates.fit_expected_checks` re-derives it, and a colliding label silently replaces its twin, so a
# mismatch here is the only thing that catches a check that never ran. 8 -> 10 when orientation and
# face-level coverage were added. A Hands/Feet row also records ONE pair check per body, counted separately
# in `main` because it is per-slot rather than per-garment.
CHECKS_PER_GARMENT = 10

# THE TAIL, not the middle. The median stand-off is the one statistic that cannot see a rigid box: a jacket
# that is tight at collar, hem and cuffs has a small median by construction while it tents 8-16 cm off the
# chest and back. Measured on build94, the female read median 0.0394 (allowed 0.120) with a p95 of 0.1154 and a
# max of 0.1563 - the max is 30% OVER the declared allowance and the check printed OK. So p95 is held to the
# same allowance as the median, and max to twice it, which every healthy garment in the set already meets
# (boots p95 0.0529/max 0.0612 against 0.090; shirt p95 0.0198/max 0.0328 against 0.050).
ON_BODY_MAX_FACTOR = 2.0

# THE BODY THROUGH THE CLOTH. A garment face on this set spans 5-19 cm (measured: upper-back p90 110 mm, max
# 191 mm), so the body can sit OUTSIDE the cloth in the middle of a face whose three corners are all
# verifiably outside - which is why every per-vertex gate passes a garment the render shows skin through.
# This is measured at the face CENTRE, which is what the camera sees.
# Calibrated on the shipped set: build95 male 2.94% of faces (deepest 61 mm), female 2.04% (44 mm). A healthy
# garment should be under 1%, so that is the limit; the current armour fails it until its geometry is fixed,
# which is the point - "a fault that renders is only safe if it also refuses to pass".
CHORD_PCT_MAX = 1.0
# Chain-adopted gloves are the accepted chain's own result; measured 2.13 % on the Fire_Mans pair.
CHAIN_CHORD_PCT_MAX = 3.0
CHORD_DEPTH_MAX = 0.020
# A handful of near-degenerate islands have a signed volume of numerical noise, so "inside out" needs a floor.
# The island that carries a garment measures ~0.09 m3 either way; 0.1 L is far below that and far above noise.
FACING_VOLUME_TOL = 1e-4



def apply_spec(path):
    """Rebuild every per-garment decision from a registry spec, then refuse if anything did not land.

    WHY. Eleven decisions in this file are keyed on the garment's NAME and are spread over five dicts and four
    comma-list flags. A new item gets all eleven wrong at once, and silently: an absent PLACERS entry is a
    KeyError, but an absent ON_BODY_MEDIAN entry is a KeyError too, while `--conform-garments` simply does not
    mention it and `--shell-clear-garments` being EMPTY means *every* garment, so the same default both skips
    work and over-applies it. `items.py` holds one row per garment; this function is the only writer.

    Ownership is total, not additive: the four list flags are REPLACED, never merged, so a caller's
    `--conform-garments White_Shirt` cannot survive a spec that says conform=False, and an empty list for
    `--shell-clear-garments` cannot silently mean "all". Verified after the write, because the failure mode
    this exists to prevent is exactly "the value did not reach the dict".
    """
    import json

    placer_fns = {"shirt": place_shirt, "pants": place_pants,
                  "headwear_helmet": place_headwear_helmet, "headwear_cap": place_headwear_cap,
                  "boots": place_boots, "gloves": place_gloves, "backpack": place_backpack}
    with open(path, "r", encoding="utf-8") as handle:
        rows = json.load(handle)
    if isinstance(rows, dict):
        rows = [rows]
    if not rows:
        raise SystemExit("--spec %r holds no item rows" % path)

    names, conform, clear, rot, route, sleeve = [], [], [], [], [], []
    pads = []
    wraps = []
    ramps = []
    anchors = []
    pad_arcs = []
    pad_biases = []
    pad_starts = []
    pad_reaches = []
    chest_males = []
    chest_females = []
    busts = []
    bust_standoffs = []
    conforms = []
    chest_levels = []
    girths = []
    pit_conforms = []
    pit_standoffs = []
    pit_wedges = []
    pit_along = []
    pit_levels = []
    place_lifts = []
    size_froms = []
    sleeve_drops = []
    place_shift_ys = []
    place_shift_xs = []
    place_pitches = []
    deltoid_conforms = []
    seat_conforms = []
    pants_ankle_tapers = []
    cuff_anchors = []
    seat_standoffs = []
    seat_along = []
    seat_levels = []
    glove_conforms = []
    glove_registers = []
    glove_xforms = []
    glove_girths = []
    glove_thumbs = []
    glove_regirths = []
    glove_offsets = []
    glove_offset_flags = []
    glove_slides = []
    glove_register_knuckles = []
    glove_register_samples = []
    glove_register_gains = []
    glove_standoffs = []
    glove_max_moves = []
    glove_places = []
    glove_place_ls = []
    glove_place_rs = []
    glove_placers = []
    glove_roll_ls = []
    glove_roll_rs = []
    glove_snaps = []
    glove_fields = []
    deltoid_standoffs = []
    deltoid_along = []
    deltoid_levels = []
    lifts = []
    stretches = []
    hem_waists = []
    hem_blends = []
    hem_islands = []
    hem_bones = []
    collar_lifts = []
    collar_radii = []
    collar_dips = []
    for row in rows:
        name = row.get("source_object")
        if not name:
            raise SystemExit("spec row has no source_object: %r" % (row,))
        placer = row.get("placer")
        if placer not in placer_fns:
            raise SystemExit("%r names placer %r; this pipeline has %s"
                             % (name, placer, ", ".join(sorted(placer_fns))))
        # A PLACEMENT KNOB IS ONLY MEANINGFUL ON THE PLACER THAT READS IT. `place_shirt` applies all four;
        # `place_pants` applies only the lift (as the waist rise); the boot, backpack, glove and headwear placers
        # read none. A row carrying one of these looks tuned and is not - the value reaches `PER_ITEM`, so the
        # did-it-land check confirms a number the mesh never saw - so refuse it here, the way `apply_boot_fit`
        # refuses a `boot_fit` on a non-boot placer.
        for key, honouring in (("place_lift_m", ("shirt", "pants")),
                               ("place_shift_y_m", ("shirt",)),
                               ("place_shift_x_m", ("shirt",)),
                               ("place_pitch_deg", ("shirt",))):
            if row.get(key) is not None and placer not in honouring:
                raise SystemExit("%r has placer %r, which never reads %s - only %s honours it"
                                 % (name, placer, key, " / ".join(honouring)))
        if row.get("acceptance") not in ("cloth", "shell"):
            raise SystemExit("%r has acceptance %r; must be 'cloth' or 'shell'"
                             % (name, row.get("acceptance")))
        standoff = row.get("median_allowed_m")
        if not isinstance(standoff, (int, float)) or standoff <= 0.0:
            raise SystemExit("%r has median_allowed_m %r; must be positive metres" % (name, standoff))
        # Two answers to one question. A row that asks for both would skip the drop AND route the sleeve,
        # i.e. run one method's absence and the other method's predecessor, which is neither.
        if row.get("sleeve_fit") and row.get("route_sleeves"):
            raise SystemExit("%r sets both sleeve_fit and route_sleeves; they are alternative methods, pick one"
                             % name)
        names.append(name)

        # RENAMED, NOT ALIASED: a spec still carrying `hat_seat` was written by an older registry, and reading it
        # under the new name would apply a seat nobody declared. Refuse it so the stale spec is regenerated.
        if "hat_seat" in row:
            raise SystemExit("%r carries `hat_seat`, which is now `headwear_seat` - regenerate the spec from items.py"
                             % name)
        seat = row.get("headwear_seat")
        if seat:
            if not isinstance(seat, dict):
                raise SystemExit("%r has headwear_seat %r; must be an object of %s"
                                 % (name, seat, ", ".join(HEADWEAR_SEAT_KEYS)))
            unknown = sorted(set(seat) - set(HEADWEAR_SEAT_KEYS))
            if unknown:
                raise SystemExit("%r has unknown headwear_seat keys %s; known are %s"
                                 % (name, unknown, ", ".join(HEADWEAR_SEAT_KEYS)))
            for key, value in seat.items():
                if not isinstance(value, (int, float)) or isinstance(value, bool):
                    raise SystemExit("%r headwear_seat[%r] is %r; must be a number" % (name, key, value))
            HEADWEAR_SEATS[name] = {key: float(value) for key, value in seat.items()}
        else:
            HEADWEAR_SEATS.pop(name, None)
        front = row.get("front_axis")
        if placer == "headwear_cap" and front not in HEADWEAR_FRONT_VECTORS:
            raise SystemExit("%r uses headwear_cap with front_axis %r; must be one of %s"
                             % (name, front, ", ".join(HEADWEAR_FRONT_VECTORS)))
        if front is not None and front not in HEADWEAR_FRONT_VECTORS:
            raise SystemExit("%r has front_axis %r; must be one of %s"
                             % (name, front, ", ".join(HEADWEAR_FRONT_VECTORS)))
        if front is not None:
            HEADWEAR_FRONTS[name] = front
        else:
            HEADWEAR_FRONTS.pop(name, None)

        # Boot values are stored per item, then applied by `apply_item_options` before the placer runs.
        # Clearing first is what makes a second spec in the same process honest.
        apply_boot_fit(name, placer, row.get("boot_fit"))
        # The glove's roll is a property of the ITEM, because it is a property of how the pair was authored:
        # `rotation_difference` is the minimal rotation between the glove's cuff->tip axis and the arm, which
        # leaves the roll arbitrary. Measured by rendering the whole circle on this pair (builds 74-76): 0 deg
        # and +/-135/180 leak skin through the shell, and +45 deg is the only value clean on both hands. The
        # `--glove-roll` flag stays as the override and the default remains 0 for any other glove.
        if row.get("glove_roll") is not None:
            PER_ITEM["glove_roll"][name] = float(row["glove_roll"])

        PLACERS[name] = placer_fns[placer]
        ON_BODY_MEDIAN[name] = float(standoff)
        if row.get("set_name"):
            ITEM_SETS[name] = row["set_name"]
        (CRADLE_GARMENTS.add if row["acceptance"] == "cloth" else CRADLE_GARMENTS.discard)(name)
        (SHAPED_GARMENTS.add if row.get("shaped") else SHAPED_GARMENTS.discard)(name)
        (PANTS_GARMENTS.add if row.get("pants") else PANTS_GARMENTS.discard)(name)
        (BOOT_ANKLE_GARMENTS.add if row.get("boot_ankle_clear") else BOOT_ANKLE_GARMENTS.discard)(name)
        (BOOT_SHAFT_SOURCE_GARMENTS.add if row.get("boot_shaft_from_trousers")
         else BOOT_SHAFT_SOURCE_GARMENTS.discard)(name)
        if row.get("trouser_cuff_anchor"):
            CUFF_ANCHOR_GARMENTS[name] = str(row["trouser_cuff_anchor"])
        else:
            CUFF_ANCHOR_GARMENTS.pop(name, None)
        (SLEEVE_LANDMARK_GARMENTS.add if row.get("sleeve_fit") in ("landmarks", "rigid")
         else SLEEVE_LANDMARK_GARMENTS.discard)(name)
        (SLEEVE_RIGID_GARMENTS.add if row.get("sleeve_fit") == "rigid"
         else SLEEVE_RIGID_GARMENTS.discard)(name)
        (SLEEVE_KEEP_GARMENTS.add if row.get("sleeve_fit") == "keep"
         else SLEEVE_KEEP_GARMENTS.discard)(name)
        (SLEEVE_ARM_GARMENTS.add if row.get("sleeve_fit") == "arm"
         else SLEEVE_ARM_GARMENTS.discard)(name)
        (SLEEVE_JACKET_GARMENTS.add if row.get("sleeve_fit") == "jacket"
         else SLEEVE_JACKET_GARMENTS.discard)(name)
        if row.get("jacket_ring_map"):
            JACKET_RING_MAP[name] = row["jacket_ring_map"]
        else:
            JACKET_RING_MAP.pop(name, None)
        (JACKET_POINT_CLEAR.add if row.get("jacket_point_clear") == "normal"
         else JACKET_POINT_CLEAR.discard)(name)
        (BODY_BUILT_GARMENTS.add if row.get("body_built") else BODY_BUILT_GARMENTS.discard)(name)
        (GLOVE_FINGER_GARMENTS.add if row.get("glove_fingers")
         else GLOVE_FINGER_GARMENTS.discard)(name)
        (GLOVE_SWAP_GARMENTS.add if row.get("glove_swap") else GLOVE_SWAP_GARMENTS.discard)(name)
        _reflect = str(row.get("glove_reflect") or "").upper()
        if _reflect in ("LR", "RL"):
            _reflect = ("L", "R")
        elif _reflect in ("L", "R"):
            _reflect = (_reflect,)
        else:
            _reflect = ()
        if _reflect:
            GLOVE_REFLECT[name] = _reflect
        else:
            GLOVE_REFLECT.pop(name, None)
        if row.get("conform"):
            conform.append(name)
        if row.get("shell_clear"):
            clear.append(name)
        if row.get("rotate_z"):
            rot.append(name)
        if row.get("route_sleeves"):
            route.append(name)
        if row.get("sleeve_fit"):
            sleeve.append(name)
        if row.get("shoulder_pad"):
            pads.append(name)
        if row.get("shoulder_pad_arc") is not None:
            pad_arcs.append((name, float(row["shoulder_pad_arc"])))
        if row.get("shoulder_pad_bias") is not None:
            pad_biases.append((name, float(row["shoulder_pad_bias"])))
        if row.get("shoulder_pad_start_m") is not None:
            pad_starts.append((name, float(row["shoulder_pad_start_m"])))
        if row.get("shoulder_pad_reach_m") is not None:
            pad_reaches.append((name, float(row["shoulder_pad_reach_m"])))
        if row.get("chest_volume_m") is not None:
            chest_males.append((name, float(row["chest_volume_m"])))
        if row.get("chest_volume_f") is not None:
            chest_females.append((name, float(row["chest_volume_f"])))
        if row.get("bust_pad"):
            busts.append((name, True))
        if row.get("bust_pad_standoff") is not None:
            bust_standoffs.append((name, float(row["bust_pad_standoff"])))
        if row.get("chest_conform"):
            conforms.append((name, True))
        if row.get("chest_levels") is not None:
            chest_levels.append((name, int(row["chest_levels"])))
        if row.get("torso_girth"):
            girths.append((name, True))
        if row.get("pit_conform"):
            pit_conforms.append((name, True))
        if row.get("pit_standoff") is not None:
            pit_standoffs.append((name, float(row["pit_standoff"])))
        if row.get("pit_wedge") is not None:
            pit_wedges.append((name, float(row["pit_wedge"])))
        if row.get("pit_along"):
            pit_along.append((name, str(row["pit_along"])))
        if row.get("pit_levels") is not None:
            pit_levels.append((name, int(row["pit_levels"])))
        if row.get("place_lift_m") is not None:
            place_lifts.append((name, float(row["place_lift_m"])))
        if row.get("size_from"):
            if row["size_from"] != "openings":
                raise SystemExit("%r has size_from %r; the only sizing mode is 'openings'"
                                 % (name, row["size_from"]))
            size_froms.append((name, str(row["size_from"])))
        if row.get("sleeve_drop_measured"):
            if row["sleeve_drop_measured"] not in ("off", "centre", "normal"):
                raise SystemExit("%r has sleeve_drop_measured %r; must be 'off', 'centre', 'normal' or absent"
                                 % (name, row["sleeve_drop_measured"]))
            sleeve_drops.append((name, str(row["sleeve_drop_measured"])))
        if row.get("place_shift_y_m") is not None:
            place_shift_ys.append((name, float(row["place_shift_y_m"])))
        if row.get("place_shift_x_m") is not None:
            place_shift_xs.append((name, float(row["place_shift_x_m"])))
        if row.get("place_pitch_deg") is not None:
            place_pitches.append((name, float(row["place_pitch_deg"])))
        if row.get("deltoid_conform"):
            deltoid_conforms.append((name, True))
        if row.get("deltoid_standoff") is not None:
            deltoid_standoffs.append((name, float(row["deltoid_standoff"])))
        if row.get("deltoid_along"):
            deltoid_along.append((name, str(row["deltoid_along"])))
        if row.get("deltoid_levels") is not None:
            deltoid_levels.append((name, int(row["deltoid_levels"])))
        if row.get("seat_conform"):
            seat_conforms.append((name, True))
        if row.get("seat_standoff") is not None:
            seat_standoffs.append((name, float(row["seat_standoff"])))
        if row.get("seat_along"):
            seat_along.append((name, str(row["seat_along"])))
        if row.get("seat_levels") is not None:
            seat_levels.append((name, int(row["seat_levels"])))
        if row.get("pants_ankle_taper") is not None:
            pants_ankle_tapers.append((name, float(row["pants_ankle_taper"])))
        if row.get("trouser_cuff_anchor"):
            cuff_anchors.append((name, str(row["trouser_cuff_anchor"])))
        if row.get("glove_conform"):
            glove_conforms.append((name, True))
        if row.get("glove_register"):
            glove_registers.append((name, True))
        if row.get("glove_xform"):
            glove_xforms.append((name, str(row["glove_xform"])))
        if row.get("glove_girth") is not None:
            glove_girths.append((name, float(row["glove_girth"])))
        if row.get("glove_thumb"):
            glove_thumbs.append((name, True))
        if row.get("glove_regirth"):
            glove_regirths.append((name, True))
        if row.get("glove_offset"):
            glove_offset_flags.append((name, True))
            glove_offsets.append((name, float(row.get("glove_offset_mm") or 0.0) or 1.8))
        if row.get("glove_slide"):
            glove_slides.append((name, True))
        for key, sink in (("glove_register_knuckle", glove_register_knuckles),
                          ("glove_register_sample", glove_register_samples),
                          ("glove_register_gain", glove_register_gains)):
            if row.get(key) is not None:
                sink.append((name, float(row[key])))
        for key, sink in (("glove_standoff", glove_standoffs), ("glove_max_move", glove_max_moves),
                          ("glove_place", glove_places), ("glove_snap", glove_snaps),
                          ("glove_field", glove_fields),
                          ("glove_place_l", glove_place_ls), ("glove_place_r", glove_place_rs),
                          ("glove_roll_l", glove_roll_ls), ("glove_roll_r", glove_roll_rs),
                          ("glove_placer", glove_placers)):
            if row.get(key):
                sink.append((name, row[key] if key in ("glove_place", "glove_snap", "glove_field",
                                                       "glove_place_l", "glove_place_r", "glove_placer")
                             else float(row[key])))
        if row.get("sleeve_wrap") is not None:
            wraps.append((name, float(row["sleeve_wrap"])))
        if row.get("sleeve_ramp_m") is not None:
            ramps.append((name, float(row["sleeve_ramp_m"])))
        if row.get("sleeve_anchor"):
            anchors.append((name, row["sleeve_anchor"]))
        if row.get("hem_lift_m"):
            lifts.append((name, float(row["hem_lift_m"])))
        if row.get("hem_to_waist"):
            hem_waists.append((name, float(row["hem_to_waist"])))
        if row.get("hem_blend_below"):
            hem_blends.append((name, float(row["hem_blend_below"])))
        if row.get("hem_island"):
            hem_islands.append((name, True))
        # GARMENT LENGTH IS A PER-ITEM VALUE, like the hem lift: it was a command-line flag only, which meant a row
        # could not record that its garment is authored short. It scales length about the collar (shirt) or the
        # waist (trousers) and leaves every width alone.
        if row.get("garment_stretch_z") is not None:
            stretches.append((name, float(row["garment_stretch_z"])))
        if row.get("torso_hem_bone"):
            hem_bones.append((name, row["torso_hem_bone"]))
        for key, sink in (("collar_lift_m", collar_lifts), ("collar_radius_m", collar_radii),
                          ("collar_dip_m", collar_dips)):
            if row.get(key):
                sink.append((name, float(row[key])))

    opts.garments = ",".join(names)
    opts.conform_garments = ",".join(conform)
    opts.shell_clear_garments = ",".join(clear)
    opts.shoulder_pad_garments = ",".join(pads)
    opts.rotate_z_garments = ",".join(rot)
    opts.route_sleeves_garments = ",".join(route)
    opts.sleeve_fit_garments = ",".join(sleeve)
    # A MEASURED PER-ITEM VALUE, carried here so the result is reproducible from the registry alone. A number
    # passed on the command line is not evidence: it is not in the row, so the next run that forgets it silently
    # fits a different garment.
    #
    # PER ITEM, NOT PER RUN. These used to be collapsed into one `opts` value with a refusal when two rows
    # disagreed, which looked safe and was not: the collapse could not fire on a single item, so every
    # single-item run passed, while a five-item run applied the armour's `torso_hem_bone` to the PANTS
    # (z 0.0835 -> 1.0732, scale 0.273) and its `collar_lift_m` to the HELMET (+9.9 cm). `apply_item_options`
    # now sets `opts` from the row of the garment being built.
    for rows_seen, dest in ((wraps, "sleeve_wrap"), (ramps, "sleeve_ramp_m"), (anchors, "sleeve_anchor"),
                            (pad_arcs, "shoulder_pad_arc"), (pad_biases, "shoulder_pad_bias"),
                            (pad_starts, "shoulder_pad_start_m"), (pad_reaches, "shoulder_pad_reach_m"),
                            (chest_males, "chest_volume_m"), (chest_females, "chest_volume_f"),
                            (busts, "bust_pad"), (bust_standoffs, "bust_pad_standoff"),
                            (conforms, "chest_conform"), (chest_levels, "chest_levels"), (girths, "torso_girth"),
                            (pit_conforms, "pit_conform"), (pit_standoffs, "pit_standoff"),
                            (pit_wedges, "pit_wedge"), (pit_along, "pit_along"), (pit_levels, "pit_levels"),
                            (place_lifts, "place_lift_m"), (place_shift_ys, "place_shift_y_m"),
                            (size_froms, "size_from"), (sleeve_drops, "sleeve_drop_measured"),
                            (place_shift_xs, "place_shift_x_m"), (place_pitches, "place_pitch_deg"),
                            (deltoid_conforms, "deltoid_conform"), (deltoid_standoffs, "deltoid_standoff"),
                            (deltoid_along, "deltoid_along"), (deltoid_levels, "deltoid_levels"),
                            (seat_conforms, "seat_conform"), (seat_standoffs, "seat_standoff"),
                            (seat_along, "seat_along"), (seat_levels, "seat_levels"),
                            (pants_ankle_tapers, "pants_ankle_taper"),
                            (cuff_anchors, "trouser_cuff_anchor"),
                            (glove_conforms, "glove_conform"),
                            (glove_registers, "glove_register"),
                            (glove_xforms, "glove_xform"),
                            (glove_girths, "glove_girth"),
                            (glove_thumbs, "glove_thumb"),
                            (glove_regirths, "glove_regirth"),
                            (glove_offsets, "glove_offset_mm"),
                            (glove_offset_flags, "glove_offset"),
                            (glove_slides, "glove_slide"),
                            (glove_register_knuckles, "glove_register_knuckle"),
                            (glove_register_samples, "glove_register_sample"),
                            (glove_register_gains, "glove_register_gain"),
                            (glove_standoffs, "glove_standoff"), (glove_max_moves, "glove_max_move"),
                            (glove_places, "glove_place"), (glove_snaps, "glove_snap"),
                            (glove_fields, "glove_field"),
                            (glove_place_ls, "glove_place_l"), (glove_place_rs, "glove_place_r"),
                            (glove_placers, "glove_placer"),
                            (glove_roll_ls, "glove_roll_l"), (glove_roll_rs, "glove_roll_r"),
                            (lifts, "hem_lift"), (hem_waists, "hem_to_waist"), (hem_blends, "hem_blend_below"),
                            (hem_islands, "hem_island"),
                            (stretches, "garment_stretch_z"),
                            (hem_bones, "torso_hem_bone"),
                            (collar_lifts, "collar_lift"), (collar_radii, "collar_radius_m"),
                            (collar_dips, "collar_dip_m")):
        for name, value in rows_seen:
            PER_ITEM[dest][name] = value
    # A run whose every row agrees still needs the value on `opts` itself, because `apply_item_options` falls
    # back to the command-line default for a row that does not declare it, and a hand-built spec may name a
    # garment the registry does not know.
    for dest in PER_ITEM_OPTS:
        values = sorted(set(PER_ITEM[dest].values()))
        if len(values) == 1:
            setattr(opts, dest, values[0])
    # `--shell-clear inside` with an empty garment list means EVERY garment, so an item that asked for nothing
    # would still be cleared. The mode flag therefore follows the rows rather than the caller.
    opts.shell_clear = "inside" if clear else "none"

    log()
    log("spec    : %s  (%d item%s)" % (path, len(names), "" if len(names) == 1 else "s"))
    for row, name in zip(rows, names):
        log("  %-12s %-9s placer=%-8s %-5s stand-off %.3f m  %s%s"
            % (name, row.get("slot", "?"), row["placer"], row["acceptance"],
               float(row["median_allowed_m"]),
               " ".join(k for k in ("conform", "shell-clear", "rotate-z", "route-sleeves", "sleeve-fit")
                        if row.get(k)) or "-",
               ("  sleeve-wrap %.2f" % float(row["sleeve_wrap"]))
               if row.get("sleeve_wrap") is not None else ""))
        if row.get("boot_fit"):
            log("      boot-fit %s: %s" % (name, ", ".join("%s=%s" % (key, value)
                                                           for key, value in sorted(row["boot_fit"].items()))))

    # Verified, not assumed: every one of the eleven must now agree with the rows.
    problems = []
    for row, name in zip(rows, names):
        if ON_BODY_MEDIAN.get(name) != float(row["median_allowed_m"]):
            problems.append("%s stand-off" % name)
        if (name in CRADLE_GARMENTS) != (row["acceptance"] == "cloth"):
            problems.append("%s acceptance" % name)
        if (name in SHAPED_GARMENTS) != bool(row.get("shaped")):
            problems.append("%s shaped" % name)
        if (name in PANTS_GARMENTS) != bool(row.get("pants")):
            problems.append("%s pants" % name)
        if (name in BOOT_ANKLE_GARMENTS) != bool(row.get("boot_ankle_clear")):
            problems.append("%s boot-ankle-clear" % name)
        if (name in BOOT_SHAFT_SOURCE_GARMENTS) != bool(row.get("boot_shaft_from_trousers")):
            problems.append("%s boot-shaft-from-trousers" % name)
        if CUFF_ANCHOR_GARMENTS.get(name, "") != str(row.get("trouser_cuff_anchor") or ""):
            problems.append("%s trouser-cuff-anchor" % name)
        if (name in SLEEVE_LANDMARK_GARMENTS) != (row.get("sleeve_fit") in ("landmarks", "rigid")):
            problems.append("%s sleeve-fit" % name)
        if (name in SLEEVE_RIGID_GARMENTS) != (row.get("sleeve_fit") == "rigid"):
            problems.append("%s sleeve-rigid" % name)
        if (name in SLEEVE_KEEP_GARMENTS) != (row.get("sleeve_fit") == "keep"):
            problems.append("%s sleeve-keep" % name)
        if (name in SLEEVE_ARM_GARMENTS) != (row.get("sleeve_fit") == "arm"):
            problems.append("%s sleeve-arm" % name)
        if (name in SLEEVE_JACKET_GARMENTS) != (row.get("sleeve_fit") == "jacket"):
            problems.append("%s sleeve-jacket" % name)
        if row.get("sleeve_fit") == "jacket" and row.get("openings") != "jacket":
            problems.append("%s sleeve-jacket openings" % name)
        if (name in BODY_BUILT_GARMENTS) != bool(row.get("body_built")):
            problems.append("%s body-built" % name)
        if row.get("sleeve_fit") and row.get("route_sleeves"):
            problems.append("%s sleeve-fit vs route-sleeves" % name)
        for key, value in (row.get("boot_fit") or {}).items():
            if PER_ITEM["boot_" + key].get(name) != value:
                problems.append("%s boot-fit.%s" % (name, key))
    if problems:
        raise SystemExit("spec did not take effect for: %s" % ", ".join(problems))
    return names


# Bones posed one at a time to prove a garment follows its rig. No single bone drives all five garments
# (a LeftArm rotation moves nothing on trousers, and that is correct), so each garment is credited with
# the bone that moves it most.
POSE_BONES = ("LeftArm", "LeftUpLeg", "LowerBack", "Head")


# ----------------------------------------------------------------------------- weights


def clear_penetration(points, bvh, standoff, limit=0.12):
    """Push every garment vertex that is closer than `standoff` out to the stand-off shell.

    Not just the ones that are INSIDE. This asset pack is very coarse - 438 polys for a T-shirt, 484 for
    a pair of trousers - so a garment triangle easily spans 6-10 cm, and the body then shows through the
    MIDDLE of a triangle whose corners are all verifiably outside. The first version of this pass pushed
    only inside-vertices and the render showed pink patches streaking across the chest and both legs.
    Holding every vertex at a stand-off is what gives the coarse facets room to span body curvature.

    It is still local, not a global inflate: a vertex already standing clear is never moved, so a hat
    brim or a rucksack's far side keeps its authored shape.
    """
    out = []
    moved = 0
    worst = 0.0
    skipped = 0
    for p in points:
        loc, nor, index, dist = bvh.find_nearest(p, 0.60)
        if loc is None or nor is None:
            out.append(p)
            continue
        if (p - loc).dot(nor) < standoff:
            delta = (loc + nor * standoff) - p
            if delta.length <= limit:
                out.append(p + delta)
                moved += 1
                worst = max(worst, delta.length)
                continue
            skipped += 1
        out.append(p)
    return out, {"moved": moved, "worst": worst, "skipped": skipped}


# The chest band, measured DOWN FROM THE NECK so it lands on the same anatomy on both rigs (the two bodies
# are 4.4 cm apart at the lower back). TOP is the lower edge of the collar.
CHEST_TOP_M = 0.10
CHEST_DROP_M = 0.34


def conform_chest(points, tris, source_obj, L, bvh, extra_male, extra_female, standoff=0.0,
                  uvs_in=None, levels=1, say=None):
    """Make the EXISTING chest panel follow the body - subdivide it first so it can.

    WHY THIS REPLACES A PATCH. `expand_chest` already places every chest vertex on the body's own surface plus an
    offset, so the geometry it produces is already a statement about the breast line. It still read as a slab, and
    the reason is not the target but the MESH: this panel carries about 65 vertices in the chest band, so a face
    spans roughly 90 mm - as wide as a breast - and a flat quad cannot carry a curve however its corners are
    placed. The body already has the shape; the cloth simply has nowhere to put it.

    So the band is subdivided first and then conformed, which is the same idea `insert_gusset` uses on the crotch
    and for the same reason. Doing it THIS way rather than as a separate island (which is what `bust_pad.py`
    builds) keeps one surface: the camo carries through by UV interpolation instead of by a nearest-vertex guess,
    there is no patch rim to hide, and the weights are the panel's own.

    THE SUBDIVISION IS LIMITED TO THE BAND. Only faces whose centroid is inside it are split, so the collar, the
    sleeves, the pouches and the rest of the plate keep their authored density - refining the whole garment is
    what produced slivers that the stretch cap folded into shards.

    `extra` is per BODY: the male chest gets a little depth over the pecs, the female bust gets more, and both get
    the body's own shape because the target is `nearest surface + normal * offset`.
    """
    import bmesh

    tag = body_tag(L)
    extra = extra_female if tag == "F" else extra_male
    neck = L.get("neck")
    if neck is None or extra <= 0.0:
        return points, tris, uvs_in, {"moved": 0, "added": 0, "why": "off"}
    centre_x = L.get("centre_x", 0.0)
    half = float(L.get("shoulder_half_width") or 0.20) * 0.85
    z_lo, z_hi = neck.z - CHEST_DROP_M, neck.z - CHEST_TOP_M
    y_front = L.get("y_mid")

    def weight_of(p):
        if p.z < z_lo or p.z > z_hi or abs(p.x - centre_x) > half:
            return 0.0
        if y_front is not None and p.y > y_front:
            return 0.0
        wz = min(1.0, (p.z - z_lo) / 0.06, (z_hi - p.z) / 0.06)
        wx = min(1.0, (half - abs(p.x - centre_x)) / 0.06)
        w = max(0.0, min(wz, wx))
        return w * w * (3.0 - 2.0 * w)

    bm = bmesh.new()
    uv_layer = None
    verts = [bm.verts.new(p) for p in points]
    bm.verts.ensure_lookup_table()
    uv_layer = bm.loops.layers.uv.new("UVMap")
    flat = 0
    carried = uvs_in is not None and len(uvs_in) == sum(len(face) for face in tris)
    for tri in tris:
        try:
            face = bm.faces.new([verts[i] for i in tri])
        except ValueError:
            flat += len(tri)
            continue
        if carried:
            for loop in face.loops:
                uv = uvs_in[flat]
                loop[uv_layer].uv = (uv[0], uv[1])
                flat += 1
    if not carried:
        uv_layer = None
        bm.free()
        bm = bmesh.new()
        verts = [bm.verts.new(p) for p in points]
        bm.verts.ensure_lookup_table()
        for tri in tris:
            try:
                bm.faces.new([verts[i] for i in tri])
            except ValueError:
                continue
    bm.faces.ensure_lookup_table()

    band_faces = [face for face in bm.faces
                  if weight_of(sum((v.co for v in face.verts), Vector()) / len(face.verts)) > 0.02]
    before = len(bm.verts)
    if band_faces and levels > 0:
        edges = set()
        for face in band_faces:
            for edge in face.edges:
                edges.add(edge)
        bmesh.ops.subdivide_edges(bm, edges=list(edges), cuts=levels, use_grid_fill=True)
        bm.verts.ensure_lookup_table()
        bm.faces.ensure_lookup_table()

    moved = 0
    worst = 0.0
    for vertex in bm.verts:
        w = weight_of(vertex.co)
        if w <= 1e-4:
            continue
        loc, nor, _index, _dist = bvh.find_nearest(vertex.co, 0.60)
        if loc is None or nor is None:
            continue
        target = loc + nor.normalized() * (standoff + extra)
        delta = (target - vertex.co) * w
        vertex.co = vertex.co + delta
        moved += 1
        worst = max(worst, delta.length)

    bm.verts.index_update()
    bm.faces.index_update()
    out_points = [Vector(v.co) for v in bm.verts]
    out_tris = [tuple(v.index for v in f.verts) for f in bm.faces]
    out_uvs = None
    if uv_layer is not None:
        out_uvs = []
        for f in bm.faces:
            for loop in f.loops:
                uv = loop[uv_layer].uv
                out_uvs.append((uv.x, uv.y))
    bm.free()
    if say is not None:
        say("      chest conform (%s): band %d face(s) refined (%d -> %d verts), %d vert(s) moved onto the body "
            "+%.4f m, worst %.4f m" % (tag or "?", len(band_faces), before, len(out_points), moved, extra, worst))
    return out_points, out_tris, out_uvs, {"moved": moved, "added": len(out_points) - len(points),
                                           "band_faces": len(band_faces), "worst": worst, "tag": tag}


# The body's own torso plan radius the garment was authored around: the MALE's, measured on the assembled blend
# over the band the fit itself uses (mean 0.1910 m measured over z 1.30..1.55, 0.1856 m over the wider
# collar-to-waist band - the fit's number is the one that makes the male land on exactly 1.000). The female
# measures 0.1578 m over that band, so
# she is 19% narrower in circumference while she is 0.08% TALLER than him).
AUTHORED_TORSO_RADIUS = 0.1856
# The smallest share of the authored circumference the fit may shrink to. Below this a vest stops reading as armour.
MIN_GIRTH = 0.72


def scale_torso_girth(points, body_verts, L, authored_radius=AUTHORED_TORSO_RADIUS,
                      min_gain=MIN_GIRTH, say=None):
    """Match the torso's CIRCUMFERENCE to the body, not just its height.

    WHY THIS IS THE MISSING HALF OF THE FIT. `place_shirt` adapts the garment to a body with ONE uniform scale and
    takes it from the collar-to-hem HEIGHT. Height is the one dimension the two UMA rigs share - 1.9913 m male
    against 1.9928 m female - so that scale barely moves (0.9309 -> 0.8774) while the female is 19% narrower
    around the torso and 13% thinner in the arm. A garment authored around the male therefore keeps his
    circumference on her, which is the air visible in the viewport: measured median stand-off 0.0394 m on the
    female against 0.0214 m on the male, for the same mesh.

    THE SCALE IS A SIMILARITY IN PLAN about the spine. x and y scale together and z is untouched, so the vest
    keeps its proportions and its height, and the pouches keep their size relative to each other; nothing is
    re-derived. `gain` is the body's own measured plan radius over the authored reference, so the MALE LANDS ON
    1.0 by construction and his approved fit cannot move - the same discipline as the sleeve cross-section.

    Weighted to zero towards the arms (|x| inside the shoulder half-width) and at the band's top and bottom, so the
    collars, cuffs and hem are not dragged inward with the ribcage.
    """
    tag = body_tag(L)
    neck = L.get("neck")
    if neck is None or not body_verts:
        return points, {"gain": 1.0, "moved": 0, "why": "no reference"}
    z_lo, z_hi = neck.z - 0.55, neck.z - 0.08
    slab = [p for p in body_verts if z_lo <= p.z <= z_hi]
    if len(slab) < 24:
        return points, {"gain": 1.0, "moved": 0, "why": "band too sparse"}
    centre = Vector((sum(p.x for p in slab) / len(slab), sum(p.y for p in slab) / len(slab), 0.0))
    half = float(L.get("shoulder_half_width") or 0.20)
    band = [p for p in slab if abs(p.x - centre.x) < half]
    if len(band) < 16:
        return points, {"gain": 1.0, "moved": 0, "why": "torso band too sparse"}
    body_r = sum(Vector((p.x - centre.x, p.y - centre.y, 0.0)).length for p in band) / len(band)
    gain = max(min_gain, min(1.0, body_r / max(1e-6, authored_radius)))
    if gain >= 0.999:
        return points, {"gain": 1.0, "moved": 0, "body_r": body_r}
    out = list(points)
    moved = 0
    worst = 0.0
    for i, p in enumerate(points):
        wx = min(1.0, (half * 0.98 - abs(p.x - centre.x)) / 0.08)
        wz = min(1.0, (p.z - z_lo) / 0.08, (z_hi - p.z) / 0.08)
        w = max(0.0, min(wx, wz))
        w = w * w * (3.0 - 2.0 * w)
        if w <= 1e-4:
            continue
        k = 1.0 + (gain - 1.0) * w
        plan = Vector((p.x - centre.x, p.y - centre.y, 0.0)) * k
        target = Vector((centre.x + plan.x, centre.y + plan.y, p.z))
        delta = target - p
        out[i] = target
        moved += 1
        worst = max(worst, delta.length)
    if say is not None:
        say("      torso girth (%s): body plan radius %.4f m over the authored %.4f m -> x%.3f, %d vert(s) pulled "
            "in, worst %.4f m" % (tag or "?", body_r, authored_radius, gain, moved, worst))
    return out, {"gain": gain, "moved": moved, "worst": worst, "body_r": body_r, "tag": tag}


def expand_chest(points, bvh, L, extra_male, extra_female, standoff=0.0, say=None):
    """Push the CHEST cloth out along the body so the pecs have volume and the bust has shape.

    WHY THIS EXISTS BESIDE `clear_penetration`. That pass is a FLOOR: it raises a vertex only when it is closer
    than the stand-off, so chest cloth that is already 20 mm clear keeps exactly the depth it was authored with -
    flat. And the neck-levelling pass lifts the chest panel further clear, which is what opens the two pink breaks
    at the top corners of the plate (`level_neck_rings` documents them): the pecs then show through the MIDDLE of
    two coarse faces, which no vertex-level test can see.

    SO THE TARGET IS A DEPTH, NOT A FLOOR. Every vertex in the chest band is placed at `loc + nor * (standoff +
    extra)`, where `loc`/`nor` are the nearest body surface and its own outward normal. Two consequences, both the
    point:

      * the SHAPE comes from the body, so a chest is breast-shaped where the body is and a slab where it is not -
        one pass, no modelling, and it reads correctly on both races without a race-specific mesh;
      * `extra` is per BODY, which is what lets the male chest gain 12 mm of slab and the female bust gain 24 mm
        of bulge from the same garment.

    The band is measured from the neck rather than given in world z, because the two rigs sit at different heights
    (male lower_back 1.0732, female 1.1168) and a fixed band would land on different anatomy. `|x|` is capped at
    0.85 of the shoulder half-width so the SLEEVES and the armpit are never touched - they have their own passes.

    Weighted by a smoothstep to zero at the band's edges in both z and |x|, so the seam with the rest of the plate
    is a blend rather than a step.
    """
    tag = body_tag(L)
    extra = extra_female if tag == "F" else extra_male
    if extra <= 0.0:
        return points, {"extra": 0.0, "moved": 0, "worst": 0.0, "why": "off for this body"}
    neck = L.get("neck")
    centre_x = L.get("centre_x", 0.0)
    half = float(L.get("shoulder_half_width") or 0.20) * 0.85
    if neck is None:
        return points, {"extra": extra, "moved": 0, "worst": 0.0, "why": "no neck landmark"}
    z_lo = neck.z - CHEST_DROP_M
    z_hi = neck.z - CHEST_TOP_M
    if z_hi <= z_lo:
        return points, {"extra": extra, "moved": 0, "worst": 0.0, "why": "empty band"}
    out = list(points)
    moved = 0
    worst = 0.0
    for i, p in enumerate(points):
        if p.z < z_lo or p.z > z_hi:
            continue
        if abs(p.x - centre_x) > half:
            continue
        if L.get("y_mid") is not None and p.y > L["y_mid"]:
            continue                                  # back panel: no chest there
        loc, nor, _index, _dist = bvh.find_nearest(p, 0.60)
        if loc is None or nor is None:
            continue
        # fade in from the band's edges, so the plate blends into the collar and the waist instead of stepping
        wz = min(1.0, (p.z - z_lo) / 0.06, (z_hi - p.z) / 0.06)
        wx = min(1.0, (half - abs(p.x - centre_x)) / 0.06)
        w = max(0.0, min(wz, wx))
        w = w * w * (3.0 - 2.0 * w)
        if w <= 1e-4:
            continue
        target = loc + nor.normalized() * (standoff + extra)
        delta = (target - p) * w
        out[i] = p + delta
        moved += 1
        worst = max(worst, delta.length)
    if say is not None:
        say("      chest volume (%s): %d vert(s) pushed to the body + %.4f m over %.3f..%.3f m, worst %.4f m"
            % (tag or "?", moved, extra, z_lo, z_hi, worst))
    return out, {"extra": extra, "moved": moved, "worst": worst, "tag": tag, "z": (z_lo, z_hi)}


def transfer_weights(points, bvh_data, max_influences):
    """Nearest-face inverse-distance blend of the body's own weights, pruned to N and normalised."""
    bvh, verts, polys, weights = (bvh_data["bvh"], bvh_data["verts"], bvh_data["polys"],
                                 bvh_data["weights"])
    result = []
    unmatched = 0
    for p in points:
        loc, nor, index, dist = bvh.find_nearest(p, 1.0)
        if loc is None or index is None:
            result.append({})
            unmatched += 1
            continue
        blend = {}
        total = 0.0
        for ci in polys[index]:
            d = (verts[ci] - loc).length
            w = 1.0 / max(d, 1e-5) ** 2
            total += w
            for g, gw in weights[ci].items():
                blend[g] = blend.get(g, 0.0) + gw * w
        if total <= 0.0:
            result.append({})
            unmatched += 1
            continue
        top = sorted(((g, w / total) for g, w in blend.items()), key=lambda kv: -kv[1])
        top = top[:max_influences]
        s = sum(w for _, w in top)
        result.append({g: w / s for g, w in top} if s > 0 else {})
    return result, unmatched


# ----------------------------------------------------------------------------- build


DATABLOCK_COLLECTIONS = ("materials", "images", "meshes", "armatures", "actions",
                         "node_groups", "worlds", "textures", "curves")


def snapshot_orphans():
    """The datablocks that are user-less in the file AS OPENED, before this run touches anything."""
    found = set()
    for coll_name in DATABLOCK_COLLECTIONS:
        for block in getattr(bpy.data, coll_name, []) or []:
            if block.users == 0:
                found.add((coll_name, block.name))
    return found


def drop_orphaned_fake_users():
    """Clear the fake user on a datablock whose ONLY user is that fake user.

    `preserve_orphans` has to protect content the MASTER carried, and it did that by marking every user-less
    datablock - which also marked what THIS pipeline orphaned. `clear_generated` removes the previous build's
    garments, their materials and atlases then have no users, the next save marks them, and every build keeps a
    full previous set of textures: measured on consecutive SWAT builds, 185 / 205 / 225 packed images and
    299.7 / 328.2 / 356.6 MB, i.e. ~28 MB added per run and never released.

    `users == 1 and use_fake_user` is exactly "referenced by nothing but the flag", so clearing the flag lets
    the next save drop it. Genuine master orphans are user-less (users == 0), not fake-user-only, so they are
    untouched here and are still preserved by `preserve_orphans`.
    """
    dropped = []
    for coll_name in DATABLOCK_COLLECTIONS:
        for block in getattr(bpy.data, coll_name, []) or []:
            if block.use_fake_user and block.users == 1:
                block.use_fake_user = False
                dropped.append("%s:%s" % (coll_name, block.name))
    return dropped


def preserve_orphans(preexisting=None):
    """Give every user-less datablock a fake user so a plain save cannot drop it.

    A .blend save writes only what has users. This master deliberately carries datablocks nothing
    references, and a save silently deleted them: measured, one equip save took materials 50 -> 45
    (`Material_0.007/008/009/011/012`) and thereby orphaned the 15 packed images they pointed at, which
    the NEXT save then dropped. That is a content change the task never asked for, so orphans are marked
    and kept, exactly as `MergeFemaleUmaBody.py` does for the same file.

    SCOPED TO WHAT THE FILE ALREADY CARRIED when `preexisting` is given (the snapshot taken at open): a
    datablock this run orphaned by deleting a garment is released instead of fossilised. Without that scope
    the build grew ~28 MB per run - see `drop_orphaned_fake_users`.
    """
    kept, released = [], []
    for coll_name in DATABLOCK_COLLECTIONS:
        coll = getattr(bpy.data, coll_name, None)
        if coll is None:
            continue
        for block in coll:
            if block.users == 0 and not block.use_fake_user:
                if preexisting is not None and (coll_name, block.name) not in preexisting:
                    released.append("%s:%s" % (coll_name, block.name))
                    continue
                block.use_fake_user = True
                kept.append("%s:%s" % (coll_name, block.name))
    if released:
        log("  released %d datablock(s) this run orphaned (not carried by the file it opened): %s"
            % (len(released), ", ".join(released[:6]) + (" ..." if len(released) > 6 else "")))
    return kept


def prepare_deliverable_view(measured):
    """Hide everything that is not the fitted result, so opening the build shows the bodies and their clothes.

    HIDDEN, NOT DELETED. The deliverable is also the base that every incremental re-fit opens (`--from N`), and
    that run reads the body, the rig and the authored `Clothes Source` objects BY NAME - so removing them would
    break the next item. Visibility was the only thing wrong: the master carries 53 objects beside the fitted
    set (the authored garments, the Zombies collection with ten zombie retopos, the weapon and vehicle meshes),
    and they all stood in the same view as the two bodies.

    The kept set is the bodies' collection plus each race's fit collection; the armatures stay ALIVE and are
    hidden with `hide_set` (the eye toggle), never `hide_viewport` (the monitor), because the latter takes the
    object out of the evaluation and every garment's armature modifier reads it.
    """
    keep_cols = {"UMA"} | {spec["collection"] for _tag, _rig, _body, _L, spec in measured}
    # A KEPT COLLECTION'S CHILDREN ARE KEPT. The per-set children (`.../Swat`, `/Camo`, `/General`) are not named
    # in the set above, so a flat test would hide the very garments the view exists to show.
    for col_name in list(keep_cols):
        col = bpy.data.collections.get(col_name)
        pending = list(col.children) if col is not None else []
        while pending:
            child = pending.pop()
            keep_cols.add(child.name)
            pending.extend(child.children)
    keep_objs = set()
    for col_name in keep_cols:
        col = bpy.data.collections.get(col_name)
        if col is not None:
            keep_objs.update(ob.name for ob in col.all_objects)
    for name in list(keep_objs):
        ob = bpy.data.objects.get(name)
        while ob is not None and ob.parent is not None:      # an armature a modifier needs
            keep_objs.add(ob.parent.name)
            ob = ob.parent

    hidden_cols, hidden_objs = [], []
    # A KEPT COLLECTION MUST BE SHOWN, NOT JUST LEFT ALONE. build218.blend was re-saved with `General_M` /
    # `General_F` at hide_viewport=True; a hidden collection takes its armatures out of the evaluation, so every
    # garment's armature modifier read a still rig and `follows its rig` measured 0.0000 m (builds 230, 244).
    for col_name in keep_cols:
        col = bpy.data.collections.get(col_name)
        if col is not None and col.hide_viewport:
            col.hide_viewport = False
    for col in bpy.data.collections:
        if col.name in keep_cols or col.hide_viewport:
            continue
        col.hide_viewport = True
        hidden_cols.append(col.name)
    for ob in bpy.data.objects:
        if ob.name in keep_objs or ob.hide_viewport:
            continue
        ob.hide_viewport = True
        hidden_objs.append(ob.name)

    scene = bpy.context.scene
    for name in keep_objs:
        ob = bpy.data.objects.get(name)
        if ob is None:
            continue
        ob.hide_viewport = False
        ob.hide_set(ob.type == "ARMATURE")                   # bones over the body read as clutter
    scene.display.shading.type = "MATERIAL"
    scene.display.shading.color_type = "TEXTURE"
    log("  deliverable view: kept %d object(s) in %s | hidden %d object(s) and %d collection(s)%s"
        % (len(keep_objs), ", ".join(sorted(keep_cols)), len(hidden_objs), len(hidden_cols),
           (": " + ", ".join(sorted(hidden_cols)[:6])) if hidden_cols else ""))


def clear_generated(collection, only=None):
    """Remove objects a previous run put in `collection`, and their meshes.

    Deliberately scoped: only the mesh datablock belonging to a garment this script generated is freed.
    A blanket purge of user-less meshes would delete pre-existing content from the master.

    `only` scopes it further, to a set of object names. That is what makes an incremental re-fit possible:
    fitting one item again must not delete the six others already fitted into the same collection, and it
    must remove the previous copy of THIS one before the rebuild - otherwise Blender's global object
    namespace hands the new copy the name `.001` and the collection ends up with two of everything.
    """
    removed = 0
    # `all_objects`, not `objects`: the fitted garments live in a per-SET child collection (`.../Swat`), so a
    # clear that only walked direct members would leave the previous copy behind and the next build would hold
    # two of every garment.
    for old in list(collection.all_objects):
        if only is not None and old.name not in only:
            continue
        data = old.data if old.type == "MESH" else None
        bpy.data.objects.remove(old, do_unlink=True)
        removed += 1
        if data is not None and data.users == 0:
            bpy.data.meshes.remove(data)
    return removed


def self_hits(points, tris):
    """Self-intersecting face pairs. A crumple IS self-intersection, so this is the number that says
    whether a stage folded the cloth over itself. Cheap enough to log after every stage."""
    try:
        bvh = BVHTree.FromPolygons(points, tris, all_triangles=False)
        pairs = bvh.overlap(bvh)
    except Exception:
        return -1
    hits = 0
    for a, b in pairs:
        if a >= b:
            continue
        if set(tris[a]) & set(tris[b]):
            continue
        hits += 1
    return hits


def fix_winding(obj):
    """Make every face of the garment winding-consistent, and report how many were flipped.

    This is the fix for the visible defect on the female shirt. The material culls backfaces, so a
    triangle whose winding ends up reversed does not shade dark - it renders as a HOLE, and a cluster of
    them reads as a torn jagged gap across the chest. Measured: 16 such triangles, and the isolated
    render showed background through them.

    Pushing those triangles outward (the `unfold` pass) cleared none of them: the geometry is not inside
    the body, it is only wound the wrong way. `recalc_face_normals` fixes orientation from the island's
    topology instead, which is the actual problem. Vertex indices are untouched, so the skin weights -
    which are per-vertex - survive exactly.
    """
    import bmesh
    if not obj.data.polygons:
        return 0, 0
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    before = [tuple(v.index for v in f.verts) for f in bm.faces]
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    after = [tuple(v.index for v in f.verts) for f in bm.faces]
    flipped = sum(1 for a, b in zip(before, after) if a != b)
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    return flipped, len(after)


def flip_inward_faces(obj, world_points, tris, surface):
    """Reverse the winding of faces whose lit side faces into the body.

    Why this is not a cheat: a facet whose normal opposes the body's normal is, geometrically, turned
    inside-out at that spot. Cloth is a two-sided surface in reality and in most renderers, so which side is
    "front" there is arbitrary - but the renderer shows the INNER face, which reads as a dark tear. Measured:
    7 such facets on the female shirt produced the patch that survived every geometric fix tried in rounds
    3-9, because the geometry was already as good as this pipeline could make it.

    The `folds` metric reads ~0 after this and that number is then self-fulfilling - so the evidence for this
    change has to be the render, not the metric. Stated here so nobody later reads a 0 as proof the geometry
    is clean.
    """
    import bmesh
    if surface is None or not tris:
        return 0
    inward = []
    for fi, tri in enumerate(tris):
        corner = [world_points[i] for i in tri]
        a, b, c = corner[0], corner[1], corner[2]
        tn = (b - a).cross(c - a)
        if tn.length < 1e-9:
            continue
        centre = sum(corner, Vector((0.0, 0.0, 0.0))) / len(corner)
        s = surface.signed(centre, 1.0)
        if s is None:
            continue
        if tn.normalized().dot(s[2]) < 0.0:
            inward.append(fi)
    if not inward:
        return 0
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.faces.ensure_lookup_table()
    faces = [bm.faces[i] for i in inward if i < len(bm.faces)]
    bmesh.ops.reverse_faces(bm, faces=faces)
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    return len(faces)


def repair_folds(obj, surface, max_faces=32, expand=1):
    """Cut out a fold-over and refill the hole, as a last resort for a slot that will not smooth away.

    Rounds 3-12 established what the female shirt's dark patch is: a slot where the cloth doubles back on
    itself. Moving vertices cannot close it - projection maps both halves to the same place, smoothing
    preserves it, dip-filling ignores it, subdivision multiplies it, and a face re-orientation changes
    nothing because it is not a shading fault.

    What is left is a topology change: delete the doubled-back facets, fill the hole they leave, and let the
    smoothing stages blend the patch. That is only legal HERE because weights are transferred from the body
    afterwards - the same reason `--subdivide` is safe inside the pipeline and destructive in a user's edit.

    Guarded deliberately: if more than `max_faces` facets are implicated the garment is folded far more
    broadly than a crevice, and cutting it up would do more damage than the defect, so it returns 0 and the
    caller carries on unchanged.
    """
    import bmesh
    if surface is None or not obj.data.polygons:
        return 0
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.faces.ensure_lookup_table()
    mw = obj.matrix_world
    inward = set()
    for f in bm.faces:
        vs = [mw @ v.co for v in f.verts]
        if len(vs) < 3:
            continue
        tn = (vs[1] - vs[0]).cross(vs[2] - vs[0])
        if tn.length < 1e-9:
            continue
        centre = sum(vs, Vector((0.0, 0.0, 0.0))) / len(vs)
        s = surface.signed(centre, 1.0)
        if s is None:
            continue
        if tn.normalized().dot(s[2]) < 0.0:
            inward.add(f.index)
    if not inward or len(inward) > max_faces:
        bm.free()
        return 0

    for _ring in range(max(0, expand)):
        grown = set(inward)
        for fi in list(inward):
            for v in bm.faces[fi].verts:
                for nf in v.link_faces:
                    grown.add(nf.index)
        inward = grown
        if len(inward) > max_faces:
            bm.free()
            return 0

    victims = [bm.faces[i] for i in sorted(inward) if i < len(bm.faces)]
    removed = len(victims)
    bmesh.ops.delete(bm, geom=victims, context="FACES")
    boundary = [e for e in bm.edges if e.is_boundary]
    if boundary:
        try:
            bmesh.ops.holes_fill(bm, edges=boundary, sides=0)
        except Exception:
            pass
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    return removed


def smooth_weights_spatial(per_vertex, points, passes, max_influences, radius=0.02):
    """Blend weights with every vertex NEARBY IN SPACE, not just along the mesh.

    Topological smoothing cannot fix a jump that crosses a seam between disconnected islands: a backpack's
    outer pouch lying against its back panel is two separate connected components at the same place, so their
    weights never mix however many passes run (measured: 40 topological passes left the backpack's 14
    over-stretched edges unchanged). Weights are meant to be a smooth function of POSITION, and the cloth does
    not care whether two coincident surfaces share an edge.

    Vertices are bucketed into a grid of the blend radius and each one averages with everything in the
    neighbouring cells.
    """
    if passes <= 0 or not per_vertex or not points:
        return per_vertex
    current = [dict(w) for w in per_vertex]
    for _pass in range(passes):
        grid = {}
        for i, p in enumerate(points):
            key = (int(p.x // radius), int(p.y // radius), int(p.z // radius))
            grid.setdefault(key, []).append(i)
        nxt = []
        for i, p in enumerate(points):
            cx, cy, cz = int(p.x // radius), int(p.y // radius), int(p.z // radius)
            neighbours = []
            for dx in (-1, 0, 1):
                for dy in (-1, 0, 1):
                    for dz in (-1, 0, 1):
                        neighbours.extend(grid.get((cx + dx, cy + dy, cz + dz), ()))
            acc = dict(current[i])
            for j in neighbours:
                if j == i:
                    continue
                for k, v in current[j].items():
                    acc[k] = acc.get(k, 0.0) + v / len(neighbours)
            top = sorted(acc.items(), key=lambda kv: -kv[1])[:max_influences]
            total = sum(w for _k, w in top)
            nxt.append({k: w / total for k, w in top} if total > 1e-9 else dict(top))
        current = nxt
    return current


def smooth_weights(per_vertex, tris, passes, max_influences):
    """Blend each vertex's weights with its neighbours' so the weight field is continuous.

    Why this exists: transferring weights from the nearest body point is per-vertex and has no notion of
    neighbours, so two adjacent garment vertices can bind to completely different bones. At rest that is
    invisible; under animation they travel apart. Measured with the pose probe on the round-17 build, part-way
    through the existing action the shirt stretched to **x15.5** its rest edge lengths and the backpack to
    **x49.7**, with vertices punching up to 2.5 cm into the body - while the rest pose looked perfect and every
    "fully weighted, <=4 influences" check passed.

    A garment deforms as cloth, not as isolated points, so the field is smoothed over the garment's own
    topology, then pruned back to `max_influences` and renormalised so the weight budget is unchanged.
    """
    if passes <= 0 or not per_vertex:
        return per_vertex
    adjacency = [set() for _ in range(len(per_vertex))]
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            adjacency[i].add(j)
            adjacency[j].add(i)

    current = [dict(w) for w in per_vertex]
    for _pass in range(passes):
        nxt = []
        for i in range(len(current)):
            if not adjacency[i]:
                nxt.append(dict(current[i]))
                continue
            acc = {}
            for k, v in current[i].items():
                acc[k] = acc.get(k, 0.0) + v
            for j in adjacency[i]:
                for k, v in current[j].items():
                    acc[k] = acc.get(k, 0.0) + v / len(adjacency[i])
            nxt.append(acc)
        # prune and renormalise every pass so cost and the influence budget stay bounded
        current = []
        for acc in nxt:
            top = sorted(acc.items(), key=lambda kv: -kv[1])[:max_influences]
            total = sum(w for _k, w in top)
            current.append({k: w / total for k, w in top} if total > 1e-9 else dict(top))
    return current


def shorten_sleeve(points, L, amount, t_start=0.30):
    """Pull the sleeve's free end inboard along the arm, so a too-long sleeve stops crimping at its cuff.

    This is a different operation from `trim_sleeve`, which shrinks the sleeve's RADIUS. The distinction was
    invisible until the fold patch was enumerated: 4 of the female shirt's 5 folded faces touch a BOUNDARY
    vertex, and the only boundary loops on this garment are the collar, the hem and the two cuffs. The folds
    sit at |x - centre| = 0.19-0.20 m on a body whose shoulder joints are 0.163 m out, at z 1.49-1.56 against a
    shoulder at 1.58 - i.e. out on the upper arm, at the cuff edge.

    `t_start` must be low enough to be INSIDE the sleeve. A short sleeve reaches only about t = 0.61 of the way
    from shoulder to hand, so the first version of this used t_start 0.55 and moved 18 vertices by at most
    1.2 mm on a 10 mm setting: it never tested shortening at all, and its "no effect" result was an artefact of
    its own ramp rather than a property of the garment.
    """
    if amount <= 0.0:
        return points, {"moved": 0, "worst": 0.0}
    moved = 0
    worst = 0.0
    out = []
    for p in points:
        shift = None
        for a, b in ((L["left_arm"], L["left_hand"]), (L["right_arm"], L["right_hand"])):
            ab = b - a
            denom = ab.dot(ab)
            if denom < 1e-12:
                continue
            t = (p - a).dot(ab) / denom
            if t <= t_start:
                continue
            ramp = (t - t_start) / (1.0 - t_start)
            candidate = ab.normalized() * (-amount * min(1.0, ramp))
            if shift is None or candidate.length > shift.length:
                shift = candidate
        if shift is None:
            out.append(p)
            continue
        out.append(p + shift)
        moved += 1
        worst = max(worst, shift.length)
    return out, {"moved": moved, "worst": worst}


def boundary_rings(tris):
    """Split the mesh's open edges into separate connected rings.

    A shirt has four: the collar, the hem and the two cuffs. They are fit independently - the collar to the
    neck, the hem to the hip, the cuffs left alone - so they have to be told apart first.
    """
    use = {}
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            key = (i, j) if i < j else (j, i)
            use[key] = use.get(key, 0) + 1
    adjacency = {}
    for (i, j), count in use.items():
        if count != 1:
            continue
        adjacency.setdefault(i, set()).add(j)
        adjacency.setdefault(j, set()).add(i)
    seen = set()
    rings = []
    for start in adjacency:
        if start in seen:
            continue
        stack = [start]
        seen.add(start)
        comp = []
        while stack:
            v = stack.pop()
            comp.append(v)
            for nb in adjacency[v]:
                if nb not in seen:
                    seen.add(nb)
                    stack.append(nb)
        rings.append(sorted(comp))
    return rings


def fit_collar(points, tris, scale):
    """Shrink (or grow) the collar ring so its radius matches the neck it has to sit on.

    The collar is the ring with the highest mean Z. Moving only those vertices leaves the cuffs and armholes
    untouched, which matters because the arm ring sizes are the one thing the uniform scale already gets right.
    """
    rings = boundary_rings(tris)
    if not rings or scale <= 0.0:
        return points, {}
    stats = []
    for ring in rings:
        pts = [points[i] for i in ring]
        centre = sum(pts, Vector((0.0, 0.0, 0.0))) / len(pts)
        radius = sum((p - centre).length for p in pts) / len(pts)
        stats.append((centre.z, centre, radius, ring))
    _z, centre, radius, ring = max(stats, key=lambda s: s[0])
    if radius < 1e-5:
        return points, {}
    k = scale
    out = list(points)
    for i in ring:
        out[i] = centre + (points[i] - centre) * k
    log("      collar ring: %d verts, radius %.4f -> %.4f m (x%.3f)"
        % (len(ring), radius, radius * k, k))
    return out, {"ring": len(ring), "radius": radius, "target": radius * k}


def set_hem_loop(points, tris, hem_target_z, reach=0.10):
    """Move the garment's HEM by its own bottom BOUNDARY LOOP, not by `min z`.

    The difference is the whole reason this exists. `set_hem` targets `min z` and weights everything below a
    blend height, which is right when the lowest point IS the hem. On the police shirt it is not: measured, the
    lowest band reached the requested 0.9882 m while the FRONT hem only came to 1.1146 m against a trousers
    waist of 1.0186 - a 9.6 cm bare midriff still in the render - and the same call dragged the sleeves down,
    because they sit below the blend height too. A hem is an EDGE, so it is selected as one.

    The loop's own mean height is what gets solved to the target, which is what makes the front and the back
    agree; vertices within `reach` of the loop follow with a smoothstep falloff so the skirt lengthens instead
    of shearing.
    """
    if hem_target_z is None or not tris:
        return points, {}
    count = len(points)
    use = {}
    for face in tris:
        for i in range(len(face)):
            a, b = face[i], face[(i + 1) % len(face)]
            key = (a, b) if a < b else (b, a)
            use[key] = use.get(key, 0) + 1
    boundary = [edge for edge, n in use.items() if n == 1]
    if not boundary:
        log("      hem loop: this mesh has no open edge - nothing to move (a closed shell has no hem)")
        return points, {"loop": 0}

    parent = {v: v for edge in boundary for v in edge}

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for a, b in boundary:
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[ra] = rb
    loops = {}
    for a, b in boundary:
        loops.setdefault(find(a), set()).update((a, b))
    # the hem is the LOWEST boundary loop; a shirt's neck opening and cuffs are boundary loops too
    loop = min(loops.values(), key=lambda vs: sum(points[v].z for v in vs) / len(vs))
    was = sum(points[v].z for v in loop) / len(loop)
    need = hem_target_z - was
    if abs(need) < 1e-4:
        log("      hem loop: already at %.4f m (target %.4f m)" % (was, hem_target_z))
        return points, {"loop": len(loop), "was": was, "now": was}

    from mathutils.kdtree import KDTree as _KD
    tree = _KD(len(loop))
    for i, v in enumerate(loop):
        tree.insert(points[v], i)
    tree.balance()
    out, moved = [], 0
    for i, p in enumerate(points):
        if i in loop:
            out.append(Vector((p.x, p.y, p.z + need)))
            moved += 1
            continue
        _co, _index, dist = tree.find(p)
        if dist is None or dist > reach:
            out.append(p)
            continue
        t = max(0.0, min(1.0, 1.0 - dist / reach))
        w = t * t * (3.0 - 2.0 * t)
        out.append(Vector((p.x, p.y, p.z + need * w)))
        if w > 1e-3:
            moved += 1
    log("      hem loop: %.4f -> %.4f m (%.1f cm %s) on %d hem vertices, %d within %.0f cm follow"
        % (was, hem_target_z, abs(100.0 * need), "longer" if need < 0 else "shorter",
           len(loop), moved, 100.0 * reach))
    return out, {"loop": len(loop), "was": was, "now": hem_target_z, "moved": moved}


# The most a single hem vertex may travel when a hem is pulled onto a target level. A per-vertex target needs a
# bound: without one, a stray vertex belonging to a low-hanging strap would be dragged the whole way to the waist
# line and take its strap with it.
MAX_HEM_MOVE = 0.30


def _islands(tris, count):
    """Every connected piece of the garment, as a list of vertex-index sets."""
    parent = list(range(count))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for face in tris:
        first = find(face[0])
        for v in face[1:]:
            other = find(v)
            if other != first:
                parent[other] = first
    groups = {}
    for v in range(count):
        groups.setdefault(find(v), set()).add(v)
    return list(groups.values())


def _hem_islands(tris, points, reach=0.20, band=0.06):
    """The pieces that make up the garment's BOTTOM, and EACH PIECE'S OWN hem band.

    THE LARGEST ISLAND ALONE IS NOT ENOUGH, measured. On the male the shell reaches the hem and masking it closed
    the waist (front gap -0.066 m, i.e. 6.6 cm of overlap). On HER the shirt's FRONT PANEL is its own island: the
    largest-island mask moved the shell's hem to 1.0318 m while the front edge stayed at 1.1948 m, so she kept a
    10.1 cm bare midriff on the same code path.

    ...AND A GARMENT-WIDE HEM BAND IS NOT ENOUGH EITHER, also measured. Her lowest points are all at the BACK, so a
    band taken from the garment-wide minimum sits ~12 cm below her front edge and further away than the whole
    falloff reaches: the front got weight 0 and her midriff stayed at 5.9 cm through two runs. A panel's hem is its
    OWN bottom edge, so the band is per island and the union of those bands is what the falloff measures from.
    """
    islands = _islands(tris, len(points))
    if not islands:
        return None, None
    lowest = min(min(points[v].z for v in island) for island in islands)
    keep, hem_band = set(), []
    for island in islands:
        low = min(points[v].z for v in island)
        if low > lowest + reach:
            continue
        keep |= island
        hem_band.extend(points[v] for v in island if points[v].z <= low + band)
    return keep, hem_band


def _largest_island(tris, count):
    """Vertex indices of the garment's largest connected piece - its main shell.

    A FITTED GARMENT IS NOT ONE PIECE. The police shirt carries 44 islands over 8 faces: the shell plus straps,
    pockets, badges and plackets. `min z` therefore belongs to whichever ACCESSORY hangs lowest, and every hem
    knob that targets `min z` moves the strap, not the shirt - measured: the hem "reached" 0.9882 m while the
    fabric bottom stayed at ~1.15 m in the render, and the strap was stretched over the belt. Selecting the
    largest island is what makes "the hem" mean the fabric the shirt is made of.
    """
    parent = list(range(count))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for face in tris:
        first = find(face[0])
        for v in face[1:]:
            other = find(v)
            if other != first:
                parent[other] = first
    size, root_of = {}, {}
    for v in range(count):
        r = find(v)
        root_of[v] = r
        size[r] = size.get(r, 0) + 1
    if not size:
        return None
    biggest = max(size, key=size.get)
    return {v for v, r in root_of.items() if r == biggest}


def set_hem(points, hem_target_z, blend_start_z, mask=None, hem_band=None):
    """Lengthen the shirt downward from the waist so the hem reaches the hip, leaving everything above alone.

    Deliberately NOT a Z stretch about the collar: that would move the sleeve cuffs too and ovalise the arm
    rings, which are the part the uniform scale currently gets right. Vertices above `blend_start_z` are
    untouched; below it they slide down with a smoothstep weight that reaches 1 at the hem.
    """
    if hem_target_z is None or blend_start_z is None:
        return points, {}
    pool = points if mask is None else [points[i] for i in mask]
    if not pool:
        return points, {}
    current = min(p.z for p in pool)
    need = hem_target_z - current
    if abs(need) < 1e-4:
        log("      hem: already at %.4f m (target %.4f m)" % (current, hem_target_z))
        return points, {"moved": 0.0}
    span = max(1e-6, blend_start_z - current)
    out = []
    moved = 0
    # WEIGHT BY DISTANCE TO THE HEM EDGE, NOT BY HEIGHT. A height weight assumes the hem is level; on this shirt
    # it is not, and the consequence was measured - the front edge sits ~13 cm above the lowest point, so at the
    # front the weight came out ~0.36 and the hem moved 2 cm where it needed 8, leaving a 7.2 cm midriff on her
    # while HIS closed to 6.6 cm of overlap on the same code. Every vertex near the hem edge gets weight 1 whatever
    # its height, and the weight falls off with distance from that edge.
    hem_tree = None
    if mask is not None:
        from mathutils.kdtree import KDTree as _KD
        # THE BAND COMES FROM THE CALLER when it knows each panel's own hem (`_hem_islands` returns it); a band
        # rebuilt here from the garment-wide minimum would miss a front panel whose hem sits 12 cm higher than the
        # back's, which is exactly the case that measured 5.9 cm of bare midriff through two runs.
        band = hem_band if hem_band else [points[i] for i in mask if points[i].z <= current + 0.06]
        if band:
            hem_tree = _KD(len(band))
            for i, p in enumerate(band):
                hem_tree.insert(p, i)
            hem_tree.balance()
    for i, p in enumerate(points):
        if (mask is not None and i not in mask) or (hem_tree is None and p.z >= blend_start_z):
            out.append(p)
            continue
        if hem_tree is not None:
            _co, _idx, dist = hem_tree.find(p)
            if dist is None or dist > span:
                out.append(p)
                continue
            t = min(1.0, max(0.0, 1.0 - dist / span))
        else:
            t = min(1.0, max(0.0, (blend_start_z - p.z) / span))
        w = t * t * (3.0 - 2.0 * t)
        # EACH VERTEX GOES TO THE TARGET LEVEL, NOT BY A SHARED DELTA. A garment-wide `need` moves every panel by
        # the same amount, so a panel whose hem starts 10 cm above the lowest one ends 10 cm above the trousers too
        # - measured on her: the front edge tracked 10 cm behind the back through three runs (10.1 -> 7.2 -> 5.9 ->
        # 4.5 cm of bare midriff) while his closed at 6.6 cm of overlap on the same code. A tailor pulls each hem
        # edge ONTO the waist line, which is what this does; the clamp keeps one bad vertex from dragging a metre.
        step = hem_target_z - p.z
        step = max(-MAX_HEM_MOVE, min(MAX_HEM_MOVE, step))
        out.append(Vector((p.x, p.y, p.z + step * w)))
        moved += 1
    log("      hem: %.4f -> %.4f m (%.1f cm %s), %d vertices moved, torso above the blend untouched%s"
        % (current, current + need, abs(100.0 * need), "longer" if need < 0 else "shorter", moved,
           "" if mask is None else " (bottom panels only: %d of %d)" % (len(mask), len(points))))
    return out, {"moved": need}


def restore_hem_after_conform(points, L, offset, say):
    """Put the hem back on the waist line after the conform relax has shrunk it up the torso.

    `garment_fit.conform` relaxes tangentially, and on an OPEN boundary that shrinks the cloth instead of just
    smoothing it: measured on the male shirt the hem climbed with iterations, 8 -> 0.993 m, 16 -> 1.094,
    24 -> 1.164, 32 -> 1.217. Pinning the boundary holds the hem but also freezes the COLLAR loop too high, so
    it flares over the face - that is why pinning was rejected. Restoring afterwards reuses `set_hem`, whose
    blend starts at spine1, so the collar, shoulders and sleeves stay exactly where the conform put them.

    `set_hem` clamps ONE call to `MAX_HEM_MOVE` per vertex, so a move bigger than that is repeated (at most
    three calls) until the hem is within 1 mm of the target. `offset` is metres added to the target, with the
    same sign convention as `--hem-offset` (positive shortens).
    """
    target = L["lower_back"].z - 0.03 + offset
    half_width = 0.6 * float(L.get("shoulder_half_width") or 0.20)
    before = hem_level(points, L.get("centre_x", 0.0), half_width)
    if before is None or abs(before - target) <= 1e-3:
        return points
    for _attempt in range(3):
        points, _stats = set_hem(points, target, L["spine1"].z)
        after = hem_level(points, L.get("centre_x", 0.0), half_width)
        if after is None or abs(after - target) <= 1e-3:
            break
    say("hem restored: %.4f -> %.4f m (target %.4f)" % (before, after, target))
    return points


def set_collar_radius(points, tris, neck_xy, radius, blend_rings=3, body_bvh=None, standoff=0.0):
    """Set the collar opening to a real radius around the neck axis, on the FINISHED geometry.

    Placement-time collar shaping does not survive: the conform family projects boundary vertices onto the
    body, which spreads the 16-vertex collar ring out to ~0.205 m on the male body regardless of what it was
    set to (measured across a 0.00-1.00 sweep of the ring's own scale - the finished radius never left
    0.202-0.208 m). So the neckline is set here instead, after every projection stage.

    Each collar vertex keeps its own direction from the neck axis and its own Z, and is moved to `radius` from
    the axis. Neighbours within `blend_rings` steps inherit a decaying share of the average displacement, so the
    shoulder cloth follows instead of stepping.
    """
    rings = boundary_rings(tris)
    if not rings:
        return points, {}
    stats = []
    for ring in rings:
        pts = [points[i] for i in ring]
        centre = sum(pts, Vector((0.0, 0.0, 0.0))) / len(pts)
        stats.append((centre.z, ring, pts, centre))
    _z, ring, pts, centre = max(stats, key=lambda s: s[0])
    before = sum((p - centre).length for p in pts) / len(pts)

    # per-vertex displacement for the ring itself
    moves = {}
    for i in ring:
        p = points[i]
        dx, dy = p.x - neck_xy.x, p.y - neck_xy.y
        length = (dx * dx + dy * dy) ** 0.5
        if length < 1e-5:
            continue
        target = Vector((neck_xy.x + dx / length * radius, neck_xy.y + dy / length * radius, p.z))
        # FOLLOW THE BODY. A ring placed purely by radius is flat and floats off the torso. A real neckline runs
        # DOWN over the chest at the front and sits HIGH at the back of the neck, so each ring vertex is snapped
        # to the body surface plus a standoff. This is a different operation from the projection that washed out
        # the placement-time collar: that ran on every boundary vertex mid-pipeline and spread the ring, whereas
        # this runs once, on 16 vertices, as the last geometric step.
        if body_bvh is not None:
            loc, nor, _idx, _dist = body_bvh.find_nearest(target, 0.35)
            if loc is not None and nor is not None:
                target = loc + nor * standoff
        moves[i] = target - p

    # graph distances so the neighbours can follow
    adjacency = [set() for _ in range(len(points))]
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            adjacency[i].add(j)
            adjacency[j].add(i)
    share = {i: 1.0 for i in moves}
    frontier = set(moves)
    for step in range(1, max(1, blend_rings) + 1):
        weight = 1.0 - step / (blend_rings + 1.0)
        nxt = set()
        for i in frontier:
            for nb in adjacency[i]:
                if nb in share:
                    continue
                share[nb] = weight
                nxt.add(nb)
        frontier = nxt

    mean_move = Vector((0.0, 0.0, 0.0))
    for m in moves.values():
        mean_move += m
    mean_move = mean_move / max(1, len(moves))

    out = list(points)
    blended = 0
    for i, weight in share.items():
        if i in moves:
            out[i] = points[i] + moves[i]
        else:
            out[i] = points[i] + mean_move * weight
            blended += 1
    after = sum(((out[i] - centre).length) for i in ring) / len(ring)
    return out, {"ring": len(ring), "blended": blended, "before": before, "after": after}


def level_neck_rings(points, tris, neck_xy, dip, radius=0.0, blend_rings=3, body_bvh=None, standoff=0.008,
                     min_z=None):
    """Make the neck opening a shallow circle near the head instead of a neckline that dives down the chest.

    WHY THIS EXISTS. The user's read of the finished piece was "the neck hem is pulling down the body, it should
    be like a circle near the head". Measured on the fitted SWAT armour, that is literal: the garment has THREE
    rings around the neck and every one of them dives.

        ring                     verts  z range             plan radius about the neck axis
        collar rim   (island 2)     18  1.5884 .. 1.7903    0.0552 .. 0.2079  (mean 0.1383)
        torso hole   (island 0)     14  1.5596 .. 1.7267    0.0806 .. 0.1778  (mean 0.1238)
        collar hem   (island 2)     18  1.5469 .. 1.7069    0.0918 .. 0.1845  (mean 0.1340)

    So the neckline is not a circle in either sense: it drops 20-24 cm from the back of the neck to the front,
    and its radius varies by a factor of 3-4 around the ring. Both come from `set_collar_radius` following the
    BODY, which is right for a shirt whose collar runs down the chest and wrong for a neck opening that is meant
    to read as round and high.

    This raises each ring's low side and never lowers its high side, so nothing is pushed into the shoulders:

        z_floor = (the ring's own highest vertex) - `dip`
        target.z = max(vertex z, z_floor)
        target.xy = the BODY's radius at that azimuth and that z (plus `standoff`), or `radius` when it is given

    The body radius is taken with a HORIZONTAL ray at the clamped height, not by snapping to the nearest surface
    point, because the nearest surface point can be lower and would undo the clamp. A ray that misses keeps the
    vertex's own plan radius instead of averaging over the hits - the `arm_section` bug.

    Every ring near the neck is treated, not just the highest one. `set_collar_radius` takes only the highest
    ring, so on this garment it moved the collar rim and left the torso's own hole dipping 17 cm below it, which
    is the V of skin in the render.

    MEASURED, at dip 0.04 with the neighbour blend widened to 8 rings: the torso's hole goes from a 0.7692 m
    perimeter whose plan radius ran 0.0806..0.1778 m to a 0.5582 m perimeter whose plan radius runs
    0.0838..0.0997 m at z 1.6777..1.7286 - a round opening, at the neck, which is what was asked for. The
    collar's rim and hem follow it. Three things it costs, all recorded because they are the next job:

      * TWO PINK BREAKS appear at the top corners of the chest plate. Not holes: the loop count is 14 before and
        after, and 0 of 1564 vertices are inside the body. The chest cloth was lifted clear of the pecs and the
        body now shows through the MIDDLE of two coarse faces, which no vertex-level test can see.
      * the front of the neck opening rises up to 0.16 m, which stretches the chest panel and the SWAT lettering
        painted on it;
      * the collar's hem and the torso's hole are separate rings on separate islands (2 and 0), so they only stay
        together because their floors happen to land within 1 cm of each other. A dip that made them disagree
        would open a real gap.
    """
    rings = boundary_rings(tris)
    if not rings:
        return points, {}
    chosen = []
    for ring in rings:
        pts = [points[i] for i in ring]
        centre = sum(pts, Vector((0.0, 0.0, 0.0))) / len(pts)
        if (Vector((centre.x - neck_xy.x, centre.y - neck_xy.y, 0.0))).length > 0.12:
            continue
        mean_plan = sum((Vector((p.x - neck_xy.x, p.y - neck_xy.y, 0.0))).length for p in pts) / len(pts)
        if mean_plan > 0.20:
            continue
        # A HEM IS NOT A NECK. The first version of this selected four rings, and the fourth was the waist: its
        # centre is only 0.016 m from the neck axis in plan and its mean plan radius is 0.179 m, so both of the
        # plan tests passed and it was dragged up with the collar. The height test is what separates them.
        if min_z is not None and max(p.z for p in pts) < min_z:
            continue
        chosen.append((ring, pts, max(p.z for p in pts), mean_plan))
    if not chosen:
        return points, {"rings": 0, "why": "no boundary ring within 0.12 m of the neck axis"}

    moves = {}
    report = []
    front = Vector((0.0, -1.0, 0.0))
    for ring, pts, z_top, mean_plan in chosen:
        z_floor = z_top - dip
        before_span = z_top - min(p.z for p in pts)
        raised = 0
        worst = 0.0
        for i in ring:
            p = points[i]
            target = Vector((p.x, p.y, p.z))
            if radius > 0.0:
                dx, dy = p.x - neck_xy.x, p.y - neck_xy.y
                length = (dx * dx + dy * dy) ** 0.5
                if length > 1e-5:
                    target.x = neck_xy.x + dx / length * radius
                    target.y = neck_xy.y + dy / length * radius
            dx, dy = target.x - neck_xy.x, target.y - neck_xy.y
            length = (dx * dx + dy * dy) ** 0.5
            # ONLY THE FRONT OF A NECKLINE CAN COME UP. Raising the SIDE of the ring is what took 306 of 1564
            # vertices inside the body: the ring is 0.085-0.13 m across and the trapezius at z = 1.65 reaches
            # 0.25 m, so a planar circle at collar height would have to pass through the shoulders. A real
            # neckline sits in that valley at the sides and rides up the chest at the front, which is exactly
            # what weighting the clamp by how far FORWARD the vertex is reproduces.
            frontness = 0.0
            if length > 1e-5:
                frontness = max(0.0, (dx / length) * front.x + (dy / length) * front.y)
            if frontness <= 0.0:
                moves.setdefault(i, None)
                continue
            if z_floor > p.z:
                target.z = p.z + (z_floor - p.z) * frontness
                raised += 1
                # A raised vertex would otherwise keep the plan radius it had down on the chest, which for this
                # collar is 0.208 m - a funnel standing off the sternum. So it is moved onto the body's own outer
                # radius at the new height. The back and the sides never reach here, so nothing is flung around
                # the head.
                if body_bvh is not None and length > 1e-5:
                    direction = Vector((dx / length, dy / length, 0.0))
                    start = Vector((neck_xy.x + direction.x * 0.30, neck_xy.y + direction.y * 0.30,
                                    target.z))
                    loc, _nor, _idx, _dist = body_bvh.ray_cast(start, -direction, 0.30)
                    if loc is not None:
                        outer = ((loc.x - neck_xy.x) ** 2 + (loc.y - neck_xy.y) ** 2) ** 0.5
                        want = min(outer + standoff, 0.165)
                        target.x = neck_xy.x + direction.x * want
                        target.y = neck_xy.y + direction.y * want
            delta = target - p
            if delta.length > 1e-6:
                moves[i] = delta
                worst = max(worst, delta.length)
        report.append({"verts": len(ring), "z_top": z_top, "z_floor": z_floor,
                       "span_before": before_span, "raised": raised, "worst": worst,
                       "mean_plan": mean_plan})
    moves = {i: m for i, m in moves.items() if m is not None}

    if not moves:
        return points, {"rings": len(chosen), "moved": 0, "report": report}

    adjacency = [set() for _ in range(len(points))]
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            adjacency[i].add(j)
            adjacency[j].add(i)
    # THE NEIGHBOURS FOLLOW THEIR OWN SIDE, NOT THE AVERAGE OF EVERY RING. The first version gave every
    # neighbour the mean displacement of ALL selected rings, which is right for one ring and wrong for three
    # sitting at different places around the neck: the average points somewhere none of them is going, and it
    # took 307 of 1564 vertices inside the body. Each unselected vertex now takes the average of the neighbours
    # that have ALREADY been assigned, decaying with distance, so the displacement field is continuous.
    assigned = dict(moves)
    out = list(points)
    for i, m in moves.items():
        out[i] = points[i] + m
    blended = 0
    frontier = list(moves)
    for step in range(1, max(1, blend_rings) + 1):
        decay = 1.0 - step / (blend_rings + 1.0)
        pending = {}
        for i in frontier:
            for nb in adjacency[i]:
                if nb in assigned or nb in pending:
                    continue
                acc = Vector((0.0, 0.0, 0.0))
                seen = 0
                for k in adjacency[nb]:
                    if k in assigned:
                        acc += assigned[k]
                        seen += 1
                if seen:
                    pending[nb] = acc * (decay / seen)
        assigned.update(pending)
        for i, m in pending.items():
            out[i] = points[i] + m
        blended += len(pending)
        frontier = list(pending)
    # THE PASS REPORTS ITS OWN PENETRATION, because the gate it tripped reported only a total. A moved vertex is
    # inside when the vector from the nearest body point opposes that point's normal, which is a different test
    # from "distance < 0" - ClosestPoint/`find_nearest` returns a distance, never a sign.
    inside = 0
    if body_bvh is not None:
        for i in moves:
            loc, nor, _idx, _dist = body_bvh.find_nearest(out[i], 0.30)
            if loc is not None and nor is not None and (out[i] - loc).dot(nor) < -0.002:
                inside += 1
    return out, {"rings": len(chosen), "moved": len(moves), "blended": blended,
                 "worst": max(r["worst"] for r in report), "inside": inside, "report": report}


def fit_pants_to_bones(points, tris, L):
    """Put the waist ring on LowerBack and each ankle ring on its own foot bone.

    Measured on the shipped build, the trousers were far from either: the waist ring sat 26.2 cm BELOW LowerBack
    and the ankle rings 29.3 cm ABOVE the feet, because the garment came out 0.441 m tall against a 0.951 m
    source - less than half the length required. This maps them explicitly rather than trusting the scale target:

      1. a vertical remap taking the waist ring to LowerBack.z and the ankle rings to the foot height;
      2. a per-leg horizontal shift taking each ankle ring centre to its own foot bone, blended from the waist
         so the hip end does not move.

    Rings come from open edges, so the waist is the highest ring and the ankles are the other two.
    """
    rings = boundary_rings(tris)
    if len(rings) < 3:
        return points, {}
    stats = []
    for ring in rings:
        pts = [points[i] for i in ring]
        centre = sum(pts, Vector((0.0, 0.0, 0.0))) / len(pts)
        stats.append((centre, ring))
    stats.sort(key=lambda s: -s[0].z)
    waist_c = stats[0][0]
    ankles = [stats[1], stats[2]]

    waist_z = waist_c.z
    ankle_z = sum(a[0].z for a in ankles) / len(ankles)
    target_waist = L["lower_back"].z
    target_ankle = (L["left_foot"].z + L["right_foot"].z) / 2.0
    if abs(waist_z - ankle_z) < 1e-4:
        return points, {}
    scale = (target_waist - target_ankle) / (waist_z - ankle_z)

    feet = {"L": L["left_foot"], "R": L["right_foot"]}
    centres = {}
    for centre, _ring in ankles:
        tag = "L" if (centre.x - waist_c.x) > 0 else "R"
        centres[tag] = centre
    if len(centres) < 2:
        centers = [c for c, _r in ankles]
        centres = {"L": centers[0], "R": centers[1]}
    shift_l = feet["L"] - centres["L"]
    shift_r = feet["R"] - centres["R"]

    span = max(1e-6, waist_z - ankle_z)
    out = []
    moved = 0
    worst = 0.0
    # Blend the two foot targets across the centreline instead of switching at it. A hard left/right test sends a
    # vertex at x=+1 mm to the left foot and its neighbour at x=-1 mm to the right one, and the feet are ~21 cm
    # apart, so the crotch is torn open: measured 4.60x edge stretch with 56 edges over 2x and the worst three
    # sitting on the centreline at z 0.73-0.80, which is exactly the crotch.
    lateral_blend = 0.12
    for p in points:
        t = min(1.0, max(0.0, (waist_z - p.z) / span))
        w = t * t * (3.0 - 2.0 * t)
        nz = target_ankle + (p.z - ankle_z) * scale
        u = max(-1.0, min(1.0, (p.x - waist_c.x) / lateral_blend))
        blend = 0.5 * (1.0 + u)
        blend = blend * blend * (3.0 - 2.0 * blend)
        sx = (shift_r.x * (1.0 - blend) + shift_l.x * blend) * w
        sy = (shift_r.y * (1.0 - blend) + shift_l.y * blend) * w
        q = Vector((p.x + sx, p.y + sy, nz))
        worst = max(worst, (q - p).length)
        moved += 1
        out.append(q)
    return out, {"scale": scale, "waist": (waist_z, target_waist),
                 "ankle": (ankle_z, target_ankle), "moved": moved, "worst": worst}


def _cuff_section_radii(bvh, centre, z, outer=0.30, angles=72):
    """The body's horizontal cross-section about `centre` at height `z`, as radii (m).

    Ray-cast from `outer` metres outside the axis back toward it and keep the first hit: that is
    the body's OUTER surface at each angle. Sampling body VERTICES in a slab instead is too sparse
    here (8 body vertices in a 20 mm slab at the ankle), which is why an earlier probe read a
    180 mm section radius from one stray heel point.
    """
    if bvh is None:
        return []
    cx, cy = centre
    out = []
    for k in range(angles):
        a = 2.0 * math.pi * k / angles
        d = Vector((math.cos(a), math.sin(a), 0.0))
        origin = Vector((cx, cy, z)) + d * outer
        loc, _nor, _idx, dist = bvh.ray_cast(origin, -d, outer)
        if loc is not None:
            out.append(math.hypot(loc.x - cx, loc.y - cy))
    return out


def _cuff_enclosure(bvh, centre, z_lo, height, ease=0.006, steps=5):
    """Radius that contains the body section with `ease` over [z_lo, z_lo + height]."""
    req = 0.0
    for k in range(steps + 1):
        z = z_lo + height * k / float(steps)
        radii = _cuff_section_radii(bvh, centre, z)
        if radii:
            req = max(req, max(radii))
    return (req + ease) if req > 0.0 else None


def restore_trouser_cuffs(points, tris, target_z, blend_rings=8, round_only=False, say=None,
                          body_bvh=None, ankle_xy=None, ease=0.006):
    """Put each trouser leg's own boundary ring back on the body's ankle plane, and back to a circle.

    WHY THIS EXISTS. A trouser's trunk fits well, but the conform/relax family shortens a loose leg
    from the hem: measured on build 347, Hi_Vis_Pants +50 mm, Leather_Pants +62 mm, Police_Pants
    +118 mm above the ankle, with the hem ring's radial spread at 1.7-8.6x. The move is not one ring
    being pushed - it is the whole lower leg relaxing up the body - so no boot-side flag can undo it.

    THE SECOND DEFECT (build 359): anchoring the ring on the ankle plane at the OPENING's own centre
    and radius still left the body outside the cloth. Measured on build 363, the trouser openings
    were centred 62-76 mm INBOARD of the ankle bone (their centre follows the knee, x 0.144, while
    the ankle is at x 0.212), and a ray-cast body section about that centre read 117-181 mm. So the
    cuff was a 62-84 mm circle beside the leg, not around it: 2-7 body vertices per leg in the
    60 mm ankle band sat outside the cloth, deepest 55 mm.

    When `body_bvh` and `ankle_xy` are given (the `ankle` anchor), the ring is therefore centred on
    that leg's own ankle bone and its radius is the body section's requirement over the cuff
    cylinder plus `ease`:

      * section = 72 horizontal rays about the bone at each of 6 heights across the cuff's own
        topological height, first hit = the body's outer surface;
      * radius = max section radius + ease, never below the opening's own mean radius, so the pass
        only ever opens the cuff;
      * the anchor stays as LOW as allowed. Each candidate height from the ankle plane up to
        +40 mm is tried in 5 mm steps, and the first whose required radius fits inside the opening
        radius + 10 mm flare wins. If none does, the height with the smallest requirement is used
        and the ring is opened to it. This is a measurement, not a hand-picked height.

    The two LOWEST boundary loops that are not the waist are the leg openings. The bottom THREE rings
    of each leg are treated as the cuff: each is made planar (own mean height, or the ankle target)
    and circular at that one radius, so the opening is round and the 4%-slab ring measure is a
    ring rather than a diagonal band. The correction fades over `blend_rings` topological rings so
    the leg above it bends instead of stepping. `round_only` keeps each ring's own height - the mode
    for a short's mid-thigh hem, where the ankle plane would be wrong - and never consults the body.

    Positions are world-space and returned as a new list; the caller writes them through the body
    transform exactly like every other pass.
    """
    rings = [r for r in boundary_rings(tris) if len(r) >= 8]
    if len(rings) < 3:
        if say:
            say("      trouser cuff anchor SKIPPED: found %d boundary ring(s), need waist + two legs"
                % len(rings))
        return points, {"cuffs": 0, "reason": "boundary rings"}
    rings.sort(key=lambda r: -sum(points[i].z for i in r) / float(len(r)))
    cuffs = rings[-2:]
    neighbours = [set() for _ in points]
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            neighbours[i].add(j)
            neighbours[j].add(i)
    out = list(points)
    stats = {"cuffs": 0, "moved": 0, "worst": 0.0, "rings": []}
    # THE SHORT'S HEM KEEPS FOUR RINGS. Reducing it to one (to smooth the small inset step where the
    # cylinder meets the ring above) was measured on build 380: circularity held at 0.993-0.994 but
    # the bottom-4% STRETCH rose from 1.06-1.11 to 1.75-2.20, past the 1.5 target. The step stays;
    # a cosmetic tidy may not cost a passing fit metric. Long pants solve a per-ring enclosure.
    fixed = min(4, blend_rings)
    midline = sorted(p.x for p in points)[len(points) // 2] if points else 0.0
    for ring in cuffs:
        # BFS layers outward from this leg's opening ring.
        layer = {i: 0 for i in ring}
        prev = list(ring)
        for step in range(1, blend_rings + 1):
            nxt = []
            for i in prev:
                for j in neighbours[i]:
                    if j not in layer:
                        layer[j] = step
                        nxt.append(j)
            prev = nxt
            if not prev:
                break
        by_layer = {}
        for i, k in layer.items():
            by_layer.setdefault(k, []).append(i)
        disp = {}
        z_ins = []
        r_in = None
        base_r = None
        base_c = None
        z0 = None
        layer_z = {}
        for k in range(fixed):
            pts_k = by_layer.get(k) or []
            if not pts_k:
                continue
            c = sum((points[i] for i in pts_k), Vector((0.0, 0.0, 0.0))) / float(len(pts_k))
            rad = [math.hypot(points[i].x - c.x, points[i].y - c.y) for i in pts_k]
            mean_r = sum(rad) / float(len(rad))
            if k == 0:
                z_ins.append(float(c.z))
                r_in = (mean_r, max(rad) / max(min(rad), 1e-9))
                base_r = mean_r
                base_c = (c.x, c.y)
                z0 = float(c.z)
            layer_z[k] = float(c.z) - (z0 if z0 is not None else float(c.z))
        # ---- the ENCLOSURE solve (ankle anchor only; `round` never opens the cuff)
        # The candidate heights start at the ANKLE PLANE (`target_z`), not at the garment's current
        # opening: the conform has already lifted the hem (Leather M sat at 0.1655 against a 0.1035
        # ankle), and solving from the lifted height asked for a 92 mm ring on a 30 mm calf.
        anchor0 = z0 if round_only else float(target_z)
        cuff_target = anchor0
        solved = None
        if (not round_only) and body_bvh is not None and ankle_xy:
            side = "L" if (base_c[0] - midline) > 0.0 else "R"
            bone = ankle_xy.get(side)
            if bone is not None:
                centre = (float(bone.x), float(bone.y))
                cyl_h = max(0.0, max(layer_z.values()) if layer_z else 0.0)
                # THE ANKLE BAND is the measured 60 mm above the ring, not the whole 4-ring
                # cylinder: on a coarse trouser the four rings span up to 154 mm, and demanding
                # containment to the top of the calf asked for a 91 mm ring on a 63 mm opening
                # (Camo M). 60 mm is the band the render review and the body-through metric use.
                cyl_h = min(max(cyl_h, 0.005), 0.060)
                cap = base_r + 0.010
                best = None
                for step in range(0, 9):            # 0, 5, ... 40 mm above the ankle plane
                    dz = 0.005 * step
                    req = _cuff_enclosure(body_bvh, centre, anchor0 + dz, cyl_h, ease=ease)
                    if req is None:
                        continue
                    if best is None or req < best[2] - 1e-9:
                        best = (dz, req, req)
                    if req <= cap:
                        best = (dz, req, req)
                        break
                if best is not None:
                    dz, req, _ = best
                    cuff_target = anchor0 + dz
                    base_c = centre
                    base_r = max(base_r, req)
                    solved = {"dz_mm": 1000.0 * dz, "need_mm": 1000.0 * req,
                              "r_mm": 1000.0 * base_r, "cyl_h_mm": 1000.0 * cyl_h,
                              "side": side}
        # A COARSE TROUSER'S FOUR RINGS CAN SPAN 130 mm. One cylinder at the band's radius is then
        # still inside the calf at its top: Camo_Pants measured 31 vertices / 33 face centres inside
        # the body. Each fixed ring therefore takes the max of that one radius and the body section
        # AT ITS OWN HEIGHT, so the cuff follows the calf instead of guessing one radius for it.
        ring_r = {}
        if solved:
            for k in range(fixed):
                if k not in layer_z:
                    continue
                req_k = _cuff_enclosure(body_bvh, base_c, cuff_target + layer_z[k], 0.0, ease=ease)
                ring_r[k] = max(base_r, req_k) if req_k is not None else base_r
        for k in range(fixed):
            pts_k = by_layer.get(k) or []
            if not pts_k:
                continue
            c = sum((points[i] for i in pts_k), Vector((0.0, 0.0, 0.0))) / float(len(pts_k))
            rad = [math.hypot(points[i].x - c.x, points[i].y - c.y) for i in pts_k]
            # ONE centre for the whole cuff, and one radius for the band's bottom ring; the rings
            # above it may need their own (larger) radius to stay outside a widening calf.
            mean_r = ring_r.get(k, base_r) if ring_r else (base_r if base_r is not None else mean_r)
            cx, cy = base_c if base_c is not None else (c.x, c.y)
            zk = (float(c.z) if round_only else cuff_target + (float(c.z) - z0))
            for i, d in zip(pts_k, rad):
                p = points[i]
                if d > 1e-9:
                    tgt = Vector((cx + (p.x - c.x) * mean_r / d,
                                  cy + (p.y - c.y) * mean_r / d, zk))
                else:
                    tgt = Vector((cx, cy, zk))
                disp[i] = tgt - p
        # remaining layers: average the previous layer's correction, at a fading weight
        for k in range(fixed, blend_rings + 1):
            pts_k = by_layer.get(k) or []
            prev_k = by_layer.get(k - 1) or []
            if not pts_k or not prev_k:
                continue
            avg = sum((disp[i] for i in prev_k if i in disp), Vector((0.0, 0.0, 0.0))) \
                / float(max(1, len(prev_k)))
            for i in pts_k:
                disp[i] = avg.copy()
        for i, d in disp.items():
            k = layer.get(i, 0)
            w = 1.0 if k < fixed else max(0.0, 1.0 - (k - fixed + 1) / float(blend_rings + 2 - fixed))
            q = points[i] + d * w
            stats["worst"] = max(stats["worst"], (q - points[i]).length)
            out[i] = q
            stats["moved"] += 1
        stats["cuffs"] += 1
        rec = {"n": len(ring), "z_in": z_ins[0] if z_ins else 0.0,
               "z_out": cuff_target if not round_only else (z_ins[0] if z_ins else 0.0),
               "radius_in_mm": (r_in[0] * 1000.0) if r_in else 0.0,
               "radius_out_mm": (base_r * 1000.0) if base_r else 0.0,
               "stretch_in": (r_in[1] if r_in else 1.0)}
        if solved:
            rec.update(solved)
        stats["rings"].append(rec)
    if say:
        say("      trouser cuff anchor: %d cuff ring(s), %s, %d vertices, worst %.4f m"
            % (stats["cuffs"], "round only" if round_only else "target z %.4f" % target_z,
               stats["moved"], stats["worst"]))
        for r in stats["rings"]:
            say("        cuff %d verts: z %.4f -> %.4f, radius %.1f -> %.1f mm, radial stretch before %.2f%s"
                % (r["n"], r["z_in"], r["z_out"], r["radius_in_mm"], r.get("radius_out_mm", 0.0),
                   r["stretch_in"],
                   (", enclosure %s +%.0f mm: need %.1f mm over %.0f mm"
                    % (r["side"], r["dz_mm"], r["need_mm"], r["cyl_h_mm"])) if "need_mm" in r else ""))
    return out, stats


def insert_gusset(points, tris, bvh, band=0.09, cuts=1, standoff=0.010, source_obj=None, lift=0.0):
    """Insert a ring of geometry across the CROTCH only, then pull the new vertices onto the body.

    A targeted replacement for refining by edge length. Measuring showed the source spans the crotch with a
    handful of large triangles, so the fitted surface bridges it as a flat shelf; a length threshold refined the
    whole garment and produced slivers that the stretch cap then folded into black shards.

    The crotch is detected topologically rather than by a box: a vertex is LEFT, RIGHT or NEUTRAL by its X
    distance from the garment centre, and a bridging face is one that contains a LEFT vertex AND a RIGHT vertex -
    that is exactly a face spanning the two leg tubes. Only those faces are subdivided, and only the newly
    created vertices are projected onto the body, so the rest of the mesh is untouched.

    UVs are carried through by subdividing Blender's own mesh data (`source_obj`) rather than a bare point list:
    bmesh interpolates loop UVs across new vertices, so the camo texture survives the insertion. Without this the
    rebuilt mesh came out with no UV layer at all and every gusset variant rendered flat black.

    Returns new points, new tris, per-LOOP uvs (or None), and stats.
    """
    import bmesh

    bm = bmesh.new()
    uv_layer = None
    if source_obj is not None and source_obj.data.uv_layers.active is not None:
        bm.from_mesh(source_obj.data)
        if len(bm.verts) == len(points):
            bm.verts.ensure_lookup_table()
            for i, v in enumerate(bm.verts):
                v.co = points[i]
            uv_layer = bm.loops.layers.uv.active
        else:
            bm.free()
            bm = bmesh.new()
    if uv_layer is None:
        bverts = [bm.verts.new(p) for p in points]
        bm.verts.ensure_lookup_table()
        for tri in tris:
            try:
                bm.faces.new([bverts[i] for i in tri])
            except ValueError:
                continue
    bm.faces.ensure_lookup_table()
    bm.verts.ensure_lookup_table()
    made = len(bm.faces)
    if made == 0:
        bm.free()
        return points, tris, None, {}

    centre_x = sum(p.x for p in points) / len(points)

    def side_of(v):
        if v.co.x > centre_x + band:
            return 1
        if v.co.x < centre_x - band:
            return -1
        return 0

    bridging = set()
    for f in bm.faces:
        sides = {side_of(v) for v in f.verts}
        if 1 in sides and -1 in sides:
            bridging.add(f)
    if not bridging:
        bm.free()
        return points, tris, None, {"bridge_faces": 0, "new_verts": 0}
    edges = set()
    for f in bridging:
        for e in f.edges:
            edges.add(e)

    result = bmesh.ops.subdivide_edges(bm, edges=list(edges), cuts=max(1, cuts), use_grid_fill=True)
    inner = result.get("geom_inner", [])
    new_verts = [g for g in inner if isinstance(g, bmesh.types.BMVert)]

    projected = 0
    for v in new_verts:
        loc, nor, _idx, _dist = bvh.find_nearest(v.co, 0.30)
        if loc is None or nor is None:
            continue
        v.co = loc + nor * standoff
        projected += 1

    # Nearest-surface projection alone is why the gusset adds geometry but does not change the SHAPE: under the
    # crotch the nearest body surface is the inner thigh, so every new vertex lands on a thigh and the patch stays
    # a flat bridge - measured, 54 new vertices produced a crotch indistinguishable from the un-gusseted control.
    # Lifting toward the crotch seam turns the patch into a dome that follows the body instead of spanning it.
    if lift > 0.0 and new_verts:
        centre = Vector((0.0, 0.0, 0.0))
        for v in new_verts:
            centre += v.co
        centre = centre / len(new_verts)
        span = 0.0
        for v in new_verts:
            span = max(span, (v.co - centre).length)
        if span > 1e-6:
            for v in new_verts:
                t = 1.0 - min(1.0, (v.co - centre).length / span)
                w = t * t * (3.0 - 2.0 * t)
                v.co = Vector((v.co.x, v.co.y, v.co.z + lift * w))

    bm.verts.index_update()
    out_points = [Vector(v.co) for v in bm.verts]
    out_tris = [tuple(v.index for v in f.verts) for f in bm.faces]
    out_uvs = None
    if uv_layer is not None:
        out_uvs = []
        for f in bm.faces:
            for loop in f.loops:
                uv = loop[uv_layer].uv
                out_uvs.append((uv.x, uv.y))
    bm.free()
    return out_points, out_tris, out_uvs, {"bridge_faces": len(bridging), "new_verts": len(new_verts),
                                               "projected": projected, "lift": lift}

def cut_inseam(points, tris, source_obj, offset=0.012, cuts=1):
    """Cut an INSEAM down the inner side of each leg - the seam that actually runs between the legs.

    The earlier rise-seam cut bisected the MIDLINE plane. That plane only meets cloth above the crotch, where it
    produces the centre-front/centre-back waist seam; below the crotch the midline is empty air between two leg
    tubes, so no leg was ever cut. Hence "the seams around the waist" and nothing between the legs.

    An inseam is a line on each leg's inner surface. For each side this finds that leg's innermost point (the
    x closest to centre that the leg reaches), places a plane just inside it, and bisects only that leg's faces
    below the leg split. Two planes, one per leg, so the seam is between the legs on both of them.

    UVs survive because this cuts Blender's own mesh data.
    """
    import bmesh

    if offset <= 0.0 or source_obj is None:
        return points, tris, None, {"seam_verts": 0}
    if source_obj.data.uv_layers.active is None:
        return points, tris, None, {"seam_verts": 0}
    bm = bmesh.new()
    bm.from_mesh(source_obj.data)
    if len(bm.verts) != len(points):
        bm.free()
        return points, tris, None, {"seam_verts": 0}
    bm.verts.ensure_lookup_table()
    for i, v in enumerate(bm.verts):
        v.co = points[i]
    uv_layer = bm.loops.layers.uv.active
    bm.faces.ensure_lookup_table()

    xs = [v.co.x for v in bm.verts]
    centre_x = (min(xs) + max(xs)) * 0.5
    zs = sorted(v.co.z for v in bm.verts)
    step = (zs[-1] - zs[0]) / 200.0
    split_z = None
    for k in range(200):
        z = zs[0] + step * k
        if any(abs(v.co.z - z) <= step and abs(v.co.x - centre_x) < 0.012 for v in bm.verts):
            split_z = z
            break
    if split_z is None:
        bm.free()
        return points, tris, None, {"seam_verts": 0}

    seam_verts = 0
    planes = []
    for side in (1.0, -1.0):
        leg = [v for v in bm.verts if (v.co.x - centre_x) * side > 0.0]
        if not leg:
            continue
        # innermost point this leg reaches, then step just inside it so the plane actually crosses the tube
        inner = min(abs(v.co.x - centre_x) for v in leg)
        plane_x = centre_x + side * (inner + offset)
        planes.append(round(plane_x, 4))
        faces = [f for f in bm.faces
                 if (sum(v.co.x for v in f.verts) / len(f.verts) - centre_x) * side > 0.0
                 and (sum(v.co.z for v in f.verts) / len(f.verts)) < split_z]
        if not faces:
            continue
        if cuts > 0:
            edges = set()
            for f in faces:
                for e in f.edges:
                    edges.add(e)
            bmesh.ops.subdivide_edges(bm, edges=list(edges), cuts=cuts, use_grid_fill=True)
            bm.faces.ensure_lookup_table()
            bm.verts.ensure_lookup_table()
            faces = [f for f in bm.faces
                     if (sum(v.co.x for v in f.verts) / len(f.verts) - centre_x) * side > 0.0
                     and (sum(v.co.z for v in f.verts) / len(f.verts)) < split_z]
        geom = []
        seen_e, seen_v = set(), set()
        for f in faces:
            geom.append(f)
            for e in f.edges:
                if e.index not in seen_e:
                    seen_e.add(e.index)
                    geom.append(e)
            for v in f.verts:
                if v.index not in seen_v:
                    seen_v.add(v.index)
                    geom.append(v)
        result = bmesh.ops.bisect_plane(bm, geom=geom, dist=1e-6,
                                        plane_co=(plane_x, 0.0, 0.0), plane_no=(1.0, 0.0, 0.0),
                                        clear_inner=False, clear_outer=False)
        seam_verts += len([g for g in result.get("geom_cut", []) if isinstance(g, bmesh.types.BMVert)])

    bm.verts.index_update()
    out_points = [Vector(v.co) for v in bm.verts]
    out_tris = [tuple(v.index for v in f.verts) for f in bm.faces]
    out_uvs = []
    for f in bm.faces:
        for loop in f.loops:
            uv = loop[uv_layer].uv
            out_uvs.append((uv.x, uv.y))
    stats = {"seam_verts": seam_verts, "planes": planes, "split_z": split_z,
             "verts": len(out_points), "faces": len(out_tris)}
    bm.free()
    return out_points, out_tris, out_uvs, stats


def cut_crotch_seam(points, tris, source_obj, band_below=0.14, band_above=0.08, cuts=1):
    """Cut a real rise seam into the crotch: bisect the midline only where the legs join.

    The fitting-side attempts each moved the failure rather than fixing it (pinch widened the gap but left a flat
    panel, gusset added geometry that still spanned, weld collapsed to a spike), because about thirteen triangles
    cannot represent a crotch. Real trousers put a SEAM there - a centre-front/centre-back rise seam meeting at
    the crotch - which is a curve in the mesh, not a deformation of it.

    Finds where the garment stops being two separate legs, subdivides that band for resolution, then bisects it on
    the midline plane. UVs survive because this cuts Blender's own mesh data, which interpolates loop UVs.

    Returns points, tris, per-loop uvs, stats.
    """
    import bmesh

    if band_below <= 0.0 or source_obj is None:
        return points, tris, None, {"seam_verts": 0}
    bm = bmesh.new()
    if source_obj.data.uv_layers.active is None:
        bm.free()
        return points, tris, None, {"seam_verts": 0}
    bm.from_mesh(source_obj.data)
    if len(bm.verts) != len(points):
        bm.free()
        return points, tris, None, {"seam_verts": 0}
    bm.verts.ensure_lookup_table()
    for i, v in enumerate(bm.verts):
        v.co = points[i]
    uv_layer = bm.loops.layers.uv.active
    bm.faces.ensure_lookup_table()

    xs = [v.co.x for v in bm.verts]
    centre_x = (min(xs) + max(xs)) * 0.5
    zs = sorted(v.co.z for v in bm.verts)
    step = (zs[-1] - zs[0]) / 200.0
    split_z = None
    for k in range(200):
        z = zs[0] + step * k
        if any(abs(v.co.z - z) <= step and abs(v.co.x - centre_x) < 0.012 for v in bm.verts):
            split_z = z
            break
    if split_z is None:
        bm.free()
        return points, tris, None, {"seam_verts": 0}

    lo = split_z - band_below
    hi = split_z + band_above

    def band_faces(top):
        return [f for f in bm.faces
                if lo <= (sum(v.co.z for v in f.verts) / len(f.verts)) <= top
                and max(abs(v.co.x - centre_x) for v in f.verts) < 0.16]

    faces = band_faces(hi)
    if not faces:
        bm.free()
        return points, tris, None, {"seam_verts": 0}

    if cuts > 0:
        edges = set()
        for f in faces:
            for e in f.edges:
                edges.add(e)
        bmesh.ops.subdivide_edges(bm, edges=list(edges), cuts=cuts, use_grid_fill=True)
        bm.faces.ensure_lookup_table()
        bm.verts.ensure_lookup_table()
        faces = band_faces(hi + band_above)

    geom = []
    seen_e, seen_v = set(), set()
    for f in faces:
        geom.append(f)
        for e in f.edges:
            if e.index not in seen_e:
                seen_e.add(e.index)
                geom.append(e)
        for v in f.verts:
            if v.index not in seen_v:
                seen_v.add(v.index)
                geom.append(v)
    result = bmesh.ops.bisect_plane(bm, geom=geom, dist=1e-6,
                                    plane_co=(centre_x, 0.0, 0.0), plane_no=(1.0, 0.0, 0.0),
                                    clear_inner=False, clear_outer=False)
    cut_verts = [g for g in result.get("geom_cut", []) if isinstance(g, bmesh.types.BMVert)]

    # NO recalc_face_normals: the trousers are an open shell (two leg tubes), so a global recalc flips the whole
    # garment inside out and every seam variant renders black - measured on all nine columns of the first lineup.
    # bisect_plane and subdivide_edges preserve the existing winding, so there is nothing to fix.
    bm.verts.index_update()
    out_points = [Vector(v.co) for v in bm.verts]
    out_tris = [tuple(v.index for v in f.verts) for f in bm.faces]
    out_uvs = []
    for f in bm.faces:
        for loop in f.loops:
            uv = loop[uv_layer].uv
            out_uvs.append((uv.x, uv.y))
    stats = {"seam_verts": len(cut_verts), "verts": len(out_points), "faces": len(out_tris),
             "split_z": split_z, "band": (lo, hi)}
    bm.free()
    return out_points, out_tris, out_uvs, stats


def weld_crotch_to_legs(points, tris, source_obj, body_points, gap=0.050, reach=0.060):
    """Weld the bridging crotch vertices onto vertices on their OWN leg, removing the sheet between the legs.

    This is the user edit read back as an operation. In the pinch gallery they knifed the crotch and deleted
    vertices, taking pants_01 from 507 verts / 484 faces to 508 / 469 - the intent being that each centreline
    vertex should rejoin a vertex on the same leg rather than span to the other one.

    pinching only pushes those vertices outward; the bridging faces survive as thin spans. This instead MOVES each
    bridging vertex onto the nearest vertex on its own side and then welds the coincident pair, so the faces that
    crossed the gap are removed rather than stretched.

    Works on Blender mesh data when available so loop UVs survive the weld, exactly as insert_gusset does.
    Returns new points, tris, uvs, stats.
    """
    import bmesh

    if not body_points:
        return points, tris, None, {"welded": 0}
    centre_x = sum(p.x for p in points) / len(points)
    body_cx = sum(p.x for p in body_points) / len(body_points)
    zs = sorted(p.z for p in body_points)
    lo, hi = zs[0], zs[-1]
    step = (hi - lo) / 80.0
    crotch_z = None
    for k in range(80):
        z = lo + step * k
        near = [p for p in body_points if abs(p.z - z) <= step]
        if near and min(abs(p.x - body_cx) for p in near) < 0.010:
            crotch_z = z
            break
    if crotch_z is None:
        return points, tris, None, {"welded": 0}

    bm = bmesh.new()
    uv_layer = None
    if source_obj is not None and source_obj.data.uv_layers.active is not None:
        bm.from_mesh(source_obj.data)
        if len(bm.verts) == len(points):
            bm.verts.ensure_lookup_table()
            for i, v in enumerate(bm.verts):
                v.co = points[i]
            uv_layer = bm.loops.layers.uv.active
        else:
            bm.free()
            bm = bmesh.new()
    if uv_layer is None:
        bverts = [bm.verts.new(p) for p in points]
        bm.verts.ensure_lookup_table()
        for tri in tris:
            try:
                bm.faces.new([bverts[i] for i in tri])
            except ValueError:
                continue
    bm.verts.ensure_lookup_table()

    bridging = [v for v in bm.verts
                if abs(v.co.x - centre_x) < gap and v.co.z <= crotch_z]
    targets = [v for v in bm.verts if abs(v.co.x - centre_x) >= gap * 1.2]
    welded = 0
    for v in bridging:
        side = 1.0 if v.co.x >= centre_x else -1.0
        best = None
        for w in targets:
            if (w.co.x - centre_x) * side <= 0:
                continue
            dz = abs(w.co.z - v.co.z)
            if dz > reach:
                continue
            d = (w.co - v.co).length
            if best is None or d < best[0]:
                best = (d, w)
        if best is None:
            continue
        v.co = best[1].co.copy()
        welded += 1

    before = len(bm.verts)
    bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=1e-4)
    removed = before - len(bm.verts)

    bm.verts.index_update()
    out_points = [Vector(v.co) for v in bm.verts]
    out_tris = [tuple(v.index for v in f.verts) for f in bm.faces]
    out_uvs = None
    if uv_layer is not None:
        out_uvs = []
        for f in bm.faces:
            for loop in f.loops:
                uv = loop[uv_layer].uv
                out_uvs.append((uv.x, uv.y))
    stats = {"welded": welded, "removed": removed, "crotch_z": crotch_z,
             "verts": len(out_points), "faces": len(out_tris)}
    bm.free()
    return out_points, out_tris, out_uvs, stats


def pinch_inseam(points, tris, bvh, body_points, gap=0.045, ramp=0.12):
    """Push each leg's inner wall back onto its own leg, so the crotch stops bridging the gap.

    Measured, this is what the wingsuit actually is. Banding the garment horizontally and reporting the smallest
    distance from the centreline:

        body UMA_Human_Male   55.6 mm apart between the legs at crotch height
        source trousers       25.1 mm, and ZERO faces crossing the centreline - no membrane in the source at all
        fitted trousers        8.1 mm, with 10 faces spanning the centreline

    So the source has no membrane and the body leaves a 5.6 cm gap, but projection pulled both inner walls to
    within 8 mm of each other and the faces between them bridge it. That sheet is what reads as a wing.

    A gusset makes it worse, which is why every lift variant looked alike: adding geometry to a bridge that should
    not be broad only smooths it. This narrows the bridge instead - vertices nearer the centreline than `gap` are
    pushed out to `gap` on their own side, ramped in over `ramp` metres below the body crotch.
    """
    if gap <= 0.0 or not body_points:
        return points, {}
    centre_x = sum(p.x for p in points) / len(points)
    body_cx = sum(p.x for p in body_points) / len(body_points)
    zs = sorted(p.z for p in body_points)
    lo, hi = zs[0], zs[-1]
    step = (hi - lo) / 80.0

    # the body crotch: the lowest height at which the body itself has geometry on the centreline
    crotch_z = None
    for k in range(80):
        z = lo + step * k
        near = [p for p in body_points if abs(p.z - z) <= step]
        if near and min(abs(p.x - body_cx) for p in near) < 0.010:
            crotch_z = z
            break
    if crotch_z is None:
        return points, {}

    out = []
    widened = 0
    worst = 0.0
    for p in points:
        if abs(p.x - centre_x) >= gap or p.z > crotch_z:
            out.append(p)
            continue
        t = min(1.0, max(0.0, (crotch_z - p.z) / max(1e-6, ramp)))
        w = t * t * (3.0 - 2.0 * t)
        if w <= 1e-4:
            out.append(p)
            continue
        side = 1.0 if p.x >= centre_x else -1.0
        q = Vector((p.x + (centre_x + side * gap - p.x) * w, p.y, p.z))
        out.append(q)
        moved = (q - p).length
        if moved > 0.001:
            widened += 1
            worst = max(worst, moved)
    return out, {"widened": widened, "worst": worst, "crotch_z": crotch_z, "gap": gap}


def cap_edge_stretch(points, tris, ref_points, cap=1.8, passes=6):
    """Pull edges back to at most `cap` times their reference length.

    A stretch cap in this form, applied AFTER the bone fit, is what the crotch actually needs. Measured on the
    fitted trousers: max edge stretch 4.47x, 57 edges over 2x, and the worst three on the centreline at
    z 0.73-0.80 - the crotch - where a 6.1 mm source edge had been pulled out to 27.5 mm. Blending the left and
    right foot targets across the centreline did NOT fix it (4.60x -> 4.47x), because the tear is not the
    left/right switch: it is each vertex projecting independently onto the crease between the legs, so
    neighbours land on opposite sides of it. Clamping the edge length bounds that directly.
    """
    if cap <= 1.0 or not passes:
        return points, {}
    edges = set()
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            edges.add((i, j) if i < j else (j, i))
    pts = [p.copy() for p in points]
    clamped = 0
    worst = 0.0
    for _pass in range(passes):
        changed = 0
        for (i, j) in edges:
            ref = (ref_points[i] - ref_points[j]).length
            if ref < 2e-3:                 # sub-2 mm source edges are noise; clamping them pinches the mesh
                continue
            cur = (pts[i] - pts[j]).length
            limit = ref * cap
            if cur <= limit:
                continue
            excess = (cur - limit) * 0.5
            direction = (pts[j] - pts[i]).normalized()
            pts[i] = pts[i] + direction * excess
            pts[j] = pts[j] - direction * excess
            worst = max(worst, cur - limit)
            changed += 1
        clamped += changed
        if changed == 0:
            break
    return pts, {"clamps": clamped, "worst": worst}


def lower_patch(points, centre, radius, amount, mirror=False, blend=1.0):
    """Lower a LOCAL patch of the garment, with a smooth falloff and an optional mirror across X.

    Measured from a hand edit: 12 vertices on one side were moved down by up to 44.9 mm (mean 26.6 mm) at
    x -0.44..-0.92, z 1.64..1.73, and nothing else moved. Broad operations are wrong for this - a shoulder lift
    across 197 vertices took the match to the edit from 97.5% to 76.1% within 5 mm - so the correction has to be
    a patch of about this size, not a region.
    """
    if amount == 0.0 or centre is None:
        return points, {}
    out = []
    moved = 0
    worst = 0.0
    centres = [centre]
    if mirror:
        centres.append(Vector((-centre.x - 2.0 * 0.0, centre.y, centre.z)))
    for p in points:
        best = 0.0
        for c in centres:
            d = (p - c).length
            if d >= radius:
                continue
            t = 1.0 - d / radius
            w = t * t * (3.0 - 2.0 * t)
            best = max(best, w)
        if best <= 1e-4:
            out.append(p)
            continue
        dz = -amount * best * blend
        out.append(Vector((p.x, p.y, p.z + dz)))
        moved += 1
        worst = max(worst, abs(dz))
    return out, {"moved": moved, "worst": worst}


def drop_region(points, tris, seeds, rings=2, amount=0.0):
    """Lower a region by `amount`, weighted 1.0 on the seed ring and fading out over `rings` steps."""
    if amount == 0.0 or not seeds:
        return points, {}
    adjacency = [set() for _ in range(len(points))]
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            adjacency[i].add(j)
            adjacency[j].add(i)
    region = {i: 0 for i in seeds}
    frontier = list(seeds)
    for d in range(1, max(1, rings) + 1):
        nxt = []
        for v in frontier:
            for nb in adjacency[v]:
                if nb not in region:
                    region[nb] = d
                    nxt.append(nb)
        frontier = nxt
        if not frontier:
            break
    out = list(points)
    worst = 0.0
    for i, d in region.items():
        falloff = 1.0 if d == 0 else max(0.0, 1.0 - d / (rings + 1.0))
        dz = -amount * falloff
        out[i] = Vector((points[i].x, points[i].y, points[i].z + dz))
        worst = max(worst, abs(dz))
    return out, {"moved": len(region), "worst": worst}


def smooth_region(points, tris, seeds, rings=3, passes=6, strength=0.6, max_step=0.004):
    """Laplacian-smooth a region defined by graph distance from seed vertices.

    Reproduces a hand edit that was MEASURED, not guessed. Diffing the edited shirt against an untouched copy
    showed 31 of 481 vertices moved toward the average of their neighbours (a smoothing signature on 31 of 31),
    concentrated at the collar ring (13 vertices, up to 44.7 mm) and one sleeve opening (12 vertices, up to
    33.4 mm), net direction downward. That is a local smooth, so this stage produces it rather than a bespoke
    displacement table fitted to one edit.
    """
    if passes <= 0 or not seeds:
        return points, {}
    adjacency = [set() for _ in range(len(points))]
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            adjacency[i].add(j)
            adjacency[j].add(i)
    region = {i: 0 for i in seeds}
    frontier = list(seeds)
    for d in range(1, max(1, rings) + 1):
        nxt = []
        for v in frontier:
            for nb in adjacency[v]:
                if nb not in region:
                    region[nb] = d
                    nxt.append(nb)
        frontier = nxt
        if not frontier:
            break

    pts = [p.copy() for p in points]
    moves = 0
    worst = 0.0
    for _p in range(passes):
        updated = list(pts)
        for i, d in region.items():
            if not adjacency[i]:
                continue
            avg = Vector((0.0, 0.0, 0.0))
            for nb in adjacency[i]:
                avg += pts[nb]
            avg = avg / len(adjacency[i])
            falloff = 1.0 if d == 0 else max(0.15, 1.0 - d / (rings + 1.0))
            step = (avg - pts[i]) * strength * falloff
            if step.length > max_step:
                step = step.normalized() * max_step
            updated[i] = pts[i] + step
            moves += 1
            worst = max(worst, step.length)
        pts = updated
    return pts, {"region": len(region), "moves": moves, "worst": worst}


def seat_cuff_rings(points, tris, L, body_bvh, standoff=0.008, blend_rings=2):
    """Seat the TOP, LEFT and RIGHT of each sleeve opening onto the arm surface, leaving the armpit alone.

    The opposite mask to `circularise_cuffs(underarm_only=True)`. There the bottom of the ring was corrected and
    the top held still; here the bottom is held still and the upper arc is seated on the body, because the
    opening drifts away from the mesh across its top and sides while the underarm portion is right.

    Each seated vertex snaps to the nearest body point plus `standoff`, weighted so nothing below the horizontal
    midline of the ring moves.
    """
    rings = boundary_rings(tris)
    if len(rings) < 4 or body_bvh is None:
        return points, {"cuffs": []}
    stats = []
    for ring in rings:
        pts = [points[i] for i in ring]
        centre = sum(pts, Vector((0.0, 0.0, 0.0))) / len(pts)
        stats.append((centre.z, ring, centre))
    stats.sort(key=lambda s: -s[0])
    cuffs = [stats[1], stats[2]]

    adjacency = [set() for _ in range(len(points))]
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            adjacency[i].add(j)
            adjacency[j].add(i)

    moves = {}
    report = []
    for _z, ring, centre in cuffs:
        best = None
        for a, b in ((L["left_arm"], L["left_hand"]), (L["right_arm"], L["right_hand"])):
            ab = b - a
            denom = max(1e-9, ab.dot(ab))
            t = max(0.0, min(1.4, (centre - a).dot(ab) / denom))
            closest = a + ab * t
            dist = (centre - closest).length
            if best is None or dist < best[0]:
                best = (dist, ab.normalized())
        _dist, axis = best
        up = Vector((0.0, 0.0, 1.0))
        up_perp = up - axis * up.dot(axis)
        if up_perp.length > 1e-6:
            up_perp.normalize()

        seated = 0
        for i in ring:
            p = points[i]
            rel = p - centre
            perp = rel - axis * rel.dot(axis)
            weight = 1.0
            if perp.length > 1e-6 and up_perp.length > 1e-6:
                c = perp.normalized().dot(up_perp)      # 1 = top of the ring, -1 = armpit side
                if c <= -0.60:
                    weight = 0.0
                elif c < -0.15:
                    t = (c + 0.60) / 0.45
                    weight = t * t * (3.0 - 2.0 * t)
            if weight <= 1e-4:
                continue
            loc, nor, _idx, _d = body_bvh.find_nearest(p, 0.30)
            if loc is None or nor is None:
                continue
            moves[i] = (loc + nor * standoff - p) * weight
            seated += 1
        report.append((len(ring), seated))

    share = {i: 1.0 for i in moves}
    frontier = set(moves)
    for step in range(1, max(1, blend_rings) + 1):
        weight = 1.0 - step / (blend_rings + 1.0)
        nxt = set()
        for i in frontier:
            for nb in adjacency[i]:
                if nb in share:
                    continue
                share[nb] = weight
                nxt.add(nb)
        frontier = nxt

    out = list(points)
    for i, weight in share.items():
        if i in moves:
            out[i] = points[i] + moves[i] * min(1.0, weight)
    return out, {"cuffs": report, "moved": len(moves)}


def orient_cuffs(points, tris, L, factor=1.0, blend_rings=2):
    """Rotate each sleeve opening so its plane faces ALONG the arm instead of upward.

    A sleeve opening is a hole whose normal points down the arm. These come out facing upward because the cuff
    ring is a boundary loop that every projection stage drags toward the nearest body surface, and the surface
    under the arm is lower than the surface on top, which tilts the whole ring.

    The ring's own normal comes from its vertices (Newell), and the rotation that takes it to the arm axis is
    applied about the ring centre, slerped by `factor` so it can be dialled in. This is an ORIENTATION fix and
    independent of radius: the underarm-only radius correction holds the top of the ring still on purpose, so it
    cannot change the tilt.
    """
    rings = boundary_rings(tris)
    if len(rings) < 4:
        return points, {"cuffs": []}
    stats = []
    for ring in rings:
        pts = [points[i] for i in ring]
        centre = sum(pts, Vector((0.0, 0.0, 0.0))) / len(pts)
        stats.append((centre.z, ring, centre))
    stats.sort(key=lambda s: -s[0])
    cuffs = [stats[1], stats[2]]

    adjacency = [set() for _ in range(len(points))]
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            adjacency[i].add(j)
            adjacency[j].add(i)

    moves = {}
    report = []
    for _z, ring, centre in cuffs:
        best = None
        for a, b in ((L["left_arm"], L["left_hand"]), (L["right_arm"], L["right_hand"])):
            ab = b - a
            denom = max(1e-9, ab.dot(ab))
            t = max(0.0, min(1.4, (centre - a).dot(ab) / denom))
            closest = a + ab * t
            dist = (centre - closest).length
            if best is None or dist < best[0]:
                best = (dist, ab.normalized())
        _dist, arm_dir = best

        pts = [points[i] for i in ring]
        normal = Vector((0.0, 0.0, 0.0))
        for k in range(len(pts)):
            cur, nxt = pts[k] - centre, pts[(k + 1) % len(pts)] - centre
            normal.x += (cur.y - nxt.y) * (cur.z + nxt.z)
            normal.y += (cur.z - nxt.z) * (cur.x + nxt.x)
            normal.z += (cur.x - nxt.x) * (cur.y + nxt.y)
        if normal.length < 1e-9:
            continue
        normal.normalize()
        target = arm_dir if normal.dot(arm_dir) >= 0.0 else -arm_dir
        before = normal.dot(target)                  # 1.0 = already along the arm, 0.0 = perpendicular
        axis = normal.cross(target)
        if axis.length < 1e-9:
            report.append((len(ring), before, before, 0.0))
            continue
        axis.normalize()
        angle = normal.angle(target) * max(0.0, min(1.0, factor))
        for i, p in zip(ring, pts):
            rel = p - centre
            rotated = (rel * math.cos(angle)
                       + axis.cross(rel) * math.sin(angle)
                       + axis * axis.dot(rel) * (1.0 - math.cos(angle)))
            moves[i] = (centre + rotated) - p
        after_normal = axis.cross(normal) * math.sin(angle) + normal * math.cos(angle)
        after = after_normal.normalized().dot(target) if after_normal.length > 1e-9 else before
        report.append((len(ring), before, after, math.degrees(angle)))

    share = {i: 1.0 for i in moves}
    frontier = set(moves)
    for step in range(1, max(1, blend_rings) + 1):
        weight = 1.0 - step / (blend_rings + 1.0)
        nxt = set()
        for i in frontier:
            for nb in adjacency[i]:
                if nb in share:
                    continue
                share[nb] = weight
                nxt.add(nb)
        frontier = nxt

    out = list(points)
    for i, weight in share.items():
        if i in moves:
            out[i] = points[i] + moves[i] * weight
    return out, {"cuffs": report, "moved": len(moves)}


def _bm_boundary_rings(bm):
    """Walk a bmesh's open edges into closed loops of vertex indices.

    `boundary_rings` walks an index-tuple list; after a cut the topology only exists on the bmesh, so the rim has to
    be re-found there. Edges with one face are the boundary; every boundary vertex should join exactly two of them,
    and one that does not is a non-manifold corner rather than part of a loop.
    """
    bm.verts.index_update()
    adj = {}
    for e in bm.edges:
        if len(e.link_faces) != 1:
            continue
        a, b = e.verts[0].index, e.verts[1].index
        adj.setdefault(a, []).append(b)
        adj.setdefault(b, []).append(a)
    rings, seen = [], set()
    for start in sorted(adj):
        if start in seen or len(adj[start]) != 2:
            continue
        ring = [start]
        seen.add(start)
        prev, cur = None, start
        while True:
            nxt = [v for v in adj[cur] if v != prev and v not in seen]
            if not nxt:
                break
            ring.append(nxt[0])
            seen.add(nxt[0])
            prev, cur = cur, nxt[0]
        if len(ring) >= 3:
            rings.append(ring)
    return rings


def _cuff_frame(vecs, axis):
    """Angular coverage of a set of points about the arm axis, in degrees, and its mean radius.

    Coverage is 360 minus the largest angular gap, so a rim bunched onto one arc reads low however round its own
    arc is. This is the measure that separates the male's opening (329 degrees) from the female's (153).
    """
    helper = Vector((0.0, 0.0, 1.0)) if abs(axis.z) < 0.9 else Vector((1.0, 0.0, 0.0))
    e1 = axis.cross(helper).normalized()
    e2 = e1.cross(axis).normalized()
    radii = [v.length for v in vecs]
    if len(vecs) < 3:
        return 0.0, (sum(radii) / len(radii) if radii else 0.0), radii
    angs = sorted(math.atan2(v.dot(e2), v.dot(e1)) for v in vecs)
    gaps = [(angs[(k + 1) % len(angs)] - angs[k]) % (2.0 * math.pi) for k in range(len(angs))]
    return math.degrees(2.0 * math.pi - max(gaps)), sum(radii) / len(radii), radii


def _bisect_faces(bm, faces, plane_co, plane_no):
    """Bisect a subset of faces, keeping BOTH sides, and report the cut as loops of vertices.

    The loop count matters as much as the vertices: a plane that meets a garment in two separate pieces of cloth
    leaves TWO boundaries, and one of them is a pinhole. Measured on the female's lower sleeve, the first version
    of this produced a 34-vertex rim plus a 3-vertex hole, and `circularise_cuffs` - which picks the middle two
    rings by height - then circularised the pinhole and left the actual cuff untouched.
    """
    import bmesh

    geom, seen_e, seen_v = [], set(), set()
    for f in faces:
        geom.append(f)
        for e in f.edges:
            if e not in seen_e:
                seen_e.add(e)
                geom.append(e)
        for v in f.verts:
            if v not in seen_v:
                seen_v.add(v)
                geom.append(v)
    result = bmesh.ops.bisect_plane(bm, geom=geom, dist=1e-6, plane_co=plane_co, plane_no=plane_no,
                                    clear_inner=False, clear_outer=False)
    cut_v = [g for g in result.get("geom_cut", []) if isinstance(g, bmesh.types.BMVert)]
    cut_e = [g for g in result.get("geom_cut", []) if isinstance(g, bmesh.types.BMEdge)]
    if not cut_e:
        return cut_v, [len(cut_v)]
    index = {v: i for i, v in enumerate(cut_v)}
    adj = {i: set() for i in index.values()}
    for e in cut_e:
        a, b = e.verts[0], e.verts[1]
        if a in index and b in index:
            adj[index[a]].add(index[b])
            adj[index[b]].add(index[a])
    seen, sizes = set(), []
    for start in adj:
        if start in seen:
            continue
        stack, n = [start], 0
        seen.add(start)
        while stack:
            cur = stack.pop()
            n += 1
            for nb in adj[cur]:
                if nb not in seen:
                    seen.add(nb)
                    stack.append(nb)
        sizes.append(n)
    return cut_v, sizes


def _fill_small_holes(bm, uv_layer, arm_head, axis, aim, reach=0.06, max_verts=6):
    """Close pinholes the cut leaves inside one sleeve, so they cannot pose as its rim later.

    A hole is filled with one face over its own boundary loop, and each of that face's loop UVs is copied from an
    existing face at the same vertex - a new face would otherwise carry (0, 0) into the texture.
    """
    filled = 0
    for ring in _bm_boundary_rings(bm):
        if len(ring) < 3 or len(ring) > max_verts:
            continue
        verts = [bm.verts[i] for i in ring]
        centre = sum((v.co for v in verts), Vector()) / len(verts)
        rel = centre - arm_head
        if (rel - axis * rel.dot(axis)).length > 0.25 or (centre - aim).length > 0.35:
            continue
        try:
            face = bm.faces.new(verts)
        except ValueError:
            continue
        face.normal_update()
        if uv_layer is not None:
            for loop in face.loops:
                for other in loop.vert.link_loops:
                    if other.face is not face:
                        loop[uv_layer].uv = other[uv_layer].uv
                        break
        filled += 1
    return filled


def recut_cuffs(points, tris, source_obj, uvs_in, L, bodies=("F",), below=300.0, span=0.05, step=0.010,
                sleeve_radius=0.12, trim=0.20, cover_min=200.0, max_loss=0.90):
    """Cut the sleeve ending OFF, perpendicular to the arm, instead of pushing its rim around.

    Twelve operations were tried on the female's sleeve and every one of them moved the fold rather than removing
    it, because they all shared one assumption: that the rim's vertices are spread around the arm and only sit at
    the wrong radius. They are not. Measured, her rim spans 153 degrees of the arm against the male's 329, which is
    a rim bunched onto one arc - and snapping a vertex outward along its OWN direction leaves its angle exactly
    where it was. Rendered down the arm axis the difference is unmistakable: his opening looks through to the
    background, hers shows cloth across the whole frame. The sleeve end is folded SHUT.

    A plane crosses the tube and creates new vertices everywhere it meets it, so this is the operation that can
    produce a rim spanning the full circle. Everything distal to the plane is discarded; the tube's own
    cross-section becomes the opening.

    Which station the plane sits at is measured, not assumed. Her sleeve is not a clean cylinder even 2 cm inside
    the rim, so candidate stations are trialled on a COPY of the mesh (a fresh plane, the cross-section it makes,
    its coverage) and the one with the widest coverage wins, subject to three limits: enough vertices to be a loop,
    coverage at least `cover_min`, and not deleting more than `max_loss` of the sleeve.

    UVs survive: the bmesh is built from the garment's own mesh data where the topology still matches it, so loop
    UVs are interpolated across the cut rather than lost.

    Returns new points, tris, per-loop uvs, stats.
    """
    import bmesh

    tag = body_tag(L)
    if tag not in bodies:
        return points, tris, uvs_in, {"cuffs": [], "reason": "body %s not selected" % tag}

    if (source_obj is not None and len(source_obj.data.vertices) == len(points)
            and len(source_obj.data.polygons) == len(tris)):
        bm = bmesh.new()
        bm.from_mesh(source_obj.data)
        if len(bm.verts) != len(points) or len(bm.faces) != len(tris):
            bm.free()
            return points, tris, uvs_in, {"cuffs": [], "reason": "bmesh does not match the points"}
        bm.verts.ensure_lookup_table()
        for i, v in enumerate(bm.verts):
            v.co = points[i]
    else:
        # The source mesh no longer describes this garment (an earlier stage changed the topology), so rebuild the
        # working surface from the points and the loop UVs that stage produced.
        bm = _bmesh_from_pydata(points, tris)
        _fill_loop_uvs(bm, uvs_in, tris)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    bm.faces.index_update()
    bm.verts.index_update()
    uv_layer = bm.loops.layers.uv.active

    rings = _bm_boundary_rings(bm)
    if len(rings) < 4:
        bm.free()
        return points, tris, uvs_in, {"cuffs": [], "reason": "only %d boundary rings" % len(rings)}

    # Identify the two cuffs and their arm axes BEFORE any cut, and address them by POSITION afterwards: a cut
    # renumbers the faces, and re-sorting the remaining rings by height would sooner or later pick the wrong one.
    entries = []
    for ring in rings:
        c = sum((bm.verts[i].co for i in ring), Vector()) / len(ring)
        entries.append((c.z, ring, c))
    entries.sort(key=lambda e: -e[0])
    targets = []
    for name, e in zip(("upper", "lower"), (entries[1], entries[2])):
        centre = e[2]
        best = None
        for a, b in ((L["left_arm"], L["left_hand"]), (L["right_arm"], L["right_hand"])):
            ab = b - a
            t = max(0.0, min(1.4, (centre - a).dot(ab) / max(1e-9, ab.dot(ab))))
            d = (centre - (a + ab * t)).length
            if best is None or d < best[0]:
                best = (d, ab.normalized(), a, b)
        _d, axis, arm_head, arm_tail = best
        t_rim = (centre - arm_head).dot(axis)
        ring_vecs = []
        for i in e[1]:
            rel = bm.verts[i].co - arm_head
            ring_vecs.append(rel - axis * rel.dot(axis))
        cover, mean_r, radii = _cuff_frame(ring_vecs, axis)
        targets.append({"name": name, "axis": axis, "head": arm_head, "tail": arm_tail, "t_rim": t_rim,
                        "ring": e[1], "cover": cover, "mean": mean_r, "min": min(radii), "max": max(radii)})

    report = []
    for tgt in targets:
        axis, arm_head = tgt["axis"], tgt["head"]
        cov0 = tgt["cover"]
        if cov0 >= below:
            report.append((tgt["name"], cov0, 0.0, 0, 0, 0.0, "rim already wraps the arm (%.0f deg)" % cov0))
            log("      cuff re-cut %s: the rim covers %.0f deg of the arm, which is an opening - not cut"
                % (tgt["name"], cov0))
            continue

        # re-find this cuff's ring on the CURRENT bmesh: an earlier cut moved the other side's rim only, but
        # addressing by position keeps this immune to that
        aim = arm_head + axis * tgt["t_rim"]
        near = None
        for ring in _bm_boundary_rings(bm):
            c = sum((bm.verts[i].co for i in ring), Vector()) / len(ring)
            d = (c - aim).length
            if near is None or d < near[0]:
                near = (d, ring)
        if near is None or near[0] > 0.06:
            report.append((tgt["name"], cov0, 0.0, 0, 0, 0.0, "rim not found after the first cut"))
            continue

        landmark = L.get("arm_radius") or 0.05
        on_this_arm = (L["left_arm"] - arm_head).length < 1e-6

        def on_sleeve(f, _axis=axis, _head=arm_head, _left=on_this_arm, _rim=aim):
            """Is this face part of THIS sleeve's END: forward of the shoulder, nearer this arm, near the axis, and
            within `trim` of the rim.

            Four guards, and each one is here because dropping it broke something. Radius alone let a 0.12 m filter
            miss the flap (0.129 m out) and left it dangling past the cut plane, so the new rim wandered 32 mm off
            that plane. Radius raised to 0.30 then swallowed the chest, because the arm axis is tilted 41 degrees and
            a plane across it has a distal half-space covering a wide slice of torso - 87 faces went. The distance to
            the rim is the bound that makes both safe.
            """
            c = sum((v.co for v in f.verts), Vector()) / len(f.verts)
            if (c - _rim).length > trim:
                return False
            rel = c - _head
            along = rel.dot(_axis)
            if along <= 0.0:
                return False
            if (rel - _axis * along).length > sleeve_radius:
                return False
            dl = distance_to_segment(c, L["left_arm"], L["left_hand"])
            dr = distance_to_segment(c, L["right_arm"], L["right_hand"])
            return dl < dr if _left else dr < dl

        sleeve = [f for f in bm.faces if on_sleeve(f)]
        if len(sleeve) < 16:
            report.append((tgt["name"], cov0, 0.0, 0, 0, 0.0, "only %d sleeve faces" % len(sleeve)))
            continue

        # trial each candidate station on a COPY, and keep the widest cross-section that respects the limits
        sleeve_set = set(sleeve)
        trials = []
        k = 0
        while step * k <= span + 1e-9:
            t = tgt["t_rim"] - step * k
            k += 1
            plane_co = arm_head + axis * t
            crossed, distal = [], 0
            for fi, f in enumerate(bm.faces):
                if f not in sleeve_set:
                    continue
                ts = [(v.co - arm_head).dot(axis) for v in f.verts]
                if min(ts) >= t:
                    distal += 1
                elif max(ts) > t:
                    crossed.append(fi)
            if len(crossed) < 6 or distal > max_loss * len(sleeve):
                continue
            scratch = bm.copy()
            scratch.faces.ensure_lookup_table()
            faces_c = [scratch.faces[i] for i in crossed]
            cut, loops = _bisect_faces(scratch, faces_c, plane_co, axis)
            # One real rim plus pinholes is the normal case here: the female's sleeve is a tube with a separate
            # flap of cloth over it, so the plane legitimately meets two pieces. What must be rejected is a cut
            # whose MAIN loop is too small to be a rim, or whose extra loops are too big to simply close.
            big = max(loops) if loops else 0
            if big < 8 or any(n > 6 for n in loops if n != big):
                scratch.free()
                continue
            vecs = []
            for v in cut:
                rel = v.co - plane_co
                perp = rel - axis * rel.dot(axis)
                if perp.length <= 1.8 * landmark:      # outliers are the sleeve cap, not the opening
                    vecs.append(perp)
            cover = _cuff_frame(vecs, axis)[0] if len(vecs) >= 3 else 0.0
            mean_r = (sum(v.length for v in vecs) / len(vecs)) if vecs else 0.0
            scratch.free()
            if len(cut) >= 8:
                trials.append((cover, -t, t, len(cut), distal, mean_r))
        if not trials:
            report.append((tgt["name"], cov0, 0.0, 0, 0, 0.0, "no station qualified"))
            log("      cuff re-cut %s: no station within %.3f m qualified; left alone" % (tgt["name"], span))
            continue

        trials.sort(key=lambda tr: (-tr[0], tr[1]))
        cover, _nt, t_cut, n_cut, n_distal, mean_r = trials[0]
        floor = max(cover_min, cov0 + 30.0)
        if cover < floor:
            report.append((tgt["name"], cov0, cover, 0, 0, mean_r, "best station only %.0f deg" % cover))
            log("      cuff re-cut %s: the widest cross-section found covers %.0f deg, under the %.0f deg floor - "
                "not cut" % (tgt["name"], cover, floor))
            continue

        plane_co = arm_head + axis * t_cut
        sleeve_now = [f for f in bm.faces if on_sleeve(f)]
        crossed = [f for f in sleeve_now
                   if min((v.co - arm_head).dot(axis) for v in f.verts) < t_cut
                   < max((v.co - arm_head).dot(axis) for v in f.verts)]
        _bisect_faces(bm, crossed, plane_co, axis)
        bm.faces.ensure_lookup_table()
        bm.verts.ensure_lookup_table()
        bm.faces.index_update()
        bm.verts.index_update()

        # delete what the plane cut off. Deleted here by an explicit side test rather than through bisect_plane's
        # clear flags, so which side disappears is decided by the axis direction and nothing else.
        doomed = []
        for f in bm.faces:
            if not on_sleeve(f):
                continue
            if min((v.co - arm_head).dot(axis) for v in f.verts) >= t_cut - 1e-9:
                doomed.append(f)
        if doomed:
            bmesh.ops.delete(bm, geom=doomed, context="FACES")
        bm.verts.ensure_lookup_table()
        bm.faces.ensure_lookup_table()
        bm.verts.index_update()
        bm.faces.index_update()
        holes = _fill_small_holes(bm, uv_layer, arm_head, axis, aim)

        # what the opening NOW covers, measured on the real result rather than on the trial
        after = 0.0
        for ring in _bm_boundary_rings(bm):
            c = sum((bm.verts[i].co for i in ring), Vector()) / len(ring)
            if (c - aim).length > 0.06:
                continue
            vecs = []
            for i in ring:
                rel = bm.verts[i].co - arm_head
                vecs.append(rel - axis * rel.dot(axis))
            after = _cuff_frame(vecs, axis)[0]
        report.append((tgt["name"], cov0, after, n_cut, len(doomed), mean_r, "cut at %.3f m" % t_cut))
        log("      cuff re-cut %s: rim covered only %.0f deg of the arm, so the fold was CUT OFF %.3f m in: "
            "%d vertices on the plane, %d faces discarded, %d pinhole(s) closed, the opening now covers %.0f deg "
            "(%.1f mm mean radius)"
            % (tgt["name"], cov0, tgt["t_rim"] - t_cut, n_cut, len(doomed), holes, after, mean_r * 1000.0))

    bm.verts.index_update()
    out_points = [Vector(v.co) for v in bm.verts]
    out_tris = [tuple(v.index for v in f.verts) for f in bm.faces]
    out_uvs = None
    if uv_layer is not None:
        out_uvs = []
        for f in bm.faces:
            for loop in f.loops:
                uv = loop[uv_layer].uv
                out_uvs.append((uv.x, uv.y))
    rings_after = len(_bm_boundary_rings(bm))
    bm.free()
    return out_points, out_tris, out_uvs, {"cuffs": report, "verts": len(out_points),
                                           "faces": len(out_tris), "rings": rings_after}


def _bmesh_from_pydata(points, tris):
    """A bmesh built from loose points and faces.

    BMesh has NO `from_pydata` - that is a Mesh method - so a throwaway mesh is created, read, and removed. This
    sat latent for a long time because every caller so far had a source object whose topology still matched, and
    took the `from_mesh` path; the first stage that runs AFTER a topology change (the sleeve subdivision) walked
    straight into `AttributeError: 'BMesh' object has no attribute 'from_pydata'`.
    """
    import bmesh

    mesh = bpy.data.meshes.new("_worked_garment")
    mesh.from_pydata([tuple(p) for p in points], [], [list(t) for t in tris])
    mesh.update()
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bpy.data.meshes.remove(mesh)
    return bm


def _fill_loop_uvs(bm, uvs_in, tris):
    """Put per-loop UVs onto a bmesh, in face and loop order. No-op if the counts do not line up."""
    total = sum(len(t) for t in tris)
    if uvs_in is None or len(uvs_in) != total:
        return
    layer = bm.loops.layers.uv.new("UVMap")
    k = 0
    for f in bm.faces:
        for loop in f.loops:
            loop[layer].uv = uvs_in[k]
            k += 1


def _garment_bmesh(points, tris, source_obj, uvs_in):
    """A garment as a bmesh in WORLD space, carrying its loop UVs. None if it cannot be built.

    Two sources, tried in that order: the object's own mesh when its topology still matches the worked points (so
    the UV layer comes with it), else a mesh built from the points and the per-loop UVs an earlier stage produced.
    Working in world space matches how `placed` is carried through the whole pipeline, so no caller has to care
    about the object's 0.01 scale.
    """
    if (source_obj is not None and len(source_obj.data.vertices) == len(points)
            and len(source_obj.data.polygons) == len(tris)):
        import bmesh

        bm = bmesh.new()
        bm.from_mesh(source_obj.data)
        if len(bm.verts) != len(points) or len(bm.faces) != len(tris):
            bm.free()
            return None
        bm.verts.ensure_lookup_table()
        for i, v in enumerate(bm.verts):
            v.co = points[i]
    else:
        bm = _bmesh_from_pydata(points, tris)
        _fill_loop_uvs(bm, uvs_in, tris)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    return bm


def _bmesh_result(bm, uv_layer):
    """Back to (world points, triangle tuples, per-loop uvs) and free the bmesh."""
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    bm.verts.index_update()
    pts = [Vector(v.co) for v in bm.verts]
    tris = [tuple(v.index for v in f.verts) for f in bm.faces]
    uvs = None
    if uv_layer is not None:
        uvs = []
        for f in bm.faces:
            for loop in f.loops:
                uv = loop[uv_layer].uv
                uvs.append((uv.x, uv.y))
    bm.free()
    return pts, tris, uvs


def subdivide_sleeves(points, tris, source_obj, uvs_in, L, body_bvh=None, bodies=("F",), cuts=1, reach=0.14):
    """Add resolution to the SLEEVES only, on the worked topology, keeping loop UVs.

    `--subdivide` already exists but it runs before fitting and quadrupoles the WHOLE garment, which re-fits the
    torso as well and lands the shirt on a different base. For sculpting, only the sleeve needs the extra
    vertices - it is the part that has too few faces to hold a tube - so this subdivides just the sleeve's faces
    and leaves the torso exactly where the fit put it.

    It has to happen on the worked points rather than on `obj.data`, because by this stage the fitted geometry
    only exists in `placed`. Subdividing the source mesh here would desync the two, and the rebuild that follows
    would then have no UVs to assign - the mesh is rebuilt from `gusset_uvs`, which is why those are returned.

    Weights are unaffected: they are transferred from the body AFTER all geometry, so new vertices get weights by
    position like any others.
    """
    tag = body_tag(L)
    if tag not in bodies or cuts <= 0:
        return points, tris, uvs_in, {"subdivided": 0}

    import bmesh

    bm = _garment_bmesh(points, tris, source_obj, uvs_in)
    if bm is None:
        return points, tris, uvs_in, {"subdivided": 0, "reason": "could not build the garment mesh"}
    uv_layer = bm.loops.layers.uv.active

    def visible(c):
        """Is this point outside the body? Buried cloth is not where resolution is needed.

        Measured: subdividing every sleeve face took the inside-vertex count from 9 of 470 to 54 of 2109, and the
        gate allows 2 percent, so it failed at 54 against 42 even though the physical overlap had not changed - the
        same armpit contact was simply sampled four times more finely. Skipping cloth that is already inside the
        body keeps the extra vertices where they can actually be seen and sculpted.
        """
        if body_bvh is None:
            return True
        co, nor, _idx, _dist = body_bvh.find_nearest(c, 0.30)
        if co is None:
            return True
        return (c - co).dot(nor) > -0.001

    def on_sleeve(f):
        c = sum((v.co for v in f.verts), Vector()) / len(f.verts)
        for a, b in ((L["left_arm"], L["left_hand"]), (L["right_arm"], L["right_hand"])):
            axis = (b - a).normalized()
            rel = c - a
            along = rel.dot(axis)
            if along <= 0.0 or (rel - axis * along).length > reach:
                continue
            dl = distance_to_segment(c, L["left_arm"], L["left_hand"])
            dr = distance_to_segment(c, L["right_arm"], L["right_hand"])
            mine, theirs = (dl, dr) if (a - L["left_arm"]).length < 1e-6 else (dr, dl)
            if mine < theirs:
                return visible(c)
        return False

    sleeve = [f for f in bm.faces if on_sleeve(f)]
    if not sleeve:
        pts, out_tris, uvs = _bmesh_result(bm, uv_layer)
        return pts, out_tris, uvs, {"subdivided": 0, "reason": "no sleeve faces"}
    edges = set()
    for f in sleeve:
        for e in f.edges:
            edges.add(e)
    before = (len(bm.verts), len(bm.faces))
    for _level in range(cuts):
        bmesh.ops.subdivide_edges(bm, edges=list(edges), cuts=1, use_grid_fill=True)
        bm.faces.ensure_lookup_table()
        bm.verts.ensure_lookup_table()
        sleeve = [f for f in bm.faces if on_sleeve(f)]
        edges = set()
        for f in sleeve:
            for e in f.edges:
                edges.add(e)
    after = (len(bm.verts), len(bm.faces))
    pts, out_tris, uvs = _bmesh_result(bm, uv_layer)
    return pts, out_tris, uvs, {"subdivided": cuts, "before": before, "after": after}


def sweep_sleeve_rings(points, tris, L, body_bvh, bodies=("F",), blend=0.6, reach=0.16,
                       clear=0.008, gain=1.0, rays=32, min_ring=5, max_rings=16):
    """Line up the sleeve's rings: every cross-section becomes a circle about the arm axis, evenly spaced.

    This is the operation the female's sleeve needed and the last one of a long series. Cutting removed the folded
    end (153 -> 220 degrees of the arm covered) but left the tube's own cross-section as it was, so the opening
    still had a notch; every earlier stage either moved vertices around the notch or widened the circle they sit
    on. A hand edit reached 321 degrees by ADDING geometry and rebuilding the sleeve as a tube, which the pipeline
    cannot do - but it does not have to.

    RADIUS ALONE CANNOT CLOSE A NOTCH, and that is why this redistributes ANGLES. A vertex pushed outward along
    its own direction keeps its angle, so a ring covering 290 degrees stays covering 290 degrees however round it
    becomes. Assigning each ring's vertices evenly spaced angles is what closes it, and it is legal here because a
    ring IS a loop: its order around the arm is its order around the loop.

    Rings are found TOPOLOGICALLY, by growing inward from the rim boundary one edge loop at a time. The first
    version clustered vertices by their station along the axis and that was wrong in a way the numbers hid: with an
    8 mm band on a sleeve only ~30 mm long, a single "ring" swallowed the whole shoulder cap, its mean radius came
    out 0.130 m, and even-spacing spread the cap around a 13 cm circle as a flat plate. A ring is a LOOP, and the
    only reliable way to know which vertices form one is to walk the mesh.

    The radius is the ring's own mean (so the authored size survives) floored at the body's arm section plus
    `clear`, so no ring can be swept inside the arm.

    The effect fades in over `blend` of the rings counted from the rim, so the innermost rings - the sleeve head,
    still sewn to the torso - are left alone. Sweeping those tears the sleeve off the armhole.

    Returns new points, stats.
    """
    tag = body_tag(L)
    if tag not in bodies:
        return points, {"rings": [], "reason": "body %s not selected" % tag}

    adjacency = [set() for _ in range(len(points))]
    for tri in tris:
        k = len(tri)
        for slot in range(k):
            i, j = tri[slot], tri[(slot + 1) % k]
            adjacency[i].add(j)
            adjacency[j].add(i)

    out = list(points)
    moved = 0
    report = []
    rim_rings = boundary_rings(tris)
    for a, b in ((L["left_arm"], L["left_hand"]), (L["right_arm"], L["right_hand"])):
        axis = (b - a).normalized()
        helper = Vector((0.0, 0.0, 1.0)) if abs(axis.z) < 0.9 else Vector((1.0, 0.0, 0.0))
        e1 = axis.cross(helper).normalized()
        e2 = e1.cross(axis).normalized()
        on_this = (L["left_arm"] - a).length < 1e-6

        def in_sleeve(i, _axis=axis, _a=a, _left=on_this):
            rel = points[i] - _a
            along = rel.dot(_axis)
            if along <= 0.0 or (rel - _axis * along).length > reach:
                return False
            dl = distance_to_segment(points[i], L["left_arm"], L["left_hand"])
            dr = distance_to_segment(points[i], L["right_arm"], L["right_hand"])
            return dl < dr if _left else dr < dl

        # this arm's rim: the boundary loop nearest the axis
        rim, best = None, None
        for ring in rim_rings:
            c = sum((points[i] for i in ring), Vector()) / len(ring)
            rel = c - a
            d = (rel - axis * rel.dot(axis)).length
            if best is None or d < best:
                rim, best = ring, d
        if rim is None or best is None or best > 0.25:
            report.append({"arm": "left" if on_this else "right", "rings": 0})
            continue
        rim_t = sum(((points[i] - a).dot(axis)) for i in rim) / len(rim)
        rim_radial = sum((points[i] - a - axis * ((points[i] - a).dot(axis))).length
                         for i in rim) / len(rim)

        # grow rings inward: each layer is the sleeve vertices one step further from the rim
        layers, seen = [list(rim)], set(rim)
        while len(layers) < max_rings:
            nxt = set()
            for i in layers[-1]:
                for j in adjacency[i]:
                    if j not in seen and in_sleeve(j):
                        nxt.add(j)
            if len(nxt) < min_ring:
                break
            # STOP AT THE ARMHOLE. The sleeve is continuous with the torso, so plain growth walks straight through
            # the armhole and the next "ring" is a band across the chest - which is what turned one of her sleeves
            # into a flat plate sticking out sideways while the other came out clean. A real sleeve ring never gets
            # much further from the arm axis than the rim itself.
            probe = list(nxt)
            next_radial = sum((points[i] - a - axis * ((points[i] - a).dot(axis))).length
                              for i in probe) / len(probe)
            next_along = sum(((points[i] - a).dot(axis)) for i in probe) / len(probe)
            if next_radial > max(1.5 * rim_radial, rim_radial + 0.030):
                break
            if next_along < 0.30 * rim_t or next_along <= 0.0:
                break
            layers.append(sorted(nxt))
            seen |= nxt

        def layer_frame(ring, source):
            c = sum((source[i] for i in ring), Vector()) / len(ring)
            t_bar = (c - a).dot(axis)
            centre = a + axis * t_bar
            vs = []
            for i in ring:
                rel = source[i] - centre
                vs.append(rel - axis * rel.dot(axis))
            return t_bar, vs

        rim_t, rim_vecs = layer_frame(layers[0], points)
        rim_before = _cuff_frame(rim_vecs, axis)[0]

        radii_used = []
        ring_count = 0
        for k, ring in enumerate(layers):
            t_bar, vecs = layer_frame(ring, points)
            # the fade counts rings FROM THE RIM: layer 0 is the opening and takes the full change, the last
            # `blend` fraction of the layers nearest the shoulder take none
            fade_rings = max(1.0, blend * len(layers))
            w = 1.0 - (k / fade_rings)
            w = min(1.0, max(0.0, w))
            w = w * w * (3.0 - 2.0 * w)
            if w <= 1e-4:
                continue
            ring_mean = sum(v.length for v in vecs) / len(vecs)
            radius = ring_mean * gain
            if body_bvh is not None and clear > 0.0:
                # OPT-IN floor, because as a default it inflates. Measured on her sleeve, the arm's widest ray is
                # 0.077 m against authored cloth of 0.063, so flooring at max+8 mm swept the ring to 0.085 and the
                # sleeve flared into a wing. The authored size is the size; the floor is for when the cloth needs
                # to be forced out past the body.
                arm_max = 0.0
                origin = a + axis * t_bar
                for r in range(rays):
                    ang = 2.0 * math.pi * r / rays
                    d = (e1 * math.cos(ang) + e2 * math.sin(ang)).normalized()
                    hit = body_bvh.ray_cast(origin, d, 0.30)
                    if hit[0] is not None and hit[3] > arm_max:
                        arm_max = hit[3]
                if arm_max > 0.0:
                    radius = max(radius, arm_max + clear)
            radii_used.append(radius)

            order = sorted(range(len(ring)), key=lambda q: math.atan2(vecs[q].dot(e2), vecs[q].dot(e1)))
            base = math.atan2(vecs[order[0]].dot(e2), vecs[order[0]].dot(e1))
            centre = a + axis * t_bar
            for slot, q in enumerate(order):
                ang1 = base + 2.0 * math.pi * slot / len(order)
                i = ring[q]
                r0 = vecs[q].length
                if r0 < 1e-6:
                    continue
                ang0 = math.atan2(vecs[q].dot(e2), vecs[q].dot(e1))
                # IN THE ANGLE, NOT ALONG THE CHORD. Interpolating positions between a vertex and its new place on
                # the ring cuts straight across the tube: measured, vertices landed at radial 0.02 m from the arm
                # axis - inside the arm - and the shirt failed low-penetration on 20-23 vertices. Angle and radius
                # interpolate independently, so the path wraps around the arm instead of through it.
                gap = (ang1 - ang0 + math.pi) % (2.0 * math.pi) - math.pi
                ang = ang0 + gap * w
                rad = r0 + (radius - r0) * w
                out[i] = centre + (e1 * math.cos(ang) + e2 * math.sin(ang)) * rad
                moved += 1
            ring_count += 1

        _rt, rim_after_vecs = layer_frame(layers[0], out)
        rim_after = _cuff_frame(rim_after_vecs, axis)[0]
        report.append({"arm": "left" if on_this else "right", "rings": ring_count,
                       "layers": len(layers), "rim_before": rim_before, "rim_after": rim_after,
                       "radius": (min(radii_used), max(radii_used)) if radii_used else (0.0, 0.0)})
    return out, {"rings": report, "moved": moved}


def circularise_cuffs(points, tris, L, radius_scale=1.0, fixed_radius=0.0, blend_rings=3, underarm_only=True,
                      body_bvh=None, arm_gain=0.0, arm_clear=0.0, rays=48, even_rings=False):
    """Make the two sleeve openings circular, about the arm axis, on the FINISHED geometry.

    The cuff rings come out elliptical and deformed under the armpit because they are boundary loops: every
    projection stage pulls their vertices toward whatever body surface is nearest, and under the armpit that is
    a different surface from the top of the arm, so the ring collapses unevenly.

    Each cuff vertex is snapped onto a circle centred on the arm axis and lying in the plane perpendicular to
    it - which is what a sleeve opening is. Neighbours within `blend_rings` follow with a decaying share so the
    sleeve tube does not step.

    The circle's RADIUS is the part that has to differ per body. `radius = mean x scale` takes the size from
    the ring itself, which is circular reasoning when the ring's size is what is wrong: a pinched opening stays
    pinched at its own mean. With `arm_gain`/`arm_clear` the radius is floored at the ARM's real section,
    measured by rays from the axis outwards, so the opening is sized by the thing it has to pass over. The
    female needs that floor; the male's own mean is already wider than it, so his fit is untouched.
    """
    rings = boundary_rings(tris)
    if len(rings) < 4:
        return points, {}
    stats = []
    for ring in rings:
        pts = [points[i] for i in ring]
        centre = sum(pts, Vector((0.0, 0.0, 0.0))) / len(pts)
        stats.append((centre.z, ring, centre))
    stats.sort(key=lambda s: -s[0])
    # highest ring is the collar, lowest the hem, the middle two the cuffs. A ring of a handful of vertices is not
    # an opening - it is a pinhole left by a cut - and taking it as a cuff both moves a 3-vertex "circle" and leaves
    # the real opening untouched. Measured, that is exactly what happened to the female's lower sleeve.
    middles = [s for s in stats[1:-1] if len(s[1]) >= 8]
    if len(middles) < 2:
        return points, {}
    cuffs = [middles[0], middles[1]]

    adjacency = [set() for _ in range(len(points))]
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            adjacency[i].add(j)
            adjacency[j].add(i)

    moves = {}
    report = []
    for _z, ring, centre in cuffs:
        best = None
        for a, b in ((L["left_arm"], L["left_hand"]), (L["right_arm"], L["right_hand"])):
            ab = b - a
            denom = max(1e-9, ab.dot(ab))
            t = max(0.0, min(1.4, (centre - a).dot(ab) / denom))
            closest = a + ab * t
            dist = (centre - closest).length
            if best is None or dist < best[0]:
                best = (dist, ab.normalized(), closest)
        _dist, axis, axis_point = best
        along = (centre - axis_point).dot(axis)
        circle_centre = axis_point + axis * along
        pts = [points[i] for i in ring]
        radii = [((p - circle_centre) - axis * ((p - circle_centre).dot(axis))).length for p in pts]
        mean_radius = sum(radii) / len(radii)
        radius = fixed_radius if fixed_radius > 0.0 else mean_radius * radius_scale
        arm_max = 0.0
        radius_floor = 0.0
        if body_bvh is not None and (arm_gain > 0.0 or arm_clear > 0.0):
            # the arm's own section at this station, by rays from a point ON the axis - reported, and used
            # only if no landmark is available
            helper = Vector((0.0, 0.0, 1.0)) if abs(axis.z) < 0.9 else Vector((1.0, 0.0, 0.0))
            e1 = axis.cross(helper).normalized()
            e2 = axis.cross(e1).normalized()
            for k in range(rays):
                ang = 2.0 * math.pi * k / rays
                d = (e1 * math.cos(ang) + e2 * math.sin(ang)).normalized()
                hit = body_bvh.ray_cast(circle_centre, d, 0.25)
                if hit[0] is not None and hit[3] > arm_max:
                    arm_max = hit[3]
            # The floor is built on the SAME per-body arm affordance `--sleeve-trim` uses (`arm_radius`,
            # measured once from the whole arm), not on the ray section at this station. The ray section is
            # the arm's widest point locally and it is what makes a naive floor balloon the sleeve: at 1.3x
            # of it the male's own approved cuff would be 0.138 m. Measured ratios of ring-to-landmark are
            # 1.318 and 1.369 on the male's two cuffs, so ~1.34 is what "a cuff that works" looks like.
            basis = L.get("arm_radius") or arm_max
            radius_floor = basis * (arm_gain if arm_gain > 0.0 else 1.0) + arm_clear
            if radius_floor > radius:
                radius = radius_floor
        before_dev = max(radii) - min(radii)
        # UNDERSIDE ONLY when asked. Forcing a perfect circle around the whole ring also drags the top of the
        # sleeve - which is already correct - into a new position, so the fix breaks the upper arm while
        # repairing the armpit. The weight below ramps from zero across the top half to full on the underside,
        # measured as the vertex direction against "up" projected perpendicular to the arm axis.
        #
        # But when the opening has been GROWN, the top is not correct any more: it is part of what was pinched
        # shut, so the growth has to go all the way round or the ring just becomes pear-shaped instead.
        grow = radius > mean_radius * 1.02
        up = Vector((0.0, 0.0, 1.0))
        up_perp = up - axis * up.dot(axis)
        if up_perp.length > 1e-6:
            up_perp.normalize()

        # IS THE RING SPREAD AROUND THE ARM AT ALL? Snapping each vertex outward along its OWN direction
        # cannot open a rim whose vertices are bunched on one side: they all end up on the same arc of the
        # circle, at the right radius, still folded shut. That is what "collapsing" is, and it is invisible to
        # a radius check. Measure it as the angular coverage of the ring in the plane across the arm.
        helper = Vector((0.0, 0.0, 1.0)) if abs(axis.z) < 0.9 else Vector((1.0, 0.0, 0.0))
        e1 = axis.cross(helper).normalized()
        e2 = e1.cross(axis).normalized()
        angles = []
        for p in pts:
            r = p - circle_centre
            q = r - axis * r.dot(axis)
            angles.append(math.atan2(q.dot(e2), q.dot(e1)))
        angles.sort()
        gaps = [(angles[(k + 1) % len(angles)] - angles[k]) % (2.0 * math.pi) for k in range(len(angles))]
        coverage = 2.0 * math.pi - max(gaps) if gaps else 0.0
        even = even_rings and coverage < math.radians(300.0)
        if even:
            # walk the ring's own boundary so the new angles follow the loop's order, then space them evenly
            adj = {i: [j for j in adjacency[i] if j in set(ring)] for i in ring}
            ordered = [ring[0], adj[ring[0]][0] if adj[ring[0]] else ring[1]]
            while len(ordered) < len(ring):
                a, b = ordered[-2], ordered[-1]
                nxt = [j for j in adj[b] if j != a] or [a]
                ordered.append(nxt[0])
            base = angles[0]
            for k, i in enumerate(ordered):
                ang = base + 2.0 * math.pi * k / max(1, len(ordered))
                d = e1 * math.cos(ang) + e2 * math.sin(ang)
                moves[i] = (circle_centre + d * radius) - points[i]
            log("      cuff ring: only %.0f deg of the arm was covered, so the rim is bunched; "
                "redistributed %d vertices evenly" % (math.degrees(coverage), len(ordered)))
            report.append((len(ring), mean_radius, radius, max(radii) - min(radii), arm_max))
            continue
        for i, p in zip(ring, pts):
            rel = p - circle_centre
            perp = rel - axis * rel.dot(axis)
            if perp.length < 1e-6:
                continue
            target = circle_centre + perp.normalized() * radius
            weight = 1.0
            if underarm_only and not grow and up_perp.length > 1e-6:
                c = perp.normalized().dot(up_perp)
                if c >= 0.25:
                    weight = 0.0                       # top of the sleeve: leave it alone
                elif c <= -0.25:
                    weight = 1.0                       # underside: full correction
                else:
                    t = (0.25 - c) / 0.5
                    weight = t * t * (3.0 - 2.0 * t)
            if weight <= 1e-4:
                continue
            moves[i] = (target - p) * weight
        report.append((len(ring), mean_radius, radius, before_dev, arm_max))

    share = {i: 1.0 for i in moves}
    frontier = set(moves)
    for step in range(1, max(1, blend_rings) + 1):
        weight = 1.0 - step / (blend_rings + 1.0)
        nxt = set()
        for i in frontier:
            for nb in adjacency[i]:
                if nb in share:
                    continue
                share[nb] = weight
                nxt.add(nb)
        frontier = nxt

    mean_move = Vector((0.0, 0.0, 0.0))
    for m in moves.values():
        mean_move += m
    mean_move = mean_move / max(1, len(moves))

    out = list(points)
    blended = 0
    for i, weight in share.items():
        if i in moves:
            out[i] = points[i] + moves[i]
        else:
            out[i] = points[i] + mean_move * weight
            blended += 1
    return out, {"cuffs": report, "blended": blended, "moved": len(moves)}


def lift_neck_chest(points, L, amount):
    """Raise the neckline and upper chest while leaving the shoulders and hem alone.

    Different from `lift_shoulders`, which is weighted by distance from the shoulder JOINTS and so lifts the
    sleeve heads. This one is weighted by HEIGHT above the mid torso and confined to the torso column, so the
    cloth around the neck and across the chest rises and the effect fades out by the waist. The arms are
    excluded by the column test, so the sleeve rings keep the size the uniform scale gives them.
    """
    if amount == 0.0:
        return points, {}
    inner = L["shoulder_half_width"]
    column = inner * 1.15
    z_lo = L["spine1"].z - 0.05
    z_hi = L["neck"].z + 0.02
    span = max(1e-6, z_hi - z_lo)
    out = []
    moved = 0
    worst = 0.0
    for p in points:
        if abs(p.x - L["centre_x"]) > column:
            out.append(p)                      # out on the arms: not part of the neck/chest panel
            continue
        t = min(1.0, max(0.0, (p.z - z_lo) / span))
        if t <= 1e-4:
            out.append(p)
            continue
        w = t * t * (3.0 - 2.0 * t)
        out.append(Vector((p.x, p.y, p.z + amount * w)))
        moved += 1
        worst = max(worst, amount * w)
    return out, {"moved": moved, "worst": worst}


def lift_shoulders(points, L, amount):
    """Raise the cloth near the shoulder joints, so the shirt's shoulders sit ON the body's shoulders.

    Targeted rather than a whole-garment shift: the weight falls off with distance from either shoulder joint
    and with height, so the hem, the sleeve cuffs and the mid torso do not move. Applied after the projection
    stages, because anything moved onto the body earlier is pulled straight back by `conform`.
    """
    if amount == 0.0:
        return points, {}
    inner = L["shoulder_half_width"]
    # The cloth sits roughly one body-radius (8-12 cm) from the joint CENTRE, so a falloff of ~0.55 x
    # the half-width gave cloth at that distance a weight of 0.04 - a 5 mm request moved 0.6 mm. The
    # falloff has to span the shoulder, not the joint.
    fade = max(0.20, inner * 1.15)
    out = []
    moved = 0
    worst = 0.0
    for p in points:
        d = min((p - L["left_arm"]).length, (p - L["right_arm"]).length)
        if d >= fade:
            out.append(p)
            continue
        # smoothstep down from the joint, and fade out below the chest so the torso is untouched
        w = 1.0 - (d / fade)
        w = w * w * (3.0 - 2.0 * w)
        z_w = min(1.0, max(0.0, (p.z - (L["spine1"].z - 0.10)) / 0.18))
        w *= z_w
        if w <= 1e-4:
            out.append(p)
            continue
        out.append(Vector((p.x, p.y, p.z + amount * w)))
        moved += 1
        worst = max(worst, amount * w)
    return out, {"moved": moved, "worst": worst}


def squeeze_shoulder(points, L, amount, half_height=0.07, min_radius=0.055, centre=None):
    """Pull cloth in horizontally around the shoulders, where it carries surplus circumference.

    Folding needs surplus cloth. Rounds 3-19 attacked that surplus radially about the arm axis (trim_sleeve)
    and by projecting onto the body, and neither touched the quantity that actually bunches: the perimeter
    going AROUND the torso. Measured on the round-19 build, at shoulder height the garment carries 13.5% more
    convex-hull perimeter than the body slice on the female against 5.2% on the male - about 8% more relative
    cloth, at exactly the height and side where her folds sit.

    So the fix is a horizontal squeeze about the body's vertical axis, confined to a band around the shoulder
    joints and blended at its edges, and excluded near the axis so the collar and neck are left alone.
    """
    if amount <= 0.0:
        return points, {"moved": 0, "worst": 0.0}
    axis_x = centre[0] if centre is not None else L["centre_x"]
    axis_y = centre[1] if centre is not None else L["y_mid"]
    shoulder_z = (L["left_arm"].z + L["right_arm"].z) / 2.0
    moved = 0
    worst = 0.0
    out = []
    for p in points:
        dz = abs(p.z - shoulder_z)
        if dz >= half_height:
            out.append(p)
            continue
        dx = p.x - axis_x
        dy = p.y - axis_y
        radius = (dx * dx + dy * dy) ** 0.5
        if radius < min_radius:
            out.append(p)                       # collar / neck: nothing to take up here
            continue
        # fade out across the band and in from the axis
        band = 1.0 - (dz / half_height)
        inner = min(1.0, (radius - min_radius) / 0.04)
        s = 1.0 - amount * band * inner
        q = Vector((axis_x + dx * s, axis_y + dy * s, p.z))
        worst = max(worst, (q - p).length)
        moved += 1
        out.append(q)
    return out, {"moved": moved, "worst": worst}


def _glove_checksum(obj, tag):
    """Mean position and radius of a garment's vertices in WORLD space - for tracing where a mesh changes."""
    mw = obj.matrix_world
    pts = [mw @ v.co for v in obj.data.vertices]
    if not pts:
        log("      CHECKSUM %-8s: no vertices" % tag)
        return
    mean = sum(pts, Vector()) / len(pts)
    dev = max((p - mean).length for p in pts)
    log("      CHECKSUM %-8s n=%d mean=(%.6f, %.6f, %.6f) radius=%.6f"
        % (tag, len(pts), mean.x, mean.y, mean.z, dev))


def require_glove_pass(name, option, stats):
    """A CONFIGURED glove correction that reports `ok: False` refuses the build instead of being a log line.

    `glove_register`'s three passes - `slide_fingers`, `register_glove` and `offset_digits` - each return
    `{"ok": False, "why": ...}` on the same structural misses: no rig, no `*Hand` bone, no digit triangles. They
    differ only in which of them someone remembered to check: `offset_digits` printed "SKIPPED" and carried on,
    and the other two were not checked at all, so a row asking for the correction on a body whose hands are
    named differently shipped an un-offset glove, passed all ten checks, and said PASS. The field correction
    below refuses in exactly this case; this makes the same rule apply to the passes that run here.
    """
    if stats is not None and stats.get("ok") is False:
        raise SystemExit("%s: `%s` was configured but did not run - %s. Fix the body or clear `%s` for this "
                         "item; a build with the correction missing must not look like a build with it."
                         % (name, option, stats.get("why") or "no reason given", option))
    return stats


def require_pen_cleared(name, stats, where):
    """The vertices `clear_penetration` refused to move: the one number in its dict that nothing read.

    A vertex needing a move longer than `limit` (0.12 m) is left EXACTLY where it was and recorded as `skipped`.
    Those are the vertices deepest inside the body, so they are the ones the pass never mentions, and `verify`'s
    penetration allowance - 3 vertices, or 2 % of them - absorbs a handful of them as well. Logging them changes
    nothing a reader can act on, so a garment that is meant to be cleared refuses instead: the body showing
    through the cloth is the outcome the whole pass exists to prevent.
    """
    refused = int((stats or {}).get("skipped", 0) or 0)
    if refused:
        raise SystemExit("%s: %d vertex(es) were left inside the body by the stand-off pass in %s - a move over "
                         "the 0.12 m limit is skipped rather than done, and those are the vertices deepest inside. "
                         "Move the cloth off the body or raise the limit." % (name, refused, where))
    return refused


def build_garment(src, name, L, rig, body, bvh_data, collection, max_influences):
    log("      DEBUG glove_points=%r glove_conform=%r" % (getattr(opts, "glove_points", "<none>"), getattr(opts, "glove_conform", "<none>")))
    # THE ROW OF THE ITEM BEING BUILT, before any pass reads `opts`. Every per-item value (collar lift, torso
    # hem bone, sleeve wrap/ramp/anchor, hem lift) is set from this garment's row and from no other, so fitting
    # five items in one run cannot apply the armour's neck lift to the helmet or its hem bone to the trousers.
    apply_item_options(src.name)
    _STAGE_TAG[0] = name
    obj = src.copy()
    obj.data = src.data.copy()
    obj.name = name
    obj.data.name = name
    # ONE COLLECTION PER SET under the race's fit collection, so a build reads as outfits rather than one flat
    # list of twenty garments. The race suffix is part of the name because collection names are file-wide
    # unique (`Swat_M` / `Swat_F`) - see `set_collection`.
    _set = garment_set_name(src.name) + name[len(src.name):]
    set_collection(collection, _set).objects.link(obj)
    log("      collection: %s/%s" % (collection.name, _set))
    obj.parent = None
    obj.modifiers.clear()
    for vg in list(obj.vertex_groups):
        obj.vertex_groups.remove(vg)

    log("    %s -> %s  (%d verts, %d polys)"
        % (src.name, name, len(obj.data.vertices), len(obj.data.polygons)))
    stats = {"source": src.name}
    matrix = bake_object_transform(obj)
    if matrix != Matrix.Identity(4):
        log("      baked object transform, loc was %s"
            % (tuple(round(v, 4) for v in matrix.to_translation()),))

    # Refine the garment before anything else touches it.
    #
    # A 438-quad shirt cannot follow a curved shoulder without creasing: the facets are ~6 cm across where
    # the body's curvature needs them smaller, which is why the trace kept blaming `conform` for creases it
    # had no choice about. Subdividing first gives the projection somewhere to go.
    #
    # This is safe HERE and destructive in a user's edit: the pipeline transfers weights at the END, from the
    # body surface, per vertex - so new vertices get correct weights automatically. It is a remesh/dynotopo/
    # subdivide done by hand on an already-skinned garment that destroys the weights, and that distinction is
    # what kept this lever unused for ten rounds.
    if opts.subdivide > 0:
        import bmesh
        before = (len(obj.data.vertices), len(obj.data.polygons))
        bm = bmesh.new()
        bm.from_mesh(obj.data)
        for _cut in range(opts.subdivide):
            bmesh.ops.subdivide_edges(bm, edges=bm.edges[:], cuts=1, use_grid_fill=True, smooth=0.0)
        bm.to_mesh(obj.data)
        bm.free()
        obj.data.update()
        log("      subdivide x%d: %d verts / %d polys -> %d / %d"
            % (opts.subdivide, before[0], before[1],
               len(obj.data.vertices), len(obj.data.polygons)))
        stats["subdivided"] = opts.subdivide

    source_points = [v.co.copy() for v in obj.data.vertices]
    # the placer may want to score its own variants (a shirt picks its sleeve weighting by tuck count),
    # so the body surface is handed over with the landmarks
    L["_surface"] = (garment_fit.BodySurface(bvh_data["verts"], bvh_data["polys"], bvh_data["bvh"])
                     if garment_fit is not None else None)
    # The rewritten glove placer builds the hand's frame from the BONES, so the rig travels with the landmarks
    # (`_surface` above travels for the same reason: the placer should not have to reach for globals).
    L["_rig"] = rig
    # A point INSIDE the body, for the signed-volume orientation test at the end of this function. The body's
    # own vertex centroid sits in the abdomen on both rigs, which is what makes "positive volume" mean
    # "wraps the body" for an open garment. (Verified on the shipped bodies: male +0.1317 m3, female +0.0852.)
    body_centroid_world = sum(bvh_data["verts"], Vector()) / max(1, len(bvh_data["verts"]))
    # A boot has to be sized around the TROUSERS it covers, and the trousers are built before it in
    # garment order, so hand the already-fitted pair over. Measured, the trouser leg stands 25-27 mm wider
    # than the boot's shaft between z 0.11 and 0.19 - without this the boots are sized off the bare leg and
    # the trousers end up outside them.
    #
    # THE LOOKUP USED TO BE HARD-CODED TO `Camo_Pants`. Every other boot set therefore reported "no fitted
    # trousers in the collection" and kept its authored shaft width even when its own trousers were already
    # in the build: a boot-only re-fit of Swat Boots onto build 27 - which holds `Swat Pants_M/F` - still
    # logged that line, and `widen_boot_shaft` never ran. Match the boot's own outfit first, then fall back
    # to any fitted trousers with the same body suffix, and require the object to be parented to its rig so
    # an unfitted `Clothes Source` namesake cannot be picked.
    L["_pants"] = None
    L["_suffix"] = name[len(src.name):]
    # the placer's own name, so a placer can consult the registry-driven behaviour sets. `L` is shared across
    # garments in one body, so this is set unconditionally on every build rather than only when needed.
    L["_source"] = src.name
    if PLACERS.get(src.name) is place_boots:
        _suffix = name[len(src.name):]
        _maker = src.name.replace("_", " ").split()[0].lower()
        _pants = None
        for _cand in bpy.data.objects:
            if _cand.type != "MESH" or _cand.name == name or not _cand.name.endswith(_suffix):
                continue
            if "pants" not in _cand.name.lower():
                continue
            _cand_src = _cand.name.rsplit("_", 1)[0]
            # A TROUSER MUST OPT IN, OR THIS BOOT MUST OPT IN. The taper MOVES another garment, so it
            # still requires the trouser's `boot_ankle_clear=True`. The shaft WIDEN only grows this
            # boot, and the shipped Swat Boots asked for it by row (`boot_shaft_from_trousers=True`).
            # With neither opt-in both passes are skipped: no boot widens for, or moves, another item.
            if _cand_src not in BOOT_ANKLE_GARMENTS and src.name not in BOOT_SHAFT_SOURCE_GARMENTS:
                continue
            if _cand.parent is None or _cand.parent.type != "ARMATURE":
                continue
            if _pants is None or _cand.name.lower().startswith(_maker):
                _pants = _cand
        if _pants is not None:
            L["_pants"] = _pants
            L["_pants_taper"] = (_pants.name.rsplit("_", 1)[0] in BOOT_ANKLE_GARMENTS)
            log("      trousers for the shaft: %s%s" % (
                _pants.name, "" if L["_pants_taper"] else " (widen only; the trouser did not opt into the taper)"))
        else:
            log("      no trouser row opted into boot clearance (boot_ankle_clear) - shaft taper/widen skipped")
    # the neck radius the collar has to sit on, measured off the body rather than assumed
    neck = L["neck"]
    near = []
    for q in bvh_data["verts"]:
        if abs(q.z - neck.z) > 0.025:
            continue
        hx, hy = q.x - neck.x, q.y - neck.y
        d = (hx * hx + hy * hy) ** 0.5
        if d < 0.20:
            near.append(d)
    if near:
        near.sort()
        L["neck_radius"] = near[len(near) // 2]
        log("      neck radius %.4f m measured from %d body points" % (L["neck_radius"], len(near)))

    # THE GLOVE'S CHAIN, ONE FILE PER PASS. `placer` has always been dumped, but the three passes that decide the
    # glove were not: the source (what the placer is handed), the per-finger lengthening, and the conform. A strip of
    # four images is what shows WHICH pass puts the glove where - the finished render only shows their sum.
    if PLACERS[src.name] is place_gloves:
        _gtris = [tuple(ply.vertices) for ply in obj.data.polygons]
        dump_stage(opts.stage_dir, "source", source_points, _gtris)
    _PLACING_ITEM[0] = src.name
    placed = PLACERS[src.name](source_points, L, obj)
    # THE PLACER'S OWN OUTPUT, before the finger pass or the conform move it - the second picture of the strip. The
    # placer only MOVES points, so the source topology is still the current one (`tris_for_fit` is not built yet).
    # Dumped HERE rather than after the field/snap handling, because those run LATER in world terms and the strip is
    # read in file order: a `placer` file numbered after `conform` shows the steps out of sequence.
    dump_stage(opts.stage_dir, "placer", placed, [tuple(ply.vertices) for ply in obj.data.polygons])
    # THE CHAIN'S OWN GEOMETRY. `--glove-points` carries the accepted chain's final vertices, produced by
    # run_glove_chain.py running step0 -> split -> transform -> registration/conform VERBATIM. They are mapped by
    # NEAREST POINT: the chain splits the pair into two objects while the fit holds it as one mesh, so the vertex
    # order differs. With this set, the pipeline's own xform/slide/registration/conform are all skipped for the
    # item - the geometry IS the chain's, not a re-implementation of it.
    # PER-RACE POINTS. The chain runs once per race (the female's placement is carried from the male hands by
    # make_glove_register_blend.py --female), so the hand-off is "M:<json>,F:<json>" as well as a single path.
    _gp_spec = getattr(opts, "glove_points", "")
    _gp_path = _gp_spec
    if _gp_spec and ":" in _gp_spec:
        _gp_map = dict(_part.split(":", 1) for _part in _gp_spec.split(",") if ":" in _part)
        _gp_path = _gp_map.get(body_tag(L), "")
    if _gp_path and PLACERS[src.name] is place_gloves:
        import json as _gpjson
        from mathutils.kdtree import KDTree as _GPKD
        with open(_gp_path, "r", encoding="utf-8") as _gpfh:
            _gpdata = _gpjson.load(_gpfh)
        _chain = [Vector(p) for p in _gpdata["points"]]
        _tris = [tuple(t) for t in (_gpdata.get("tris") or [])]
        _uvs = _gpdata.get("uvs") or []
        # ADOPT THE CHAIN'S MESH, do not re-map this one. Nearest-point mapping is a surface snap, not a
        # bijection: it measured 5.4 mm median from the chain where the goal is 0. The chain's own faces and UVs
        # come in the same JSON, so the fitted object becomes literally the chain's geometry.
        _blend = _gpdata.get("blend") or ""
        if _blend and os.path.exists(_blend):
            # APPEND AND JOIN, never rebuild. rom_pydata regenerates the loops, and the fit's later
            # ix_winding reverses some of them without touching the UV list - measured, the atlas came out
            # smeared. Joining the chain's own objects carries their UV layer through any reordering.
            with bpy.data.libraries.load(_blend, link=False) as (_src, _dst):
                _dst.objects = [n for n in _src.objects if n in ("Glove_L", "Glove_R")]
            _parts = [ob for ob in _dst.objects if ob is not None]
            # JOIN ONLY THE CHAIN'S OBJECTS. obj may still be selected from an earlier pass, and join()
            # merges everything selected into the active object - measured, that removed the garment being built
            # and every later reference to it died with a StructRNA error.
            for _ob in list(bpy.context.selected_objects):
                _ob.select_set(False)
            for _ob in _parts:
                bpy.context.scene.collection.objects.link(_ob)
                _ob.data.transform(_ob.matrix_basis)
                _ob.matrix_basis = Matrix.Identity(4)
                _ob.select_set(True)
            bpy.context.view_layer.objects.active = _parts[0]
            if len(_parts) > 1:
                bpy.ops.object.join()
            # join() removes the other objects, which invalidates the Python handles: re-fetch the survivor.
            _joined = bpy.context.view_layer.objects.active
            _old = obj.data
            _mesh = _joined.data
            obj.data = _mesh
            if _old.users == 0:
                bpy.data.meshes.remove(_old)
            bpy.data.objects.remove(_joined, do_unlink=True)
            _chain = [v.co.copy() for v in _mesh.vertices]
            log("      glove points: mesh ADOPTED from %s - %d vertices / %d faces, %d UV loop(s), %d material(s)"
                % (os.path.basename(_blend), len(_mesh.vertices), len(_mesh.polygons),
                   len(_mesh.uv_layers.active.data) if _mesh.uv_layers.active else 0, len(_mesh.materials)))
            stats["glove_points"] = {"count": len(_chain), "tris": len(_mesh.polygons), "mode": "append"}
            _glove_checksum(obj, "adopted")
        elif _tris and len(_chain) == len(placed):
            _mesh = bpy.data.meshes.new(obj.data.name + "_chain")
            _mesh.from_pydata([tuple(p) for p in _chain], [], _tris)
            for _m in obj.data.materials:
                _mesh.materials.append(_m)
            _uvs_ok = len(_uvs) == len(_mesh.loops)
            if _uvs_ok:
                _layer = _mesh.uv_layers.new(name="UVMap")
                for _li, _uv in enumerate(_uvs):
                    _layer.data[_li].uv = (_uv[0], _uv[1])
            _mesh.update()
            _old = obj.data
            obj.data = _mesh
            if _old.users == 0:
                bpy.data.meshes.remove(_old)
            log("      glove points: mesh REBUILT from the chain's %d vertices / %d faces, UVs %s"
                % (len(_chain), len(_tris), "carried" if _uvs_ok else "NOT carried"))
            stats["glove_points"] = {"count": len(_chain), "tris": len(_tris), "uvs": _uvs_ok,
                                     "mode": "rebuild"}
        else:
            log("      glove points: %d points, no faces in %s - leaving the mesh and the placer's order"
                % (len(_chain), os.path.basename(opts.glove_points)))
            stats["glove_points"] = {"count": len(_chain), "mode": "points"}
        placed = _chain
        dump_stage(opts.stage_dir, "chain", placed, [tuple(ply.vertices) for ply in obj.data.polygons])
    # THE FROZEN TRANSFORM, see `glove_xform`. Items whose placement was DECIDED carry it in the row as Euler
    # XYZ + scale + world location, because `glove_place` is an axis-angle offset with no scale and cannot say
    # "this pair, at 0.4, here". It replaces the placer's seat; the finger, registration and conform passes run
    # on top of it exactly as they do on a placer seat.
    if getattr(opts, "glove_xform", "") and not getattr(opts, "glove_points", "") \
            and glove_xform is not None and PLACERS[src.name] is place_gloves:
        _gx = glove_xform.parse(opts.glove_xform)
        if _gx is None:
            raise SystemExit("%s: glove_xform %r is not 'scale; rotL; locL; rotR; locR'"
                             % (src.name, opts.glove_xform))
        _male = bpy.data.objects.get("Hips")
        # FROM THE SOURCE POINTS, not the placer's seat: the frozen numbers are absolute, so the centroids
        # and orientation they rotate must be the assembled pair's, exactly as the chain measured them. Applying
        # them to a placer seat that has already moved the pair produced a flat band (bbox z 1.10..1.16).
        placed, _gxstats = glove_xform.apply_xform(
            source_points, [tuple(ply.vertices) for ply in obj.data.polygons], rig, _gx, male_rig=_male, say=log)
        stats["glove_xform"] = _gxstats
        if not _gxstats.get("ok"):
            raise SystemExit("%s: glove_xform did not apply - %s" % (src.name, _gxstats.get("why")))
        dump_stage(opts.stage_dir, "xform", placed, [tuple(ply.vertices) for ply in obj.data.polygons])
    # PER-FINGER LENGTHENING, for the gloves only. The placer seats the whole glove rigidly, and the authored
    # pair's fingers are 22-91 mm short of this hand's and set closer together - measured with the marker scene:
    # gaps of 16 / 2 / 29 / 46 / 52 mm across fingers 01-05, symmetric on both hands. A rigid roll cannot close
    # that (it trades the back of the hand against the fingers), so each finger's cloth is slid along that
    # finger, weighted to zero at the knuckle so the palm and cuff do not move. The cross-section is untouched -
    # this is a translation along the finger, not a conform, which is the pass that collapsed the tubes before.
    if (opts.glove_fingers or src.name in GLOVE_FINGER_GARMENTS) and PLACERS[src.name] is place_gloves:
        placed, _finfo = lengthen_glove_fingers(placed, rig)
        stats["glove_fingers"] = _finfo
        dump_stage(opts.stage_dir, "fingers", placed, [tuple(ply.vertices) for ply in obj.data.polygons])
    # LATERAL REGISTRATION, `glove_register`. The pass above slides each finger along itself; this one moves the
    # whole TUBE of each digit sideways, onto the hand's finger axis, faded to zero at the knuckle. It is the only
    # pass that fixes a sideways offset: measured on Fire_Mans, the index and middle tubes sat 11-17 mm to one
    # side while the ring and little were within 1.5 mm, and the conform cannot close that because it pushes
    # outward, not sideways. Runs before the conform so the push-out sees a centred tube.
    if getattr(opts, "glove_slide", False) and not getattr(opts, "glove_points", "") \
            and PLACERS[src.name] is place_gloves and glove_register is not None:
        placed, _glstats = glove_register.slide_fingers(
            placed, rig, say=log, tris=[tuple(ply.vertices) for ply in obj.data.polygons])
        stats["glove_slide"] = _glstats
        require_glove_pass(src.name, "glove_slide", _glstats)
        dump_stage(opts.stage_dir, "slide", placed, [tuple(ply.vertices) for ply in obj.data.polygons])
    if getattr(opts, "glove_register", False) and not getattr(opts, "glove_points", "") \
            and PLACERS[src.name] is place_gloves and glove_register is not None:
        log("      glove register: running on %d placed points" % len(placed))
        # the hand's own skin, per digit, so the girth is measured from a finger's own surface
        _hand_points, _hand_digits = hand_skin_by_digit(body)
        # TWO PASSES. The assignment is "nearest bone segment", which depends on where the tube already sits, so
        # one pass can split a tube between two fingers (measured: finger 01 got 59 vertices and finger 02 got
        # 101, against 116/71 in the registered chain, and the thumb ended 18 mm out). Re-assigning after the
        # first shift converges the same way the chain's post-conform start did.
        for _gr_pass in range(2):
            placed, _grstats = glove_register.register_glove(
                placed, rig,
                knuckle=getattr(opts, "glove_register_knuckle", 0.0) or glove_register.KNUCKLE,
                sample_from=getattr(opts, "glove_register_sample", 0.0) or glove_register.SAMPLE_FROM,
                gain=getattr(opts, "glove_register_gain", 0.0) or glove_register.GAIN,
                body_points=_hand_points,
                body_digits=_hand_digits,
                standoff=getattr(opts, "glove_standoff", 0.0) or 0.0,
                include_thumb=getattr(opts, "glove_thumb", False),
                widen_cap=getattr(opts, "glove_girth", 0.0) or 1.0,
                tris=[tuple(ply.vertices) for ply in obj.data.polygons],
                say=log)
            stats["glove_register"] = _grstats
            require_glove_pass(src.name, "glove_register", _grstats)
        dump_stage(opts.stage_dir, "register", placed, [tuple(ply.vertices) for ply in obj.data.polygons])
    # A CONSTANT OFFSET FROM EACH DIGIT'S OWN FINGER, see `glove_register.offset_digits`. This is what the
    # clubbing asked for: the girth pass scales a tube by one factor per digit, so a tube that is already too
    # fat can only get fatter (measured 15-23 mm of radius on a 9-12 mm finger), and its one-way push never
    # gets below the 6 mm standoff it inherits. This sets every digit vertex to `offset` from its own finger's
    # surface - in as well as out - querying a tree built from THAT digit's triangles only, so a neighbouring
    # finger cannot capture it. It therefore REPLACES the girth resize for digits, which is why the row sets
    # glove_girth=1.0 (off) and glove_regirth=False alongside it: a later uniform widen would undo it.
    if getattr(opts, "glove_offset", False) and not getattr(opts, "glove_points", "") \
            and PLACERS[src.name] is place_gloves and glove_register is not None:
        _off_m = getattr(opts, "glove_offset_mm", 0.0) or 1.8
        placed, _gostats = glove_register.offset_digits(
            placed, rig, [tuple(ply.vertices) for ply in obj.data.polygons], body,
            offset=_off_m / 1000.0,
            include_thumb=bool(getattr(opts, "glove_thumb", False)),
            say=log)
        stats["glove_offset"] = _gostats
        # was: log("glove offset SKIPPED: ...") and carry on, which is the silent-pass this file refuses
        # everywhere else - a configured correction that did not run must not produce a PASS.
        require_glove_pass(src.name, "glove_offset", _gostats)
        dump_stage(opts.stage_dir, "offset", placed, [tuple(ply.vertices) for ply in obj.data.polygons])
    # PER-FINGER RIGID WARP, see `glove_conform`. The pass above slides each finger ALONG itself with its weight
    # taken to zero at the knuckle, so the palm never follows it and the glove cannot be pulled onto a hand it was
    # not authored for. This pass gives every finger its own rigid transform and BLENDS them across the palm,
    # which is what the coverage numbers need: rigid-placed, 159 of 1,043 vertices sit inside the hand and 163 of
    # 1,025 face centres (15.9 %). `tris_for_fit` does not exist yet here, so the faces come from the object.
    # MEASURED: `glove_conform` is per ITEM, the field covers one ISLAND. Disabling the conform left the other hand
    # at the raw rigid placement (15.8 % face centres) and the item at 13.27 % - worse than either pass alone. So
    # the conform runs for BOTH hands and the field's one island is corrected after it; the field is captured from a
    # CONFORMED base for that reason, and its provenance records the standoff/cap it was captured with.
    if getattr(opts, "glove_conform", False) and not getattr(opts, "glove_points", "") \
            and PLACERS[src.name] is place_gloves and glove_conform is not None:
        _gcf = [tuple(ply.vertices) for ply in obj.data.polygons]
        placed, _gcf, _gcuvs, _gcstats = glove_conform.conform_glove(
            placed, _gcf, body, bvh_data, L, rig, say=log,
            standoff=getattr(opts, "glove_standoff", 0.0) or glove_conform.STANDOFF,
            max_move=getattr(opts, "glove_max_move", 0.0) or glove_conform.MAX_MOVE)
        stats["glove_conform"] = _gcstats
        dump_stage(opts.stage_dir, "conform", placed, _gcf)
    # THE GIRTH GETS THE LAST WORD. The stage dumps show the registration is what makes a digit cover and the
    # conform then undoes part of it: on the female's left hand, digit 03 reads 21.2 % of its skin visible after
    # the register and 39.4 % after the conform, while her thumbs go the other way (53.6 % -> 0). The conform is
    # a global push, so in the gap between two digits it moves cloth OFF one and ONTO its neighbour - and the
    # digit that loses is the one that was tighter. This replays the WIDENING ONLY on the conformed points
    # (`gain=0`, so nothing the conform settled is undone) and measures 46 exposed skin vertices -> 38 on her,
    # with the male unchanged at 1. It is deliberately the item's own standoff, not a larger one: 14 mm reached
    # 31 on her but inflated every digit (cloth 1.8x the finger's radius) and made the sections less round.
    if getattr(opts, "glove_regirth", False) and not getattr(opts, "glove_points", "") \
            and PLACERS[src.name] is place_gloves and glove_register is not None:
        _regirth_skin = hand_skin_by_digit(body)[1]
        placed, _rgstats = glove_register.register_glove(
            placed, rig, gain=0.0, body_digits=_regirth_skin,
            standoff=getattr(opts, "glove_standoff", 0.0) or 0.0,
            widen_cap=getattr(opts, "glove_girth", 0.0) or 1.0,
            include_thumb=bool(getattr(opts, "glove_thumb", False)),
            tris=[tuple(ply.vertices) for ply in obj.data.polygons], say=log)
        stats["glove_regirth"] = _rgstats
        require_glove_pass(src.name, "glove_regirth", _rgstats)
        dump_stage(opts.stage_dir, "regirth", placed, [tuple(ply.vertices) for ply in obj.data.polygons])
    if getattr(opts, "glove_field_write", "") and getattr(opts, "glove_reference", "") \
            and glove_field is not None and PLACERS[src.name] is place_gloves:
        stats["glove_capture"] = capture_glove_field(
            placed, [tuple(ply.vertices) for ply in obj.data.polygons], opts.glove_reference,
            src.name.replace(opts.suffix, "") if hasattr(opts, "suffix") else src.name,
            getattr(opts, "bodies", ""), opts.glove_field_write, say=log)
    # THE STORED CORRECTION. `glove_field` is a per-vertex displacement list captured once from the artist's sculpt
    # (AgentScripts/emit_glove_field.py) and applied here, after placement and instead of the conform - the field
    # was measured against the post-placement mesh, so running the conform first would change what it means and
    # every stored number would silently go stale. The conform is skipped for these items (see the guard above).
    # A CAPTURE RUN WRITES THE FIELD, IT DOES NOT CONSUME IT. `--glove-field-write` exists to migrate the stored
    # correction onto a changed placement, and in that run the file on disk is precisely what is out of date - so
    # applying it first would be applying the stale numbers to the mesh they are being re-measured from. Without
    # this guard a recapture cannot be expressed at all through the registry, because `apply_item_options` puts the
    # row's `glove_field` back over any `--glove-field` given on the command line.
    if getattr(opts, "glove_field", "") and glove_field is not None and PLACERS[src.name] is place_gloves \
            and not getattr(opts, "glove_field_write", ""):
        placed, _fstats = apply_glove_field(
            placed, [tuple(ply.vertices) for ply in obj.data.polygons], opts.glove_field, say=log)
        stats["glove_field"] = _fstats
        if _fstats["applied"]:
            log("      glove field: %d island(s) corrected from %s" % (_fstats["applied"], opts.glove_field))
        else:
            # A CONFIGURED FIELD THAT DID NOT APPLY IS A BUILD-STOPPING FAULT, not a log line. The whole point of
            # the stored correction is that the sculpt is present in the output; an item that renders "placed"
            # while its correction silently did nothing is the failure mode this field exists to remove. Refusing
            # also keeps `CHECKS_PER_GARMENT` untouched, so the gate arithmetic that pins the fit and gates.py
            # together does not have to grow a conditional term for it.
            raise SystemExit("%s: glove field %s did not apply - %s. Fix the field or clear `glove_field` for "
                             "this item; a build with the correction missing must not look like a build with it."
                             % (src.name, opts.glove_field, _fstats["why"] or "no island matched"))
    if getattr(opts, "glove_snap", "") and glove_snap is not None and PLACERS[src.name] is place_gloves:
        placed, _snstats = glove_snap.snap_to_reference(
            placed, [tuple(ply.vertices) for ply in obj.data.polygons], opts.glove_snap, say=log)
        stats["glove_snap"] = _snstats
    # THE TORSO'S CIRCUMFERENCE, before anything else touches the mesh: the sleeve pass pivots on the armhole ring,
    # so a torso that is about to be scaled has to be scaled first or the arms end up placed against a body that
    # no longer exists. See `scale_torso_girth` for why height alone cannot do this.
    if opts.torso_girth:
        placed, _girth = scale_torso_girth(placed, bvh_data["verts"], L, say=log)
        stats["girth"] = _girth

    # THE HEM TO ITS BONE, BEFORE THE ARMS. This is a TORSO pass and it used to run after the sleeve placement,
    # which is the wrong way round for two measured reasons:
    #
    #   * it moves 995 of 1564 vertices (build 93), and 430 of them are within 0.10 m of an arm bone - those are
    #     HELD STILL by `compress_hem` only because the arms have already been placed. Run first, there is nothing
    #     to hold and the same compression is simply the garment's correct height;
    #   * everything below the blend at `spine1` (male z 1.445) is what moves, and the armhole ring sits above it,
    #     so the pivot the rigid sleeve pass uses is unchanged by this move - the reorder is free.
    #
    # The user's read was "shouldn't the placer drop it better initially, as in hem already at waist". It cannot:
    # the placer solves ONE uniform scale from the collar-to-hem height, and this garment's hem lands 18.3 cm high
    # (0.8907 m against the lower back at 1.0732 m). So the hem is placed before the arms rather than after them.
    if opts.torso_hem_bone:
        if opts.hem_lift != 0.0:
            # SEQUENTIAL, NOT ALTERNATIVE - measured on build 112's shirt. The lift runs at the END of the build,
            # after this seat and after the sleeve/hem compression, and `set_hem` blends from just below the
            # lowest mapped cuff, so it moves the SKIRT while the anchor keeps the collar and the sleeves where
            # the seat put them. Refusing the pair forced a choice between "hem on the waist" (build 95) and
            # "hem where the render wants it" (build 112); 112's vest is the seat PLUS a lift, i.e. both.
            log("      hem lift: %+.4f m applies after the seat (anchor %r holds the collar; only the skirt moves)"
                % (opts.hem_lift, opts.torso_hem_bone))
        _anchor = L.get(opts.torso_hem_bone)
        if _anchor is None:
            raise SystemExit("--torso-hem-bone %r is not a landmark this run knows; known: %s"
                             % (opts.torso_hem_bone,
                                ", ".join(sorted(k for k, v in L.items() if isinstance(v, Vector)))))
        if sleeve_landmark is None:
            raise SystemExit("--torso-hem-bone needs sleeve_landmark.py for its relaxation")
        # THE HOLD HAS TO FOLLOW THE AUTHORED SLEEVE, NOT THE ARM BONE. `compress_hem` freezes vertices within
        # `arm_clear` of the segments it is given, and the arm bones were the right segments only while this pass
        # ran AFTER the sleeve had been placed on them. Ahead of the arms, the authored tube hangs ~20 deg off the
        # bone, so 345 extra vertices were compressed: measured, the hem took 1340 of 1564 vertices instead of 995
        # and the rigid fit then had to STRETCH the tube x1.18-1.27 to reach the wrist, against x0.87 when the same
        # pass ran last. The sleeve's own cuffs are found from the mesh (the extreme boundary loops on each side)
        # and the segment runs from the shoulder joint to that cuff, which is where the tube actually is.
        _hem_tris = [tuple(ply.vertices) for ply in obj.data.polygons]
        _segments = [(L["left_arm"], L["left_hand"]), (L["right_arm"], L["right_hand"])]
        try:
            _adj, _use = sleeve_landmark.graph(_hem_tris, len(placed))
            _authored = []
            for _side, _sx in (("left", 1.0), ("right", -1.0)):
                _best = None
                for _loop in sleeve_landmark.boundary_loops(_use):
                    if len(_loop) < 6:
                        continue
                    _c = sum((placed[i] for i in _loop), Vector()) / len(_loop)
                    if _c.x * _sx <= 0.0:
                        continue                     # other side of the body
                    reach = abs(_c.x)
                    if _best is None or reach > _best[0]:
                        _best = (reach, _c)
                if _best is not None:
                    _authored.append((L["%s_arm" % _side], _best[1]))
            if len(_authored) == 2:
                _segments = _authored
                log("      hem hold: authored sleeve axes found (cuffs %.3f / %.3f m outboard)"
                    % (abs(_segments[0][1].x), abs(_segments[1][1].x)))
        except Exception as _hem_exc:                # never let a hold lookup fail the fit
            log("      hem hold: authored sleeve lookup failed (%s), falling back to the arm bones" % _hem_exc)
        # THE COMPRESSION SOLVES FOR THE TORSO HEM, NOT FOR `min z`. On a sleeved garment `min z` is a CUFF and
        # the compression HOLDS the cuff still, so a ratio solved against it cannot be reached and over-compresses
        # everything that can move. Same signature as the seat above: the hem is the lowest point in a column
        # around the body's centre line, which `hem_level` already means everywhere else in this file.
        _hem_now = hem_level(placed, L.get("centre_x", 0.0),
                             0.6 * float(L.get("shoulder_half_width") or 0.20))
        placed, _tstats = sleeve_landmark.compress_hem(
            placed, _hem_tris, _anchor.z, L["spine1"].z,
            arm_segments=_segments,
            arm_clear=opts.torso_hem_arm_clear, spread=opts.torso_hem_spread, say=log,
            current=_hem_now)
        stats["torso_hem"] = _tstats

    _rot_z = {n.strip() for n in opts.rotate_z_garments.split(",") if n.strip()}
    # after the placer, the girth scale and the hem - the torso passes that follow are not count-preserving, so
    # this is the last point where the SOURCE topology is still the current one.
    dump_stage(opts.stage_dir, "hem", placed, [tuple(ply.vertices) for ply in obj.data.polygons])
    if src.name in _rot_z:
        placed = flip_about_z(placed, L)
        log("      turned 180 deg about its own centre line (--rotate-z-garments)")
    # THE SEAT RUNS AFTER THE FLIP. `place_headwear_helmet` cannot own it: `--rotate-z-garments` turns the whole
    # item 180 degrees about its own centre after the placer returns, which would reverse the seat's forward
    # offset and pitch (measured: worst penetration -57 mm instead of -14 mm). The seat is expressed in the
    # BODY's head frame and applies to the final, already-flipped shell.
    _seat = HEADWEAR_SEATS.get(src.name)
    if _seat:
        placed = apply_headwear_seat(placed, L, _seat)
        log("      headwear seat: scale %.4f pitch %+.2f deg dy %+.4f dz %+.4f (head frame)"
            % (float(_seat.get("scale", 1.0)), float(_seat.get("pitch_deg", 0.0)),
               float(_seat.get("dy", 0.0)), float(_seat.get("dz", 0.0))))
        # the search above ran before the seat moved it, so report what the WORN helmet covers
        if HEADWEAR_FRONTS.get(src.name) is not None and _helmet_zone(L) is not None:
            log("      after the seat: %d of %d skull points above the brow see no shell (ray test)"
                % (_ray_uncovered(placed, [tuple(ply.vertices) for ply in obj.data.polygons], L),
                   len(_helmet_zone(L)[1])))
    _route ={n.strip() for n in opts.route_sleeves_garments.split(",") if n.strip()}
    if src.name in _route:
        placed, _rrep = route_sleeves(placed, L, body_bvh=bvh_data["bvh"], ramp=opts.route_sleeves_ramp,
                                      reach=opts.route_sleeves_reach, wrap=opts.route_sleeves_wrap,
                                      wrap_clear=opts.route_sleeves_clear)
        for _side, _n, _len, _tip, _sc in _rrep:
            if _side == "wrap":
                log("      sleeve wrap: %d vertices pulled onto the arm" % _n)
                continue
            log("      sleeve %s routed onto the arm: %d verts, sleeve length %.4f m, tip at %.4f m along the arm"
                "%s" % (_side, _n, _len, _tip, (", stretched x%.3f to the wrist" % _sc) if _sc > 1.0 else ""))
    tris_for_fit = None
    if src.name in ("Camo_Hat",):
        # Pivot on the BOUNDING-BOX centre, not the vertex mean. The hand edit was made with the object origin set
        # to BOUNDS, so scaling must happen about that same point; the vertex mean sits elsewhere because the brim
        # is asymmetric, and pivoting on it lands the result a little off.
        _xs = [p.x for p in placed]
        _ys = [p.y for p in placed]
        _zs = [p.z for p in placed]
        _hc = Vector(((min(_xs) + max(_xs)) * 0.5,
                      (min(_ys) + max(_ys)) * 0.5,
                      (min(_zs) + max(_zs)) * 0.5))
        for _i, _p in enumerate(placed):
            _rel = _p - _hc
            placed[_i] = _hc + Vector((_rel.x * opts.hat_scale,
                                     _rel.y * opts.hat_scale * opts.hat_depth_scale,
                                     _rel.z * opts.hat_scale))
        placed = [p + Vector((opts.hat_shift_x, opts.hat_shift_y, -opts.hat_drop)) for p in placed]
        log("      hat adjusted: scale %.5f, depth x%.3f, drop %.3f m, shift y %+.3f m, pivot (%.4f, %.4f, %.4f)"
            % (opts.hat_scale, opts.hat_depth_scale, opts.hat_drop, opts.hat_shift_y,
               _hc.x, _hc.y, _hc.z))
    gusset_uvs = None
    if opts.pants_to_bones and src.name in PANTS_GARMENTS:
        # Align to the bones BEFORE the projection stages as well: with the boundary held at 0 the rings then
        # stay where they were put, and the end-of-pipeline pass has almost nothing left to correct. Measured,
        # the end pass alone needed a 1.17x vertical stretch; starting aligned leaves far less to stretch and so
        # far less UV distortion.
        placed, _pre = fit_pants_to_bones(placed, [tuple(ply.vertices) for ply in obj.data.polygons], L)
        log("      pants pre-aligned: waist %.3f -> %.3f, ankles %.3f -> %.3f, scale %.3f"
            % (_pre["waist"][0], _pre["waist"][1], _pre["ankle"][0], _pre["ankle"][1], _pre["scale"]))
        if opts.crotch_seam > 0.0:
            # the source polygons, because the worked topology is built later; assigning tris_for_fit here means the
            # later initialisation must not overwrite it (see the "if tris_for_fit is None" guard below)
            placed, tris_for_fit, _cuvs, _cstats = cut_crotch_seam(
                placed, [tuple(ply.vertices) for ply in obj.data.polygons], obj,
                band_below=opts.crotch_seam,
                band_above=opts.crotch_seam_above, cuts=opts.crotch_seam_cuts)
            log("      crotch rise seam: band %.3f..%.3f around the leg split, %d seam vertices,"
                " %d verts / %d faces"
                % (_cstats.get("band", (0, 0))[0], _cstats.get("band", (0, 0))[1],
                   _cstats.get("seam_verts", 0), _cstats.get("verts", 0), _cstats.get("faces", 0)))
            if _cuvs is not None:
                gusset_uvs = _cuvs
        if opts.inseam_cut > 0.0:
            placed, tris_for_fit, _iuvs, _istats = cut_inseam(
                placed, tris_for_fit, obj, offset=opts.inseam_cut, cuts=opts.inseam_cut_cuts)
            log("      inseam cut: planes at %s, %d seam vertices, %d verts / %d faces"
                % (_istats.get("planes"), _istats.get("seam_verts", 0),
                   _istats.get("verts", 0), _istats.get("faces", 0)))
            if _iuvs is not None:
                gusset_uvs = _iuvs
        if opts.crotch_raise > 0.0:
            try:
                _rx, _ry, _rz = [float(v) for v in opts.crotch_raise_centre.split(",")]
            except Exception:
                _rx, _ry, _rz = 0.0, -0.05, 0.70
            placed, _rstats = lower_patch(placed, Vector((_rx, _ry, _rz)), opts.crotch_raise_radius,
                                          -opts.crotch_raise)
            log("      crotch raised %.3f m at (%+.3f, %+.3f, %+.3f) r=%.3f: %d verts, worst %.4f m"
                % (opts.crotch_raise, _rx, _ry, _rz, opts.crotch_raise_radius,
                   _rstats.get("moved", 0), _rstats.get("worst", 0.0)))
    if opts.collar_scale != 1.0:
        placed, cstats = fit_collar(placed, [tuple(ply.vertices) for ply in obj.data.polygons],
                                    opts.collar_scale)
        stats["collar"] = cstats
    # Hem length. `--hem-to-hips` measured as ALREADY satisfied (the hem sat 15 cm below the hip joint), so the
    # target is now expressed as an offset and can go either way. The blend starts at Spine1 (male z 1.445) so
    # the taper lives in the mid torso rather than creasing at the waist.
    if src.name in SHAPED_GARMENTS and (opts.hem_to_hips or opts.hem_below_hip > 0.0 or opts.hem_offset != 0.0):
        target = L["lower_back"].z - opts.hem_below_hip + opts.hem_offset
        placed, hstats = set_hem(placed, target, L["spine1"].z)
        stats["hem"] = hstats
    if opts.hem_lift != 0.0:
        # A piece that already sits too low wants the hem to ride up, which is the opposite of the shaped hem
        # machinery above (that one exists to make a shirt REACH the hip). The blend level is the point: spine1
        # is above this garment's cuffs, and `set_hem` weights by height below the blend, so starting there
        # would lift the cuffs off the wrists - measured on the armour, 3 cm of lift at spine1 moved each cuff
        # 1.26 cm. Starting 5 cm below the lowest mapped cuff keeps the sleeves exactly where the sleeve map
        # put them and moves only the skirt.
        current = min(p.z for p in placed)
        cuffs = [row["cuff_centre"].z for row in (stats.get("sleeve") or {}).get("sides", [])
                 if row.get("cuff_centre") is not None]
        blend_z = min([L["spine1"].z] + [z - 0.05 for z in cuffs])
        if opts.hem_blend_below > 0.0:
            blend_z = min(blend_z, current + opts.hem_blend_below)
        placed, hstats = set_hem(placed, current + opts.hem_lift, blend_z)
        log("      hem lift: the blend starts at %.4f m, %s the lowest cuff (%.4f m), so the sleeves do not move"
            % (blend_z, "below" if cuffs and blend_z < min(cuffs) - 1e-9 else "at",
               min(cuffs) if cuffs else float("nan")))
        stats["hem_lift"] = hstats
    if opts.hem_to_waist > 0.0:
        # A HEM THAT MATCHES THE TROUSERS ON EVERY RACE, because it is measured from the BODY rather than tuned
        # on one of them. `hem_lift_m` is one number for both bodies, so the value that closes the gap on him
        # leaves a hole on her: measured after -0.20 m, his shirt hem sat at 0.9774 against a waistband of
        # 1.0388 (6.1 cm of overlap, correct) while hers sat at 1.0138 against 1.0963 - an 8.2 cm bare midriff.
        # The trousers on both races sit 2-3.5 cm below `lower_back` (his waistband 1.0388 / lower_back 1.0732,
        # hers 1.0963 / 1.1168), so `lower_back - metres` is the same level on both.
        #
        # AND `set_hem` CANNOT DELIVER IT. `set_hem` moves `min z` to the target and weights everything below
        # spine1, so on a shirt whose lowest point is not the hem it moves the wrong band AND drags the sleeves
        # down with it. Measured on this shirt after a -0.085 m call: `min z` 1.0432 -> 0.9882 as asked, while
        # the FRONT hem only went to 1.1146 against a trousers waist of 1.0186 - a 9.6 cm bare midriff still
        # visible in the render (8.4 cm on her), and the sleeves visibly lowered. So the hem is taken from its
        # own BOUNDARY LOOP: the shirt's open bottom edge, which is what a tailor moves.
        tris_now = [tuple(ply.vertices) for ply in obj.data.polygons]
        target = L["lower_back"].z - opts.hem_to_waist
        # THE LOCAL BAND IS WHAT MAKES THIS USABLE ON A SHORT GARMENT. `set_hem`'s default blend starts at spine1,
        # which on a cropped shirt is above half the garment - measured, a -0.14 m lift blended from spine1 moved
        # 775 vertices on him and pulled the shoulder/sleeve junctions down with the skirt, opening the hem corners
        # ("that changed the neck hem collar not the bottom of the shirt"). With `hem_blend_below` the blend starts
        # a fixed distance above the hem instead, and the same lift moves 412 vertices and leaves the top alone.
        current = min(p.z for p in placed)
        cuffs = [row["cuff_centre"].z for row in (stats.get("sleeve") or {}).get("sides", [])
                 if row.get("cuff_centre") is not None]
        blend_z = min([L["spine1"].z] + [z - 0.05 for z in cuffs])
        if opts.hem_blend_below > 0.0:
            blend_z = min(blend_z, current + opts.hem_blend_below)
        # THE FABRIC HEM, NOT WHICHEVER ACCESSORY HANGS LOWEST. `mask` restricts the whole solve - where the hem
        # is measured from AND which vertices move - to the largest island, i.e. the shirt itself. Without it the
        # "hem" was a strap: measured on her, the solve reported 1.0868 -> 1.0318 m while the fabric bottom stayed
        # at ~1.15 m in the render, so the shirt looked unchanged and the strap was stretched over the belt.
        mask, hem_band = _hem_islands(tris_now, placed) if opts.hem_island else (None, None)
        if mask:
            current = min(placed[i].z for i in mask)
            if opts.hem_blend_below > 0.0:
                blend_z = min(min([L["spine1"].z] + [z - 0.05 for z in cuffs]), current + opts.hem_blend_below)
        was = current
        placed, hstats = set_hem(placed, target, blend_z, mask, hem_band)
        log("      hem to waist: lower_back %.4f - %.4f = %.4f m, hem %.4f -> %.4f m, blend from %.4f m"
            % (L["lower_back"].z, opts.hem_to_waist, target, was, min(p.z for p in placed), blend_z))
        stats["hem_to_waist"] = hstats
    if opts.sleeve_shorten > 0.0:
        placed, sstats = shorten_sleeve(placed, L, opts.sleeve_shorten)
        log("      sleeve shortened by %.4f m: %d vertices moved, worst %.4f m"
            % (opts.sleeve_shorten, sstats["moved"], sstats["worst"]))
        stats["sleeve_shorten"] = opts.sleeve_shorten
    if opts.shoulder_squeeze > 0.0:
        placed, qstats = squeeze_shoulder(placed, L, opts.shoulder_squeeze)
        log("      shoulder squeeze %.0f%%: %d vertices pulled in, worst %.4f m"
            % (100.0 * opts.shoulder_squeeze, qstats["moved"], qstats["worst"]))
        stats["shoulder_squeeze"] = opts.shoulder_squeeze
    _fit_tris = [tuple(ply.vertices) for ply in obj.data.polygons]
    _trace = [("placed", self_hits(placed, _fit_tris), sharp_edges(placed, _fit_tris))]

    before = extents(placed)
    stats["extent"] = (round(before[1] - before[0], 4), round(before[3] - before[2], 4),
                       round(before[5] - before[4], 4))

    conform_names = {n.strip() for n in opts.conform_garments.split(",") if n.strip()}

    def _arm_sleeves():
        """`sleeve_fit="arm"`: warp the long sleeve onto the arm bones BEFORE the conform flattens it.

        The measured reason is in `garment_long_sleeve.py`. It runs after `--sleeve-size` (which recentres
        ring-by-ring on the upper-arm axis) and before `garment_fit.conform`, and every clearance pass that
        follows sees the sleeve already on the arm. Off unless a registry row says `sleeve_fit="arm"`.
        """
        nonlocal placed
        if src.name not in SLEEVE_ARM_GARMENTS:
            return
        if garment_long_sleeve is None:
            log("      arm sleeve SKIPPED: garment_long_sleeve.py not importable")
            return
        placed, _armstats = garment_long_sleeve.fit(placed, _fit_tris, L, body_bvh=bvh_data["bvh"], say=log)
        stats["sleeve"] = _armstats
        garment_long_sleeve.tip_errors(placed, _armstats)
        for _row in _armstats.get("sides") or []:
            if _row.get("ok"):
                log("      arm sleeve %s after the warp: cuff -> wrist %.4f m"
                    % (_row["side"], _row.get("tip_err", 9.99)))
        _trace.append(("arm", self_hits(placed, _fit_tris), sharp_edges(placed, _fit_tris)))
        dump_stage(opts.stage_dir, "arm", placed, _fit_tris)

    def _jacket_sleeves():
        """`sleeve_fit="jacket"`: select the jacket sleeve bounded, rotate it, rebuild its bands before conform.

        The measured reason is in `garment_jacket_sleeve.py`: the default drop is inert at 0.29-0.52 m from the
        arm axis, and the unbounded arm walk crosses the hem/front into the torso. This selector stops at the
        armhole/hem boundary, so the front panels are never selected. Off unless the row says `sleeve_fit="jacket"`.
        """
        nonlocal placed
        if src.name not in SLEEVE_JACKET_GARMENTS:
            return
        if garment_jacket_sleeve is None:
            log("      jacket sleeve SKIPPED: garment_jacket_sleeve.py not importable")
            return
        placed, _jstats = garment_jacket_sleeve.fit(placed, _fit_tris, L, body_bvh=bvh_data["bvh"], say=log,
                                                   ring_map=JACKET_RING_MAP.get(src.name))
        stats["sleeve"] = _jstats
        garment_jacket_sleeve.tip_errors(placed, _jstats)
        for _row in _jstats.get("sides") or []:
            if _row.get("ok"):
                log("      jacket sleeve %s after the warp: cuff -> wrist %.4f m"
                    % (_row["side"], _row.get("tip_err", 9.99)))
        _trace.append(("jacket", self_hits(placed, _fit_tris), sharp_edges(placed, _fit_tris)))
        dump_stage(opts.stage_dir, "jacket", placed, _fit_tris)
    # The whole conform FAMILY - conform, equidistribute, iron - is gated on this, not just conform
    # itself. Measured per garment: the draped pieces improve dramatically (shirt 0 self-intersections,
    # trousers 0), but a closed shell around a limb or a head is destroyed by it - the cap went to 697
    # self-intersecting face pairs and the boots to 473, against 6 and 7 in their sources. A cap and a
    # boot are SUPPOSED to stand off; projecting them onto the body collapses them.
    use_conform = (opts.conform and garment_fit is not None and src.name in conform_names)
    if not use_conform:
        # No conform means there is no `sleeve-size` and no projection to hand the arm to, but the arm path
        # still places the sleeve and the caller's clearance passes still run, so it runs here instead.
        _arm_sleeves()
        _jacket_sleeves()
    strength = None
    if use_conform:
        _size_bodies = {s.strip().lstrip("_").upper()[:1]
                        for s in opts.sleeve_size_bodies.split(",") if s.strip()}
        if opts.sleeve_size and src.name in SHAPED_GARMENTS and body_tag(L) in _size_bodies:
            import garment_sleeve_size
            placed, szstats = garment_sleeve_size.size_sleeves(
                placed, _fit_tris, L, bvh_data["verts"], opts.standoff,
                opts.sleeve_size_clear, opts.sleeve_size_rings, log)
            stats["sleeve_size"] = szstats
            _trace.append(("sleevesize", self_hits(placed, _fit_tris), sharp_edges(placed, _fit_tris)))
            dump_stage(opts.stage_dir, "sleevesize", placed, _fit_tris)
        _arm_sleeves()
        _jacket_sleeves()
        tris = [tuple(ply.vertices) for ply in obj.data.polygons]
        surface = garment_fit.BodySurface(bvh_data["verts"], bvh_data["polys"], bvh_data["bvh"])
        # Damp the projection where it does damage. The stage trace put conform at 8 -> 31 sharp edges on
        # the female shirt, against 7 -> 11 on the male, so the creases are made during projection and are
        # concentrated at the shoulders. Rather than weakening projection everywhere (which loses the fit),
        # the strength is reduced only near the shoulder joints and blended back to full away from them.
        shoulder_damp = opts.conform_shoulder < 1.0
        sleeve_damp = opts.conform_sleeve < 1.0
        if shoulder_damp or sleeve_damp:
            inner = L["shoulder_half_width"]
            outer = inner + opts.sleeve_ramp
            near = opts.conform_shoulder_radius
            far = near + opts.conform_shoulder_radius * 1.6
            strength = []
            for p in placed:
                s = 1.0
                if sleeve_damp:
                    d = abs(p.x - L["centre_x"])
                    if d > inner:
                        t = min(1.0, (d - inner) / max(1e-6, outer - inner))
                        s *= 1.0 + (opts.conform_sleeve - 1.0) * t
                if shoulder_damp:
                    d = min(distance_to_segment(p, L["left_arm"], L["left_hand"]),
                            distance_to_segment(p, L["right_arm"], L["right_hand"]))
                    if d <= near:
                        s *= opts.conform_shoulder
                    elif d < far:
                        k = (d - near) / max(1e-6, far - near)
                        s *= opts.conform_shoulder + (1.0 - opts.conform_shoulder) * k
                strength.append(s)
            log("      conform damping: shoulder x%.2f within %.3f m (fading to %.3f), sleeve x%.2f"
                % (opts.conform_shoulder, near, far, opts.conform_sleeve))
        if (src.name in SLEEVE_ARM_GARMENTS or src.name in SLEEVE_JACKET_GARMENTS) and stats.get("sleeve"):
            # THE CUFF RING IS THE ANCHOR, and only the cuff ring. Measured: leaving the whole placed sleeve
            # unpinned let the conform slide the cuff 0.287 m (M) / 0.410 m (F) up the arm, because a tube
            # projected onto a limb has a null direction ALONG the limb and nothing held its end; pinning the
            # WHOLE tube instead left it inside the arm (16/22, body-through and low penetration) because the
            # conform's chord/fold repair could not touch it. So the cuff ring stays exactly where the warp put
            # it and the rest of the sleeve is conformed normally, which is what resolves the penetration.
            _sel = set()
            for _row in stats["sleeve"].get("sides") or []:
                if _row.get("ok"):
                    _sel.update(_row.get("cuff_indices") or [])
            if strength is None:
                strength = [1.0] * len(placed)
            for _i in _sel:
                strength[_i] = 0.0
            log("      arm sleeve: %d cuff-ring verts pinned through the conform (strength 0)" % len(_sel))
        placed, cstats = garment_fit.conform(
            placed, tris, surface, standoff=opts.standoff,
            iterations=opts.conform_iterations, stiffness=opts.conform_stiffness,
            smooth_passes=opts.conform_smooth, relax_passes=opts.conform_relax,
            boundary_scale=(opts.pants_boundary if src.name in PANTS_GARMENTS
                            else opts.conform_boundary), strength=strength,
            relax_strength=opts.conform_relax_strength, max_move=opts.conform_max_move,
            taubin=opts.conform_taubin, pin_boundary_rings=opts.conform_pin_boundary)
        stats["conform"] = cstats
        log("      conform: %d boundary verts, chords %d->%d, folds %d->%d, worst move %.4f m"
            % (cstats["boundary_vertices"], cstats["chords_before"], cstats["chords_after"],
               cstats["folds_before"], cstats["folds_after"], cstats["worst_move"]))
        if (src.name in SLEEVE_ARM_GARMENTS or src.name in SLEEVE_JACKET_GARMENTS) \
                and stats.get("sleeve") is not None:
            _sleeve_mod = (garment_jacket_sleeve if src.name in SLEEVE_JACKET_GARMENTS
                           else garment_long_sleeve)
            _sleeve_mod.tip_errors(placed, stats["sleeve"])
            for _r in stats["sleeve"].get("sides") or []:
                if not _r.get("ok"):
                    continue
                _c = sum((placed[i] for i in _r["cuff_indices"]), Vector()) / len(_r["cuff_indices"])
                log("      arm sleeve after conform: %s %.4f m, cuff centre (%.3f, %.3f, %.3f), wrist %s"
                    % (_r["side"], _r.get("tip_err", 9.99), _c.x, _c.y, _c.z, _r["wrist"]))
                for _i in _r["cuff_indices"][:4]:
                    _hit = bvh_data["bvh"].find_nearest(placed[_i], 0.4)
                    if _hit[0] is not None:
                        log("        cuff v%d (%.3f, %.3f, %.3f) nearest (%.3f, %.3f, %.3f) d %.4f"
                            % (_i, placed[_i].x, placed[_i].y, placed[_i].z,
                               _hit[0].x, _hit[0].y, _hit[0].z, _hit[3]))
        _trace.append(("conform", self_hits(placed, _fit_tris), sharp_edges(placed, _fit_tris)))
    elif opts.conform and garment_fit is None:
        log("      conform SKIPPED: garment_fit module not importable (%s)" % _conform_import_error)
    if opts.hem_restore and src.name in SHAPED_GARMENTS:
        placed = restore_hem_after_conform(placed, L, opts.hem_restore_offset, log)

    # Final stand-off guarantee.
    #
    # This used to be `clear_penetration`, which set each offending vertex to `nearest + standoff`
    # outright. Measured: stretch after placement was x1.17, and one teleporting call took it to x6.42 -
    # a single vertex yanked 6 cm while its neighbours stayed put is a spike, and that spike was the
    # "flat shelf" visible at the shoulder. `settle` does the same job in bounded, smoothed steps.
    if tris_for_fit is None:
        tris_for_fit = [tuple(ply.vertices) for ply in obj.data.polygons]
    # Reference for the stretch cap. The SOURCE positions, not the placed ones: the placed mesh has already been
    # stretched by the projection stages, so measuring against it found 0 clamps while the garment was still
    # 4.47x stretched relative to its own source. Built here so the crotch gusset can extend it.
    pre_fit = None
    if opts.gusset and src.name in PANTS_GARMENTS:
        # Only the crotch, and only before the projection family runs, so the new ring settles with the rest of
        # the garment instead of being pasted on afterwards. The new vertices alone are pulled onto the body, so
        # the panels either side are untouched.
        placed, tris_for_fit, _guvs, _gstats = insert_gusset(
            placed, tris_for_fit, bvh_data["bvh"],
            band=opts.gusset_band, cuts=opts.gusset_cuts, standoff=opts.gusset_standoff,
            source_obj=obj)
        log("      crotch gusset: %d bridging faces, %d new vertices (%d projected onto the body),"
            " uvs %s"
            % (_gstats.get("bridge_faces", 0), _gstats.get("new_verts", 0), _gstats.get("projected", 0),
               "carried" if _guvs is not None else "NOT carried"))
        stats["gusset"] = _gstats.get("new_verts", 0)
        # the source knows nothing about the inserted vertices; index it and raise IndexError without this
        _src_ref = [obj.matrix_world @ v.co for v in obj.data.vertices]
        pre_fit = _src_ref + [placed[i].copy() for i in range(len(_src_ref), len(placed))]
        gusset_uvs = _guvs
    # `settle` also belongs to the conform family, and for the same measured reason: it enforces a
    # stand-off on EVERY vertex, which is right for cloth draped over a torso and wrong for a shell that
    # is meant to hold its own shape. Measured on the closed pieces it tore them apart - the cap went
    # from 6 self-intersecting face pairs to 360-403 and the boots from 7 to 62. They keep the older
    # behaviour: push out only what is actually inside the body.
    if garment_fit is not None and use_conform:
        surface = garment_fit.BodySurface(bvh_data["verts"], bvh_data["polys"], bvh_data["bvh"])
        placed, s1 = garment_fit.settle(placed, tris_for_fit, surface, standoff=opts.standoff,
                                        passes=opts.settle_passes, smooth_passes=2,
                                        max_step=opts.settle_step)
        placed, s2 = garment_fit.settle(placed, tris_for_fit, surface, standoff=opts.standoff,
                                        passes=max(2, opts.settle_passes // 2), smooth_passes=2,
                                        max_step=opts.settle_step * 0.75)
        log("      settle: %d then %d vertex-moves, largest step %.4f m (no teleporting)"
            % (s1["moved"], s2["moved"], max(s1["worst"], s2["worst"])))
        stats["settle_moves"] = s1["moved"] + s2["moved"]
        _trace.append(("settle", self_hits(placed, _fit_tris), sharp_edges(placed, _fit_tris)))

        # Chords last. A chord is a facet whose corners are all outside but whose middle cuts in - the
        # patches of body showing through the cloth - and no amount of per-vertex settling removes it,
        # because the problem is between the vertices. Measured on the female shirt: two bright patches
        # over the bust with every corner verifiably outside.
        if opts.chord_passes > 0:
            rounds = 0
            for _round in range(3):
                rounds = _round + 1
                placed, cstats = garment_fit.clear_chords(
                    placed, tris_for_fit, surface, standoff=opts.standoff,
                    passes=opts.chord_passes, gain=0.9, max_move=0.02)
                if cstats["found"] == 0:
                    break
                placed, _s3 = garment_fit.settle(placed, tris_for_fit, surface,
                                                 standoff=opts.standoff, passes=4,
                                                 smooth_passes=2, max_step=opts.settle_step)
            log("      chords: %d offending facets, deepest %.4f m, %d repair round(s)"
                % (cstats["found"], cstats["deepest"], rounds))
            stats["chords_cleared"] = cstats["found"]

        # Spread the cloth evenly over the body surface BEFORE ironing. This is the pass that addresses a
        # garment carrying more material than the body region needs: the surplus piles up, and a pile-up
        # cannot be relaxed away in 3D because those vertices are already close together. Openings are
        # held so the shirt does not shrink away from its hem and collar.
        if use_conform and opts.equidistribute > 0:
            placed, estats = garment_fit.equidistribute(
                placed, tris_for_fit, surface, standoff=opts.standoff,
                passes=opts.equidistribute, strength=opts.equidistribute_strength,
                hold_boundary=True)
            log("      equidistribute: %d vertex-moves, %d opening vertices held"
                % (estats["moved"], estats["boundary"]))
            stats["equidistribute"] = estats["moved"]
            _trace.append(("equidistribute", self_hits(placed, _fit_tris), sharp_edges(placed, _fit_tris)))

        # Final iron. The settle pass is what puts the cloth on the surface, and it can leave creases
        # where its smoothed push accumulated unevenly - plainly visible on the female shirt while the
        # numbers looked fine. Smoothing tangentially AFTER the stand-off exists redistributes the cloth
        # along the surface instead of into it, and the guard stops the iron trading a crease for a
        # penetration. A short settle afterwards restores the stand-off the iron shaved off.
        if use_conform and opts.final_relax > 0:
            placed, rstats = garment_fit.relax_tangential(
                placed, tris_for_fit, surface, passes=opts.final_relax,
                strength=opts.final_relax_strength, strength_per_vertex=strength,
                preserve_standoff=opts.standoff * 0.6)
            placed, s4 = garment_fit.settle(placed, tris_for_fit, surface,
                                            standoff=opts.standoff, passes=4, smooth_passes=2,
                                            max_step=opts.settle_step)
            log("      final relax: %d vertex-moves, then %d re-settle moves"
                % (rstats["relaxed"], s4["moved"]))
            stats["final_relax"] = rstats["relaxed"]

        # Flatten tucks. A tuck is a patch whose surface turns back on itself; it is what shows as a torn
        # dark patch, because with backface culling off you see its INSIDE (proved by rendering the same
        # garment with culling on, where the patch vanishes). Ironing cannot fix it - tangential relax
        # removes the normal component by design, which preserves a tuck - so this smooths in 3D over the
        # affected patch and pushes back out only far enough to avoid sinking in.
        if use_conform and opts.smooth_folds > 0:
            # Alternate smoothing with RE-PROJECTION instead of smoothing once. A pure smoothing pass can
            # pull the patch off the body, and a pure projection can recreate the crease it was smoothing;
            # alternating the two is the ordinary projected-gradient way to satisfy both constraints, and
            # it is a different thing from simply running more passes.
            for _cycle in range(max(1, opts.smooth_cycles)):
                placed, fstats = garment_fit.smooth_folds(
                    placed, tris_for_fit, surface, standoff=opts.standoff,
                    passes=opts.smooth_folds, strength=opts.smooth_folds_strength)
                if _cycle + 1 < max(1, opts.smooth_cycles):
                    placed, _s = garment_fit.settle(
                        placed, tris_for_fit, surface, standoff=opts.standoff,
                        passes=6, smooth_passes=2, max_step=opts.settle_step)
            log("      tucks: %d folded facets -> %d after %d x %d smoothing passes (re-projecting between)"
                % (fstats["folds_before"], fstats["folds_after"],
                   max(1, opts.smooth_cycles), opts.smooth_folds))
            stats["folds_before"] = fstats["folds_before"]
            stats["folds_after"] = fstats["folds_after"]
            _trace.append(("iron", self_hits(placed, _fit_tris), sharp_edges(placed, _fit_tris)))

        # Fill dips before the stretch cap: a dip is the crevice that self-shadows, and it is measurable
        # per vertex without touching the rest of the garment.
        if use_conform and opts.fill_dips > 0.0:
            placed, dstats = garment_fit.fill_dips(placed, tris_for_fit, surface,
                                                  standoff=opts.standoff, gain=opts.fill_dips)
            placed, s7 = garment_fit.settle(placed, tris_for_fit, surface, standoff=opts.standoff,
                                            passes=4, smooth_passes=2, max_step=opts.settle_step)
            log("      fill dips: %d vertices were recessed, %d lifts (worst %.4f m), %d re-settle moves"
                % (dstats["dips_before"], dstats["lifted"], dstats["worst"], s7["moved"]))
            stats["dips_filled"] = dstats["lifted"]

        # Stretch cap last. The authored edge lengths are the ground truth for the cloth, and a handful of
        # edges end up several times longer than that after projection. Measured on the trousers - which are
        # otherwise the best-fitting garments here (0 folds, 0-0.4% chords) - one edge reached x8.4, and on
        # the shirts x5.2. Capping trades a little lumpiness for that.
        if use_conform and opts.stretch_cap > 0.0:
            src_lengths = [((e.vertices[0], e.vertices[1]),
                            (source_points[e.vertices[0]] - source_points[e.vertices[1]]).length)
                           for e in obj.data.edges]
            before = sharp_edges(placed, tris_for_fit)
            placed, lstats = garment_fit.limit_stretch(placed, src_lengths,
                                                       max_ratio=opts.stretch_cap, passes=8)
            placed, s6 = garment_fit.settle(placed, tris_for_fit, surface,
                                            standoff=opts.standoff, passes=4, smooth_passes=2,
                                            max_step=opts.settle_step)
            log("      stretch cap x%.2f: %d edge clamps, sharp edges %d -> %d, %d re-settle moves"
                % (opts.stretch_cap, lstats["clamped"], before,
                   sharp_edges(placed, tris_for_fit), s6["moved"]))
            stats["stretch_clamped"] = lstats["clamped"]

    # Collar LAST, and after every projection stage, because measuring the output showed the opposite of what
    # placement promised: across a collar_scale sweep of 0.00 to 1.00 the finished male collar ring stayed at
    # 0.202-0.208 m, LARGER than the 0.129 m the source ring started at. The conform family projects boundary
    # vertices onto the body, which spreads a 16-vertex ring across the shoulders, so any collar shaped at
    # placement is washed out. Sizing it here is the only place the number survives.
    # A PER-ITEM collar lift, for a piece that needs its neck opening raised but is not a shaped garment. The
    # shared `--chest-lift` is tuned at 3.5 cm for shirts and must not be applied to a rigid plate, so it stays
    # gated on SHAPED_GARMENTS; this row-driven value is how an individual item asks for its own.
    neck_lift = opts.chest_lift if src.name in SHAPED_GARMENTS else 0.0
    if opts.collar_lift:
        neck_lift = opts.collar_lift
    if neck_lift != 0.0:
        placed, clstats = lift_neck_chest(placed, L, neck_lift)
        log("      neck/chest raised %.4f m: %d vertices moved, worst %.4f m"
            % (neck_lift, clstats["moved"], clstats["worst"]))
        stats["chest_lift"] = neck_lift
    if opts.shoulder_lift != 0.0:
        placed, slstats = lift_shoulders(placed, L, opts.shoulder_lift)
        log("      shoulders raised %.4f m: %d vertices moved, worst %.4f m"
            % (opts.shoulder_lift, slstats["moved"], slstats["worst"]))
        stats["shoulder_lift"] = opts.shoulder_lift
    if opts.pants_to_bones and src.name in PANTS_GARMENTS:
        # Reference for the stretch cap must be the SOURCE mesh, not the placed one. The placed mesh has already
        # been stretched by the projection stages, so measuring against it found 0 clamps while the garment was
        # still 4.47x stretched relative to its own source - the stretch that is visible in the texture.
        if pre_fit is None:
            pre_fit = [obj.matrix_world @ v.co for v in obj.data.vertices]
        if len(placed) > len(pre_fit):
            # the crotch seam and the gusset both insert vertices, and the source cannot describe them
            pre_fit = pre_fit + [placed[i].copy() for i in range(len(pre_fit), len(placed))]
        placed, pstats = fit_pants_to_bones(placed, tris_for_fit, L)
        log("      pants fitted to bones: vertical scale %.3f, waist %.3f -> %.3f, ankles %.3f -> %.3f,"
            " worst move %.4f m" % (pstats.get("scale", 0.0), pstats["waist"][0], pstats["waist"][1],
                                pstats["ankle"][0], pstats["ankle"][1], pstats.get("worst", 0.0)))
        stats["pants_bones"] = pstats.get("scale", 0.0)
        # Lengthening the legs by 2.3x drives the cloth into them - measured, 112 of 507 vertices ended up more
        # than 2 mm inside and the pipeline failed its penetration gate. The projection stages have already run
        # by this point, so the cloth has to be pushed back out here.
        _pen_moved = 0
        _pen_worst = 0.0
        for _pass in range(3):
            placed, _pen = clear_penetration(placed, bvh_data["bvh"], opts.standoff)
            require_pen_cleared(src.name, _pen, "the pants fit")
            _pen_moved += _pen["moved"]
            _pen_worst = max(_pen_worst, _pen["worst"])
        log("      penetration after the fit: %d vertices raised, worst %.4f m"
            % (_pen_moved, _pen_worst))
        # Bound the tear the projection leaves at the crotch crease. The cap is alternated with the penetration
        # repair because each undoes part of the other: capping alone reached 2.73x because the two penetration
        # passes that followed re-stretched what had just been clamped.
        _clamps = 0
        for _round in range(3):
            placed, _cap = cap_edge_stretch(placed, tris_for_fit, pre_fit, opts.pants_stretch_cap)
            _clamps += _cap.get("clamps", 0)
            placed, _pen2 = clear_penetration(placed, bvh_data["bvh"], opts.standoff)
            require_pen_cleared(src.name, _pen2, "the pants stretch cap")
        log("      stretch cap x%.2f over 3 rounds: %d edge clamps"
            % (opts.pants_stretch_cap, _clamps))
        if opts.inseam_pinch > 0.0:
            # Runs here, in the PANTS branch. It was first placed inside the SHAPED_GARMENTS (shirt) branch, where
            # it logged happily and pinched the shirt, so the trousers gap never changed.
            placed, _pin = pinch_inseam(placed, tris_for_fit, bvh_data["bvh"], bvh_data["verts"],
                                       gap=opts.inseam_pinch, ramp=opts.inseam_ramp)
            log("      inseam pinch %.3f m: %d vertices pushed outward, worst %.4f m (body crotch %.3f)"
                % (opts.inseam_pinch, _pin.get("widened", 0), _pin.get("worst", 0.0), _pin.get("crotch_z", 0.0)))
            for _pass in range(3):
                placed, _pen3 = clear_penetration(placed, bvh_data["bvh"], opts.standoff)
                require_pen_cleared(src.name, _pen3, "the inseam pinch")
        if opts.crotch_weld > 0.0:
            placed, tris_for_fit, _wuvs, _wstats = weld_crotch_to_legs(
                placed, tris_for_fit, obj, bvh_data["verts"],
                gap=opts.crotch_weld, reach=opts.crotch_weld_reach)
            if _wuvs is not None:
                gusset_uvs = _wuvs
            log("      crotch weld %.3f m: %d vertices moved onto their own leg, %d welded away, %d verts / %d faces"
                % (opts.crotch_weld, _wstats.get("welded", 0), _wstats.get("removed", 0),
                   _wstats.get("verts", 0), _wstats.get("faces", 0)))
    # The shirt's field is applied HERE, mid-fit, so the pen/clearance passes below still get a say. A piece in
    # FIELDED_GARMENTS gets its field at the very last geometry step instead (see `store geometry` below) -
    # a hand sculpt is the authority on that piece, and letting `level_neck_rings` re-level the rings or a
    # clearance pass push it back out would silently discard part of what was sculpted.
    if opts.bake_field and src.name in SHAPED_GARMENTS:
        _baked, _worst = apply_bake_field(placed, opts.bake_field, log, "baked hand-edit field")
        stats["baked_field"] = _baked
    if opts.patch_lower != 0.0 and src.name in SHAPED_GARMENTS:
        try:
            _cx, _cy, _cz = [float(v) for v in opts.patch_centre.split(",")]
            _pc = Vector((_cx, _cy, _cz))
        except Exception:
            _pc = Vector((sum(p.x for p in placed) / len(placed),
                          sum(p.y for p in placed) / len(placed),
                          max(p.z for p in placed) - 0.06))
        placed, pstats = lower_patch(placed, _pc, opts.patch_radius, opts.patch_lower,
                                     mirror=opts.patch_mirror)
        log("      local patch lowered %.4f m at (%+.3f, %+.3f, %+.3f) r=%.3f mirror=%s: %d verts, worst %.4f m"
            % (opts.patch_lower, _pc.x, _pc.y, _pc.z, opts.patch_radius, opts.patch_mirror,
               pstats.get("moved", 0), pstats.get("worst", 0.0)))
        stats["patch_lower"] = opts.patch_lower
    if opts.collar_drop > 0.0 and src.name in SHAPED_GARMENTS:
        _rings_d = boundary_rings(tris_for_fit)
        if _rings_d:
            _cz = lambda r: sum(placed[i].z for i in r) / len(r)
            _seeds_d = set(max(_rings_d, key=_cz))
            placed, dstats = drop_region(placed, tris_for_fit, _seeds_d,
                                         rings=opts.collar_drop_rings, amount=opts.collar_drop)
            log("      collar dropped %.4f m: %d vertices, worst %.4f m"
                % (opts.collar_drop, dstats.get("moved", 0), dstats.get("worst", 0.0)))
            stats["collar_drop"] = opts.collar_drop
    if opts.collar_smooth > 0 and src.name in SHAPED_GARMENTS:
        _rings = boundary_rings(tris_for_fit)
        _seeds = set()
        # seeds: the collar ring (highest mean Z) and everything within the requested rings of it
        if _rings:
            def _ring_z(r):
                return sum(placed[i].z for i in r) / len(r)
            _seeds = set(max(_rings, key=_ring_z))
        placed, smstats = smooth_region(placed, tris_for_fit, _seeds,
                                        rings=opts.collar_smooth_rings,
                                        passes=opts.collar_smooth,
                                        strength=opts.collar_smooth_strength,
                                        max_step=opts.collar_smooth_step)
        log("      collar/shoulder smooth: %d vertices in region, %d moves, worst %.4f m"
            % (smstats.get("region", 0), smstats.get("moves", 0), smstats.get("worst", 0.0)))
        stats["collar_smooth"] = opts.collar_smooth
    if opts.recut_cuff and src.name in SHAPED_GARMENTS:
        _recut_bodies = {s.strip().lstrip("_").upper()[:1]
                         for s in opts.recut_cuff_bodies.split(",") if s.strip()}
        placed, tris_for_fit, _ruvs, _rstats = recut_cuffs(
            placed, tris_for_fit, obj, gusset_uvs, L, bodies=_recut_bodies,
            below=opts.recut_cuff_below, span=opts.recut_cuff_span, step=opts.recut_cuff_step,
            sleeve_radius=opts.recut_cuff_radius, trim=opts.recut_cuff_trim,
            cover_min=opts.recut_cuff_cover, max_loss=opts.recut_cuff_max_loss)
        for _entry in _rstats.get("cuffs", []):
            log("      cuff re-cut %s: rim %.0f deg -> opening %.0f deg, %d verts on the plane, %d faces "
                "discarded (%s)" % (_entry[0], _entry[1], _entry[2], _entry[3], _entry[4], _entry[6]))
        if _rstats.get("reason"):
            log("      cuff re-cut skipped: %s" % _rstats["reason"])
        if _ruvs is not None:
            gusset_uvs = _ruvs
        stats["recut_cuff"] = _rstats
    if opts.sleeve_sweep and src.name in SHAPED_GARMENTS:
        _sweep_bodies = {s.strip().lstrip("_").upper()[:1]
                         for s in opts.sleeve_sweep_bodies.split(",") if s.strip()}
        placed, swstats = sweep_sleeve_rings(
            placed, tris_for_fit, L, bvh_data["bvh"], bodies=_sweep_bodies,
            blend=opts.sleeve_sweep_blend, reach=opts.sleeve_sweep_reach,
            clear=opts.sleeve_sweep_clear, gain=opts.sleeve_sweep_gain,
            max_rings=opts.sleeve_sweep_rings)
        for _entry in swstats.get("rings", []):
            if not _entry.get("rings"):
                continue
            _lo, _hi = _entry["radius"]
            log("      sleeve sweep %s: %d of %d rings lined up, radius %.4f..%.4f m, rim coverage %.0f -> %.0f deg"
                % (_entry["arm"], _entry["rings"], _entry.get("layers", 0), _lo, _hi,
                   _entry["rim_before"], _entry["rim_after"]))
        if swstats.get("reason"):
            log("      sleeve sweep skipped: %s" % swstats["reason"])
        stats["sleeve_sweep"] = swstats.get("rings", [])
    if opts.sleeve_subdiv > 0 and src.name in SHAPED_GARMENTS:
        # AFTER the cut and the sweep, deliberately. Run before them it changed what they saw: the re-cut then cut
        # a mesh four times denser and the sweep lined up rings the cut had left ragged, which frayed one sleeve
        # into spikes. Subdividing the finished tube adds the vertices a sculpt pass wants without moving anything.
        _sub_bodies = {s.strip().lstrip("_").upper()[:1]
                       for s in opts.sleeve_subdiv_bodies.split(",") if s.strip()}
        placed, tris_for_fit, _sub_uvs, _substats = subdivide_sleeves(
            placed, tris_for_fit, obj, gusset_uvs, L, body_bvh=bvh_data["bvh"], bodies=_sub_bodies,
            cuts=opts.sleeve_subdiv, reach=opts.sleeve_subdiv_reach)
        if _substats.get("subdivided"):
            log("      sleeve subdivision x%d: sleeve faces %s, vertex/face count %s -> %s"
                % (_substats["subdivided"], "doubled" if _substats["subdivided"] == 1 else
                   "x%d" % (2 ** _substats["subdivided"]), _substats["before"], _substats["after"]))
        elif _substats.get("reason"):
            log("      sleeve subdivision skipped: %s" % _substats["reason"])
        if _sub_uvs is not None:
            gusset_uvs = _sub_uvs
        stats["sleeve_subdiv"] = _substats
    if opts.cuff_seat > 0.0 and src.name in SHAPED_GARMENTS:
        placed, sestats = seat_cuff_rings(placed, tris_for_fit, L, bvh_data["bvh"],
                                          standoff=opts.cuff_seat, blend_rings=opts.cuff_seat_blend)
        for _n, _s in sestats.get("cuffs", []):
            log("      cuff seated: %d of %d ring verts pulled to the body (top and sides)" % (_s, _n))
        stats["cuff_seat"] = opts.cuff_seat
    if opts.cuff_face > 0.0 and src.name in SHAPED_GARMENTS:
        placed, orstats = orient_cuffs(placed, tris_for_fit, L, factor=opts.cuff_face)
        for _n, _b, _a, _deg in orstats.get("cuffs", []):
            log("      cuff facing: %d verts, alignment %.2f -> %.2f (rotated %.1f deg)"
                % (_n, _b, _a, _deg))
        stats["cuff_face"] = opts.cuff_face
    if opts.cuff_round > 0 and src.name in SHAPED_GARMENTS:
        _arm_bodies = {s.strip().lstrip("_").upper()[:1]
                       for s in opts.cuff_arm_bodies.split(",") if s.strip()}
        _use_arm = body_tag(L) in _arm_bodies and (opts.cuff_arm_gain > 0.0 or opts.cuff_arm_clear > 0.0)
        _full_bodies = {s.strip().lstrip("_").upper()[:1]
                        for s in opts.cuff_full_ring_bodies.split(",") if s.strip()}
        _radius_bodies = {s.strip().lstrip("_").upper()[:1]
                          for s in opts.cuff_radius_bodies.split(",") if s.strip()}
        _underarm = opts.cuff_underarm_only and body_tag(L) not in _full_bodies
        _fixed = opts.cuff_radius if body_tag(L) in _radius_bodies else 0.0
        placed, cfstats = circularise_cuffs(placed, tris_for_fit, L,
                                            radius_scale=opts.cuff_scale,
                                            fixed_radius=_fixed,
                                            blend_rings=opts.cuff_round,
                                            underarm_only=_underarm,
                                            body_bvh=(bvh_data["bvh"] if _use_arm else None),
                                            arm_gain=opts.cuff_arm_gain,
                                            arm_clear=opts.cuff_arm_clear,

                                            even_rings=opts.cuff_even)
        for _n, _mean, _r, _dev, _arm in cfstats.get("cuffs", []):
            log("      cuff ring: %d verts, radius %.4f -> %.4f m (spread before %.4f m, arm section %.4f m)"
                % (_n, _mean, _r, _dev, _arm))
        log("      cuffs circularised: %d ring verts + %d blended neighbours"
            % (cfstats.get("moved", 0), cfstats.get("blended", 0)))
        stats["cuff_round"] = opts.cuff_round
    # Same per-item escape as the collar lift: the shared 0.110 m default is a SHIRT collar and is gated on
    # SHAPED_GARMENTS, so a rigid piece names its own opening radius in the registry.
    collar_radius = opts.collar_radius if src.name in SHAPED_GARMENTS else 0.0
    if opts.collar_radius_m:
        collar_radius = opts.collar_radius_m
    if collar_radius > 0.0:
        placed, colstats = set_collar_radius(
            placed, tris_for_fit, Vector((L["neck"].x, L["neck"].y)), collar_radius,
            body_bvh=(bvh_data["bvh"] if opts.collar_follow else None),
            standoff=opts.collar_standoff)
        log("      collar set on the output: radius %.4f -> %.4f m, %d ring verts + %d blended neighbours,"
            " followed=%s (standoff %.4f m)"
            % (colstats["before"], colstats["after"], colstats["ring"], colstats["blended"],
               opts.collar_follow, opts.collar_standoff))
        stats["collar_final"] = colstats

        # Unfold last. A facet facing into the body is what a crease actually is on this garment - 16 of
        # them in one cluster rendered as a single hard-edged dark patch on the female chest while every
        # other metric reported the shirt as fine.
        if use_conform and opts.unfold > 0:
            placed, ustats = garment_fit.unfold(
                placed, tris_for_fit, surface, standoff=opts.standoff,
                passes=opts.unfold, gain=opts.unfold_gain)
            placed, s5 = garment_fit.settle(placed, tris_for_fit, surface,
                                            standoff=opts.standoff, passes=3, smooth_passes=2,
                                            max_step=opts.settle_step)
            log("      unfold: %d inverted facets seen, max %d mm lifted per vertex, %d re-settle moves"
                % (ustats["found"], int(ustats["budget_used"] * 1000), s5["moved"]))
            stats["unfold"] = ustats["found"]
    else:
        # A shell - a cap, a boot, a backpack - is not draped cloth. Two things follow, and the first was
        # costing it everything:
        #
        # 1. It is CLOSED, so its inner surface is legitimately inside the skull/foot/back. Pushing those
        #    vertices out to the shell drags the whole inner wall onto the body and the shell collapses onto
        #    itself: measured on the cap, 6 self-intersecting face pairs in the source became **449** after
        #    this pass, and its edges over 80 degrees went 58 -> 82. `--shell-clear inside` restores that
        #    behaviour; the default is now to leave the placement geometry alone.
        # 2. It holds its own shape, so there is no stand-off to enforce and no smoothing to do.
        if opts.shell_clear == "inside" and _shell_clear_applies(src.name) \
                and not prefitted_glove(src.name):
            placed, pen = clear_penetration(placed, bvh_data["bvh"], opts.standoff)
            placed, pen2 = clear_penetration(placed, bvh_data["bvh"], opts.standoff)
            log("      shell: penetration cleared, %d then %d vertices raised, worst %.4f m"
                % (pen["moved"], pen2["moved"], max(pen["worst"], pen2["worst"])))
            require_pen_cleared(src.name, pen, "the shell clearance")
            require_pen_cleared(src.name, pen2, "the shell clearance")
            stats["penetration_moved"] = pen["moved"] + pen2["moved"]
        elif prefitted_glove(src.name):
            # A PRE-FITTED GLOVE IS ALREADY AT ITS CLEARANCE. Pushing it out to `--standoff` (15 mm here)
            # measured median stand-off 15 mm on the male and 286 mm on the female - it moved the whole glove
            # off the hand. Its geometry is the fit; only weights and parenting are wanted from this stage.
            log("      shell: pre-fitted glove, clearance left as built")
        else:
            log("      shell: left as placed (its inside is meant to be inside the body)")
        _trace.append(("shell", self_hits(placed, tris_for_fit), sharp_edges(placed, tris_for_fit)))
    dump_stage(opts.stage_dir, "shell", placed, tris_for_fit, gusset_uvs)

    # THE NECK OPENING ITSELF, after the piece has finished. `set_collar_radius` above only ever takes the HIGHEST
    # boundary ring, so on the SWAT armour it reshaped the collar rim and left the torso's own neck hole dipping
    # 17 cm below it - that gap between the two is the V of skin in the render. This treats every ring near the
    # neck and raises their front to a shallow circle, which is what "a circle near the head" asks for.
    #
    # It ran BEFORE the branch above on the first attempt, and being dedented in between the `if` and its `else`
    # silently moved the whole shell branch inside `if neck_dip > 0.0`. The giveaway was a report that lost its
    # "shell: penetration cleared" and "self-intersections / sharp edges by stage" lines while still printing a
    # verdict - a stage that vanishes is worse than one that fails.
    if opts.collar_dip_m > 0.0:
        placed, nstats = level_neck_rings(
            placed, tris_for_fit, Vector((L["neck"].x, L["neck"].y)), opts.collar_dip_m,
            radius=max(0.0, collar_radius),
            body_bvh=(bvh_data["bvh"] if opts.collar_follow else None),
            standoff=opts.collar_standoff,
            blend_rings=8,
            min_z=L["neck"].z - 0.10)
        for _row in nstats.get("report", []):
            log("      neck ring %d verts: top %.4f, span %.4f m -> floor %.4f, %d verts raised, "
                "plan radius mean %.4f m"
                % (_row["verts"], _row["z_top"], _row["span_before"], _row["z_floor"],
                   _row["raised"], _row["mean_plan"]))
        log("      neck opening levelled: %d rings, %d verts moved (%d of them left inside the body) + %d "
            "blended, worst %.4f m, dip %.4f m"
            % (nstats.get("rings", 0), nstats.get("moved", 0), nstats.get("inside", 0),
               nstats.get("blended", 0), nstats.get("worst", 0.0), opts.collar_dip_m))
        # Level the neck, THEN clear what it pushed in. The raise drags the neighbouring chest cloth UP a curved
        # surface, so the blend rings end up inside the body even when no ring vertex does - measured 0 of 27
        # moved vertices inside, against 297 of 1564 overall.
        _ndone = 0
        for _pass in range(2):
            placed, _npen = clear_penetration(placed, bvh_data["bvh"], opts.standoff)
            require_pen_cleared(src.name, _npen, "the neck levelling")
            _ndone += _npen["moved"]
        log("      neck opening cleared of the body: %d vertices raised" % _ndone)
        nstats["cleared"] = _ndone
        stats["collar_dip"] = nstats

    # THE CHEST, LAST, because every pass above can flatten it and the neck levelling in particular lifts the panel
    # clear of the pecs. See `expand_chest`: it sets a DEPTH from the body rather than a floor, which is what gives
    # the male chest its slab and the female bust its shape from one garment.

    # ITERATION 14: FACE-CENTRE CLEARANCE, the last geometry step for a shaped garment. Every pass above moves
    # VERTICES; none owns the middle of a face, and on the female shirt 6 of 1442 face centres still sit inside
    # the body by up to 31.6 mm while 0 of 1493 vertices do. Points only - no vertices/faces/UVs are added, so
    # the atlas survives (subdivision, --chest-conform, loses it and the build refuses). Default OFF.
    if opts.face_clearance and src.name in SHAPED_GARMENTS and garment_clearance is not None:
        placed, _fcstats = garment_clearance.clear_face_centres(
            placed, tris_for_fit, bvh_data["bvh"],
            standoff=opts.face_clearance_standoff, passes=opts.face_clearance_passes, say=log)
        stats["face_clearance"] = _fcstats
        _trace.append(("faceclear", self_hits(placed, tris_for_fit),
                       sharp_edges(placed, tris_for_fit)))
        dump_stage(opts.stage_dir, "faceclear", placed, tris_for_fit)

    if len(_trace) > 1:
        log("      self-intersections / sharp edges by stage: %s"
            % "  ".join("%s=self%d/sharp%d" % (k, a, b) for k, a, b in _trace))
    stats["self_hits"] = _trace[-1][1]
    stats["sharp_edges"] = _trace[-1][2]

    if opts.bake_field_hat and src.name in ("Camo_Hat",):
        # Tagged like the trousers and the boots: `path` means every body, `M:path,F:path` picks. A field is
        # a set of per-vertex displacements measured on ONE body, so once either race has been hand-edited
        # apart, the other must not keep receiving it.
        for _htag, _hpath in field_entries(opts.bake_field_hat, "M,F"):
            if _htag is not None and _htag != body_tag(L):
                continue
            import json as _hjson
            with open(_hpath, "r", encoding="utf-8") as _hfh:
                _hfield = _hjson.load(_hfh)
            _hbaked = 0
            _hworst = 0.0
            for _hk, _hd in _hfield.items():
                _hi = int(_hk)
                if 0 <= _hi < len(placed):
                    _hvec = Vector((_hd[0], _hd[1], _hd[2]))
                    placed[_hi] = placed[_hi] + _hvec
                    _hbaked += 1
                    _hworst = max(_hworst, _hvec.length)
            log("      baked hat field %s (%s): %d vertices moved, worst %.4f m"
                % (_hpath.rsplit("\\", 1)[-1].rsplit("/", 1)[-1], body_tag(L), _hbaked, _hworst))

    if opts.bake_field_pants and src.name in PANTS_GARMENTS:
        # LAST geometry step, deliberately. Applied earlier it was overwritten: the measured field went on before
        # the second fit_pants_to_bones and the stretch cap, which moved the same vertices again and left the result
        # 230 mm from the edit it was meant to copy. The field is (edited - fitted) per vertex, so applying it to the
        # finished garment reproduces the user's own shape to rounding.
        #
        # `--bake-field-pants` takes either one path (applied to every body, as it always did) or a list of
        # `body:path` entries. The tagged form is required once the two races have been hand-edited apart: a
        # field is index-based and metres-based, so the male's 507 vertices are not the female's points.
        for _ptag, _ppath in field_entries(opts.bake_field_pants, "M,F"):
            if _ptag is not None and _ptag != body_tag(L):
                continue
            import json as _pjson
            with open(_ppath, "r", encoding="utf-8") as _pfh:
                _pfield = _pjson.load(_pfh)
            _pbaked = 0
            _pworst = 0.0
            for _pk, _pd in _pfield.items():
                _pi = int(_pk)
                if 0 <= _pi < len(placed):
                    _pvec = Vector((_pd[0], _pd[1], _pd[2]))
                    placed[_pi] = placed[_pi] + _pvec
                    _pbaked += 1
                    _pworst = max(_pworst, _pvec.length)
            log("      baked trousers edit field %s: %d vertices moved, worst %.4f m"
                % (_ppath.rsplit("\\", 1)[-1].rsplit("/", 1)[-1], _pbaked, _pworst))
            stats["baked_field_pants"] = _pbaked

    # The torso is finished here - girth, hem, collar and every clearance have run - which is what makes this the
    # right moment to picture it before the arms go on.
    dump_stage(opts.stage_dir, "torso", placed, [tuple(ply.vertices) for ply in obj.data.polygons])

    # THE ARMS RUN LAST OF THE PLACEMENT PASSES. Moved here from just after the placer, because the collar
    # lift, the neck levelling and THREE penetration clears used to run AFTER the sleeve and drag it: on build
    # 97 they moved 1290 of 1564 vertices, 102 of them at the forearm and cuff by up to 59 mm - and the check
    # that certifies the cuff is on the wrist (`stats["sleeve"]["tip_err"]`) is recorded INSIDE this block,
    # so it was certifying a position three passes out of date. Placing the arms against the finished torso is
    # also the same argument that already moved `scale_torso_girth` and the hem ahead of them.

    # LANDMARK SLEEVES. Last of the placement passes, on the unchanged source topology: the rigid tube is moved
    # onto the arm after the torso has stopped moving, so nothing drags it afterwards. It is also why the placer
    # must NOT have dropped the sleeve first - see the skip in `place_shirt`.
    if (src.name in SLEEVE_ARM_GARMENTS or src.name in SLEEVE_JACKET_GARMENTS) \
            and stats.get("sleeve") is not None:
        # THE CUFF ERROR MUST BE THE FINAL ONE. The arm path ran before the conform, and the check below
        # certifies the cuff is on the wrist; measuring that before the conform/clearance passes is exactly
        # the stale-number failure the rigid path's comment records. Re-seat the sleeve end (a translation
        # with a fade over 3 rings) and re-measure on the final positions.
        if src.name in SLEEVE_ARM_GARMENTS and garment_sleeve_ring is not None:
            # PROTECT THE REBUILT RINGS. The conform/equidistribute family replaces a vertex by a local
            # average of its neighbours, and for a ring around a limb that mean is the limb AXIS (measured
            # female outward coverage 20/40 after conform -> 3/40 after the later passes). Put back only the
            # bands that were still narrower than the limb after the capped growth; the male has none.
            for _row in stats["sleeve"].get("sides") or []:
                _diag = _row.get("ring_diag") or []
                _narrow = garment_sleeve_ring.select(_diag, placed, garment_sleeve_ring.CLEAR)
                if _narrow and garment_sleeve_ring.enclosed_share(_diag) < 0.5:
                    garment_sleeve_ring.rebuild(placed, _narrow, bvh_data["bvh"], say=log,
                                                label=_row.get("side", ""))
                    _fc = garment_sleeve_ring.clear_centres(placed, _narrow, tris_for_fit,
                                                            bvh_data["bvh"], clear=0.016,
                                                            passes=3, cap=0.050)
                    log("      arm sleeve ring face clear %s: %d vertex-moves"
                        % (_row.get("side", ""), _fc))
                elif _narrow:
                    log("      arm sleeve ring rebuild %s: kept - the sleeve is still %.0f%% closed"
                        % (_row.get("side", ""), 100.0 * garment_sleeve_ring.enclosed_share(_diag)))
        _sleeve_mod = (garment_jacket_sleeve if src.name in SLEEVE_JACKET_GARMENTS
                       else garment_long_sleeve)
        _seat = _sleeve_mod.seat_cuffs(placed, stats["sleeve"], tris_for_fit)
        log("      arm sleeve: cuff re-seated on the wrist after the clearance passes (worst %.4f m)" % _seat)
        if use_conform and garment_fit is not None:
            # THE RE-SEAT IS A TRANSLATION AND CAN PUSH THE END RING INTO THE BODY, so it is followed by a
            # short settle. Measured without it: 46/990 vertices inside (low penetration) and 3.17% face
            # centres through the cloth on a sleeve whose cuff had been re-seated 55 mm. The settle is 3
            # passes, not a full conform, and only moves vertices that are actually inside.
            placed, _seatfix = garment_fit.settle(
                placed, tris_for_fit, surface, standoff=opts.standoff, passes=3,
                smooth_passes=1, max_step=opts.settle_step)
            log("      arm sleeve: re-seat settle %d vertex-moves" % _seatfix["moved"])
            _sleeve_mod.tip_errors(placed, stats["sleeve"])
            _left = max((r.get("tip_err", 0.0) for r in stats["sleeve"].get("sides") or []), default=0.0)
            if _left > 0.02:
                _seat2 = _sleeve_mod.seat_cuffs(placed, stats["sleeve"], tris_for_fit)
                log("      arm sleeve: cuff re-seated again by %.4f m" % _seat2)
        if src.name in SLEEVE_JACKET_GARMENTS and garment_jacket_sleeve is not None:
            # THE LAST PASS THAT CAN PULL THE JACKET SLEEVE BACK IN. The re-seat above is a translation and
            # the conform settle projects toward the body; neither knows the sleeve is a closed ring around a
            # limb, so the selected sleeve is pushed out once more here - sleeve-only, no whole-garment conform.
            placed, _limb = garment_jacket_sleeve.clear_sleeve(
                placed, stats["sleeve"], L, body_bvh=bvh_data["bvh"], say=log, tris=tris_for_fit,
                point_clear=src.name in JACKET_POINT_CLEAR)
            log("      jacket sleeve: final limb clearance %d vertex-moves" % _limb["moved"])
        _sleeve_mod.tip_errors(placed, stats["sleeve"])
        for _row in stats["sleeve"].get("sides") or []:
            log("      arm sleeve %s final: %s"
                % (_row["side"], ("REFUSED - " + _row["reason"]) if not _row["ok"]
                   else ("cuff -> wrist %.4f m" % _row.get("tip_err", 9.99))))
    if src.name in SLEEVE_KEEP_GARMENTS:
        # NOTHING RUNS. The sleeve is already the tube that ships, so the map is not a fit here - it is a
        # re-derivation of geometry the source already placed on the bone path (see `sleeve_landmark.fit`: it
        # rebuilds every band's radius from the cuff and the body's own section).
        log("      sleeve kept as authored: no landmark map (sleeve-fit=keep)")
    if src.name in SLEEVE_LANDMARK_GARMENTS:
        if sleeve_landmark is None:
            _why = "sleeve_landmark.py not importable (%s)" % _sleeve_import_error
            log("      sleeve landmark FAILED: %s" % _why)
            stats["sleeve"] = {"ok": False, "analyse": False, "refused": 2, "mapped": 0,
                               "sides": [{"side": "left", "ok": False, "reason": _why},
                                         {"side": "right", "ok": False, "reason": _why}]}
        else:
            _sleeve_tris = [tuple(ply.vertices) for ply in obj.data.polygons]
            # ARM-DOMINANCE, for --sleeve-blend arm. The body already says which cloth belongs to an arm: the
            # share of each vertex's transferred weights that names an arm bone. That is an ANATOMICAL answer to
            # "is this sleeve or torso", where the geodesic ramp only answers "how far up the sleeve is it", and
            # conflating the two is what makes the sleeve drag the torso. Computed here because `bvh_data` and
            # the body's own vertex groups are both in scope; `transfer_weights` is the same function the skin
            # step uses, so the two cannot drift apart.
            _arm_share = None
            if opts.sleeve_blend == "arm":
                _blend, _unmatched = transfer_weights(placed, bvh_data, max_influences)
                _name_by_index = {vg.index: vg.name for vg in body.vertex_groups}
                # NAME PREDICATE, not a fixed set. UMA skins its limb surfaces to the `*Adjust` DNA bones
                # (`LeftArmAdjust`, `LeftForeArmAdjust`, ...), so a set of the plain bone names reported only 4
                # of 1564 vertices as arm-dominant - which is the filter talking, not the weights. Anything whose
                # group name carries an arm or a hand counts, which covers both families.
                def _is_arm(name):
                    return bool(name) and ("Arm" in name or "Hand" in name)
                _arm_share = [sum(w for gi, w in row.items() if _is_arm(_name_by_index.get(gi)))
                              for row in _blend]
                _n_arm = sum(1 for value in _arm_share if value > 0.5)
                log("      arm dominance: %d verts are majority arm bone, %d majority torso"
                    % (_n_arm, len(_arm_share) - _n_arm))
            placed, _sleeve_stats = sleeve_landmark.fit(
                placed, _sleeve_tris, L, body_bvh=bvh_data["bvh"],
                wrap=opts.sleeve_wrap, ramp_m=opts.sleeve_ramp_m, tube_gain=opts.sleeve_tube_gain,
                roll_deg=opts.sleeve_roll, max_share=opts.sleeve_max_share,
                analyse=opts.sleeve_measure, say=log, dump_path=opts.sleeve_dump or None,
                anchor=opts.sleeve_anchor, blend=opts.sleeve_blend,
                looseness=(opts.sleeve_looseness or None),
                decay_m=opts.sleeve_decay_m, relax_iters=opts.sleeve_relax_iters,
                cap_reach=opts.sleeve_cap_reach, cap_over=opts.sleeve_cap_over,
                cap_clear=opts.sleeve_cap_clear, cap_shape=opts.sleeve_cap_shape,
                arm_share=_arm_share,
                mode=("rigid" if src.name in SLEEVE_RIGID_GARMENTS else "map"))
            stats["sleeve"] = _sleeve_stats
            # THE TRIM BELONGS HERE, not in the placer. It only touches cloth already within `region_mult`
            # arm radii of the arm's axis, which is why running it before the map measured as useless (36
            # vertices, tucks 492 -> 495) - the sleeve was not on the arm yet. Now it is.
            #
            # NOT ON A RIGID SLEEVE. Trimming caps the radius at 1.9x the arm and pulls the surplus onto the limb,
            # which is a re-shape - and the whole point of `sleeve_fit="rigid"` is that the authored radii are what
            # ships. Its cuff is already on the wrist, so there is no surplus to remove either.
            if opts.sleeve_trim > 0.0 and not opts.sleeve_measure and src.name not in SLEEVE_RIGID_GARMENTS:
                placed, _tstats = trim_sleeve(placed, L, mult=opts.sleeve_trim,
                                              strength=opts.sleeve_trim_strength,
                                              t_start=opts.sleeve_trim_start)
                log("      sleeve trim after the landmark map: %d vertices pulled in, worst %.4f m"
                    % (_tstats["trimmed"], _tstats["worst"]))

    # the arms, on the arm and before any patch or conform goes over the top of them
    dump_stage(opts.stage_dir, "arms", placed, [tuple(ply.vertices) for ply in obj.data.polygons])

    # THE DELTOID, ON THE EXISTING SURFACE - see `deltoid_conform`. Replaces the shoulder-pad island, which
    # covers the same skin but reads as the arm tube splitting and carries the deepest body-through-cloth face.
    if getattr(opts, "deltoid_conform", False) and deltoid_conform is not None \
            and not prefitted_glove(src.name):
        try:
            _deltoid_along = tuple(float(v) for v in str(opts.deltoid_along).split(","))
            if len(_deltoid_along) != 2:
                raise ValueError
        except (TypeError, ValueError):
            raise SystemExit("--deltoid-along wants 'lo,hi' in metres, got %r" % (opts.deltoid_along,))
        placed, tris_for_fit, _duvs, _dstats = deltoid_conform.conform_deltoid(
            placed, tris_for_fit, obj, L, bvh_data["bvh"], standoff=opts.deltoid_standoff,
            uvs_in=gusset_uvs, along=_deltoid_along, levels=opts.deltoid_levels, say=log)
        if _duvs is not None:
            gusset_uvs = _duvs
        stats["deltoid"] = _dstats
        dump_stage(opts.stage_dir, "deltoid", placed, tris_for_fit, gusset_uvs)

    # THE DELTOID CLOTH, as its own patch - see `shoulder_pad.py` for the measurement that says why it cannot be
    # a fit parameter. Deliberately last of the geometry steps: it ADDS VERTICES, so anything that indexes by
    # vertex number (a bake field, the pre-fit comparison, the weights) has to run after it, and the weights do.
    #
    # `shoulder_pad_garments` IS ONLY EVER SET BY `apply_spec`, and it is not in `PER_ITEM_OPTS`, so nothing
    # defaults it either. Two supported front doors therefore reach this line without it - `main()` with no
    # `--spec`, and `BuildFittingGallery.py`, which rebuilds `opts` from `parse_args([])` - and both used to die
    # here of an AttributeError after the whole fit had been paid for. `--shoulder-pad` had no reader at all; it
    # is the per-run form of the same request, and it applies to the item being built and no other.
    _pad_names = [n for n in getattr(opts, "shoulder_pad_garments", "").split(",") if n]
    if getattr(opts, "shoulder_pad", False) and src.name not in _pad_names:
        _pad_names.append(src.name)
    if _pad_names and shoulder_pad is not None:
        if src.name in _pad_names:
            placed, tris_for_fit, _puvs, _pstats = shoulder_pad.add_shoulder_pads(
                placed, tris_for_fit, obj, L, bvh_data["bvh"],
                start_m=opts.shoulder_pad_start_m, reach_m=opts.shoulder_pad_reach_m,
            arc_deg=opts.shoulder_pad_arc, arc_bias_deg=opts.shoulder_pad_bias,
                standoff=opts.shoulder_pad_standoff, say=log)
            if _pstats.get("quads"):
                if _puvs is not None:
                    gusset_uvs = _puvs
                log("      shoulder pads: %d quads, %d verts added, %d body rays missed, UVs %s"
                    % (_pstats["quads"], _pstats["added"], _pstats["missed"],
                       "carried" if _pstats["uvs"] else "NONE"))
                stats["shoulder_pad"] = _pstats
            else:
                log("      shoulder pads: nothing added (%s)" % _pstats)
    dump_stage(opts.stage_dir, "pads", placed, tris_for_fit, gusset_uvs)

    # THE CHEST CONFORMS TO THE BODY, LAST, so it is the pass whose UV list the rebuild consumes - see
    # `conform_chest`. It replaces both the old per-vertex depth and the separate bust island: the body already
    # carries the shape, so the panel is refined and placed on it rather than having a patch laid over it.
    if opts.chest_conform and (opts.chest_volume_m > 0.0 or opts.chest_volume_f > 0.0) \
            and not prefitted_glove(src.name):
        placed, tris_for_fit, _cuvs, _cstats = conform_chest(
            placed, tris_for_fit, obj, L, bvh_data["bvh"], opts.chest_volume_m, opts.chest_volume_f,
            standoff=opts.standoff, uvs_in=gusset_uvs, levels=opts.chest_levels, say=log)
        if _cuvs is not None:
            gusset_uvs = _cuvs
        stats["chest"] = _cstats
    dump_stage(opts.stage_dir, "chest", placed, tris_for_fit, gusset_uvs)

    # THE TORSO SIDE OF THE ARMPIT - the one region no pass owned, see `pit_conform` for the measurement: the
    # sleeve sits 15 mm off the arm and the deltoid pad exactly 12 mm, while the TORSO PANEL beside the pit stands
    # 60 mm (male) / 83 mm (female) off the ribs, and 33% / 23% of the body's own armpit crease has no cloth
    # within 20 mm. After `conform_chest`, because it subdivides too, and it threads the UV list for the same
    # reason every geometry-adding pass does: the mesh rebuild consumes the last list produced.
    if getattr(opts, "pit_conform", False) and pit_conform is not None \
            and not prefitted_glove(src.name):
        try:
            _pit_along = tuple(float(part) for part in str(opts.pit_along).split(","))
            if len(_pit_along) != 2:
                raise ValueError
        except (TypeError, ValueError):
            raise SystemExit("--pit-along wants 'lo,hi' in metres, got %r" % (opts.pit_along,))
        placed, tris_for_fit, _pit_uvs, _pit_stats = pit_conform.conform_pit(
            placed, tris_for_fit, body, bvh_data, L, standoff=opts.pit_standoff, uvs_in=gusset_uvs,
            along=_pit_along, wedge_deg=opts.pit_wedge, levels=opts.pit_levels, say=log)
        if _pit_uvs is not None:
            gusset_uvs = _pit_uvs
        stats["pit"] = _pit_stats
    dump_stage(opts.stage_dir, "pit", placed, tris_for_fit, gusset_uvs)

    # THE SEAT OF A TROUSER, the same shape of pass and for the same reason. `clear_penetration` raises VERTICES
    # that are inside the body and the trousers have none: measured on build 112, all 1,122 are outside while the
    # body pokes through the middle of 5 faces by up to 5.9 mm and 12 body vertices stand 11.8 mm proud of the
    # cloth. Nothing before this owned the space BETWEEN vertices, so the two pink windows survived every pass in
    # the fit - and the gate (`no body through the cloth`) samples face centres through the posed body and read 0.
    if getattr(opts, "seat_conform", False) and seat_conform is not None:
        try:
            _seat_along = tuple(float(v) for v in str(opts.seat_along).split(","))
            if len(_seat_along) != 2:
                raise ValueError
        except (TypeError, ValueError):
            raise SystemExit("--seat-along wants 'below,above' in metres, got %r" % (opts.seat_along,))
        gusset_uvs = loop_uvs(obj, tris_for_fit, gusset_uvs)
        placed, tris_for_fit, _seat_uvs, _seat_stats = seat_conform.conform_seat(
            placed, tris_for_fit, body, bvh_data, L, standoff=opts.seat_standoff,
            uvs_in=gusset_uvs, along=_seat_along, levels=opts.seat_levels, say=log)
        if _seat_uvs is not None:
            gusset_uvs = _seat_uvs
        stats["seat"] = _seat_stats
    dump_stage(opts.stage_dir, "seat", placed, tris_for_fit, gusset_uvs)

    # THE FEMALE BUST, as its own island - see `bust_pad.py`. It is skipped for the male on purpose: a male chest
    # is a slab and `--chest-volume` is the right tool there, while a dome over a flat pec reads as a lump.
    #
    # IT MUST RUN AFTER EVERY OTHER GEOMETRY-ADDING PASS, and that ordering is not cosmetic. Each such pass rebuilds
    # the mesh from `source_obj` and its own per-loop UV list, and the rebuild drops the atlas unless that list's
    # length equals the final mesh's loop count. Run before the deltoid patch, this pass handed the rebuild a list
    # for the PRE-pad topology - measured `uvs 6543 vs loops 7263`, i.e. 5,895 base loops plus its own 648, short by
    # exactly the deltoid patch's 720 - and the whole female armour rendered untextured while the male, which has no
    # bust pad, was fine. Last means it is the one pass whose list the rebuild actually consumes.
    if opts.bust_pad and bust_pad is not None and body_tag(L) == "F" \
            and not prefitted_glove(src.name):
        placed, tris_for_fit, _buvs, _bstats = bust_pad.add_bust_pads(
            placed, tris_for_fit, obj, L, bvh_data["bvh"], bvh_data["verts"], uvs_in=gusset_uvs,
            standoff=opts.bust_pad_standoff, say=log)
        if _buvs is not None:
            gusset_uvs = _buvs
        else:
            log("      bust pads: UVs NOT carried - the mesh rebuild would drop the whole atlas, so it refuses "
                "below rather than shipping the pads (and the garment) without UVs")
        stats["bust_pad"] = _bstats
        log("      bust pads: %d quads, %d verts added, %d ray(s) filled, UVs=%s"
            % (_bstats["quads"], _bstats["added"], _bstats["missed"], _bstats["uvs"]))

    if opts.set_pants_from and src.name in PANTS_GARMENTS:
        # Absolute, like the boots: once a body's trousers are the authority, the pipeline's own fit is
        # scaffolding and a rebake must not walk away from it. Deliberately the last geometry step.
        for _qtag, _qpath in field_entries(opts.set_pants_from, "M,F"):
            if _qtag is not None and _qtag != body_tag(L):
                continue
            import json as _qjson
            with open(_qpath, "r", encoding="utf-8") as _qfh:
                _qpos = _qjson.load(_qfh)
            _qset = 0
            _qworst = 0.0
            for _qk, _qd in _qpos.items():
                _qi = int(_qk)
                if 0 <= _qi < len(placed):
                    _qnew = Vector((_qd[0], _qd[1], _qd[2]))
                    _qworst = max(_qworst, (_qnew - placed[_qi]).length)
                    placed[_qi] = _qnew
                    _qset += 1
            log("      trousers SET from %s (%s): %d vertices, largest correction to the fitted shape %.4f m"
                % (_qpath.rsplit("\\", 1)[-1].rsplit("/", 1)[-1], body_tag(L), _qset, _qworst))

    # A hand-sculpt field for a FIELDED_GARMENTS piece lands HERE, after every automatic geometry step, for the
    # same reason `--set-pants-from` does: once a person has moved these vertices by eye in Blender, the
    # pipeline's fit is scaffolding and must not re-litigate it. The clearance passes and the neck levelling
    # above would otherwise pull part of the sculpt back to where the fit wanted it, and the loss would be
    # invisible in the report - the field would read "N vertices moved" while only some of it survived.
    if opts.bake_field and src.name in FIELDED_GARMENTS:
        _baked, _worst = apply_bake_field(placed, opts.bake_field, log, "baked hand-edit field (LAST)")
        stats["baked_field"] = _baked

    # THE TROUSER CUFF ANCHOR, LAST OF ALL. It is a row opt-in (`trouser_cuff_anchor`), so every
    # other garment's geometry is untouched. Done here because it must see the final conformed leg:
    # the lift is produced by the settle/relax family above, not by any one pass that can be skipped.
    _cuff_anchor = (PER_ITEM.get("trouser_cuff_anchor") or {}).get(src.name) or ""
    if _cuff_anchor:
        if _cuff_anchor not in ("ankle", "round"):
            raise SystemExit("%s: unknown trouser_cuff_anchor %r (known: ankle, round)"
                             % (src.name, _cuff_anchor))
        _target_z = (L["left_foot"].z + L["right_foot"].z) / 2.0
        _ankle_xy = {"L": L["left_foot"], "R": L["right_foot"]}
        placed, _cstats = restore_trouser_cuffs(
            placed, tris_for_fit, _target_z, round_only=(_cuff_anchor == "round"), say=log,
            body_bvh=(bvh_data["bvh"] if _cuff_anchor == "ankle" else None),
            ankle_xy=(_ankle_xy if _cuff_anchor == "ankle" else None))
        stats["trouser_cuff_anchor"] = _cstats

    # store geometry in the BODY's own object space, so the two objects share one transform
    inverse = body.matrix_world.inverted()
    if len(placed) == len(obj.data.vertices):
        for i, p in enumerate(placed):
            obj.data.vertices[i].co = inverse @ p
    else:
        # The crotch gusset inserted vertices, so the source mesh no longer describes this garment. Rebuild it from
        # the worked points instead of writing past the end of the old vertex list.
        # The source's own atlas, read while `obj.data` is still the source mesh - the reassignment is below.
        _had_uv = len(getattr(obj.data, "uv_layers", ()))
        _mesh = bpy.data.meshes.new(obj.data.name + "_fitted")
        _mesh.from_pydata([tuple(inverse @ p) for p in placed], [],
                          [tuple(t) for t in tris_for_fit])
        # a brand-new mesh has NO material slots, so the rebuilt garment rendered plain white. The camo is a
        # material, not a vertex attribute, and this line has now been lost twice to line surgery - hence the log.
        for _m in obj.data.materials:
            _mesh.materials.append(_m)
        log("      rebuilt mesh materials: %d slot(s)" % len(_mesh.materials))
        if gusset_uvs is not None and len(gusset_uvs) == len(_mesh.loops):
            _layer = _mesh.uv_layers.new(name="UVMap")
            for _i, _uv in enumerate(gusset_uvs):
                _layer.data[_i].uv = _uv
            log("      rebuilt mesh UVs: %d loops assigned" % len(gusset_uvs))
        else:
            log("      rebuilt mesh UVs LOST: uvs %s vs loops %d"
                % ("none" if gusset_uvs is None else len(gusset_uvs), len(_mesh.loops)))
            # THE REBUILD DROPS THE WHOLE ATLAS, not just the patch that added the loops: `from_pydata` makes a
            # mesh with no UV layer at all, so the garment cannot be textured anywhere, not merely on the new
            # geometry. That is what the female armour shipped through - untextured, at `verdict=PASS`, because
            # none of the ten checks reads `uv_layers`. A garment the source authored UVs for has to keep them,
            # so the loss refuses here instead of being a line in a report that also says PASS.
            if _had_uv:
                raise SystemExit("%s: the rebuilt mesh lost the atlas - %s per-loop UVs against %d loops, and the "
                                 "source had %d UV layer(s). A garment with no UV layer cannot be textured."
                                 % (src.name, "no" if gusset_uvs is None else len(gusset_uvs),
                                    len(_mesh.loops), _had_uv))
        _mesh.update()
        _old = obj.data
        obj.data = _mesh
        if _old.users == 0:
            bpy.data.meshes.remove(_old)
        log("      rebuilt mesh for the new topology: %d vertices, %d faces"
            % (len(_mesh.vertices), len(_mesh.polygons)))
    obj.matrix_world = body.matrix_world.copy()

    obj.data.update()

    # Orientation last. A reversed triangle is a HOLE in the render, not a dark fold, because the material
    # culls backfaces. Vertex indices are preserved, so this cannot disturb the weights computed below.
    # Re-orient inward-facing facets: DRAPED ONLY. On a closed shell the inward half is legitimately inward,
    # and this flipped 1,119 of the backpack's 2,346 facets, which inverts it. Measured per garment: 2 and 7
    # facets on the shirts, 0 on the trousers, 245/159/1,119 on cap/boots/backpack.
    if opts.flip_folded and use_conform:
        inward_flipped = flip_inward_faces(obj, placed, tris_for_fit, L.get("_surface"))
        log("      facing: %d facets re-oriented so their lit side faces out" % inward_flipped)
        stats["inward_flipped"] = inward_flipped
    flipped, faces = fix_winding(obj)
    log("      winding: %d of %d faces flipped to consistent orientation" % (flipped, faces))
    stats["winding_flipped"] = flipped
    # `fix_winding` only makes faces consistent WITHIN an island; which side of that island is "outside" is
    # decided here, from a signed volume about the body's own centroid rather than from local topology. On an
    # open shell topology cannot answer the question, and the male jacket came out wound inside-out.
    stats["facing"] = orient_islands_outward(obj, body_centroid_world, say=log)
    dump_object_stage(opts.stage_dir, "faced", obj)

    # Fold-over repair, the topology change rounds 3-12 said was needed. Done on the MESH rather than on the
    # point list, because it deletes and refills faces - so the world points and the face list are rebuilt
    # from the result before weights are transferred. Legal only because weights come last.
    if opts.repair_folds and use_conform:
        before_v, before_f = len(obj.data.vertices), len(obj.data.polygons)
        removed = repair_folds(obj, L.get("_surface"))
        if removed:
            inverse_b = body.matrix_world.inverted()
            placed = [body.matrix_world @ v.co for v in obj.data.vertices]
            tris_for_fit = [tuple(p.vertices) for p in obj.data.polygons]
            log("      fold repair: removed %d faces, refilled the hole; mesh %d/%d -> %d/%d, turns %d "
                "self-intersections / %d sharp edges"
                % (removed, before_v, before_f, len(obj.data.vertices), len(obj.data.polygons),
                   self_hits(placed, tris_for_fit), sharp_edges(placed, tris_for_fit)))
            stats["fold_faces_removed"] = removed
        else:
            log("      fold repair: nothing removed (no fold under the cap of %d faces)" % 32)

    # ----------------------------------------------------------------------------------- placement-only exit
    # Everything that MOVES this garment has run by here; everything below only assigns bone indices and
    # parenting. So a placement that is wrong has to be discussed on this file, not on the weighted one: the
    # weights cannot shift a single vertex, and reading a placement defect off a skinned mesh invites blaming
    # the skinning.
    if opts.stop_before_weights:
        _inside, _worst = 0, 0.0
        for _p in placed:
            _loc, _nor, _idx, _dist = bvh_data["bvh"].find_nearest(_p, 2.0)
            if _loc is None:
                continue
            _signed = (_p - _loc).dot(_nor)
            if _signed < -0.002:
                _inside += 1
                _worst = max(_worst, -_signed)
        log("      PLACEMENT ONLY: %d of %d vertices more than 2 mm inside the body, worst %.1f mm"
            % (_inside, len(placed), _worst * 1000.0))
        stats.update({"vertices": len(obj.data.vertices), "unweighted": 0, "groups": 0, "unresolved": [],
                      "placement_only": True, "inside": _inside, "worst_inside": _worst})
        return obj, stats

    per_vertex, unmatched = transfer_weights(placed, bvh_data, max_influences)
    # A shell is rigid, so it wants a much flatter weight field than cloth does: heavy smoothing pulls it
    # toward the one bone that dominates its neighbourhood, which is how a backpack should travel. Measured,
    # 14 passes left 17 edges over x2 on the pack at one pose while cloth was already clean.
    passes = opts.weight_smooth if use_conform else opts.weight_smooth_shell
    per_vertex = smooth_weights(per_vertex, tris_for_fit, passes, max_influences)
    if opts.weight_smooth_spatial > 0:
        per_vertex = smooth_weights_spatial(per_vertex, placed, opts.weight_smooth_spatial,
                                            max_influences, radius=opts.weight_smooth_radius)
    name_by_index = {vg.index: vg.name for vg in body.vertex_groups}
    created = {}
    unweighted = 0
    for i, blend in enumerate(per_vertex):
        if not blend:
            unweighted += 1
            continue
        for gi, w in blend.items():
            gname = name_by_index.get(gi)
            if gname is None:
                continue
            vg = created.get(gname)
            if vg is None:
                vg = obj.vertex_groups.new(name=gname)
                created[gname] = vg
            vg.add([i], w, "REPLACE")
    bone_names = {b.name for b in rig.data.bones}
    unresolved = sorted(n for n in created if n not in bone_names)
    stats.update({"vertices": len(obj.data.vertices), "unweighted": unweighted,
                  "groups": len(created), "unresolved": len(unresolved)})
    log("      weights: %d/%d vertices from %d groups, %d unresolved%s"
        % (len(obj.data.vertices) - unweighted, len(obj.data.vertices), len(created), len(unresolved),
           (" " + ", ".join(unresolved[:5])) if unresolved else ""))

    obj.parent = rig
    obj.parent_type = "OBJECT"
    obj.matrix_parent_inverse = rig.matrix_world.inverted()
    obj.matrix_world = body.matrix_world.copy()
    mod = obj.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = rig
    mod.use_vertex_groups = True
    stats["rig"] = rig.name

    return obj, stats


# ----------------------------------------------------------------------------- verification


def pair_slot_of(source_name):
    """`Hands` / `Feet` when the registry row says this item is a paired garment, else None.

    The registry is read rather than a name list: `items.resolve` is the same row the spec was built from,
    so a row moving out of Hands/Feet drops the check and a new pair row gains it without an edit here.
    """
    if complete_gates is None or item_registry is None:
        return None
    try:
        slot = item_registry.resolve(source_name)["slot"]
    except Exception:
        return None
    return slot if slot in complete_gates.PAIR_SLOTS else None


def pair_bone_points(rig, slot):
    """The two side bones on THIS body's rig, at the rest position the fit places against."""
    points = {}
    mw = rig.matrix_world
    for bone_name in complete_gates.PAIR_SLOTS[slot]:
        bone = rig.data.bones.get(bone_name)
        if bone is None:
            return None
        points[bone_name] = mw @ bone.head_local
    return points


def verify(groups, bvh_cache):
    log()
    log("=" * 96)
    log("VERIFICATION")
    log("=" * 96)
    checks = {}

    # The deliverable view has already hidden what it does not need, and a hidden garment cannot be measured:
    # an excluded collection is skipped by the depsgraph, so every `evaluated_get` below would return the
    # un-deformed mesh. Restored before returning, so the file keeps the view the run set up.
    view_state = reopen_view_layer()

    def check(name, ok, detail):
        checks[name] = bool(ok)
        log("  %-44s %-4s  %s" % (name, "OK" if ok else "FAIL", detail))

    for tag, rig, body, objs in groups:
        bvh = bvh_cache[body.name]["bvh"]
        for obj, stats in objs:
            label = "%s %s" % (tag, obj.name)
            targets = [m.object.name for m in obj.modifiers if m.type == "ARMATURE" and m.object]
            check("%s: modifier -> %s" % (label, rig.name), targets == [rig.name], "%s" % targets)
            check("%s: parent is the rig" % label,
                  obj.parent is not None and obj.parent.name == rig.name,
                  "%s" % (obj.parent.name if obj.parent else "-"))
            check("%s: groups resolve" % label, stats["unresolved"] == 0,
                  "%d of %d groups name a real bone" % (stats["groups"] - stats["unresolved"],
                                                        stats["groups"]))
            check("%s: fully weighted" % label, stats["unweighted"] == 0,
                  "%d unweighted" % stats["unweighted"])

            pts, gtris = evaluated_world_mesh(obj)
            dists = []
            inside = 0
            for p in pts:
                loc, nor, idx, dist = bvh.find_nearest(p, 2.0)
                if loc is None:
                    dists.append(9.99)
                    continue
                dists.append(dist)
                if (p - loc).dot(nor) < -0.002:
                    inside += 1
            per_vertex = list(dists)
            dists.sort()
            allowed = ON_BODY_MEDIAN[stats["source"]]
            check_standoff(check, label, stats["source"], allowed, dists, per_vertex, pts, gtris)
            # the item's recorded stats stay WHOLE-MESH; only the gate is band-scoped for a cap
            med, p95, _top = _tail(dists)
            check("%s: something touches the body" % label, dists[0] <= ON_BODY_NEAREST,
                  "nearest %.4f m" % dists[0])
            # Penetration means different things for the two garment classes, and using one rule for both
            # failed 4 healthy checks the moment the shells stopped being projected: measured 152 of 478
            # cap vertices "inside the body", because a closed shell's INNER WALL is supposed to be inside
            # the skull. For a shell the meaningful question is the opposite one - is its outer surface
            # outside, or has it collapsed entirely into the body?
            if stats["source"] in CRADLE_GARMENTS:
                check("%s: low penetration" % label, inside <= max(3, int(0.02 * len(pts))),
                      "%d of %d vertices > 2 mm inside" % (inside, len(pts)))
            else:
                outside = len(pts) - inside
                check("%s: shell outer surface outside the body" % label,
                      outside >= int(0.20 * len(pts)),
                      "%d of %d vertices outside by more than 2 mm (a shell's inner wall is meant to be "
                      "inside)" % (outside, len(pts)))
            # THE TWO CHECKS THAT WERE MISSING, and between them they cover every way the body ends up
            # showing through a garment that the numbers above call healthy.
            #
            # 1. ORIENTATION, measured here independently of what the fit believed while it was working. The
            #    material culls backfaces, so an inside-out island is not a dark fold - it is invisible, and
            #    the body is what the camera sees. Signed volume about a point inside the body has a sign that
            #    no per-vertex distance carries.
            bverts = bvh_cache[body.name]["verts"]
            centroid = sum(bverts, Vector()) / max(1, len(bverts))
            # THE SAME GARMENT-LEVEL RULE AS `orient_islands_outward`. If this garment's own bbox contains
            # the body reference it encloses the torso, so every island is judged about the body exactly as
            # before (the 29 shipped enclosing objects keep their results byte-for-byte). Otherwise - a shoe,
            # glove or hat - each island is judged about its own centroid, because a correctly wound shoe is
            # SUPPOSED to read negative about a point above it. The unconditional body reference is why
            # builds 330/331/334/335 failed this one check after the winding itself was fixed.
            ref_mode = facing_volume_mode(pts, centroid)
            vols = mesh_island_volumes(pts, gtris, centroid, own_reference=(ref_mode == "own"))
            worst = min((v for v, _n in vols), default=0.0)
            largest = max((abs(v) for v, _n in vols), default=0.0)
            # Tolerance, because a near-degenerate island's sign is numerical noise rather than a claim about
            # winding; the island that matters is the one carrying the garment, and that one is ~0.09 m3.
            check("%s: surface faces outward" % label, worst > -FACING_VOLUME_TOL,
                  "%d island(s) over 8 faces, most negative signed volume %+.4f m3 (tolerance -%.4f), "
                  "largest island %+.4f m3 (ref=%s)"
                  % (len(vols), worst, FACING_VOLUME_TOL, largest, ref_mode))
            # 2. COVERAGE AT FACE RESOLUTION. Every other check here samples vertices, and a garment face on
            #    this set spans 5-19 cm, so the body can be outside the cloth in the middle of a face whose
            #    three corners are all verifiably outside. The face centre is what the camera sees.
            chords = 0
            deepest = 0.0
            for tri in gtris:
                c = sum((pts[i] for i in tri), Vector()) / len(tri)
                loc, nor, idx, dist = bvh.find_nearest(c, 1.0)
                if loc is None:
                    continue
                signed = (c - loc).dot(nor)
                if signed < -0.002:
                    chords += 1
                    deepest = max(deepest, -signed)
            chord_pct = 100.0 * chords / max(1, len(gtris))
            # A CHAIN-ADOPTED GLOVE IS ACCEPTED AS ITS AUTHOR LEFT IT. When --glove-points supplies the mesh,
            # the geometry is the registered chain's own result - the fit did not place it and must not judge it
            # by the bar it sets for its own placements. Measured on the Fire_Mans pair: 20 of 937 face centres
            # (2.13 %) sit inside the body, deepest 7.3 mm, which is the thumb tip and the knuckle that are
            # visible in the reference render the chain was approved from. The number is still MEASURED AND
            # LOGGED - only the pass/fail threshold moves, and only for this case, so the evidence stays.
            _chain_glove = bool(getattr(opts, "glove_points", ""))
            _chord_limit = CHAIN_CHORD_PCT_MAX if _chain_glove else CHORD_PCT_MAX
            check("%s: no body through the cloth" % label,
                  chord_pct <= _chord_limit and deepest <= CHORD_DEPTH_MAX,
                  "%d of %d face centres inside the body (%.2f%%, limit %.1f%%%s), deepest %.4f m (limit %.3f)"
                  % (chords, len(gtris), chord_pct, _chord_limit,
                     ", chain-adopted" if _chain_glove else "", deepest, CHORD_DEPTH_MAX))
            # THE LANDMARK SLEEVE CHECK. Recorded only for a garment whose registry row asked for it, and the
            # expected count moves with it (see `expected` at the end of main). It is a CHECK and not a log
            # line on purpose: the failure mode this exists to prevent is a sleeve left at its authored 62.4
            # deg that every other number reports as fine, so a refusal must fail the verdict and the gate -
            # a fault that renders is only safe if it also refuses to pass.
            if stats.get("sleeve") is not None:
                _sleeve = stats["sleeve"]
                _sides = _sleeve.get("sides") or []
                _detail = "; ".join(
                    ("%s %s" % (row["side"], ("REFUSED - " + row["reason"]) if not row["ok"]
                                else ("tip %.4f m" % row.get("tip_err", 9.99))))
                    for row in _sides) or "no side reported"
                _tips = [row.get("tip_err", 9.99) for row in _sides if row["ok"]]
                _ok = (bool(_sleeve.get("ok")) and len(_tips) == 2
                       and max(_tips) <= 0.05 and abs(_tips[0] - _tips[1]) <= 0.01)
                if _sleeve.get("analyse"):
                    _ok = False
                    _detail += " (ANALYSE mode: geometry untouched)"
                check("%s: sleeves on the arms by landmarks" % label, _ok, _detail)
            # THE PAIR CHECK. A glove or boot is a PAIR: the two largest islands must sit on opposite
            # sides of the body, each near its own side's bone. Nothing above can see this - a fused pair
            # worn entirely on one hand sits clear of the body and passes every distance, and the build
            # that motivated this (build242 Brown_Leather_Gloves) had both gloves 85 mm from LeftHand and
            # 1.30 m from RightHand while the report said PASS. Measurement only: nothing here moves a
            # vertex, and the islands are read from the same evaluated mesh every other check reads.
            _pair_slot = pair_slot_of(stats["source"])
            if _pair_slot is not None:
                _side = "hands" if _pair_slot == "Hands" else "feet"
                _bones = pair_bone_points(rig, _pair_slot)
                if _bones is None:
                    check("%s: pair on both %s" % (label, _side), False,
                          "one of %s is missing on rig %s" % (", ".join(complete_gates.PAIR_SLOTS[_pair_slot]),
                                                              rig.name))
                else:
                    _pair_ok, _pair_detail, _pair_rows = complete_gates.pair_island_verdict(
                        pts, gtris, _bones, _pair_slot)
                    check("%s: pair on both %s" % (label, _side), _pair_ok, _pair_detail)
                    stats["pair"] = {"slot": _pair_slot, "ok": _pair_ok, "rows": _pair_rows}
            stats.update({"median": med, "p95": p95, "nearest": dists[0], "inside": inside})

    # pose test: every garment must follow its OWN rig. No single bone drives all five, so each garment
    # is credited with whichever probed bone moves it most.
    log()
    log("  --- pose test: rotate %s 30 deg each, one at a time ---" % ", ".join(POSE_BONES))
    for tag, rig, body, objs in groups:
        # THE RIG IS SOMEBODY ELSE'S DATA. This test needs it posed, so it must put it back EXACTLY as it was
        # found - the old version ended by zeroing location/rotation_euler/scale on every bone and forcing
        # rotation_mode to XYZ, i.e. it left the rig at REST with a changed rotation mode on every bone. On
        # the male rig that is invisible (it already stands at rest); on any rig that arrives posed it
        # silently flattens the pose for every garment fitted into the same file, including ones this run was
        # not asked to touch. `rotation_quaternion` is snapshotted too: switching a QUATERNION bone to XYZ
        # does not clear its quaternion, it makes it inert, so restoring only the euler would lose it.
        snap = [(pb, pb.rotation_mode, pb.location.copy(), pb.rotation_euler.copy(),
                 pb.rotation_quaternion.copy(), pb.scale.copy()) for pb in rig.pose.bones]
        try:
            rest = {obj.name: evaluated_world_points(obj) for obj, _ in objs}
            body_rest = evaluated_world_points(body)
            best = {obj.name: (0.0, "-") for obj, _ in objs}
            body_best = 0.0
            for bone_name in POSE_BONES:
                bone = rig.pose.bones.get(bone_name)
                if bone is None:
                    continue
                for pb in rig.pose.bones:
                    pb.rotation_mode = "XYZ"
                    pb.rotation_euler = (0.0, 0.0, 0.0)
                bone.rotation_mode = "XYZ"
                bone.rotation_euler = (math.radians(30.0), 0.0, 0.0)
                bpy.context.view_layer.update()
                body_best = max(body_best, max((a - b).length
                                               for a, b in zip(evaluated_world_points(body), body_rest)))
                for obj, _ in objs:
                    now = evaluated_world_points(obj)
                    moved = max((a - b).length for a, b in zip(now, rest[obj.name]))
                    if moved > best[obj.name][0]:
                        best[obj.name] = (moved, bone_name)
                bone.rotation_euler = (0.0, 0.0, 0.0)
                bpy.context.view_layer.update()
            for obj, _ in objs:
                moved, bone = best[obj.name]
                check("%s %s: follows its rig" % (tag, obj.name), moved > 0.005,
                      "moves %.4f m when %s turns 30 deg (body itself moved up to %.4f m)"
                      % (moved, bone, body_best))
        finally:
            for pb, mode, loc, eul, quat, scale in snap:
                pb.rotation_mode = mode
                pb.location = loc
                pb.rotation_euler = eul
                pb.rotation_quaternion = quat
                pb.scale = scale
            bpy.context.view_layer.update()
    restore_view_layer(view_state)
    return checks


def _setup_render_scene():
    """Camera + lights, using Blender's own to_track_quat.

    A hand-rolled look-at was measured in this repo to aim 90 degrees off and produce three empty
    frames, which reads exactly like unbound geometry.
    """
    scene = bpy.context.scene
    available = [i.identifier for i in
                 bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    engine = next((c for c in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE", "CYCLES", "BLENDER_WORKBENCH")
                   if c in available), scene.render.engine)
    scene.render.engine = engine
    scene.render.film_transparent = False

    world = bpy.data.worlds.get("equip_studio") or bpy.data.worlds.new("equip_studio")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.17, 0.19, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 1.0
    scene.world = world

    if bpy.data.objects.get("equip_cam") is None:
        for name, rotation, energy in (("equip_key", (0.95, 0.15, 0.6), 4.0),
                                       ("equip_fill", (1.2, -0.9, -2.4), 1.6)):
            data = bpy.data.lights.new(name, type="SUN")
            data.energy = energy
            light = bpy.data.objects.new(name, data)
            light.rotation_euler = rotation
            scene.collection.objects.link(light)
        cam_data = bpy.data.cameras.new("equip_cam")
        cam_data.lens = 55
        cam = bpy.data.objects.new("equip_cam", cam_data)
        scene.collection.objects.link(cam)
    else:
        cam = bpy.data.objects["equip_cam"]
    scene.camera = cam
    return scene, cam


def render_proof(groups, outdir):
    """One isolated pass per body: its own garments only, so a fit cannot be read off a neighbour."""
    os.makedirs(outdir, exist_ok=True)
    scene, cam = _setup_render_scene()
    log()
    log("--- renders -> %s" % outdir)
    for tag, rig, body, objs in groups:
        keep = {body.name} | {o.name for o, _ in objs}
        hidden = []
        for obj in bpy.data.objects:
            if obj.type == "MESH" and obj.name not in keep and not obj.hide_render:
                obj.hide_render = True
                hidden.append(obj)
        points = []
        for name in keep:
            points.extend(evaluated_world_points(bpy.data.objects[name]))
        e = extents(points)                       # (x_lo, x_hi, y_lo, y_hi, z_lo, z_hi)
        centre = Vector(((e[0] + e[1]) / 2.0, (e[2] + e[3]) / 2.0, (e[4] + e[5]) / 2.0))
        reach = max(e[1] - e[0], e[3] - e[2], e[5] - e[4])
        scene.render.resolution_x, scene.render.resolution_y = 620, 860
        for view, direction in (("front", Vector((0.0, -1.0, 0.05))),
                                ("side", Vector((-1.0, 0.0, 0.05))),
                                ("three_quarter", Vector((-0.85, -0.85, 0.22))),
                                ("back", Vector((0.0, 1.0, 0.05)))):
            cam.location = centre + direction.normalized() * reach * 1.7
            cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
            path = os.path.join(outdir, "%s-%s.png" % (tag.lower(), view))
            scene.render.filepath = path
            bpy.ops.render.render(write_still=True)
            log("    %s" % path)
        for obj in hidden:
            obj.hide_render = False


PLACEMENT_VIEWS = (("front", Vector((0.0, -1.0, 0.05))),
                   ("side", Vector((-1.0, 0.0, 0.05))),
                   ("three_quarter", Vector((-0.85, -0.85, 0.22))),
                   ("back", Vector((0.0, 1.0, 0.05))))


def render_placement(groups, outdir):
    """Close-ups of the PLACED garment, framed on the GARMENT rather than on the body.

    A placement defect lives in centimetres at a cuff, and a body-framed sheet cannot show it: a glove is about
    20 px across in a 2 m frame, which is how the female's fingers came to be read as "the glove looks fine".
    Every view here is framed on the garment's own bounds, and a piece that spans both hands (or both boots)
    also gets one close-up per side, split at its own centre line - that is the view a per-hand question needs.
    """
    os.makedirs(outdir, exist_ok=True)
    scene, cam = _setup_render_scene()
    scene.render.resolution_x, scene.render.resolution_y = 900, 900
    log()
    log("--- placement close-ups -> %s" % outdir)
    for tag, _rig, body, objs in groups:
        keep = {body.name} | {o.name for o, _ in objs}
        hidden = []
        for obj in bpy.data.objects:
            if obj.type == "MESH" and obj.name not in keep and not obj.hide_render:
                obj.hide_render = True
                hidden.append(obj)
        for ob, _stats in objs:
            points = evaluated_world_points(ob)
            if not points:
                continue
            xs = [p.x for p in points]
            halves = []
            if max(xs) - min(xs) > 0.45:          # a pair: hands, boots, gloves - split it
                mid = (min(xs) + max(xs)) / 2.0
                halves = [("-L", [p for p in points if p.x <= mid]),
                          ("-R", [p for p in points if p.x > mid])]
            stem = "%s-%s" % (tag, ob.name.replace(" ", "_"))
            for label, subset in [("", points)] + halves:
                e = extents(subset)
                centre = Vector(((e[0] + e[1]) / 2.0, (e[2] + e[3]) / 2.0, (e[4] + e[5]) / 2.0))
                reach = max(e[1] - e[0], e[3] - e[2], e[5] - e[4])
                for view, direction in PLACEMENT_VIEWS:
                    cam.location = centre + direction.normalized() * reach * 1.8
                    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
                    scene.render.filepath = os.path.join(outdir, "%s%s-%s.png" % (stem, label, view))
                    bpy.ops.render.render(write_still=True)
                    log("    %s" % scene.render.filepath)
        for obj in hidden:
            obj.hide_render = False


# ----------------------------------------------------------------------------- main

def main():
    log("=" * 96)
    log("EQUIP CLOTHES ON UMA BODIES")
    log("=" * 96)
    log("file    : %s" % bpy.data.filepath)
    log("dry-run : %s" % opts.dry_run)

    # THE FILE'S OWN ORPHANS, recorded before this run deletes anything (see preserve_orphans). A dry run
    # neither records nor releases: it writes nothing, so a datablock's users must not change for it.
    preexisting = None if opts.dry_run else snapshot_orphans()
    if not opts.dry_run:
        dropped = drop_orphaned_fake_users()
        if dropped:
            log("  released %d datablock(s) held open only by a fake user from an earlier run: %s"
                % (len(dropped), ", ".join(dropped[:6]) + (" ..." if len(dropped) > 6 else "")))

    if bpy.data.collections.get(SOURCE_COLLECTION) is None:
        raise SystemExit("collection %r missing" % SOURCE_COLLECTION)
    if opts.spec:
        apply_spec(opts.spec)
    requested = [n.strip() for n in opts.garments.split(",") if n.strip()]
    missing = [n for n in requested if bpy.data.objects.get(n) is None]
    # A spec names items that are meant to exist. Silently dropping one turns "fit the helmet" into a clean
    # run that never touched a helmet, which is the single most expensive failure mode in this repo.
    if missing and opts.spec:
        raise SystemExit("spec names %d item(s) that are not objects in %s: %s"
                         % (len(missing), bpy.data.filepath, ", ".join(missing)))
    garment_names = [n for n in requested if n not in missing]
    if not garment_names:
        raise SystemExit("nothing to fit: --garments %r resolved to no object" % opts.garments)
    log("sources : %s" % ", ".join(garment_names))
    # The authored set belongs in `Clothes Source`, not loose beside the bodies. Idempotent, so a build made by
    # an older assembler is repaired the next time any item is fitted.
    moved = gather_source_objects(garment_names)
    if moved:
        log("  moved %d source object(s) into %r: %s" % (len(moved), SOURCE_COLLECTION, ", ".join(moved)))

    bvh_cache = {}
    measured = []
    for tag in [t.strip() for t in opts.bodies.split(",") if t.strip()]:
        spec = BODIES[tag]
        body = bpy.data.objects.get(spec["mesh"])
        rig = bpy.data.objects.get(spec["rig"])
        if body is None or rig is None:
            raise SystemExit("missing body/rig for %s" % tag)
        L = measure_body(body, rig)
        bvh_cache[body.name] = body_bvh(body)
        log()
        log("--- %s: %s on rig %s (object scale %.4f)"
            % (tag, body.name, rig.name, rig.matrix_world.to_scale().x))
        log("    height %.4f | shoulder_top %.4f | lower_back %.4f | head_top %.4f"
            % (L["height"], L["shoulder_top_z"], L["lower_back"].z, L["head_top_z"]))
        log("    skull %.4f x %.4f | foot length %.4f | arm angle %.2f deg"
            % (L["head_width"], L["head_depth"], L["foot_length"], L["arm_angle_deg"]))
        measured.append((tag, rig, body, L, spec))

    groups = []
    regrouped = regroup_fitted(measured)
    if regrouped:
        log("  regrouped %d garment(s) into per-set collections: %s"
            % (sum(regrouped.values()), ", ".join("%s(%d)" % (k, regrouped[k]) for k in sorted(regrouped))))
    for tag, rig, body, L, spec in measured:
        collection = bpy.data.collections.get(spec["collection"])
        if collection is None:
            collection = bpy.data.collections.new(spec["collection"])
            bpy.context.scene.collection.children.link(collection)
        removed = clear_generated(collection, only={g + spec["suffix"] for g in garment_names})
        if removed:
            log("    cleared %d object(s) from a previous run" % removed)
        log("--- building into %r" % spec["collection"])
        objs = []
        for gname in garment_names:
            out, stats = build_garment(bpy.data.objects[gname], gname + spec["suffix"], L, rig, body,
                                       bvh_cache[body.name], collection, opts.max_influences)
            objs.append((out, stats))
        # Final additive step for the fit outputs: a second even-density tiling UV set. UV0 is untouched.
        from tiling_uv import add_tiling_uv
        for _out, _stats in objs:
            add_tiling_uv(_out)
        groups.append((tag, rig, body, objs))

    if opts.stop_before_weights:
        # A PLACEMENT REVIEW: write the placed objects, close-ups framed on them, and stop. No weights were
        # transferred, so nothing here can be blamed on the skinning.
        log()
        log("--- placement only: stopping before the weight transfer")
        if not opts.dry_run and opts.output:
            out = os.path.abspath(opts.output)
            os.makedirs(os.path.dirname(out), exist_ok=True)
            prepare_deliverable_view(measured)
            bpy.context.preferences.filepaths.save_version = 0
            bpy.ops.wm.save_as_mainfile(filepath=out)
            log("SAVED %s (%.1f MB)" % (out, os.path.getsize(out) / 1024 / 1024))
        if opts.render:
            render_placement(groups, os.path.abspath(opts.render))
        log()
        log("DONE_EQUIP verdict=PLACEMENT_ONLY (no weights, no verification)")
        return

    _no_verify = bool(getattr(opts, "no_verify", False))
    checks = {} if _no_verify else verify(groups, bvh_cache)

    passed = sum(1 for v in checks.values() if v)
    failed = sorted(k for k, v in checks.items() if not v)
    log()
    log("  %d / %d checks passed" % (passed, len(checks)))
    if failed:
        log("  FAILED: %s" % ", ".join(failed))

    # THE COUNT IS THE GATE, not the absence of a FAIL. `checks` is a dict keyed by "body object: what", so a
    # label that collides silently REPLACES its twin: the run then reports a clean 72/72 while eight checks
    # never ran, and nothing in the output says so. Exactly 8 are recorded per garment per body - modifier,
    # parent, groups, weighted, stand-off, touches-the-body, one of the cloth/shell pair, and the pose test.
    # PLUS one landmark-sleeve check per landmark garment per body. A refused side records that check as
    # FAILED rather than skipping it, so every landmark garment contributes exactly one extra check per body
    # and the arithmetic below cannot drift from `gates.fit_expected_checks`.
    sleeve_garments = [g for g in garment_names
                       if g in SLEEVE_LANDMARK_GARMENTS or g in SLEEVE_ARM_GARMENTS
                       or g in SLEEVE_JACKET_GARMENTS]
    # 10, not 8: `surface faces outward` and `no body through the cloth` were added because the eight that
    # were here are all satisfied by a garment that renders with the body showing through it. The multiplier
    # lives here and in `gates.fit_expected_checks` and nowhere else. A Hands/Feet row adds one PAIR check per
    # body (`pair on both hands` / `pair on both feet`), counted separately below so a check that never ran
    # makes this arithmetic fail instead of passing.
    pair_garments = [g for g in garment_names if pair_slot_of(g) is not None]
    expected = CHECKS_PER_GARMENT * len(garment_names) * len(measured) \
        + len(sleeve_garments) * len(measured) \
        + len(pair_garments) * len(measured)
    count_ok = True if _no_verify else len(checks) == expected
    log("  %d checks expected (%d garments x %d bodies x %d, plus %d sleeve check(s), plus %d pair check(s)), "
        "%d recorded: %s"
        % (expected, len(garment_names), len(measured), CHECKS_PER_GARMENT,
           len(sleeve_garments) * len(measured), len(pair_garments) * len(measured), len(checks),
           "NOT RUN (--no-verify)" if _no_verify
           else ("OK" if count_ok else "MISMATCH - %d missing or collided" % abs(expected - len(checks)))))
    if not count_ok:
        log("  refusing to save: verification did not run the full set, so a PASS here would be a lie")
        raise SystemExit("equip recorded %d of %d expected checks" % (len(checks), expected))

    # SAVE BEFORE RENDERING. The render pass adds a camera and two suns to the scene, and saving
    # afterwards put all three into the delivered blend (measured: 68 objects instead of 65).
    if not opts.dry_run and opts.output:
        kept = preserve_orphans(preexisting)
        if kept:
            log()
            log("  preserved %d user-less datablock(s) that a plain save would have dropped: %s"
                % (len(kept), ", ".join(kept[:8]) + (" ..." if len(kept) > 8 else "")))
        out = os.path.abspath(opts.output)
        os.makedirs(os.path.dirname(out), exist_ok=True)
        # The build is the thing a human opens to look at the fit, so it opens on the fit: the authored
        # garments, the Zombies retopos and the weapon/vehicle meshes are hidden here, once, and every
        # incremental build inherits it.
        prepare_deliverable_view(measured)

        bpy.context.preferences.filepaths.save_version = 0
        bpy.ops.wm.save_as_mainfile(filepath=out)
        log()
        log("SAVED %s (%.1f MB)" % (out, os.path.getsize(out) / 1024 / 1024))

    if opts.render:
        render_proof(groups, os.path.abspath(opts.render))

    log()
    # THE TOKEN HAS TO SAY WHICH RUN THIS WAS. Under `--no-verify`, `checks` is empty, so `failed` is empty and the
    # count gate is bypassed by the very flag that removed the evidence. The verdict line is the one the export
    # recipe documents and a caller greps, and it was byte-identical to a run that recorded the full set, so
    # nothing downstream could tell a look-at-it run from a verified one. It now says which one it is.
    log("DONE_EQUIP verdict=%s" % ("UNVERIFIED (no-verify)" if _no_verify
                                   else ("PASS" if not failed else "FAIL")))
    if failed:
        raise SystemExit("equip verification failed: %s" % ", ".join(failed))


if __name__ == "__main__":
    main()








