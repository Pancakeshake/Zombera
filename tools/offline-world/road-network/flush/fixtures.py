#!/usr/bin/env python3
"""Synthetic fixtures: each check must pass a known-good and fail a known-bad case."""
import math
import sys
import measure as m

_SHALLOW = (math.sin(math.radians(25.0)), -math.cos(math.radians(25.0)))

CASES = {
    "a": [(m.pass_a, (0.30,), True), (m.pass_a, (0.80,), False)],
    "b": [(m.pass_b, (0.50, [], []), True),
          (m.pass_b, (1.50, [], []), True),          # clean 1.24 m2 sliver
          (m.pass_b, (15.51, [7], [7]), False),
          # RN-21: two holes each under 1 m2 but summing over 2 m2 must fail.
          (m.pass_b, (m.sum_pieces([0.95, 1.10]), [], []), False),
          # A lane crossing the farther hole of a pair summing under 2 m2 fails.
          (m.pass_b, (m.sum_pieces([0.95, 0.80]), [7], []), False)],
    "c": [(m.pass_c, (0.010,), True), (m.pass_c, (0.030,), False)],
    "d": [(m.pass_d, (45.0,), True), (m.pass_d, (10.0,), False)],
    # Highway approaches north (h=0,1).  Far-stem T: east/west through arms
    # scored at 90 deg; the north stem leads on past the junction and is
    # skipped, so the T passes.
    "d-far-stem": [(m.pass_d_arms,
                    (0.0, 1.0, [(1.0, 0.0), (-1.0, 0.0), (0.0, 1.0)]), True)],
    # A real arm on the highway's own side (points back south) at 25 deg is
    # scored and fails; it is not a far-side through arm.
    "d-own-side-shallow": [(m.pass_d_arms,
                            (0.0, 1.0, [(1.0, 0.0), (-1.0, 0.0), _SHALLOW]), False)],
    "d-through": [(m.pass_d_through, (20.0, "Highway", 50.0), True),
                  (m.pass_d_through, (20.0, "Highway", 5.0), False),
                  (m.pass_d_through, (35.0, "Highway", 50.0), False),
                  (m.pass_d_through, (20.0, "Local", 50.0), False)],
    "e": [(m.pass_e, (1.0,), True), (m.pass_e, (3.0,), False)],
    "f": [(m.pass_f, (True,), True), (m.pass_f, (False,), False)],
    "g": [(m.pass_g, (0.10, 0.10, 0.10, 0.10), True),
          (m.pass_g, (0.50, 0.20, 0.10, 0.10), False),
          (m.pass_g, (0.10, 0.14, 0.10, 0.10), False)],
    # dir=1 lanes are stored in travel order too: the arrival point is p[-1],
    # never p[0].  The old expression selected p[0] for dir=1 and fails here.
    "lane-end": [(m.lane_end,
                  ({"dir": 1, "p": [[10.0, 0.0, 10.0], [0.0, 0.0, 0.0]]},),
                  [0.0, 0.0, 0.0])],
}


def _f_walk_case(roads, lanes):
    c = {"roads": roads, "lanes": lanes}
    return m.lane_check(c, roads[0]["id"], 0.0, 0.0)


# Arriving lane 10 on highway 200000 crosses directly to lane 30 on road 300.
# Lane 20 starts near the join but only ends near it: (f) must not score it.
_LANES_DIRECT = [
    {"id": 0, "road": 0, "p": [[0.0, 0, -5.0], [0.0, 0, 0.0]], "succ": [2]},
    {"id": 1, "road": 0, "p": [[0.0, 0, 0.0], [0.0, 0, -40.0]], "succ": []},
    {"id": 2, "road": 2, "p": [[0.0, 0, 0.0], [0.0, 0, 5.0]], "succ": []},
]
# Two same-road hops then the cross road is 3 steps: pass, with a walked path.
_LANES_WALK = [
    {"id": 0, "road": 0, "p": [[0.0, 0, -5.0], [0.0, 0, 0.0]], "succ": [1]},
    {"id": 1, "road": 0, "p": [[0.0, 0, 0.0], [0.0, 0, 5.0]], "succ": [2]},
    {"id": 2, "road": 0, "p": [[0.0, 0, 5.0], [0.0, 0, 10.0]], "succ": [3]},
    {"id": 3, "road": 2, "p": [[0.0, 0, 10.0], [0.0, 0, 15.0]], "succ": []},
]
# These two assert the RN-17 walk/arriving-only behaviour; the old-rules run
# exercises lane_check_old, whose direct-hop semantics differ.
if not m.OLD_RULES:
    CASES["f-arrivals"] = [
        (_f_walk_case,
         ([{"id": 200000, "cls": "Highway", "w": 10, "p": [[0.0, 0, 0.0], [0.0, 0, 1.0]]},
           {"id": 300, "cls": "Local", "w": 10, "p": [[0.0, 0, 0.0], [0.0, 0, 1.0]]}],
          _LANES_DIRECT), ("pass", [], [])),
        (_f_walk_case,
         ([{"id": 200000, "cls": "Highway", "w": 10, "p": [[0.0, 0, 0.0], [0.0, 0, 1.0]]},
           {"id": 300, "cls": "Local", "w": 10, "p": [[0.0, 0, 0.0], [0.0, 0, 1.0]]}],
          _LANES_WALK), ("pass", ["0:0>1>2>3", "1:1>2>3"], [])),
    ]


def main():
    ok = 0; total = 0
    for check, cases in CASES.items():
        for i, (fn, args, expected) in enumerate(cases):
            total += 1
            got = fn(*args)
            if got != expected:
                print("FAIL fixture %s[%d] expected %s got %s" % (check, i, expected, got))
                return 1
            ok += 1
            print("fixture %s[%d] must-%s -> %s" % (check, i, "pass" if expected else "fail", got))
    print("fixtures ran %d/%d" % (ok, total))
    return 0


if __name__ == "__main__":
    sys.exit(main())
