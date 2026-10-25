"""GLOVE PLACEMENT, REWRITTEN: MATCH FRAMES, DO NOT SCORE.

Every question the old placer answered with a score is a DIRECTION here:

  * WHICH HAND. A glove's thumb is its SHORTEST digit, so the thumb tip is the geodesic tip nearest the cuff (no
    winding, no reflection, no palm-normal sign). `<across>` is the cuff->thumb-tip direction with the finger
    component removed. A shell whose across lands on the hand's own thumb is that hand's glove.
  * THE ASSIGNMENT is pose-aware: rotate each shell's finger axis onto the hand's finger axis, and see where its
    across ends up. Highest dot wins. No `swap`, no coordinate median, no interpenetration count.
  * THE ROTATION is the rotation between two orthonormal frames, `[fingers, across, fingers x across]`, built the
    same way on the glove and on the body hand: one matrix, instead of aim + 24-angle roll sweep.
  * THE SIZE is the hand's middle-finger length over the glove's, so a gauntlet is not sized from one extreme
    vertex.
  * THE SEAT is the cuff-rim centroid onto the wrist bone.
  * DUPLICATES are DETECTED, not guessed: if both hands want the same shell, the second hand gets the other shell
    MIRRORED across its own across plane (which swaps thumb for pinky, i.e. makes it the other hand). That is the
    only reflection in the system, and it is decided by the assignment, not by a flat score.

The frame construction is deliberately identical on both sides - the sign conventions cancel - so a proper pair
needs no rotation search and a duplicate is the one case that needs a mirror, visibly.

    from glove_place_v2 import place
    points, stats = place(points, tris, rig, log=print)
"""
import heapq
import math

from mathutils import Matrix, Vector

MIN_SHELL = 40          # a glove half is ~260 verts; anything smaller is debris
TIP_FRACTION = 0.60     # a digit tip is a local geodesic maximum this far out
TIP_MERGE_M = 0.02


def _centroid(points, verts):
    total = Vector((0.0, 0.0, 0.0))
    for v in verts:
        total += points[v]
    return total / max(1, len(verts))


def _perp(v, axis):
    """The component of `v` perpendicular to unit `axis`."""
    return v - axis * v.dot(axis)


def _islands(tris, count):
    """Connected shells over the triangle graph."""
    adj = {}
    for face in tris:
        for k in range(len(face)):
            a, b = face[k], face[(k + 1) % len(face)]
            adj.setdefault(a, set()).add(b)
            adj.setdefault(b, set()).add(a)
    seen, out = set(), []
    for start in range(count):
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
        if len(comp) >= MIN_SHELL:
            out.append(sorted(comp))
    return out, adj


def _cuff_loop(tris):
    """The glove's open ends (the cuff rim), as walked loops of vertices.

    A boundary edge is a DIRECTED edge with no opposite: in a consistently wound closed surface every a->b has a
    b->a. Counting how many times an undirected edge appears (the obvious first attempt) calls every edge of a
    closed mesh "boundary", and the walk then swallows the whole shell and produces no loop - measured: 0 loops,
    so the tip search had no seed and the placer reported "no digit tips".
    """
    directed = set()
    for face in tris:
        for k in range(len(face)):
            directed.add((face[k], face[(k + 1) % len(face)]))
    boundary = [(a, b) for (a, b) in directed if (b, a) not in directed]
    nxt = {}
    for a, b in boundary:
        nxt.setdefault(a, []).append(b)
    seen, loops = set(), []
    for a, b in boundary:
        if (a, b) in seen:
            continue
        loop = [a, b]
        seen.add((a, b))
        cur = b
        while cur != loop[0]:
            step = None
            for c in nxt.get(cur, []):
                if (cur, c) not in seen:
                    step = c
                    break
            if step is None:
                break
            seen.add((cur, step))
            loop.append(step)
            cur = step
        if len(loop) >= 6:
            loops.append(loop)
    loops.sort(key=len, reverse=True)          # the cuff, not a stray opening
    return loops


def _tips(points, adj, loop, verts):
    """Digit tips: local maxima of geodesic distance from the cuff rim, deduplicated."""
    dist = {v: 0.0 for v in loop}
    heap = [(0.0, v) for v in loop]
    heapq.heapify(heap)
    while heap:
        d, v = heapq.heappop(heap)
        if d > dist.get(v, 1e30) + 1e-12:
            continue
        for u in adj.get(v, ()):
            nd = d + (points[v] - points[u]).length
            if nd < dist.get(u, 1e30):
                dist[u] = nd
                heapq.heappush(heap, (nd, u))
    if not dist:
        return [], {}
    far = max(dist.values())
    raw = [v for v in verts
           if dist.get(v, 0.0) >= TIP_FRACTION * far
           and all(dist.get(u, 0.0) <= dist.get(v, 0.0) + 1e-9 for u in adj.get(v, ()))]
    raw.sort(key=lambda v: -dist.get(v, 0.0))
    out = []
    for v in raw:
        if all((points[v] - points[r]).length > TIP_MERGE_M for r in out):
            out.append(v)
    return out, dist


