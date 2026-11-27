"""Hand a diagnostics packet to DeepSeek through scripts/agents/Invoke-DeepSeek.ps1 and bring back a
bounded, machine-checked analysis.

The brief follows the deepseek-bridge skill: scope lock first, read-only stated outright, an exact
output shape, and a size cap. The answer is parsed as JSON and every number it cites is checked
against the packet text, so a figure DeepSeek invented is flagged instead of relayed as fact.
"""

import json
import os
import re

from unity_diag_live import run_captured

WRITE_TOOLS = {"edit", "write"}


def worktree_snapshot(project):
    code, stdout, _ = run_captured(["git", "-C", project, "status", "--porcelain"], 60)
    return set(stdout.splitlines()) if code == 0 else None


def written_by_tools(run_dir):
    """Paths passed to dsh's edit/write tools. The bridge's own filesWritten also counts READS
    (any tool input with a file_path), so it cannot answer "did a read-only brief write?"."""
    paths = []
    try:
        with open(os.path.join(run_dir, "events.ndjson"), encoding="utf-8", errors="replace") as handle:
            for line in handle:
                try:
                    event = json.loads(line)
                except ValueError:
                    continue
                if event.get("type") == "tool_call" and event.get("tool") in WRITE_TOOLS:
                    path = (event.get("input") or {}).get("file_path")
                    if path and path not in paths:
                        paths.append(path)
    except OSError:
        return None
    return paths

BRIEF_HEAD = """# Scope lock
Ignore earlier sessions, chats and memory. This is a READ-ONLY analysis task.
- You may READ files under A:\\Zombera: the run directory {sources}, docs/playtest-loop.md,
  AGENTS.md section 9, and source files under Assets/ if you need to check a hypothesis.
- You must NOT create, edit or delete any file, run Unity or the unity CLI, start a build or a
  play test, or kill any process. Read-only shell commands (rg, Get-Content) are fine.
- Reply with the single JSON object specified at the end, nothing else.

{context}"""

CONTEXTS = {
    "editor": """# Context
Zombera is a Unity 6 URP game measured in the EDITOR by PlayTestHarness. The packet below was
normalised from that run's artifacts. Rules you must respect:
- Profiler numbers are per frame or per call; never reason from window totals.
- The first run of an editor session is warm-up (shader/UMA caches); never treat it as a baseline.
- EditorLoop / Application.TickSceneTracker / Inspector costs are editor-only; a built player does not pay them.
- docs/playtest-loop.md records hypotheses already REFUTED by experiment. Read it before proposing
  an experiment, and do not propose one it already settled.
- A comparison is only trustworthy as interleaved A,B,A,B pairs with equal settleSeconds, and the
  drift-control marker (Terrain.UpdateSplatProperties) agreeing within 5%.
""",
    "player": """# Context
Zombera is a Unity 6 URP game. This packet is a DEVELOPMENT BUILD player run (no editor cost),
launched by scripts/Run-BuiltPlayer.ps1 and parsed from the player's own [BuildReport] log lines
(GameManager.CommandLine*.cs). Rules you must respect:
- frameTiming averages only FrameTimingManager's last frames; window.meanFrameMs is the whole window.
- bound=GPU means gpuMs >= cpuMs and the main thread is not saturated; then CPU work cannot raise fps.
- -profiler-enable costs frame time: read ratios, not absolutes. gpuMs only compares at equal resolution.
- The first run of a fresh build has a cold shader/driver cache; it is not a baseline.
- docs/playtest-loop.md (the built-player section) records what is already measured and refuted;
  read it before proposing an experiment. Probes available: -Probe noscene|nosunshadow|nodetails.
""",
    "sceneview": """# Context
Zombera is a Unity 6 URP game. This packet describes the EDIT-MODE Scene View, which the user reports
as very laggy in the World scene: a census of what the Scene View draws and what runs in edit mode
([ExecuteAlways] types, OnDrawGizmos types, renderer/terrain/light counts, Scene View flags), plus,
when present, an 8 s capture with forced repaints (editor tick intervals) and the slowest profiler
frames' self-time markers. Rules you must respect:
- This is editor-only cost; it says nothing about the shipped game's frame rate.
- If the caveats say the World scene is not open, say so and do not diagnose the World scene.
- Prefer causes you can tie to a count or a marker in the packet; name the type or setting.
""",
}

BRIEF_TAIL = """
# Output
Return ONLY this JSON object - no prose before or after, no code fence:
{{"headline": "<one line, <=160 chars>",
 "findings": [{{"claim": "...", "evidence": "numbers copied exactly from the packet", "confidence": "high|medium|low"}}],
 "suspectedCauses": [{{"cause": "...", "where": "system, class or file", "evidence": "..."}}],
 "nextExperiment": {{"change": "...", "measure": "which packet metric", "expected": "...", "runPlan": "e.g. baseline A,B,A,B settleSeconds=5"}},
 "doNotTrust": ["numbers in this packet that should not be relied on, and why"]}}
Limits: findings <= {max_findings}, suspectedCauses <= 3, doNotTrust <= 3, every string <= 240 chars.
Cite numbers exactly as they appear in the packet. Do not report anything else.
"""


