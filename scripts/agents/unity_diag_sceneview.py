"""Edit-mode Scene View source for the diagnostics packet ("the World scene is laggy in the Scene View").

Three steps, none of which does real work inside a tool call (AGENTS.md section 9):
  1. census   - `unity command run_script` on scripts/agents/unity_diag_sceneview.cs (one pass per
                component type, timed; ~20 ms on a small scene, seconds on the full world);
  2. capture  - the same file's StartCapture() turns on EDITOR profiling, forces every Scene View to
                repaint each editor tick for 8 s, and returns at once; we wait on the FILE it writes
                (artifacts/unity-diag/sceneview-capture.txt), never on Unity;
  3. dump     - the existing queued job PlayTestProfilerDump.DumpResidentFocus("SceneView") turns the
                resident frames into artifacts/playtest/<stamp>-resident/profile-tree.txt, run
                through scripts/Run-UnityJob.ps1; then ClearFrames() drops the ~GB of resident frames.
"""

import json
import os
import re
import time

from unity_diag_live import run_captured, unity
from unity_diag_parse import key_values, read_text, short_marker

CS_FILE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "unity_diag_sceneview.cs")
FRAME_RE = re.compile(r"^\s*frame (\d+)\s+([\d.]+)ms\s+gpu=([\d.]+)ms")
BLOCK_RE = re.compile(r"^=== frame (\d+)\s+totalMs=([\d.]+)\s+gpuMs=([\d.]+)")
SELF_ROW_RE = re.compile(r"^\s*([\d.]+)\s+([\d.]+)\s+(\d+)\s+(\d+)\s+(\S.*?)\s*$")


def run_entry(project, entry, timeout_sec=120):
    data, error = unity(["command", "run_script", "--", "--file", CS_FILE, "--entry", entry], project, timeout_sec)
    result = (((data or {}).get("data") or {}).get("result")) or {}
    if not result.get("success"):
        diags = result.get("diagnostics") or []
        detail = diags[:2] or result.get("errorDetails") or result.get("error") or error or result.get("message")
        raise RuntimeError("run_script {} failed: {}".format(entry, detail))
    return result.get("result"), result.get("executeMs")


def census(project):
    text, execute_ms = run_entry(project, "UnityDiagSceneView.Census", 180)
    data = json.loads(text)
    data["executeMs"] = execute_ms
    return data


def capture(project, out_root, wait_sec=60):
    path = os.path.join(out_root, "sceneview-capture.txt")
    reply, _ = run_entry(project, "UnityDiagSceneView.StartCapture")
    if not str(reply).startswith("CAPTURING"):
        raise RuntimeError("capture refused: " + str(reply))
    deadline = time.time() + wait_sec
    while time.time() < deadline:
        kv = key_values(read_text(path))
        if kv.get("completeUtc"):
            return {k: (float(v) if re.match(r"^-?[\d.]+$", v) else v) for k, v in kv.items()}
        time.sleep(1)
    raise RuntimeError("capture never wrote {} (a domain reload kills the update hook)".format(path))


def dump(project, out_dir, focus, timeout_sec=300):
    eval_file = os.path.join(out_dir, "queue-dump.cs")
    with open(eval_file, "w", encoding="utf-8") as handle:
        handle.write('return Zombera.Editor.PlayTest.PlayTestProfilerDump.DumpResidentFocus("{}");\n'.format(focus))
    script = os.path.join(project, "scripts", "Run-UnityJob.ps1")
    code, stdout, _ = run_captured(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script,
                                    "-EvalFile", eval_file, "-TimeoutSeconds", str(timeout_sec)], timeout_sec + 60)
    match = re.search(r"-> (\S*profile-tree\.txt)", stdout)
    if code != 0 or not match:
        raise RuntimeError("profile dump failed (Run-UnityJob exit {}): {}".format(code, stdout.strip()[-400:]))
    path = match.group(1)
    return path if os.path.isabs(path) else os.path.join(project, path)


def parse_profile_tree(text, frames_detail=3, rows=10):
    kv = key_values(text)
    slowest = []
    blocks, current = [], None
    in_self = False
    for line in text.splitlines():
        match = FRAME_RE.match(line)
        if match and current is None:
            slowest.append({"frame": int(match.group(1)), "ms": float(match.group(2)), "gpuMs": float(match.group(3))})
            continue
        match = BLOCK_RE.match(line)
        if match:
            current = {"frame": int(match.group(1)), "ms": float(match.group(2)), "gpuMs": float(match.group(3)),
                       "topSelf": [], "focus": None}
            blocks.append(current)
            in_self = False
            continue
        if current is None:
            continue
        if line.startswith("==="):
            current = None
            continue
        if "focusPath=" in line and current["focus"] is None:
            current["focus"] = short_marker(line.split("focusPath=", 1)[1].split("/")[-1])
        if "--- top" in line and "by self time" in line:
            in_self = True
            continue
        row = SELF_ROW_RE.match(line) if in_self else None
        if row and len(current["topSelf"]) < rows:
            current["topSelf"].append({"marker": short_marker(row.group(5)), "selfMs": float(row.group(1)),
                                       "calls": int(row.group(3))})
        elif in_self and line.strip().startswith("---"):
            in_self = False
    detailed = [b for b in blocks if b["topSelf"]][:frames_detail]
    return {"framesInCapture": int(kv.get("framesInCapture", "0") or 0), "partial": kv.get("partial"),
            "focus": kv.get("focus"), "slowestFrames": slowest[:10], "slowFrameBreakdown": detailed}


