"""Live sources for the diagnostics packet: the unity CLI, Editor.log, build and probe artifacts.

Every Unity contact is a short CLI call (status, console, console_status, a queue) or a script the
repo already owns (Run-UnityJob.ps1, Wait-PlayTestRun.ps1). Nothing here runs real work on the
Editor main thread (AGENTS.md section 9): bulk work is queued, and results are read from files.

When the Editor is not running every live section degrades to {"available": false, "reason": ...};
the run-artifact half of the packet does not need Unity at all.
"""

import json
import os
import re
import subprocess
import tempfile
import time
from datetime import datetime, timezone

from unity_diag_parse import key_values, read_text

UNITY_EXE = os.path.join(os.environ.get("LOCALAPPDATA", ""), "Unity", "bin", "unity.exe")
EDITOR_LOG_DIR = os.path.join(os.environ.get("LOCALAPPDATA", ""), "Unity", "Editor")
TRANSIENT_RE = re.compile(r"Network error|Cannot connect|Connection refused|actively refused|"
                          r"No Pipeline instance|An error occurred while sending the request")
LOG_PROBLEM_RE = re.compile(r"Exception|error CS\d{4}|\bError\b|Assertion failed|Crash!!!|"
                            r"Shader error|NullReference", re.IGNORECASE)
STACK_LINE_RE = re.compile(r"^\s*(at |UnityEngine\.|UnityEditor\.|System\.|\(Filename:)|\(at Assets/")


def run_captured(args, timeout_sec):
    """Run a child with stdout/stderr redirected to FILES, never pipes.

    The unity CLI starts a resident auth broker that inherits an inheritable stdout handle; a pipe
    capture then waits for the broker too (measured >5 min, see Run-UnityJob.ps1). Waiting on the
    direct child and reading files afterwards is bounded.
    """
    out_fd, out_path = tempfile.mkstemp(suffix=".out")
    err_fd, err_path = tempfile.mkstemp(suffix=".err")
    try:
        with os.fdopen(out_fd, "wb") as out_file, os.fdopen(err_fd, "wb") as err_file:
            proc = subprocess.Popen(args, stdout=out_file, stderr=err_file, stdin=subprocess.DEVNULL)
            try:
                code = proc.wait(timeout=timeout_sec)
            except subprocess.TimeoutExpired:
                proc.kill()  # our own child only - never anything found by name
                proc.wait()
                code = -1
        with open(out_path, encoding="utf-8", errors="replace") as handle:
            stdout = handle.read()
        with open(err_path, encoding="utf-8", errors="replace") as handle:
            stderr = handle.read()
        return code, stdout, stderr
    finally:
        for path in (out_path, err_path):
            try:
                os.remove(path)
            except OSError:
                pass


def unity(args, project, timeout_sec=30, retries=3):
    """One unity CLI call, JSON out. Retries only connection-shaped failures (domain reloads)."""
    if not os.path.exists(UNITY_EXE):
        return None, "unity CLI not found at " + UNITY_EXE
    # The command's own flags go after '--', where the CLI cannot swallow a same-named one.
    split = args.index("--") if "--" in args else len(args)
    full = ([UNITY_EXE] + args[:split] +
            ["--project-path", project, "--format", "json", "--no-banner", "--no-pager"] + args[split:])
    for attempt in range(retries):
        code, stdout, stderr = run_captured(full, timeout_sec)
        if not TRANSIENT_RE.search(stdout + stderr) or attempt == retries - 1:
            break
        time.sleep(3)
    try:
        return json.loads(stdout), None
    except ValueError:
        return None, "unity exit {}: {}".format(code, (stdout + stderr).strip()[:200])


def unavailable(reason):
    return {"available": False, "reason": reason}


# --------------------------------------------------------------------------- editor state

def editor_status(project):
    data, error = unity(["status"], project, timeout_sec=20, retries=1)
    if data is None:
        return unavailable(error)
    if not data.get("success"):
        errors = data.get("errors") or [{}]
        return unavailable(errors[0].get("code", "status failed"))
    instances = (data.get("data") or {}).get("instances") or []
    slim = []
    for inst in instances[:3]:
        slim.append({k: inst.get(k) for k in ("projectPath", "version", "pid", "isPlaying", "isCompiling", "state")
                     if inst.get(k) is not None})
    return {"available": True, "instances": slim}


