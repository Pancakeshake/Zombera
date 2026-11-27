"""Turn one PlayTestHarness run directory into the bounded sections of a diagnostics packet.

Reads only files the harness already writes under artifacts/playtest/<runId>/ (run.json,
profile-gameplay.txt, markers.txt, console.log, manifest.txt) plus the sibling run manifests used
for the warm-up flag. Nothing here talks to Unity.

Every profiler number leaves this module PER FRAME or PER CALL. A selfMsTotal is a sum over the
window, so two windows of different length are not comparable on totals (AGENTS.md section 9,
the settle-window trap); the totals are kept only as `framesRead` so the division can be checked.
"""

import json
import os
import re
from datetime import datetime, timezone

# Markers that only CONTAIN other work. Ranking them by GC tells you nothing ("PlayerLoop
# allocated everything"), so they are dropped from the GC table. They stay in the time table,
# where a self-time reading for them is still meaningful.
GC_CONTAINERS = {
    "Main Thread", "PlayerLoop", "GC.Alloc", "UpdateScene", "Update.ScriptRunBehaviourUpdate",
    "BehaviourUpdate", "Update.ScriptRunDelayedDynamicFrameRate", "CoroutinesDelayedCalls",
    "EditorLoop", "PreLateUpdate.ScriptRunBehaviourLateUpdate", "LateBehaviourUpdate",
}

# Markers that only exist in the editor; a built player does not pay them.
EDITOR_ONLY = ("EditorLoop", "Application.TickSceneTracker", "Inspector", "SceneView")

# Engine-internal, driven by the 144 active terrains: game code cannot move it, so a change in it
# between two runs is drift in the windows, not a result (AGENTS.md section 9).
DRIFT_CONTROL = "Terrain.UpdateSplatProperties"

COUNTER_KEYS = ("mainThreadMs", "renderThreadMs", "gcAllocInFrameBytes", "drawCalls", "batches",
                "setPassCalls", "triangles", "totalUsedMemoryMB", "gcReservedMemoryMB")

ROW_RE = re.compile(r"^\s*([\d.]+)\s+(\d+)\s+(\d+)\s+(\S.*?)\s*$")
LANE_RE = re.compile(r"^\s*([\d.]+)\s+([\d.]+)\s+([\d.]+)\s+([\d.]+)\s+([\d.]+)\s+(\d+)\s+(\S.*?)\s*$")
CONSOLE_RE = re.compile(r"^(\d+)ms (ERROR|EXCEPTION|ASSERT|WARN|WARNING) (.*)$")


def read_text(path):
    try:
        with open(path, encoding="utf-8-sig", errors="replace") as handle:
            return handle.read()
    except OSError:
        return None


def read_json(path):
    text = read_text(path)
    if text is None:
        return None
    try:
        return json.loads(text)
    except ValueError:
        return None


def key_values(text):
    """Collect key=value lines; the first occurrence of a key wins."""
    found = {}
    for line in (text or "").splitlines():
        match = re.match(r"^\s*([A-Za-z][\w.]*)=(.*)$", line)
        if match and match.group(1) not in found:
            found[match.group(1)] = match.group(2).strip()
    return found


def rnd(value, digits=2):
    if value is None:
        return None
    try:
        return round(float(value), digits)
    except (TypeError, ValueError):
        return None


def short_marker(name):
    """'Zombera.World.dll!Zombera.Characters::PlayerSpawner.Foo() [Coroutine: MoveNext] [Invoke]'
    becomes 'PlayerSpawner.Foo() [co]'. Engine markers pass through unchanged."""
    short = name.split("::", 1)[1] if "::" in name else name
    short = short.replace(" [Coroutine: MoveNext]", " [co]").replace(" [Invoke]", "")
    return short.strip()


def parse_utc(text):
    if not text:
        return None
    try:
        return datetime.fromisoformat(text.rstrip("Z")[:26]).replace(tzinfo=timezone.utc)
    except ValueError:
        return None


# --------------------------------------------------------------------------- profile-gameplay.txt

