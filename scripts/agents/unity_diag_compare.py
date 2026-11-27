"""Compare play-test runs as interleaved A/B pairs, the only comparison AGENTS.md section 9 trusts.

The editor drifts ~11% slower over a long session, so A,A,B,B compares the change against the
clock. This module orders the runs by armedUtc and refuses to call a difference real unless:
  * the order alternates A,B,A,B (or B,A,B,A),
  * every run had the same settleSeconds / perfTrace / deepProfile,
  * no run is the first of an editor session (warm-up),
  * the drift-control marker agrees within tolerance inside each pair,
  * and the delta has the same sign in every pair and clears the noise floor.
"""

from datetime import datetime

CONTROL_TOLERANCE = 0.05     # 5% disagreement in the control marker = windows not comparable
JOINED_NOISE_MS = 1500.0     # single-run joinedMs differences under this are noise (section 9)
RELATIVE_NOISE = 0.05        # frame/marker metrics: under 5% is reported as noise


def armed(packet):
    stamp = (packet["run"].get("armedUtc") or "").rstrip("Z")[:26]
    try:
        return datetime.fromisoformat(stamp)
    except ValueError:
        return datetime.min


def metric_getters(packets):
    """name -> (getter, absolute noise or None). Marker metrics are the union of every run's top 6."""
    def counter(key, field):
        return lambda p: (p["settle"]["counters"].get(key) or {}).get(field) if isinstance(
            p["settle"]["counters"].get(key), dict) else None

    getters = {
        "joinedMs": (lambda p: p["load"]["joinedMs"] if (p["load"]["joinedMs"] or -1) >= 0 else None, JOINED_NOISE_MS),
        "settle.medianMs": (lambda p: (p["settle"]["frames"] or {}).get("medianMs"), None),
        "settle.p95Ms": (lambda p: (p["settle"]["frames"] or {}).get("p95Ms"), None),
        "load.p95Ms": (lambda p: (p["load"]["frames"] or {}).get("p95Ms"), None),
        "mainThreadMs.p50": (counter("mainThreadMs", "p50"), None),
        "mainThreadMs.p95": (counter("mainThreadMs", "p95"), None),
        "gcAllocInFrameKB.p50": (counter("gcAllocInFrameKB", "p50"), None),
        "drawCalls.p95": (counter("drawCalls", "p95"), None),
    }
    for stage in packets[0]["load"]["stages"]:
        name = stage["name"]
        getters["stage." + name] = (lambda p, n=name: next(
            (s["ms"] for s in p["load"]["stages"] if s["name"] == n and s["ms"] != "absent"), None), None)
    markers = []
    for packet in packets:
        for m in ((packet["markers"]["gameplayWindow"] or {}).get("bySelfPerFrame") or [])[:6]:
            if m["marker"] not in markers:
                markers.append(m["marker"])
    for name in markers:
        getters["marker." + name] = (lambda p, n=name: next(
            (m["msPerFrame"] for m in ((p["markers"]["gameplayWindow"] or {}).get("bySelfPerFrame") or [])
             if m["marker"] == n), None), None)
    return getters