def write_brief(path, packet, kind, max_findings=5, context="editor"):
    sources = (packet.get("sources") or packet.get("log") or (packet.get("profile") or {}).get("file")
               or ", ".join(packet.get("runsA", []) + packet.get("runsB", [])) or "artifacts/unity-diag")
    body = BRIEF_HEAD.format(sources=sources, context=CONTEXTS[context])
    body += "\n# Packet ({})\n```json\n{}\n```\n".format(kind, json.dumps(packet, indent=1))
    body += BRIEF_TAIL.format(max_findings=max_findings)
    with open(path, "w", encoding="utf-8") as handle:
        handle.write(body)
    return len(body)


def extract_json(text):
    text = (text or "").strip()
    text = re.sub(r"^```(?:json)?\s*|\s*```$", "", text)
    start, end = text.find("{"), text.rfind("}")
    if start < 0 or end <= start:
        return None
    try:
        return json.loads(text[start:end + 1])
    except ValueError:
        return None


def ungrounded_numbers(analysis, packet):
    """Numbers DeepSeek cites (3+ significant chars) that never appear in the packet text."""
    haystack = json.dumps(packet)
    cited = set()
    for finding in analysis.get("findings") or []:
        cited.update(re.findall(r"\d+(?:\.\d+)?", str(finding.get("evidence", "")) + " " + str(finding.get("claim", ""))))
    missing = []
    for number in sorted(cited):
        digits = number.replace(".", "")
        if len(digits) < 3:
            continue
        stripped = number.rstrip("0").rstrip(".") if "." in number else number
        if number not in haystack and stripped not in haystack:
            missing.append(number)
    return missing[:12]


def analyze(project, packet, out_dir, kind, timeout_sec=420, permission="read-only", context="editor"):
    brief = os.path.join(out_dir, "brief.md")
    brief_chars = write_brief(brief, packet, kind, context=context)
    script = os.path.join(project, "scripts", "agents", "Invoke-DeepSeek.ps1")
    args = ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script,
            "-TaskFile", brief, "-WorkDir", project, "-Live", "-ResultJson", "-MaxFinalChars", "12000",
            "-TimeoutSec", str(timeout_sec), "-PermissionMode", permission]
    before = worktree_snapshot(project)
    code, stdout, stderr = run_captured(args, timeout_sec + 120)
    after = worktree_snapshot(project)
    record = None
    for line in reversed(stdout.strip().splitlines()):
        if line.startswith("{"):
            try:
                record = json.loads(line)
                break
            except ValueError:
                continue
    result = {"bridgeExit": code, "briefChars": brief_chars, "permission": permission}
    if record is None:
        result.update(ok=False, error="no ResultJson record from the bridge", stderrTail=stderr.strip()[-400:])
        return result
    final = record.get("final") or ""
    final_path = os.path.join(record.get("runDir") or "", "final.txt")
    if os.path.isfile(final_path):  # the record caps `final`; the run dir holds all of it
        with open(final_path, encoding="utf-8", errors="replace") as handle:
            final = handle.read()
    analysis = extract_json(final)
    result.update(ok=bool(record.get("ok")) and analysis is not None, elapsedSec=record.get("elapsedSec"),
                  toolCalls=record.get("toolCalls"), filesWritten=written_by_tools(record.get("runDir") or ""),
                  # git status lines that appeared during the run; the checkout is shared, so another
                  # session's edit can land here too - read it as "check these", not as proof.
                  worktreeChangedDuringRun=sorted(after - before)[:20] if before is not None and after is not None else None,
                  runDir=record.get("runDir"), errors=record.get("errors"))
    if analysis is None:
        result["error"] = "answer was not a JSON object"
        result["raw"] = final[:1500]
        return result
    result["analysis"] = analysis
    result["ungroundedNumbers"] = ungrounded_numbers(analysis, packet)
    return result


def render_markdown(result):
    lines = ["", "## DeepSeek analysis"]
    if not result.get("analysis"):
        lines.append("FAILED: {} (bridge exit {})".format(result.get("error"), result.get("bridgeExit")))
        if result.get("raw"):
            lines.append(result["raw"][:600])
        return "\n".join(lines) + "\n"
    a = result["analysis"]
    lines.append("**{}**".format(a.get("headline", "")))
    for f in a.get("findings") or []:
        lines.append("- [{}] {} -- {}".format(f.get("confidence"), f.get("claim"), f.get("evidence")))
    if a.get("suspectedCauses"):
        lines.append("Suspected causes:")
        lines += ["- {} ({}): {}".format(c.get("cause"), c.get("where"), c.get("evidence")) for c in a["suspectedCauses"]]
    nxt = a.get("nextExperiment") or {}
    if nxt:
        lines.append("Next experiment: {} | measure {} | expect {} | plan {}".format(
            nxt.get("change"), nxt.get("measure"), nxt.get("expected"), nxt.get("runPlan")))
    if a.get("doNotTrust"):
        lines.append("Do not trust: " + "; ".join(str(x) for x in a["doNotTrust"]))
    if result.get("ungroundedNumbers"):
        lines.append("Numbers cited that are not in the packet (from raw files DeepSeek read, or invented - "
                     "verify before relaying): " + ", ".join(result["ungroundedNumbers"]))
    if result.get("filesWritten"):
        lines.append("WARNING DeepSeek called edit/write on: " + ", ".join(result["filesWritten"]))
    if result.get("worktreeChangedDuringRun"):
        lines.append("git status changed during the run (shared checkout - may be another session): " +
                     "; ".join(result["worktreeChangedDuringRun"][:6]))
    lines.append("(deepseek {}s, {} tool calls, run {})".format(result.get("elapsedSec"), result.get("toolCalls"), result.get("runDir")))
    return "\n".join(lines) + "\n"
