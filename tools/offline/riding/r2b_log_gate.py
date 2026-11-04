#!/usr/bin/env python3
"""Gate the R2B seat-offset probe log.

Usage: python r2b_log_gate.py <probe.log>

Blocks start with `== <Entry> <time>`; the lines of one result are joined by the literal
two-character sequences backslash-r backslash-n, so a whole result stays on one physical line.
The four SeatReport blocks are read in order as default, A, B, C. Hand distances are reported
for the reader but never gated. Exit 0 on PASS, 1 on FAIL.
"""
import re
import sys

TRIALS = (
    # label, expected rider y delta, expected hips dy delta, expected offset y, expected splay
    ("default", None, None, 0.0, 20.0),
    ("A", -0.05, -0.05, -0.05, 15.0),
    ("B", 0.0, 0.0, 0.0, 25.0),
    ("C", 0.05, 0.05, 0.05, 20.0),
)
RIDER_TOL = 0.002
HIPS_TOL = 0.015
OWN_TOL = 0.0005
FOOT_LIMIT = 0.100
DEFAULT_HIPS_DY_LIMIT = 0.020
DEFAULT_HIPS_HORIZONTAL_LIMIT = 0.050

HEADER = re.compile(r"^==\s+(\S+)\s+\S+")
SPLAY = re.compile(r"_saddleSplayDegrees=(-?\d+(?:\.\d+)?)")
OFFSET = re.compile(
    r"_riderSeatOffset=\(\s*(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)\s*\)"
)
RIDER = re.compile(
    r"riderLocalPosition=\(\s*(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)\s*\)"
)
HIPS = re.compile(
    r"\[hips->Saddle\]\s*vertical\(dy\)=([+-]?\d+(?:\.\d+)?)\s*m\s*horizontal\(xz\)=([+-]?\d+(?:\.\d+)?)"
)
FOOT = re.compile(r"\[([lr])-foot->Stirrup_([LR])\]\s*(-?\d+(?:\.\d+)?)")
HAND = re.compile(r"\[([lr])-hand->Rein_([LR])\]\s*(-?\d+(?:\.\d+)?)")
SPEED = re.compile(r"speed=(-?\d+(?:\.\d+)?)")
GAIT = re.compile(r"gait=(\w+)")
MOUNTED = re.compile(r"mounted=(\w+)")
HORSES = re.compile(r"horses=(\d+)")


def read_blocks(lines):
    """Return [{'entry': name, 'body': text}] for every `== Entry time` header."""
    blocks = []
    entry = None
    body = []
    for line in lines:
        header = HEADER.match(line)
        if header:
            if entry is not None:
                blocks.append({"entry": entry, "body": "\n".join(body)})
            entry = header.group(1)
            body = []
        elif entry is not None:
            body.append(line)
    if entry is not None:
        blocks.append({"entry": entry, "body": "\n".join(body)})
    return blocks


def parse_seat(body):
    """Return the gated readings of one SeatReport body, or None if any is missing."""
    rider = RIDER.search(body)
    offset = OFFSET.search(body)
    splay = SPLAY.search(body)
    hips = HIPS.search(body)
    feet = FOOT.findall(body)
    hands = HAND.findall(body)
    if not (rider and offset and splay and hips and len(feet) == 2):
        return None
    return {
        "rider_y": float(rider.group(2)),
        "offset_y": float(offset.group(2)),
        "splay": float(splay.group(1)),
        "hips_dy": float(hips.group(1)),
        "hips_horizontal": float(hips.group(2)),
        "feet": [("l-foot->Stirrup_L" if side == "l" else "r-foot->Stirrup_R", float(value))
                 for side, _, value in feet],
        "hands": [("l-hand->Rein_L" if side == "l" else "r-hand->Rein_R", float(value))
                  for side, _, value in hands],
    }


def check_global(blocks, reasons):
    for block in blocks:
        if "[FAIL]" in block["body"]:
            reasons.append("{} block contains [FAIL]".format(block["entry"]))
    return sum(1 for block in blocks if block["entry"] == "SeatReport")


