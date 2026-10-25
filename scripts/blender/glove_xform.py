"""THE FROZEN GLOVE TRANSFORM, per item: Euler XYZ + uniform scale + world translation.

The frames placer seats a glove by the hand it finds, which is right for a new glove but not for one whose
placement was *decided*: the accepted Fire_Mans/Swat pair was authored as an absolute transform - X 140,
Y -11 left / +11 right, Z 55 left / -55 right, scale 0.4, located at (0.68, 0.01, 1.14) and
(-0.71, 0.01, 1.14) - and every downstream pass (registration, conform, the artist's eye) was measured
against that. `glove_place` cannot express it: it is an axis-angle rotation plus a translation, with no
scale, applied relative to the placer's own seat.

`glove_xform` is that transform, applied to the pair BEFORE the finger/registration/conform passes:

    glove_xform = "0.4; 140,-11,55; 0.68,0.01,1.14; 140,11,-55; -0.71,0.01,1.14"
                   scale  rotL          locL            rotR           locR

The numbers are the MALE placement, because that is the pair the chain was authored on and the master's male
body is the reference. The female run composes the same placement with the male-to-female hand-frame carry
(`F_female @ inv(F_male)`), which is how the registered preview produced her gloves (hand length 0.216 vs
0.202 on the male, so the pair arrives scaled x1.068 and rotated into her hand's axes).
"""
import math

from mathutils import Euler, Matrix, Vector

CHAINS = ("01", "02", "03", "04", "05")


def parse(text):
    """`scale; rx,ry,rz; lx,ly,lz; rx,ry,rz; lx,ly,lz` -> dict, or None when unparsable/absent."""
    parts = [p.strip() for p in str(text or "").split(";") if p.strip()]
    if len(parts) != 5:
        return None
    try:
        scale = float(parts[0])
        rot_l = [float(v) for v in parts[1].split(",")]
        loc_l = [float(v) for v in parts[2].split(",")]
        rot_r = [float(v) for v in parts[3].split(",")]
        loc_r = [float(v) for v in parts[4].split(",")]
    except ValueError:
        return None
    if len(rot_l) != 3 or len(loc_l) != 3 or len(rot_r) != 3 or len(loc_r) != 3 or scale <= 0.0:
        return None
    return {"scale": scale,
            "rot": {"Left": Vector(rot_l), "Right": Vector(rot_r)},
            "loc": {"Left": Vector(loc_l), "Right": Vector(loc_r)}}


def hand_frame(rig, side):
    """A right-handed frame on one hand: origin at the wrist, +Y along the fingers, +X toward the index.

    Its 3x3 is normalised and its scale is the wrist-to-middle-knuckle distance, so composing two frames
    expresses "the same grip on a different hand".

    BUILT FROM GEOMETRY, NOT FROM THE BONE'S ROLL. Taking +Z from the hand bone's own matrix column made the
    frame as asymmetric as the rig's bone rolls, and UMA's male rig is: measured, his left hand frame reads
    euler (-141.2, 22.9, 91.2) against his right's (-144.3, -8.8, -80.1), while the female's two are a clean
    mirror. The carry `F_female @ inv(F_male)` therefore inherited his asymmetry - it came out 14.1 deg on
    her left hand and 0.5 deg on her right - and her carried right thumb landed 31.7 mm from her own against
    10.7 mm on the left. The thumb sits 43 deg off the fingers, so it is the digit that pays, and it is also
    the one digit `glove_register` skips, so nothing downstream corrected it. Wrist, middle knuckle and index
    knuckle are the same three landmarks on every rig, so this frame is mirrored by construction.
    """
    hand = rig.pose.bones.get(side + "Hand")
    mid = rig.pose.bones.get(side + "HandFinger03_01")
    index = rig.pose.bones.get(side + "HandFinger01_01")
    if hand is None or mid is None:
        return None
    wrist = rig.matrix_world @ hand.head
    knuckle = rig.matrix_world @ mid.head
    y = knuckle - wrist
    length = y.length
    if length < 1e-6:
        return None
    y.normalize()
    if index is None:
        z = (rig.matrix_world.to_3x3() @ hand.matrix.to_3x3()).col[2].normalized()
        x = y.cross(z)
        if x.length < 1e-6:
            return None
        x.normalize()
        z = x.cross(y).normalized()
    else:
        # across the palm: from the middle knuckle toward the index knuckle, orthogonal to +Y
        across = (rig.matrix_world @ index.head) - knuckle
        across = across - y * across.dot(y)
        if across.length < 1e-6:
            return None
        x = across.normalized()
        z = x.cross(y).normalized()
    m = Matrix.Identity(4)
    for row in range(3):
        m[row][0] = x[row] * length
        m[row][1] = y[row] * length
        m[row][2] = z[row] * length
        m[row][3] = wrist[row]
    return m


