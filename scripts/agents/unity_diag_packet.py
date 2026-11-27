"""Assemble one bounded diagnostics packet for a play-test run, and render its markdown summary.

The packet is what DeepSeek and Claude read instead of the raw artifacts. It is capped: a fixed
number of markers, messages and stages, and short strings, so its size does not grow with the run.
`caveats` carries the comparability rules from AGENTS.md section 9 as facts about THIS run, so a
reader cannot take a warm-up run or a deep-profiled timing at face value by accident.
"""

import os

import unity_diag_parse as parse

PACKET_VERSION = 1


def run_dir(project, run_id):
    return os.path.join(project, "artifacts", "playtest", run_id)


def latest_run_id(project):
    root = os.path.join(project, "artifacts", "playtest")
    named = (parse.read_text(os.path.join(root, "latest.txt")) or "").splitlines()
    if named and os.path.isfile(os.path.join(root, named[0].strip(), "run.json")):
        return named[0].strip()
    runs = [d for d in os.listdir(root) if os.path.isfile(os.path.join(root, d, "run.json"))]
    if not runs:
        raise FileNotFoundError("no play-test run with a run.json under " + root)
    return max(runs, key=lambda d: os.path.getmtime(os.path.join(root, d, "run.json")))


def build_run_packet(project, run_id, editor_started=None, top_markers=12, top_gc=8):
    directory = run_dir(project, run_id)
    run = parse.read_json(os.path.join(directory, "run.json"))
    if run is None:
        raise FileNotFoundError("missing or unreadable run.json in " + directory)
    options = run.get("options") or {}
    confounds = run.get("confounds") or {}
    profile = parse.parse_profile_gameplay(parse.read_text(os.path.join(directory, "profile-gameplay.txt")))
    lanes = parse.parse_marker_lanes(parse.read_text(os.path.join(directory, "markers.txt")))
    memory = run.get("memory") or {}
    census = run.get("census") or {}

    packet = {
        "packetVersion": PACKET_VERSION,
        "run": {
            "runId": run.get("runId"), "label": run.get("label"), "outcome": run.get("outcome"),
            "armedUtc": (run.get("timestamps") or {}).get("armedUtc"),
            "settleSeconds": options.get("settleSeconds"), "settleFrom": options.get("settleFrom"),
            "perfTrace": options.get("perfTrace"), "deepProfile": options.get("deepProfile"),
            "leaveInPlayMode": options.get("leaveInPlayMode"), "unCapFrameRate": options.get("unCapFrameRate"),
            "override": options.get("gameManagerOverride") or None,
            "warmup": parse.warmup_flag(os.path.dirname(directory), run_id, editor_started),
        },
        "confounds": {k: confounds.get(k) for k in ("sceneViews", "gameViews", "inspectorWindows", "profilerWindows",
                                                     "screenWidth", "screenHeight", "vSyncCount", "targetFrameRate",
                                                     "qualityName", "graphicsDevice")},
        "load": {
            "joinedMs": run.get("joinedMs"), "overlayHiddenMs": run.get("overlayHiddenMs"),
            "stages": parse.stages(run.get("stages")),
            "frames": parse.phase(run.get("loadPhase"), 5),
            "perfScopes": parse.perf_scopes(run.get("perfScopes"), 8),
        },
        "settle": {
            "frames": parse.phase(run.get("settlePhase"), 3),
            "counters": parse.counters(run.get("counters")),
        },
        "markers": {
            "gameplayWindow": parse.marker_tables(profile, top_markers, top_gc),
            "settleLanes": lanes,
        },
        "driftControl": {
            "marker": parse.DRIFT_CONTROL,
            "settleMsPerFrame": (lanes or {}).get("controlMsPerFrame"),
            "gameplayMsPerFrame": ((parse.marker_tables(profile, 0, 0) or {}).get("controlMsPerFrame")),
        },
        "memory": {
            "monoUsedMB": parse.rnd(memory.get("monoUsedMB"), 0),
            "totalAllocatedMB": parse.rnd(memory.get("totalAllocatedMB"), 0),
            "totalReservedMB": parse.rnd(memory.get("totalReservedMB"), 0),
        },
        "census": {k: census.get(k) for k in ("renderers", "visibleRenderers", "lodGroups", "colliders",
                                              "navMeshAgents", "terrains", "audioSources", "canvases")},
        "console": parse.console_problems(run, parse.read_text(os.path.join(directory, "console.log")), 8),
        "harnessErrors": [str(e)[:200] for e in (run.get("harnessErrors") or [])][:5],
        "sources": os.path.relpath(directory, project).replace("\\", "/"),
    }
    packet["caveats"] = caveats(packet, profile)
    return packet