def check_own(seat, label, expected_offset_y, expected_splay, reasons):
    if abs(seat["offset_y"] - expected_offset_y) > OWN_TOL:
        reasons.append("{} _riderSeatOffset.y {:.3f} expected {:.3f}".format(
            label, seat["offset_y"], expected_offset_y))
    if abs(seat["splay"] - expected_splay) > OWN_TOL:
        reasons.append("{} _saddleSplayDegrees {:.3f} expected {:.3f}".format(
            label, seat["splay"], expected_splay))


def check_delta(seat, label, default, expected_rider, expected_hips, reasons):
    if expected_rider is None:
        if abs(seat["hips_dy"]) > DEFAULT_HIPS_DY_LIMIT:
            reasons.append("default hips dy {:+.3f} over {:.3f}".format(seat["hips_dy"], DEFAULT_HIPS_DY_LIMIT))
        if seat["hips_horizontal"] > DEFAULT_HIPS_HORIZONTAL_LIMIT:
            reasons.append("default hips horizontal {:.3f} over {:.3f}".format(
                seat["hips_horizontal"], DEFAULT_HIPS_HORIZONTAL_LIMIT))
        return
    rider_delta = seat["rider_y"] - default["rider_y"]
    if abs(rider_delta - expected_rider) > RIDER_TOL:
        reasons.append("{} riderLocalPosition.y delta {:+.3f} expected {:+.3f} (tol {:.3f})".format(
            label, rider_delta, expected_rider, RIDER_TOL))
    hips_delta = seat["hips_dy"] - default["hips_dy"]
    if abs(hips_delta - expected_hips) > HIPS_TOL:
        reasons.append("{} hips dy delta {:+.3f} expected {:+.3f} (tol {:.3f})".format(
            label, hips_delta, expected_hips, HIPS_TOL))


def check_feet(seat, label, reasons):
    for name, distance in seat["feet"]:
        if distance > FOOT_LIMIT:
            reasons.append("{} {} {:.3f} m over {:.3f} m".format(label, name, distance, FOOT_LIMIT))


def log_body_after(blocks, anchor):
    """Body of the first Log block after the first `anchor` block, or None."""
    index = next((i for i, block in enumerate(blocks) if block["entry"] == anchor), None)
    if index is None:
        return None
    log_index = next((i for i in range(index + 1, len(blocks)) if blocks[i]["entry"] == "Log"), None)
    return None if log_index is None else blocks[log_index]["body"]


def check_gaits(blocks, reasons):
    rules = (
        ("RideWalk", 1.70, 1.90, "Walk"),
        ("RideGallop", 7.0, None, "Gallop"),
        ("Stop", -0.005, 0.005, "Halt"),
    )
    for anchor, low, high, gait_name in rules:
        body = log_body_after(blocks, anchor)
        if body is None:
            reasons.append("no Log block after {}".format(anchor))
            continue
        speed = SPEED.search(body)
        gait = GAIT.search(body)
        if speed is None or gait is None:
            reasons.append("Log after {} lacks speed/gait".format(anchor))
            continue
        value = float(speed.group(1))
        if high is None:
            speed_ok = value > low
        else:
            speed_ok = low <= value <= high
        if not speed_ok:
            reasons.append("Log after {} speed {:.2f} outside the expected range".format(anchor, value))
        if gait.group(1) != gait_name:
            reasons.append("Log after {} gait {} not {}".format(anchor, gait.group(1), gait_name))


def status_body_after(blocks, nth_press):
    """Body of the first Status block following the nth PressE block, or None."""
    press = None
    seen = 0
    for index, block in enumerate(blocks):
        if block["entry"] == "PressE":
            seen += 1
            if seen == nth_press:
                press = index
                break
    if press is None:
        return None
    for block in blocks[press + 1:]:
        if block["entry"] == "Status":
            return block["body"]
    return None


