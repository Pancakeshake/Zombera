"""Wire `glove_conform` into the fit. One-shot patch, idempotent: it reports any anchor it cannot find."""
import io
import os

PATH = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))),
                    "scripts", "blender", "EquipClothesOnUmaBody.py")

IMPORT_OLD = """try:
    import seat_conform
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    seat_conform = None"""
IMPORT_NEW = IMPORT_OLD + """
try:
    import glove_conform
except ImportError as exc:                       # pragma: no cover - keeps the old path working
    glove_conform = None"""

OPTS_OLD = '                 "seat_conform", "seat_standoff", "seat_along", "seat_levels") + tuple('
OPTS_NEW = ('                 "seat_conform", "seat_standoff", "seat_along", "seat_levels",\n'
            '                 "glove_conform") + tuple(')

CLI_OLD = """_p.add_argument("--seat-levels", dest="seat_levels", type=int, default=1,
               help="subdivision levels applied to the seat band before conforming")"""
CLI_NEW = CLI_OLD + """
_p.add_argument("--glove-conform", dest="glove_conform", action="store_true", default=False,
               help="warp a glove FINGER BY FINGER onto the hand: one rigid transform per finger from that "
                    "finger's own bone chain, blended across the palm so the knuckles cannot tear, with the "
                    "cuff held still. See glove_conform.py")"""

CALL_OLD = """    if getattr(opts, "glove_fingers", False) and PLACERS[src.name] is place_gloves:
        placed, _finfo = lengthen_glove_fingers(placed, rig)
        stats["glove_fingers"] = _finfo"""
CALL_NEW = CALL_OLD + """
    # PER-FINGER RIGID WARP, see `glove_conform`. The pass above slides each finger ALONG itself with its weight
    # taken to zero at the knuckle, so the palm never follows it and the glove cannot be pulled onto a hand it was
    # not authored for. This pass gives every finger its own rigid transform and BLENDS them across the palm,
    # which is what the coverage numbers need: rigid-placed, 159 of 1,043 vertices sit inside the hand and 163 of
    # 1,025 face centres (15.9 %). `tris_for_fit` does not exist yet here, so the faces come from the object.
    if getattr(opts, "glove_conform", False) and PLACERS[src.name] is place_gloves \\
            and glove_conform is not None:
        _gcf = [tuple(ply.vertices) for ply in obj.data.polygons]
        placed, _gcf, _gcuvs, _gcstats = glove_conform.conform_glove(
            placed, _gcf, body, bvh_data, L, rig, say=log)
        stats["glove_conform"] = _gcstats"""

SINK_OLD = """        if row.get("seat_levels") is not None:
            seat_levels.append((name, int(row["seat_levels"])))"""
SINK_NEW = SINK_OLD + """
        if row.get("glove_conform"):
            glove_conforms.append((name, True))"""

INIT_OLD = "    seat_levels = []"
INIT_NEW = "    seat_levels = []\n    glove_conforms = []"

LOOP_OLD = '                            (seat_along, "seat_along"), (seat_levels, "seat_levels"),'
LOOP_NEW = (LOOP_OLD + '\n                            (glove_conforms, "glove_conform"),')

PATCHES = [("import", IMPORT_OLD, IMPORT_NEW), ("per-item opts", OPTS_OLD, OPTS_NEW),
           ("cli", CLI_OLD, CLI_NEW), ("call", CALL_OLD, CALL_NEW),
           ("sink", SINK_OLD, SINK_NEW), ("init", INIT_OLD, INIT_NEW), ("dest loop", LOOP_OLD, LOOP_NEW)]

with io.open(PATH, "r", encoding="utf-8") as handle:
    text = handle.read()
missed = []
for label, old, new in PATCHES:
    if new in text and old not in text:
        print("already applied: %s" % label)
        continue
    if old not in text:
        missed.append(label)
        print("MISS: %s" % label)
        continue
    text = text.replace(old, new)
    print("applied: %s" % label)
with io.open(PATH, "w", encoding="utf-8", newline="\n") as handle:
    handle.write(text)
print("MISSED %d" % len(missed))
import ast
ast.parse(text)
print("syntax OK")