def _islands(points, tris):
    """Vertex index sets, one per connected shell."""
    parent = list(range(len(points)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for face in tris:
        first = face[0]
        for k in range(1, len(face)):
            ra, rb = find(first), find(face[k])
            if ra != rb:
                parent[rb] = ra
    groups = {}
    for i in range(len(points)):
        groups.setdefault(find(i), []).append(i)
    return [idx for idx in groups.values() if len(idx) > 8]


def _side_of(points, idx, rig):
    wrists = {}
    for side in ("Left", "Right"):
        hb = rig.pose.bones.get(side + "Hand")
        if hb is None:
            return None
        wrists[side] = rig.matrix_world @ hb.head
    centre = sum((points[i] for i in idx), Vector()) / len(idx)
    return "Left" if (centre - wrists["Left"]).length <= (centre - wrists["Right"]).length else "Right"


def _place(points, tris, rig, cfg):
    """Rotate each island about its own centre, scale it, then put that centre at the configured location.

    The pair arrives LAID OUT along X with the left glove at +X (the source's own convention), so the sides
    come from that layout, not from the wrists: on the assembled pair the whole pair sits to one side of the
    body's midline (centres near x -0.23 and -0.72 against wrists at +-0.6), and nearest-wrist classified BOTH
    islands as the right hand.
    """
    out = [Vector(p) for p in points]
    xs = [p.x for p in out]
    mid = 0.5 * (min(xs) + max(xs))
    for idx in _islands(out, tris):
        centre = sum((out[i] for i in idx), Vector()) / len(idx)
        side = "Left" if centre.x >= mid else "Right"
        rot = Euler(tuple(math.radians(v) for v in cfg["rot"][side]), "XYZ").to_matrix()
        for i in idx:
            out[i] = cfg["loc"][side] + rot @ ((out[i] - centre) * cfg["scale"])
    return out


def _carry(points, tris, from_rig, to_rig):
    """Move a placed pair from one rig's hands onto the other's, per hand."""
    out = [Vector(p) for p in points]
    for idx in _islands(out, tris):
        side = _side_of(out, idx, from_rig)
        if side is None:
            return None
        a, b = hand_frame(from_rig, side), hand_frame(to_rig, side)
        if a is None or b is None:
            return None
        xform = b @ a.inverted()
        for i in idx:
            out[i] = xform @ out[i]
    return out


def apply_xform(points, tris, rig, cfg, male_rig=None, say=None):
    """Place the pair by the frozen transform, on the male rig, then carry it onto `rig` if that is the female."""
    say = say or (lambda *a: None)
    male_rig = male_rig or rig
    placed = _place(points, tris, male_rig, cfg)
    if placed is None:
        return points, {"ok": False, "why": "could not classify the two islands against the male wrists"}
    if rig is male_rig or rig.name == male_rig.name:
        moved = max((a - b).length for a, b in zip(placed, points)) if points else 0.0
        say("      glove xform: pair placed at scale %.3f, loc L %s R %s (moved up to %.3f m)"
            % (cfg["scale"], tuple(round(v, 3) for v in cfg["loc"]["Left"]),
               tuple(round(v, 3) for v in cfg["loc"]["Right"]), moved))
        return placed, {"ok": True, "carried": False, "scale": cfg["scale"]}
    carried = _carry(placed, tris, male_rig, rig)
    if carried is None:
        return points, {"ok": False, "why": "no hand frame on one of the rigs"}
    moved = max((a - b).length for a, b in zip(carried, points)) if points else 0.0
    say("      glove xform: placed on the male hands and carried onto %s (scale %.3f, moved up to %.3f m)"
        % (rig.name, cfg["scale"], moved))
    return carried, {"ok": True, "carried": True, "scale": cfg["scale"]}