def parse_profile_gameplay(text):
    """The ProfilerDriver ranking over the join..runEnd window."""
    if not text:
        return None
    result = {"frameRange": None, "framesRead": None, "meanCpuMs": None, "meanGpuMs": None,
              "bySelf": [], "byGc": [], "verdictsWithheld": text.count("VERDICT: WITHHELD")}
    match = re.search(r"marker ranking over frames (\d+)\.\.(\d+)", text)
    if match:
        result["frameRange"] = [int(match.group(1)), int(match.group(2))]
    match = re.search(r"framesRead=(\d+)", text)
    if match:
        result["framesRead"] = int(match.group(1))
    match = re.search(r"meanCpuMs=([\d.]+)\s+meanGpuMs=([\d.]+)", text)
    if match:
        result["meanCpuMs"], result["meanGpuMs"] = float(match.group(1)), float(match.group(2))

    section = None
    for line in text.splitlines():
        if "top" in line and "by self time" in line:
            section = "bySelf"
            continue
        if "top" in line and "by GC allocated" in line:
            section = "byGc"
            continue
        if section is None:
            continue
        if "more markers below the cut" in line or line.startswith(("===", "###")):
            section = None
            continue
        row = ROW_RE.match(line)
        if row:
            result[section].append((float(row.group(1)), int(row.group(2)), int(row.group(3)),
                                    row.group(4)))
    return result


def marker_tables(profile, top_self, top_gc):
    """Per-frame and per-call rankings. Totals never leave this function."""
    if not profile or not profile.get("framesRead"):
        return None
    frames = profile["framesRead"]
    by_self = []
    for total, calls, _occ, name in profile["bySelf"][:top_self]:
        by_self.append({"marker": short_marker(name),
                        "msPerFrame": rnd(total / frames, 3),
                        "msPerCall": rnd(total / calls, 3) if calls else None,
                        "callsPerFrame": rnd(calls / frames, 1),
                        "editorOnly": any(tag in name for tag in EDITOR_ONLY) or None})
    by_gc = []
    for total, calls, _occ, name in profile["byGc"]:
        if name in GC_CONTAINERS:
            continue
        by_gc.append({"marker": short_marker(name),
                      "kbPerFrame": rnd(total / frames / 1024.0, 1),
                      "bytesPerCall": int(total / calls) if calls else None})
        if len(by_gc) >= top_gc:
            break
    control = None
    for total, _calls, _occ, name in profile["bySelf"]:
        if name == DRIFT_CONTROL:
            control = rnd(total / frames, 3)
    for item in by_self:
        if item["editorOnly"] is None:
            del item["editorOnly"]
    return {"window": {"frames": profile.get("frameRange"), "framesRead": frames,
                       "meanCpuMs": rnd(profile.get("meanCpuMs")),
                       "meanGpuMs": rnd(profile.get("meanGpuMs")),
                       "seriesVerdictsWithheld": profile.get("verdictsWithheld")},
            "bySelfPerFrame": by_self, "byGcPerFrame": by_gc, "controlMsPerFrame": control}


# --------------------------------------------------------------------------- markers.txt

def parse_marker_lanes(text):
    """ProfilerRecorder lanes over the settle window: msPerFrame is the comparable column."""
    if not text:
        return None
    lanes, in_table = [], False
    for line in text.splitlines():
        if "msPerFrame" in line and "marker" in line:
            in_table = True
            continue
        if not in_table:
            continue
        match = LANE_RE.match(line)
        if not match:
            if line.strip():
                in_table = False
            continue
        name = match.group(7)
        is_control = name.endswith("[control]")
        name = name.replace("[control]", "").strip()
        lanes.append({"marker": short_marker(name), "msPerFrame": rnd(match.group(1), 3),
                      "p95": rnd(match.group(4), 3), "control": is_control, "raw": name})
    kv = key_values(text)
    dead = len(re.findall(r"nonZeroFrames=0/", text))
    unresolved = text.count("->  <unresolved>")
    live = [lane for lane in lanes if lane["msPerFrame"]]
    control = next((lane["msPerFrame"] for lane in lanes if lane["raw"] == DRIFT_CONTROL), None)
    for lane in lanes:
        del lane["raw"]
        if not lane["control"]:
            del lane["control"]
    return {"framesSampled": int(kv["framesSampled"]) if kv.get("framesSampled", "").isdigit() else None,
            "lanesResolved": kv.get("lanesResolved"), "unresolvedLabels": unresolved,
            "deadLanes": dead, "lanes": live[:10], "controlMsPerFrame": control}


# --------------------------------------------------------------------------- run.json pieces

def phase(block, bucket_count):
    if not block:
        return None
    worst = []
    for bucket in block.get("buckets") or []:
        match = re.search(r"t=([\d-]+)s .*maxMs=([\d.]+)", bucket)
        if match:
            worst.append((float(match.group(2)), match.group(1)))
    worst.sort(reverse=True)
    return {"frames": block.get("frames"), "medianMs": rnd(block.get("medianMs")),
            "p95Ms": rnd(block.get("p95Ms")), "maxMs": rnd(block.get("maxMs")),
            "fpsMedian": rnd(block.get("fpsMedian")), "over50ms": block.get("framesOver50ms"),
            "over100ms": block.get("framesOver100ms"), "truncated": block.get("truncated"),
            "worstSeconds": ["t={}s max={:.0f}ms".format(t, ms) for ms, t in worst[:bucket_count]]}