def caveats(packet, profile):
    out = []
    run = packet["run"]
    warm = run["warmup"].get("firstRunOfEditorSession")
    if warm:
        out.append("FIRST RUN OF AN EDITOR SESSION: one-time warm-up (shaders, UMA atlas). Do not use as a baseline.")
    elif warm is None:
        out.append("Warm-up state unknown: " + run["warmup"].get("basis", ""))
    if run.get("outcome") != "joined+settled":
        out.append("Outcome is '{}', not joined+settled: stage and settle numbers are partial.".format(run.get("outcome")))
    if run.get("deepProfile"):
        out.append("deepProfile=True: every managed call is instrumented, so timings are inflated.")
    if run.get("perfTrace"):
        out.append("perfTrace=True: PerfTrace log lines add console cost to the load.")
    if run.get("leaveInPlayMode"):
        out.append("leaveInPlayMode=True: complete.txt may not exist yet; flags stay flipped until play mode ends.")
    if (packet["confounds"].get("sceneViews") or 0) > 0 or (packet["confounds"].get("inspectorWindows") or 0) > 0:
        out.append("Editor windows open (sceneViews/inspector): editor-only cost is in the frame; a built player does not pay it.")
    settle = (packet["settle"]["frames"] or {}).get("frames") or 0
    if settle < 30:
        out.append("Settle window has only {} frames: median/p95 are coarse.".format(settle))
    window = (packet["markers"]["gameplayWindow"] or {}).get("window") or {}
    if window.get("seriesVerdictsWithheld"):
        out.append("profile-gameplay withheld {} series verdicts (too few retained frames).".format(window["seriesVerdictsWithheld"]))
    if not packet["markers"]["gameplayWindow"]:
        out.append("No profile-gameplay.txt marker ranking for this run.")
    if packet["driftControl"]["settleMsPerFrame"] is None:
        out.append("Drift control marker not measured: cross-run comparisons cannot be checked for drift.")
    out.append("Compare per-frame/per-call only, interleave A/B, single-run joinedMs differences under ~1.5 s are noise.")
    return out


# --------------------------------------------------------------------------- markdown

def fmt(value, unit=""):
    if value is None or value == "n/a":
        return "n/a"
    return "{}{}".format(value, unit)


def counter_line(counters, key, unit):
    value = counters.get(key)
    if not isinstance(value, dict):
        return "{} n/a".format(key)
    return "{} p50 {}{} / p95 {}{}".format(key, value["p50"], unit, value["p95"], unit)


def render_markdown(packet):
    run, load, settle = packet["run"], packet["load"], packet["settle"]
    lines = ["# Unity diagnostics: {}".format(run["runId"]),
             "",
             "outcome={} settleSeconds={} perfTrace={} deepProfile={} firstRunOfEditorSession={}".format(
                 run["outcome"], run["settleSeconds"], run["perfTrace"], run["deepProfile"],
                 run["warmup"].get("firstRunOfEditorSession")),
             "",
             "## Load",
             "joinedMs={} overlayHiddenMs={}".format(load["joinedMs"], load["overlayHiddenMs"]),
             "stages: " + ", ".join("{} {}".format(s["name"], s["ms"]) for s in load["stages"])]
    frames = load["frames"] or {}
    lines.append("load frames: n={} median {} ms p95 {} ms max {} ms, >100ms {}".format(
        frames.get("frames"), frames.get("medianMs"), frames.get("p95Ms"), frames.get("maxMs"), frames.get("over100ms")))
    for scope in load["perfScopes"][:4]:
        lines.append("- scope {}: {} x {} ms/call (max {})".format(scope["name"], scope["count"], scope["msPerCall"], scope["maxMs"]))
    sframes, counters = settle["frames"] or {}, settle["counters"]
    lines += ["", "## Settle window",
              "frames n={} median {} ms p95 {} ms max {} ms, >50ms {} >100ms {}".format(
                  sframes.get("frames"), sframes.get("medianMs"), sframes.get("p95Ms"), sframes.get("maxMs"),
                  sframes.get("over50ms"), sframes.get("over100ms")),
              counter_line(counters, "mainThreadMs", " ms") + "; " + counter_line(counters, "gcAllocInFrameKB", " KB"),
              counter_line(counters, "drawCalls", "") + "; " + counter_line(counters, "setPassCalls", "")]
    gameplay = packet["markers"]["gameplayWindow"]
    if gameplay:
        win = gameplay["window"]
        lines += ["", "## Top markers (gameplay window frames {} , {} read; per frame)".format(win["frames"], win["framesRead"])]
        for m in gameplay["bySelfPerFrame"][:8]:
            lines.append("- {} ms/frame  {} ms/call  {}".format(m["msPerFrame"], m["msPerCall"], m["marker"]))
        lines.append("GC per frame: " + "; ".join("{} {} KB".format(m["marker"], m["kbPerFrame"]) for m in gameplay["byGcPerFrame"][:4]))
    drift = packet["driftControl"]
    lines += ["", "drift control {}: settle {} ms/frame, gameplay {} ms/frame".format(
        drift["marker"], fmt(drift["settleMsPerFrame"]), fmt(drift["gameplayMsPerFrame"]))]
    console = packet["console"]
    lines += ["", "## Console", "totals: " + ", ".join("{}={}".format(k, v) for k, v in console["totals"].items())]
    for message in console["top"][:5]:
        lines.append("- [{} x{}] {}".format(message["level"], message["count"], message["text"][:140]))
    lines += ["", "## Caveats"] + ["- " + c for c in packet["caveats"]]
    return "\n".join(lines) + "\n"