def editor_started_utc(project):
    """Creation time of the Unity.exe whose command line names this project. Read-only."""
    script = ("Get-CimInstance Win32_Process -Filter \"Name='Unity.exe'\" | "
              "Where-Object { $_.CommandLine -like '*" + project.replace("'", "") + "*' } | "
              "ForEach-Object { $_.CreationDate.ToUniversalTime().ToString('o') }")
    code, stdout, _ = run_captured(["powershell", "-NoProfile", "-Command", script], 30)
    stamps = [line.strip() for line in stdout.splitlines() if line.strip()]
    if code != 0 or not stamps:
        return None
    try:
        return max(datetime.fromisoformat(s[:26]).replace(tzinfo=timezone.utc) for s in stamps)
    except ValueError:
        return None


def console_since_cursor(project, cursor_file, tail=200):
    """Warnings/errors logged since OUR cursor. Run-UnityJob.ps1 keeps its own cursor; this one is
    separate so a diagnostics pass never steals lines from an agent loop."""
    cursor = (read_text(cursor_file) or "0").strip() or "0"
    data, error = unity(["command", "console", "--", "--since", cursor, "--tail", str(tail), "--level", "warn"],
                        project, timeout_sec=30)
    if data is None or not data.get("success"):
        return unavailable(error or "console command failed")
    result = (data.get("data") or {}).get("result") or {}
    folded = {}
    for entry in result.get("entries") or []:
        first = (str(entry.get("message", "")).splitlines() or [""])[0][:180]
        key = (str(entry.get("level", "")), first)
        folded[key] = folded.get(key, 0) + 1
    new_cursor = str(result.get("cursor") or cursor)
    with open(cursor_file, "w", encoding="ascii") as handle:
        handle.write(new_cursor)
    status, _ = unity(["command", "console_status"], project, timeout_sec=20)
    truth = (((status or {}).get("data") or {}).get("result") or {}).get("groundTruth") or {}
    ranked = sorted(folded.items(), key=lambda kv: (kv[0][0] != "error", -kv[1]))
    return {"available": True, "cursorFrom": cursor, "cursorTo": new_cursor,
            "reset": bool(result.get("reset")), "dropped": bool(result.get("dropped")),
            "entries": len(result.get("entries") or []), "compilationFailed": truth.get("compilationFailed"),
            "top": [{"level": k[0], "count": n, "text": k[1]} for k, n in ranked[:12]]}


# --------------------------------------------------------------------------- Editor.log

def editor_log_problems(run_id=None, max_bytes=8 * 1024 * 1024):
    """Fold error-shaped lines from the Editor.log slice covering a run (or the log's tail)."""
    for name in ("Editor.log", "Editor-prev.log"):
        path = os.path.join(EDITOR_LOG_DIR, name)
        try:
            with open(path, "rb") as handle:
                data = handle.read()
        except OSError:
            continue
        if run_id:
            start = data.find(run_id.encode("ascii"))
            if start < 0:
                continue
            chunk = data[start:start + max_bytes]
            scope = "{} from first mention of {}".format(name, run_id)
        else:
            chunk = data[-2 * 1024 * 1024:]
            scope = "last 2 MB of " + name
        return dict(scope=scope, **fold_log(chunk.decode("utf-8", errors="replace")))
    if run_id:
        return unavailable("run not in Editor.log or Editor-prev.log (rotated by later editor launches)")
    return unavailable("no Editor.log at " + EDITOR_LOG_DIR)


def fold_log(text):
    folded, problem_lines = {}, 0
    for line in text.splitlines():
        if not LOG_PROBLEM_RE.search(line) or STACK_LINE_RE.search(line):
            continue
        problem_lines += 1
        shape = re.sub(r"\d+", "#", line.strip())[:160]
        folded[shape] = folded.get(shape, 0) + 1
    ranked = sorted(folded.items(), key=lambda kv: -kv[1])
    return {"available": True, "problemLines": problem_lines, "distinct": len(folded),
            "top": [{"count": n, "shape": s} for s, n in ranked[:10]]}


# --------------------------------------------------------------------------- build + job + probes