def counters(items):
    out = {}
    for item in items or []:
        key = item.get("key")
        if key not in COUNTER_KEYS and not str(key).startswith("marker"):
            continue
        if not item.get("available"):
            out[key] = "n/a"
            continue
        scale = 1.0 / 1024.0 if key == "gcAllocInFrameBytes" else 1.0
        name = "gcAllocInFrameKB" if key == "gcAllocInFrameBytes" else key
        out[name] = {"p50": rnd(item.get("p50", 0) * scale, 1), "p95": rnd(item.get("p95", 0) * scale, 1),
                     "max": rnd(item.get("max", 0) * scale, 1)}
    return out


def stages(items):
    out = []
    for stage in items or []:
        entry = {"name": stage.get("name"), "ms": rnd(stage.get("ms"), 1) if stage.get("seen") else "absent"}
        if stage.get("timedOut"):
            entry["timedOut"] = True
        if stage.get("warning"):
            entry["warning"] = True
        out.append(entry)
    return out


def perf_scopes(items, top):
    ranked = sorted(items or [], key=lambda s: s.get("totalMs") or 0, reverse=True)
    out = []
    for scope in ranked[:top]:
        count = scope.get("count") or 0
        if not scope.get("totalMs"):
            continue
        out.append({"name": scope.get("name"), "count": count,
                    "msPerCall": rnd(scope["totalMs"] / count, 1) if count else None,
                    "maxMs": rnd(scope.get("maxMs"), 1), "loadTotalMs": rnd(scope.get("totalMs"), 1)})
    return out


def console_problems(run, console_log, top):
    """Warnings and errors from the run's console capture, folded by exact text."""
    totals = run.get("console") or {}
    folded = {}
    for line in (console_log or "").splitlines():
        match = CONSOLE_RE.match(line)
        if not match:
            continue
        level = "WARN" if match.group(2).startswith("WARN") else match.group(2)
        text = re.sub(r"\s+", " ", match.group(3)).strip()[:180]
        entry = folded.setdefault((level, text), {"level": level, "count": 0, "firstMs": int(match.group(1))})
        entry["count"] += 1
    severity = {"EXCEPTION": 0, "ERROR": 1, "ASSERT": 1, "WARN": 2}
    ranked = sorted(folded.items(), key=lambda kv: (severity.get(kv[0][0], 3), -kv[1]["count"]))
    return {"totals": {k: totals.get(k) for k in ("total", "warning", "error", "exception", "distinctExact")},
            "top": [dict(v, text=k[1]) for k, v in ranked[:top]]}


# --------------------------------------------------------------------------- warm-up flag

def editor_session_runs(playtest_root):
    """(armedUtc, offset, runId) for every run whose manifest records an Editor.log offset."""
    rows = []
    for name in os.listdir(playtest_root):
        manifest = key_values(read_text(os.path.join(playtest_root, name, "manifest.txt")))
        armed = parse_utc(manifest.get("armedUtc"))
        offset = manifest.get("editorLogOffsetBytes", "")
        if armed and offset.isdigit():
            rows.append((armed, int(offset), name))
    rows.sort()
    return rows


def warmup_flag(playtest_root, run_id, editor_started_utc=None):
    """Is this the first run of an editor session? AGENTS.md section 9: discard that run.

    Editor.log is rewritten from zero at every launch, so within one session the offset each run
    records only grows. A run whose offset is not above the previous run's is the first run of a
    new session. A known editor launch between the two runs settles it as well.
    """
    rows = editor_session_runs(playtest_root)
    index = next((i for i, row in enumerate(rows) if row[2] == run_id), None)
    if index is None:
        return {"firstRunOfEditorSession": None, "basis": "manifest has no editorLogOffsetBytes"}
    armed, offset, _ = rows[index]
    if index == 0:
        return {"firstRunOfEditorSession": True, "basis": "no earlier run on record"}
    prev_armed, prev_offset, prev_id = rows[index - 1]
    if editor_started_utc and prev_armed < editor_started_utc <= armed:
        return {"firstRunOfEditorSession": True, "basis": "editor launched after previous run " + prev_id}
    if offset <= prev_offset:
        return {"firstRunOfEditorSession": True,
                "basis": "Editor.log offset {} <= previous run {} at {} (log restarted)".format(offset, prev_id, prev_offset)}
    return {"firstRunOfEditorSession": False,
            "basis": "Editor.log offset grew from {} ({}) to {}".format(prev_offset, prev_id, offset)}