def judge(deltas, baseline, noise):
    if not deltas:
        return "missing"
    mean = sum(deltas) / len(deltas)
    median = sorted(deltas)[len(deltas) // 2] if len(deltas) % 2 else sum(sorted(deltas)[len(deltas) // 2 - 1:len(deltas) // 2 + 1]) / 2
    floor = noise if noise is not None else abs(baseline or 0) * RELATIVE_NOISE
    if abs(mean) < floor:
        return "noise"
    if abs(median) < floor:
        return "outlier-driven (one pair carries the mean)"
    same_sign = all(d > 0 for d in deltas) or all(d < 0 for d in deltas)
    if not same_sign:
        return "inconsistent"
    return "consistent" if len(deltas) >= 2 else "single-pair (unconfirmed)"


def compare(a_packets, b_packets):
    tagged = [("A", p) for p in a_packets] + [("B", p) for p in b_packets]
    tagged.sort(key=lambda t: armed(t[1]))
    order = "".join(t[0] for t in tagged)
    interleaved = all(order[i] != order[i + 1] for i in range(len(order) - 1))
    problems = []
    if not interleaved:
        problems.append("NOT INTERLEAVED (time order {}): a sequential comparison measures the editor's drift, not the change.".format(order))
    if len(a_packets) != len(b_packets):
        problems.append("Unequal run counts: A={} B={}.".format(len(a_packets), len(b_packets)))
    for key in ("settleSeconds", "perfTrace", "deepProfile", "leaveInPlayMode", "unCapFrameRate"):
        values = {}
        for _, p in tagged:
            values.setdefault(str(p["run"].get(key)), []).append(p["run"]["runId"])
        if len(values) > 1:
            problems.append("{} differs between runs ({}): windows are not comparable.".format(
                key, "; ".join("{}: {}".format(v, ", ".join(ids)) for v, ids in sorted(values.items()))))
    for _, p in tagged:
        if p["run"]["warmup"].get("firstRunOfEditorSession"):
            problems.append("{} is the first run of an editor session (warm-up): discard it.".format(p["run"]["runId"]))
        if p["run"].get("outcome") != "joined+settled":
            problems.append("{} outcome={}.".format(p["run"]["runId"], p["run"].get("outcome")))

    # Pairs follow the time order: each adjacent (A,B) or (B,A) couple is one pair.
    pairs = []
    for i in range(0, len(tagged) - 1, 2):
        first, second = tagged[i], tagged[i + 1]
        if first[0] == second[0]:
            continue
        a = first[1] if first[0] == "A" else second[1]
        b = second[1] if first[0] == "A" else first[1]
        pairs.append((a, b))
    if not interleaved:
        # Still show the deltas, paired by the order given, but they are already marked untrustworthy.
        pairs = list(zip(a_packets, b_packets))

    control = []
    for a, b in pairs:
        ca, cb = a["driftControl"]["settleMsPerFrame"], b["driftControl"]["settleMsPerFrame"]
        drift = round((cb - ca) / ca, 4) if ca and cb else None
        control.append({"a": a["run"]["runId"], "b": b["run"]["runId"], "aMs": ca, "bMs": cb, "drift": drift})
        if drift is None:
            problems.append("Pair {}/{}: control marker missing, drift unchecked.".format(a["run"]["runId"], b["run"]["runId"]))
        elif abs(drift) > CONTROL_TOLERANCE:
            problems.append("Pair {}/{}: control marker moved {:+.1%} - the windows drifted.".format(
                a["run"]["runId"], b["run"]["runId"], drift))

    metrics = []
    for name, (getter, noise) in metric_getters(a_packets + b_packets).items():
        deltas, base = [], []
        for a, b in pairs:
            va, vb = getter(a), getter(b)
            if isinstance(va, (int, float)) and isinstance(vb, (int, float)):
                deltas.append(round(vb - va, 3))
                base.append(va)
        if not deltas:
            continue
        mean_base = sum(base) / len(base)
        mean_delta = sum(deltas) / len(deltas)
        metrics.append({"metric": name, "meanA": round(mean_base, 3), "deltaBminusA": deltas,
                        "meanDelta": round(mean_delta, 3),
                        "meanPct": round(mean_delta / mean_base, 4) if mean_base else None,
                        "verdict": judge(deltas, mean_base, noise)})

    return {"compareVersion": 1, "order": order, "interleaved": interleaved, "pairs": len(pairs),
            "runsA": [p["run"]["runId"] for p in a_packets], "runsB": [p["run"]["runId"] for p in b_packets],
            "trustworthy": not problems, "problems": problems, "driftControl": control, "metrics": metrics}


def render_markdown(result):
    lines = ["# Unity diagnostics: compare A vs B",
             "",
             "A: " + ", ".join(result["runsA"]),
             "B: " + ", ".join(result["runsB"]),
             "time order {} interleaved={} pairs={} trustworthy={}".format(
                 result["order"], result["interleaved"], result["pairs"], result["trustworthy"]), ""]
    if result["problems"]:
        lines.append("## Problems (fix these before believing any delta)")
        lines += ["- " + p for p in result["problems"]]
        lines.append("")
    lines.append("## Metrics (B - A per pair)")
    for m in result["metrics"]:
        pct = "{:+.1%}".format(m["meanPct"]) if m["meanPct"] is not None else "n/a"
        lines.append("- {}: A={} delta={} ({}) {}".format(m["metric"], m["meanA"], m["deltaBminusA"], pct, m["verdict"]))
    return "\n".join(lines) + "\n"