def _shell_frame(points, adj, verts, loop):
    """[fingers, across, palm] plus the numbers the placement needs. `across` points at the THUMB."""
    cuff = _centroid(points, loop)
    tips, dist = _tips(points, adj, loop, verts)
    if not tips:
        return None
    middle = max(tips, key=lambda t: (points[t] - cuff).length)
    thumb = min(tips, key=lambda t: dist.get(t, 1e9))      # the SHORTEST digit is the thumb
    if thumb == middle and len(tips) > 1:
        thumb = sorted(tips, key=lambda t: dist.get(t, 1e9))[1]
    fingers = (points[middle] - cuff)
    if fingers.length < 1e-6:
        return None
    fingers.normalize()
    across = _perp(points[thumb] - cuff, fingers)
    if across.length < 1e-6:
        return None
    across.normalize()
    return {"cuff": cuff, "fingers": fingers, "across": across, "palm": fingers.cross(across),
            "length": (points[middle] - cuff).length, "tips": len(tips),
            "thumb_tip": points[thumb], "middle_tip": points[middle], "loop": loop}


FINGER_CHAINS = ("01", "02", "03", "04")
THUMB_CHAIN = "05"


def hand_frame(rig, side):
    """[fingers, across, palm] for one body hand, built exactly like the glove's.

    The four fingers give the width; the thumb chain's base gives the side. `05` is the thumb on this rig -
    measured: its base sits nearest the wrist and its direction diverges from the other four.
    """
    hand_bone = rig.pose.bones.get(side + "Hand")
    arm_bone = rig.pose.bones.get(side + "Arm")
    if hand_bone is None or arm_bone is None:
        return None
    mw = rig.matrix_world
    wrist = mw @ hand_bone.head
    fingers = (wrist - (mw @ arm_bone.head))
    if fingers.length < 1e-6:
        return None
    fingers.normalize()
    bases = []
    for index in FINGER_CHAINS:
        pb = rig.pose.bones.get("%sHandFinger%s_01" % (side, index))
        if pb is not None:
            bases.append(mw @ pb.head)
    thumb = rig.pose.bones.get("%sHandFinger%s_01" % (side, THUMB_CHAIN))
    if len(bases) < 3 or thumb is None:
        return None
    thumb_base = mw @ thumb.head
    across = _perp(thumb_base - _centroid(bases, list(range(len(bases)))), fingers)
    if across.length < 1e-6:
        return None
    across.normalize()
    middle = rig.pose.bones.get("%sHandFinger03_03" % side)
    tip = (mw @ middle.tail) if middle is not None else (wrist + fingers * 0.09)
    return {"wrist": wrist, "fingers": fingers, "across": across, "palm": fingers.cross(across),
            "length": (tip - wrist).length, "thumb_base": thumb_base,
            "width": (bases[0] - bases[-1]).length}


def _frame_matrix(frame):
    """Columns [fingers, across, palm]. Orthonormal with det +1 by construction."""
    m = Matrix.Identity(3)
    for row in range(3):
        m[row][0] = frame["fingers"][row]
        m[row][1] = frame["across"][row]
        m[row][2] = frame["palm"][row]
    return m


def _align_thumb(shell, hand):
    """Pose-aware: turn the shell's fingers onto the hand's, then see where its thumb points."""
    q = shell["fingers"].rotation_difference(hand["fingers"])
    return (q @ shell["across"]).dot(hand["across"])


def _mirror(points, shell, obj=None):
    """Reflect one shell across its own across plane: thumb for pinky, i.e. the same glove, other hand.

    A reflection inverts every face, so the winding of exactly those faces is reversed in the same pass - the
    `surface faces outward` check is what catches it if that is ever lost.
    """
    n = shell["across"]
    c = shell["cuff"]
    # ONE PASS OVER `verts`, WHICH ALREADY CONTAINS `loop` (`place` picks the loop from that shell's own vertices).
    # The reflection is an involution, so reflecting the cuff rim a second time returns it to where it started while
    # the rest of the shell crosses the plane - the tube flips and the rim that anchors it does not.
    for v in shell["verts"]:
        points[v] = points[v] - n * (2.0 * (points[v] - c).dot(n))
    if obj is not None and obj.type == "MESH":
        import bmesh
        cset = set(shell["verts"])
        bm = bmesh.new()
        bm.from_mesh(obj.data)
        bm.faces.ensure_lookup_table()
        faces = [f for f in bm.faces if all(v.index in cset for v in f.verts)]
        bmesh.ops.reverse_faces(bm, faces=faces)
        bm.to_mesh(obj.data)
        bm.free()
        obj.data.update()
    return points


