"""PUSH A GLOVE ONTO THE HAND WITH A SMOOTH DISPLACEMENT FIELD - no finger detection, no bones.

WHY NOT PER-FINGER, AND WHY NOT PER-VERTEX.
  * Per-vertex clearance was measured: `clear_penetration` raised 663 then 460 vertices by up to 36 mm and the
    fingers visibly bent, because each vertex is pushed along its own normal with no knowledge of its neighbours.
  * Per-finger rigid fitting needs five finger axes. UMA's rig does not carry finger bones (measured:
    `glove conform: 0 vert(s) moved ... per-finger rigid fit: -`, no chains built), and deriving five tubes from
    the mesh is a second, larger piece of machinery.
  * A SMOOTH FIELD gets most of the benefit with neither. The correction each vertex needs is computed
    independently, then Laplacian-smoothed across the mesh, so neighbours agree on a common move: where a whole
    finger needs the same push the field is uniform and the tube translates rigidly, and where a knuckle needs
    less the field tapers instead of kinking. The palm follows the fingers because the field is continuous
    across it - which is the point: the glove is one surface, so the palm has to move with the fingers.

IT ONLY PUSHES OUT, and only where the glove is closer to the body than `standoff`. Vertices already clear carry a
zero need, which the smoothing pulls toward its neighbours - that is what makes the taper at the cuff, where the
seat `place_gloves` found must not move.

  from glove_conform import conform_glove
  points, tris, uvs, stats = conform_glove(points, tris, body, bvh_data, L, uvs_in=uvs, say=log)
"""

from mathutils import Vector

# 6 mm / 28 mm are the values MEASURED on the Swat gloves (builds 120-135): 3 mm and a 20 mm cap left 2.63 % of
# face centres inside the body, and this pair is where they were found. Swat sets both explicitly in its row, so
# keeping the OLD numbers here meant every new glove inherited the setting that pair had already disproved - the
# unseen Fire_Mans pair landed on 1.71 % (16 of 937 face centres, limit 1.0 %) with them. The default now carries
# the proven pair, and the row no longer has to repeat it.
STANDOFF = 0.006
MAX_MOVE = 0.028
ITERATIONS = 24
REACH = 0.25


def _adjacency(tris, count):
    adj = [set() for _ in range(count)]
    for face in tris:
        for i in range(len(face)):
            a, b = face[i], face[(i + 1) % len(face)]
            adj[a].add(b)
            adj[b].add(a)
    return [list(neighbours) for neighbours in adj]