def check_status(blocks, reasons):
    checks = (
        (status_body_after(blocks, 1), "mounted=True", "Status after the first E press/release"),
        (status_body_after(blocks, 2), "mounted=False", "Status after the second E press/release"),
    )
    for body, needle, label in checks:
        if body is None:
            reasons.append("no {} block".format(label))
        elif needle not in body:
            reasons.append("{} lacks {}".format(label, needle))
    last = next((block for block in reversed(blocks) if block["entry"] == "Status"), None)
    if last is None:
        reasons.append("no Status block at all")
    elif "horses=0" not in last["body"]:
        reasons.append("last Status lacks horses=0")


def print_readings(blocks, seats):
    for label, _, _, _, _ in TRIALS:
        seat = seats.get(label)
        if seat is None:
            print("[{}] <missing SeatReport>".format(label))
            continue
        feet = " ".join("{}={:.3f}".format(name, value) for name, value in seat["feet"])
        print("{} riderLocalPosition.y={:.3f} _riderSeatOffset.y={:.3f} _saddleSplayDegrees={:.3f} "
              "hips.dy={:+.3f} hips.horizontal={:.3f} {}".format(
                  "[{}]".format(label), seat["rider_y"], seat["offset_y"], seat["splay"],
                  seat["hips_dy"], seat["hips_horizontal"], feet))
        for name, value in seat["hands"]:
            print("{} {}={:.3f} m: reading for the user, not gated".format(label, name, value))

    for anchor in ("RideWalk", "RideGallop", "Stop"):
        body = log_body_after(blocks, anchor)
        speed = SPEED.search(body or "")
        gait = GAIT.search(body or "")
        print("[Log after {}] speed={} gait={}".format(
            anchor, speed.group(1) if speed else "<missing>", gait.group(1) if gait else "<missing>"))

    for nth in (1, 2):
        mounted = MOUNTED.search(status_body_after(blocks, nth) or "")
        print("[Status {}] mounted={}".format(nth, mounted.group(1) if mounted else "<missing>"))
    last = next((block for block in reversed(blocks) if block["entry"] == "Status"), None)
    horses = HORSES.search(last["body"]) if last else None
    print("[Status last] horses={}".format(horses.group(1) if horses else "<missing>"))


def main(argv):
    if len(argv) != 2:
        print("usage: r2b_log_gate.py <probe.log>")
        return 2
    path = argv[1]
    try:
        with open(path, "r", encoding="utf-8", errors="replace") as handle:
            text = handle.read()
    except OSError as exc:
        print("FAIL: cannot read {}: {}".format(path, exc))
        return 1

    blocks = read_blocks(text.splitlines())
    reasons = []
    if "STOP on FAIL" in text:
        reasons.append("log contains STOP on FAIL")
    if "TIME BUDGET" in text:
        reasons.append("log contains TIME BUDGET")
    seat_count = check_global(blocks, reasons)
    if seat_count < 4:
        reasons.append("only {} SeatReport block(s), expected 4".format(seat_count))

    seat_bodies = [block["body"] for block in blocks if block["entry"] == "SeatReport"][:4]
    seats = {}
    for (label, _, _, offset_y, splay), body in zip(TRIALS, seat_bodies):
        seat = parse_seat(body)
        if seat is None:
            reasons.append("{} SeatReport is missing a gated reading".format(label))
            continue
        seats[label] = seat
        check_own(seat, label, offset_y, splay, reasons)
        check_feet(seat, label, reasons)

    default = seats.get("default")
    if default is not None:
        for label, expected_rider, expected_hips, _, _ in TRIALS[1:]:
            seat = seats.get(label)
            if seat is not None:
                check_delta(seat, label, default, expected_rider, expected_hips, reasons)
        check_delta(default, "default", default, None, None, reasons)

    print_readings(blocks, seats)
    check_gaits(blocks, reasons)
    check_status(blocks, reasons)

    if reasons:
        print("FAIL: " + "; ".join(reasons))
        return 1
    print("PASS")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
