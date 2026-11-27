"""Development-build source for the diagnostics packet: build, run, and read the player's own report.

A built player is the authoritative place to profile (no EditorLoop, no Scene View, no Inspector cost).
The pieces already exist and are reused, not duplicated:
  * Zombera.Editor.Build.DevelopmentBuild.Queue()  - an EditorJobQueue job; we wait on
                                                     artifacts/jobs/last-job.txt and read last-build.txt;
  * scripts/Run-BuiltPlayer.ps1                    - launches through Explorer with -zomberaAutoStart
                                                     -zomberaRunSeconds=N; the player samples, logs
                                                     [BuildReport] lines and quits itself;
  * GameManager.CommandLine*.cs                    - writes those [BuildReport] lines; parsed here.
Each player run's log is archived under artifacts/unity-diag/player-<stamp>/, because the next run
deletes artifacts/build/player/player.log.
"""

import os
import re
import shutil
import time
from datetime import datetime

from unity_diag_live import run_captured, unity, unavailable
from unity_diag_parse import key_values, read_text, rnd

NUM_RE = re.compile(r"(\w+)=(-?[\d.]+)")
BUCKET_RE = re.compile(r"\[BuildReport\]\s+t=(\d+)-\d+s frames=(\d+).*?maxMs=([\d.]+)")
STAGE_RE = re.compile(r"Loading stage '([^']+)' completed in ([\d.]+)s")
PROBLEM_RE = re.compile(r"Exception|error CS\d{4}|NullReference|MissingReference|Shader error", re.IGNORECASE)


def numbers(line):
    return {k.strip(): float(v) for k, v in NUM_RE.findall(line)}


def report_lines(text):
    return [line.split("[BuildReport]", 1)[1].strip() for line in text.splitlines() if "[BuildReport]" in line]


def parse_player_log(text):
    """[BuildReport] lines -> a bounded dict. Missing lines stay None, so 'absent' is never read as zero."""
    out = {"reachedPlayingAtStartupSeconds": None, "loadShape": None, "display": None, "measurement": None,
           "window": None, "frameTiming": None, "bound": None, "gfxWaitForPresentMeanMs": None,
           "stallSummary": None, "renderCounters": None, "renderVisibility": None, "completed": False}
    for line in report_lines(text):
        head = line.split(" ", 1)[0]
        values = numbers(line)
        if head.startswith("reachedPlayingAtStartupSeconds"):
            out["reachedPlayingAtStartupSeconds"] = values.get("reachedPlayingAtStartupSeconds")
        elif head == "loadShape":
            out["loadShape"] = {k: values.get(k) for k in ("frames", "managedSeconds", "worstFrameMs")}
        elif head == "display":
            out["display"] = line.split(" - ", 1)[0][len("display "):]
        elif line.startswith("measurement window"):
            out["measurement"] = line.split(" - an uncapped", 1)[0][len("measurement window: "):][:200]
        elif head.startswith("windowSeconds"):
            out["window"] = {k: values.get(k) for k in ("windowSeconds", "frames", "meanFrameMs", "worstFrameMs", "meanFps")}
        elif head == "frameTiming":
            out["frameTiming"] = {k: values.get(k) for k in ("frames", "cpuMs", "gpuMs", "mainThreadMs",
                                                             "renderThreadMs", "mainThreadPresentWaitMs")}
        elif head.startswith("gfxWaitForPresentMeanMs"):
            out["gfxWaitForPresentMeanMs"] = values.get("gfxWaitForPresentMeanMs")
        elif head == "stallSummary":
            out["stallSummary"] = {k: values.get(k) for k in ("seconds", "secondsWithAStall", "maxMs")}
        elif head == "renderCounters":
            pairs = re.findall(r", ([A-Za-z ]+?)=(unavailable|[\d.]+)", line)
            out["renderCounters"] = {k.replace(" Count", ""): (float(v) if v != "unavailable" else "n/a") for k, v in pairs}
        elif head == "renderVisibility":
            out["renderVisibility"] = {k: values.get(k) for k in ("total", "enabled", "visible")}
        elif head == "quitting.":
            out["completed"] = True
    # Decided from the numbers with GameManager.DescribeFrameBound's own rule. Older builds printed a fixed
    # sentence containing "GPU-bound" whatever the numbers said, so the text cannot be trusted.
    timing = out["frameTiming"] or {}
    if timing.get("gpuMs") is not None and timing.get("cpuMs") is not None:
        gpu_bound = timing["gpuMs"] >= timing["cpuMs"] and (timing.get("mainThreadMs") or 0) < timing["gpuMs"]
        out["bound"] = "GPU" if gpu_bound else "CPU"
    buckets = [(float(m.group(3)), int(m.group(1)), int(m.group(2))) for m in BUCKET_RE.finditer(text)]
    buckets.sort(reverse=True)
    out["worstSeconds"] = ["t={}s frames={} max={:.0f}ms".format(t, n, ms) for ms, t, n in buckets[:5]]
    out["stages"] = [{"name": name, "s": float(sec)} for name, sec in STAGE_RE.findall(text)]
    out["problems"] = fold_problems(text)
    return out