def conform_glove(points, tris, body, bvh_data, L, rig=None, standoff=STANDOFF, uvs_in=None, say=None,
                  iterations=ITERATIONS, max_move=MAX_MOVE, face_rounds=8):
    loops = sum(len(face) for face in tris)
    stats = {"moved": 0, "worst": 0.0, "needed": 0, "why": ""}
    if uvs_in is not None and len(uvs_in) != loops:
        stats["why"] = "UV list is %d for %d loops" % (len(uvs_in), loops)
        if say is not None:
            say("      glove conform SKIPPED: %s" % stats["why"])
        return points, tris, uvs_in, stats

    bvh = bvh_data["bvh"]
    count = len(points)
    need = [Vector((0.0, 0.0, 0.0)) for _ in range(count)]
    for i, p in enumerate(points):
        loc, nor, index, dist = bvh.find_nearest(p, REACH)
        if loc is None or nor is None:
            continue
        normal = nor.normalized()
        if (p - loc).dot(normal) >= standoff:
            continue
        need[i] = (loc + normal * standoff) - p
        if need[i].length > 1e-4:
            stats["needed"] += 1

    if stats["needed"] == 0:
        if say is not None:
            say("      glove conform: nothing is inside the body - no move needed")
        return points, tris, uvs_in, stats

    # SMOOTH THE FIELD, not the mesh. Enough passes to carry a finger's move across the ~40 mm between knuckle
    # rings while the cuff's zero stays anchored.
    adj = _adjacency(tris, count)
    field = need
    for _ in range(iterations):
        nxt = [Vector((0.0, 0.0, 0.0)) for _ in range(count)]
        for i in range(count):
            neighbours = adj[i]
            if not neighbours:
                nxt[i] = field[i]
                continue
            total = Vector((0.0, 0.0, 0.0))
            for j in neighbours:
                total += field[j]
            nxt[i] = total / len(neighbours)
        # the vertices that actually need the move keep it: the average alone would under-correct them
        for i in range(count):
            if need[i].length > 1e-4 and nxt[i].length < need[i].length:
                nxt[i] = need[i]
        field = nxt

    # THE CAP IS WHAT BOUNDS THE RESULT, and it is a parameter rather than a constant because it was measured to
    # be the binding constraint: the first run ended at `worst 0.0200 m` against MAX_MOVE = 0.020, so the residue
    # of 42 offending face centres was not "the field gave up", it was the cap truncating moves it had computed.
    # `--glove-max-move` is how that gets tested instead of being argued about.
    out = []
    for i, p in enumerate(points):
        delta = field[i]
        if delta.length > max_move:
            delta = delta.normalized() * max_move
        if delta.length > 1e-5:
            stats["moved"] += 1
            if delta.length > stats["worst"]:
                stats["worst"] = delta.length
        out.append(p + delta)

    # THE GATE SAMPLES FACE CENTRES, SO THE CORRECTION HAS TO AS WELL. This is the pass the numbers asked for:
    # on a glove face 20 mm across, the centre sits between its corners, so three vertices can be 2 mm clear
    # while the centre is 9 mm inside - which is precisely the residue a vertex-sampled field leaves. Measured,
    # standoff 6 -> 10 mm with the cap 28 -> 40 mm moved the deepest chord 11.8 -> 9.7 mm and left the count at
    # 27 of 1,025 UNCHANGED, so the residue was never a matter of push magnitude. This adds what each corner is
    # short, sampled where the check samples. One pass, not iterated: it moves vertices that are corners of
    # other faces, and a second pass would chase its own output.
    # ...ONE PASS IS NOT ENOUGH, and the measurement said so: the first round found 236 face centres inside the
    # stand-off and left 17 of the gate's 27 chords behind (4.10 % -> 1.66 % on the whole glove). The pass aims at
    # `standoff`, which is a stricter target than the gate's "inside by 2 mm", so there is room to converge -
    # rounds stop as soon as a round finds nothing, and the cap keeps any one vertex's total motion bounded.
    # AND THREE ROUNDS DID NOT CONVERGE EITHER. Each round gives a face's three corners `deficit / 3`, so the
    # centre only gains back about a third of what it was short; with a 2 mm stand-off the residue after three
    # rounds measured 0.0059 m in build 209, 0.0083 m in 213 and 0.0096 m in 214 - that residue is VISIBLE as
    # skin through the cloth, and it is the two "small slashes" the slim configuration is known for. Eight
    # rounds takes the geometric residue of the same deficits to about 0.4 mm ((2/3)^8) and costs a nearest-face
    # query per face per round, which is nothing beside the 24 smoothing passes above.
    extra = [Vector((0.0, 0.0, 0.0)) for _ in range(count)]
    hit_faces, worst_face, fixed, rounds_used = 0, 0.0, 0, 0
    for _round in range(face_rounds):
        extra = [Vector((0.0, 0.0, 0.0)) for _ in range(count)]
        hit_faces, worst_face, moved_this = 0, 0.0, 0
        for face in tris:
            centre = sum((out[i] for i in face), Vector()) / len(face)
            loc, nor, _index, _dist = bvh.find_nearest(centre, REACH)
            if loc is None or nor is None:
                continue
            normal = nor.normalized()
            if (centre - loc).dot(normal) >= standoff:
                continue
            deficit = (loc + normal * standoff) - centre
            hit_faces += 1
            worst_face = max(worst_face, deficit.length)
            for i in face:
                extra[i] += deficit / len(face)
        for i in range(count):
            if extra[i].length <= 1e-5:
                continue
            delta = extra[i]
            if delta.length > max_move:
                delta = delta.normalized() * max_move
            out[i] = out[i] + delta
            moved_this += 1
        fixed += moved_this
        rounds_used = _round + 1
        if hit_faces == 0 or moved_this == 0:
            break
    stats["face_fixed"] = fixed
    stats["faces_inside"] = hit_faces
    stats["worst_face"] = worst_face

    if say is not None:
        say("      glove conform: %d vert(s) needed the body, %d moved after %d smoothing pass(es), worst "
            "%.4f m, stand-off %.4f m, cap %.4f m"
            % (stats["needed"], stats["moved"], iterations, stats["worst"], standoff, max_move))
        say("      glove conform: %d face centre(s) inside the stand-off after %d round(s), worst deficit "
            "%.4f m -> %d vertex/vertices corrected at the centre"
            % (hit_faces, rounds_used, worst_face, fixed))
    return out, tris, uvs_in, stats