def place(points, tris, rig, obj=None, log=print):
    """Assign and place every glove shell. Returns (points, stats). No score anywhere."""
    points = [Vector(p) for p in points]
    shells, adj = _islands(tris, len(points))
    loops = _cuff_loop(tris)
    if len(shells) < 1:
        return points, {"ok": False, "why": "no shells"}

    frames = []
    for verts in shells[:2]:
        cset = set(verts)
        loop = next((lp for lp in loops if all(v in cset for v in lp)), [])
        if len(loop) < 6:
            continue
        frame = _shell_frame(points, adj, verts, loop)
        if frame is not None:
            frame["verts"] = verts
            frame["cset"] = cset
            frames.append(frame)
    if not frames:
        return points, {"ok": False, "why": "no digit tips"}

    hands = [(side, hand_frame(rig, side)) for side in ("Left", "Right")]
    hands = [(side, h) for side, h in hands if h is not None]
    if len(hands) < len(shells):
        # A HAND FRAME THAT DID NOT RESOLVE IS A RIG PROBLEM, NOT A PARTIAL SUCCESS. With fewer hands than shells the
        # loops below place only the gloves a hand exists for, leave the rest at the authoring position and still
        # report ok, so the caller never reaches the legacy placer that places both hands unconditionally.
        return points, {"ok": False,
                        "why": "%d hand frame(s) for %d shell(s)" % (len(hands), len(shells))}
    stats = {"ok": True, "hands": [], "mirrored": [], "unplaced": []}

    used = set()
    # ASSIGN BY THUMB SIDE, one hand at a time, best first so the confident pairing is never taken away.
    wanted = []
    for side, hand in hands:
        for index, frame in enumerate(frames):
            wanted.append((_align_thumb(frame, hand), side, index))
    wanted.sort(reverse=True)
    chosen = {}
    for score, side, index in wanted:
        if side in chosen or index in used:
            continue
        chosen[side] = (index, score)
        used.add(index)
    for side, hand in hands:                       # a hand the sort could not fill takes what is left
        if side not in chosen:
            left = [i for i in range(len(frames)) if i not in used]
            if left:
                chosen[side] = (left[0], _align_thumb(frames[left[0]], hand))
                used.add(left[0])

    out = list(points)
    for side, hand in hands:
        if side not in chosen:
            # ONE SHELL YIELDED A FRAME AND THE OTHER DID NOT. The assignment loop fills only as many hands as there
            # are frames, so indexing `chosen` here raised KeyError and took the whole multi-item run down after the
            # fit had been paid for. Record the hand that has nothing to wear instead.
            stats["unplaced"].append(side)
            log("      glove %s: no shell frame available - not placed" % side[0])
            continue
        index, score = chosen[side]
        frame = frames[index]
        mirrored = False
        # A HAND ONLY ACCEPTS A SHELL WHOSE THUMB LANDS ON ITS THUMB. If the best it could get points the
        # wrong way (both halves the same hand), mirror THAT shell - the one reflection in the system.
        if score < 0.0:
            _mirror(points, frame, obj)
            rebuilt = _shell_frame(points, adj, frame["verts"], frame["loop"])
            if rebuilt is None:
                stats["ok"] = False
                continue
            rebuilt["verts"], rebuilt["cset"] = frame["verts"], frame["cset"]
            frame = rebuilt
            mirrored = True
            stats["mirrored"].append(side)
        scale = hand["length"] / max(1e-6, frame["length"])
        rot = _frame_matrix(hand) @ _frame_matrix(frame).transposed()
        for v in frame["verts"]:
            out[v] = hand["wrist"] + (rot @ ((points[v] - frame["cuff"]) * scale))
        stats["hands"].append({"hand": side, "shell": index, "verts": len(frame["verts"]),
                               "scale": round(scale, 4), "thumb_dot": round(score, 3),
                               "mirrored": mirrored,
                               "tips": frame["tips"]})
        log("      glove %s: %d verts from shell %d, scale %.4f, thumb alignment %+.3f%s"
            % (side[0], len(frame["verts"]), index + 1, scale, score,
               "  (MIRRORED: both halves are the same hand)" if mirrored else ""))
    return out, stats