def fold_problems(text, top=8):
    folded = {}
    for line in text.splitlines():
        if PROBLEM_RE.search(line) and " (at " not in line and not line.lstrip().startswith(("at ", "UnityEngine.", "(Filename")):
            shape = re.sub(r"\d+", "#", line.strip())[:160]
            folded[shape] = folded.get(shape, 0) + 1
    ranked = sorted(folded.items(), key=lambda kv: -kv[1])
    return {"distinct": len(folded), "top": [{"count": n, "shape": s} for s, n in ranked[:top]]}


# --------------------------------------------------------------------------- build + run

def queue_build(project, timeout_sec):
    """Queue DevelopmentBuild and wait on the FILESYSTEM for its job to finish."""
    job_file = os.path.join(project, "artifacts", "jobs", "last-job.txt")
    before = key_values(read_text(job_file)).get("startedUtc")
    data, error = unity(["command", "eval", "--", "--code", "return Zombera.Editor.Build.DevelopmentBuild.Queue();"],
                        project, timeout_sec=60)
    reply = str(((data or {}).get("data") or {}).get("result") or error)
    if "REFUSED" in reply:
        raise RuntimeError("build refused: " + reply[:300])
    deadline = time.time() + timeout_sec
    while time.time() < deadline:
        job = key_values(read_text(job_file))
        if job.get("job", "").startswith("build") and job.get("startedUtc") != before and job.get("running") == "false":
            break
        time.sleep(3)
    else:
        raise RuntimeError("build did not finish within {} s (see artifacts/jobs/last-job.txt)".format(timeout_sec))
    build = key_values(read_text(os.path.join(project, "artifacts", "build", "last-build.txt")))
    if build.get("result") != "Succeeded":
        errors = [line.strip()[:220] for line in (read_text(job_file) or "").splitlines() if "error CS" in line]
        raise RuntimeError("build result={} errors={}: {}".format(build.get("result"), build.get("totalErrors"),
                                                                    " | ".join(errors[:3])))
    return build


def run_player(project, run_seconds, profiler, probe, timeout_sec):
    script = os.path.join(project, "scripts", "Run-BuiltPlayer.ps1")
    build_dir = os.path.join(project, "artifacts", "build", "player")
    args = ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-BuildDir", build_dir,
            "-RunSeconds", str(run_seconds), "-TimeoutSeconds", str(timeout_sec)]
    if profiler:
        args.append("-ProfilerEnable")
    if probe:
        args += ["-Probe", probe]
    code, stdout, _ = run_captured(args, timeout_sec + 60)
    if code != 0:
        raise RuntimeError("Run-BuiltPlayer.ps1 exited {}: {}".format(code, stdout.strip()[-400:]))
    return os.path.join(build_dir, "player.log")