def build_report(project):
    path = os.path.join(project, "artifacts", "build", "last-build.txt")
    kv = key_values(read_text(path))
    if not kv:
        return unavailable("no artifacts/build/last-build.txt")
    keep = ("buildId", "result", "buildSeconds", "totalSizeMB", "totalErrors", "totalWarnings", "buildOptions")
    report = {k: kv.get(k) for k in keep if k in kv}
    report["available"] = True
    report["note"] = "~20 EasyRoads/UMA shader errors are pre-existing; compare totalErrors with the previous build, not zero"
    return report


def last_job(project):
    text = read_text(os.path.join(project, "artifacts", "jobs", "last-job.txt"))
    if not text:
        return unavailable("no artifacts/jobs/last-job.txt")
    kv = key_values(text)
    errors = [line.strip()[:180] for line in text.splitlines() if re.match(r"^\s*\[?(Error|Exception)", line)]
    return {"available": True, "job": kv.get("job"), "running": kv.get("running"), "ok": kv.get("ok"),
            "error": (kv.get("error") or "")[:200], "finishedUtc": kv.get("finishedUtc"), "errorLines": errors[:5]}


def probes(project, queued=None):
    root = os.path.join(project, "artifacts", "probes")
    if not os.path.isdir(root):
        return unavailable("no artifacts/probes")
    files = sorted((os.path.join(root, f) for f in os.listdir(root) if f.endswith(".txt")),
                   key=os.path.getmtime, reverse=True)
    recent = [{"probe": os.path.basename(f)[:-4],
               "modifiedUtc": datetime.fromtimestamp(os.path.getmtime(f), timezone.utc).isoformat()[:19]}
              for f in files[:5]]
    out = {"available": True, "recent": recent}
    if queued:
        out["queued"] = queued
        text = read_text(os.path.join(root, queued["probe"] + ".txt")) or ""
        out["output"] = [line[:200] for line in text.splitlines() if line.strip()][:40]
    return out


def queue_probe(project, name, out_dir, timeout_sec):
    """Queue a registered WorldProbeCatalog probe through Run-UnityJob.ps1 and wait on its file."""
    if not re.match(r"^[\w.-]+$", name):
        raise ValueError("probe name must be a plain identifier: " + name)
    eval_file = os.path.join(out_dir, "queue-probe.cs")
    with open(eval_file, "w", encoding="utf-8") as handle:
        handle.write('return Zombera.Editor.WorldProbeRunner.QueueProbe("{}");\n'.format(name))
    script = os.path.join(project, "scripts", "Run-UnityJob.ps1")
    code, stdout, _ = run_captured(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script,
                                    "-EvalFile", eval_file, "-TimeoutSeconds", str(timeout_sec)], timeout_sec + 60)
    return {"probe": name, "runUnityJobExit": code, "tail": stdout.strip().splitlines()[-6:]}


# --------------------------------------------------------------------------- arming a run

def arm_and_wait(project, mode, timeout_sec):
    """Arm a PlayTestHarness run through the CLI, then block on the FILESYSTEM until it completes."""
    job_file = os.path.join(project, "artifacts", "jobs", "last-job.txt")
    before = key_values(read_text(job_file)).get("runId")
    data, error = unity(["command", "zombera_playtest_arm", "--", "--mode", mode], project, timeout_sec=60)
    # Entering play mode drops the listener, so an error here can follow a successful arm.
    run_id, deadline = None, time.time() + 90
    while time.time() < deadline:
        run_id = key_values(read_text(job_file)).get("runId")
        if run_id and run_id != before:
            break
        time.sleep(1)
    if not run_id or run_id == before:
        reply = json.dumps(data)[:300] if data else error
        raise RuntimeError("arm did not record a new runId in last-job.txt; CLI said: {}".format(reply))
    script = os.path.join(project, "scripts", "Wait-PlayTestRun.ps1")
    code, stdout, _ = run_captured(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script,
                                    "-RunId", run_id, "-TimeoutSeconds", str(timeout_sec)], timeout_sec + 60)
    if code != 0:
        raise RuntimeError("Wait-PlayTestRun.ps1 exited {} for {}: {}".format(code, run_id, stdout.strip()[-300:]))
    return run_id