def slim_census(c):
    keep = ("activeScene", "scenes", "sceneViews", "renderers", "terrains", "lights", "lodGroups", "colliders",
            "meshColliders", "particleSystems", "reflectionProbes", "canvases", "transforms", "behaviours",
            "selection", "editorWindows", "censusMs")
    out = {k: c.get(k) for k in keep}
    for view in out.get("sceneViews") or []:
        state = view.pop("state", {}) or {}
        # The state object repeats each flag as a property; keep one spelling of the ones that cost frames.
        view["state"] = {k: state.get(k) for k in ("fxEnabled", "alwaysRefresh", "showFog", "showSkybox",
                                                   "showImageEffects", "showParticleSystems", "showClouds")}
    return out


def sceneview_caveats(c, cap):
    out = []
    names = [s["name"] for s in c.get("scenes") or []]
    if not any("World" in n for n in names):
        out.append("The World scene is NOT open (open: {}): this census does not describe the laggy scene.".format(", ".join(names)))
    if c.get("isPlaying"):
        out.append("The editor is in play mode: this is not an edit-mode Scene View measurement.")
    if cap:
        out.append("Capture forced SceneView.RepaintAll every editor tick for 8 s: tick intervals are the Scene View's own frame cost plus the editor loop.")
        out.append("Editor profiling (profileEditor) adds overhead: compare tick intervals between captures, not against a player.")
    out.append("Scene View cost is editor-only; the shipped game is measured with the development-build `player` command.")
    return out


def render_markdown(packet):
    c, lines = packet["census"], ["# Unity diagnostics: Scene View (edit mode)", ""]
    lines.append("scenes: " + ", ".join("{} (roots {}{})".format(s["name"], s["roots"], ", dirty" if s["dirty"] else "")
                                        for s in c["scenes"]) + " | census {} ms".format(c.get("censusMs")))
    for v in c["sceneViews"]:
        lines.append("sceneView {} drawMode={} lighting={} gizmos={} farClip={} occlusionCulling={} state={}".format(
            v["pixels"], v["drawMode"], v["sceneLighting"], v["drawGizmos"], v["farClip"], v["occlusionCulling"], v["state"]))
    lines.append("renderers {} | terrains {} | lights {} | LODGroups {} colliders {} transforms {}".format(
        json.dumps(c["renderers"]), json.dumps(c["terrains"]), json.dumps(c["lights"]), c["lodGroups"], c["colliders"], c["transforms"]))
    b = c["behaviours"]
    lines.append("behaviours enabled={} types={}".format(b["enabled"], b["distinctTypes"]))
    lines.append("edit-mode [ExecuteAlways] types: " + json.dumps(b["executeInEditMode"]))
    lines.append("OnDrawGizmos types: " + json.dumps(b["onDrawGizmos"]))
    lines.append("selection: " + json.dumps(c["selection"]))
    cap, prof = packet.get("capture"), packet.get("profile")
    if cap:
        lines += ["", "## Capture (forced repaint)", "editor ticks={} median {} ms p95 {} ms max {} ms, >50ms {} >100ms {}".format(
            int(cap.get("ticks", 0)), cap.get("tickMedianMs"), cap.get("tickP95Ms"), cap.get("tickMaxMs"),
            int(cap.get("ticksOver50ms", 0)), int(cap.get("ticksOver100ms", 0)))]
    if prof:
        lines.append("profiler frames={} slowest: {}".format(prof["framesInCapture"], ", ".join(
            "{}ms(gpu {})".format(f["ms"], f["gpuMs"]) for f in prof["slowestFrames"][:6])))
        for block in prof["slowFrameBreakdown"]:
            lines.append("- frame {} {} ms: ".format(block["frame"], block["ms"]) + "; ".join(
                "{} {}ms x{}".format(m["marker"], m["selfMs"], m["calls"]) for m in block["topSelf"][:6]))
    lines += ["", "## Caveats"] + ["- " + x for x in packet["caveats"]]
    return "\n".join(lines) + "\n"


def build_sceneview_packet(project, out_root, out_dir, do_capture, focus):
    c = census(project)
    packet = {"packetVersion": 1, "source": "edit-mode Scene View", "census": slim_census(c)}
    if do_capture:
        packet["capture"] = capture(project, out_root)
        tree = dump(project, out_dir, focus)
        packet["profile"] = parse_profile_tree(read_text(tree) or "")
        packet["profile"]["file"] = os.path.relpath(tree, project).replace("\\", "/")
        run_entry(project, "UnityDiagSceneView.ClearFrames")
    packet["caveats"] = sceneview_caveats(c, do_capture)
    return packet