def archive_log(project, log_path, out_root):
    stamp = datetime.fromtimestamp(os.path.getmtime(log_path)).strftime("%Y%m%d-%H%M%S")
    out_dir = os.path.join(out_root, "player-" + stamp)
    os.makedirs(out_dir, exist_ok=True)
    archived = os.path.join(out_dir, "player.log")
    if os.path.abspath(archived) != os.path.abspath(log_path):
        shutil.copyfile(log_path, archived)
    return out_dir


def build_player_packet(project, log_path, options):
    text = read_text(log_path)
    if text is None:
        raise FileNotFoundError("no player log at " + log_path)
    report = parse_player_log(text)
    build = key_values(read_text(os.path.join(project, "artifacts", "build", "last-build.txt")))
    log_time = datetime.fromtimestamp(os.path.getmtime(log_path)).isoformat(timespec="seconds")
    packet = {"packetVersion": 1, "source": "development build player",
              "log": os.path.relpath(log_path, project).replace("\\", "/"), "logModified": log_time,
              "build": {k: build.get(k) for k in ("buildId", "result", "buildSeconds", "totalSizeMB", "totalErrors")},
              "options": options, "report": report}
    build_path = os.path.join(project, "artifacts", "build", "last-build.txt")
    if os.path.isfile(build_path) and os.path.getmtime(log_path) < os.path.getmtime(build_path):
        options = dict(options, logPredatesLastBuild=True)
        packet["options"] = options
    packet["caveats"] = player_caveats(report, options)
    return packet


def player_caveats(report, options):
    out = []
    if not report["completed"]:
        out.append("The player never logged '[BuildReport] quitting.': the run did not finish, numbers are partial.")
    if options.get("profiler"):
        out.append("-profiler-enable costs real frame time: read gpu/cpu RATIOS, not absolute meanFrameMs.")
    if options.get("probe"):
        out.append("Probe '{}' removed one GPU cost inside the window: compare against a clean run, not alone.".format(options["probe"]))
    if options.get("logPredatesLastBuild"):
        out.append("This log is OLDER than the last build attempt: it measures an earlier binary, and the build block describes a different build.")
    if options.get("firstRunOfBuild"):
        out.append("First run of a fresh build: the shader/driver cache was cold. Discard it as a baseline.")
    timing = report.get("frameTiming") or {}
    if timing.get("frames") is not None and timing["frames"] < 60:
        out.append("frameTiming averages only the last {} frames (FrameTimingManager buffer).".format(int(timing["frames"])))
    out.append("gpuMs only compares between runs at the same display resolution ({}).".format(report.get("display")))
    return out


def render_markdown(packet):
    r = packet["report"]
    lines = ["# Unity diagnostics: development build player",
             "", "log {} ({}) build {} result={}".format(packet["log"], packet["logModified"],
                                                          packet["build"].get("buildId"), packet["build"].get("result")),
             "options: " + ", ".join("{}={}".format(k, v) for k, v in packet["options"].items()),
             "", "## Load",
             "reachedPlayingAtStartupSeconds={} loadShape={}".format(r["reachedPlayingAtStartupSeconds"], r["loadShape"]),
             "stages: " + ", ".join("{} {}s".format(s["name"], s["s"]) for s in r["stages"]),
             "", "## Frame window (display {})".format(r["display"]),
             "window: {}".format(r["window"]),
             "frameTiming: {} -> {}-bound".format(r["frameTiming"], r["bound"]),
             "gfxWaitForPresentMeanMs={} stallSummary={}".format(r["gfxWaitForPresentMeanMs"], r["stallSummary"]),
             "renderCounters: {}".format(r["renderCounters"]),
             "renderVisibility: {}".format(r["renderVisibility"]),
             "worst seconds: " + "; ".join(r["worstSeconds"]),
             "measurement: {}".format(r["measurement"]),
             "", "## Problems ({} distinct)".format(r["problems"]["distinct"])]
    lines += ["- x{} {}".format(p["count"], p["shape"][:140]) for p in r["problems"]["top"][:5]]
    lines += ["", "## Caveats"] + ["- " + c for c in packet["caveats"]]
    return "\n".join(lines) + "\n"
