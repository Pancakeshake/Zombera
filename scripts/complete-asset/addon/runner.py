"""The subprocess side: build the command, run it, tail its log, read the gates out of it.

Everything here is careful about one thing - the addon must never be able to report success that the driver
did not print. The verdict, the gate count and the failures are all PARSED from the driver's own output, so if
the log is missing a line the panel says so instead of guessing. `pipeline.py` already refuses to publish on a
failed gate; this file's job is to show that, not to reproduce the judgement.
"""

import os
import re
import shutil
import subprocess
import sys
import time

import bpy

from . import props

# A tick while a run is in flight. The log is small and the driver is minutes, so anything faster only burns
# the UI thread.
TICK_SECONDS = 0.6
TAIL_LINES = 16
_TAIL_BYTES = 24000

_proc = None
_handle = None
# Wall-clock start, kept as a Python float rather than in an ID property. A Blender `FloatProperty` is a C
# float (32-bit), and a Unix timestamp near 1.7e9 has a resolution of about 128 SECONDS in float32 - measured:
# a dry run that takes 0.1 s reported "finished in 0:22". Elapsed time is a small number and can live in a
# property; an absolute timestamp cannot.
_started_at = 0.0


def _settings():
    manager = getattr(bpy.context, "window_manager", None)
    return getattr(manager, "complete_asset", None)


# -------------------------------------------------------------------------------------------- environment
def resolve_python():
    """PATH first, then this Blender's own bundled CPython.

    `sys.executable` inside Blender is blender.exe, which is why this cannot just use it. The bundled
    interpreter is a real CPython and `pipeline.py` is stdlib-only, so it is a reliable second choice - and it
    is the one that works on a machine with no Python on PATH, which is the common case for an artist.
    """
    preference = props.prefs()
    if preference is not None and preference.python_exe:
        explicit = bpy.path.abspath(preference.python_exe)
        if os.path.isfile(explicit):
            return explicit
    for name in ("python", "python3"):
        found = shutil.which(name)
        if found:
            return found
    root = os.path.dirname(os.path.dirname(bpy.app.binary_path))
    for candidate in (os.path.join(root, "%d.%d" % bpy.app.version[:2], "python", "bin", "python.exe"),
                      os.path.join(root, "%d.%d" % bpy.app.version[:2], "python", "bin", "python")):
        if os.path.isfile(candidate):
            return candidate
    return ""


def published_builds():
    folder = os.path.join(props.repo_root(), "clothes-fit")
    found = []
    if os.path.isdir(folder):
        for name in os.listdir(folder):
            m = re.match(r"^build(\d+)\.blend$", name)
            if m:
                found.append(int(m.group(1)))
    return sorted(found)


def log_path():
    return os.path.join(props.repo_root(), "clothes-fit", "addon-run.log")


# -------------------------------------------------------------------------------------------- step evidence
def last_build_number():
    """The build the current log belongs to - parsed from the driver's own banner, so a partial run that never
    published still resolves to the folder its evidence went into."""
    match = re.search(r"COMPLETE ASSET PIPELINE\s+build\s+(\d+)", read_log())
    return int(match.group(1)) if match else 0


def step_root(number=None):
    number = number or last_build_number()
    if not number:
        return ""
    return os.path.join(props.repo_root(), "clothes-fit", "build%d" % number, "steps")


def _folders_in(root):
    found = []
    if root and os.path.isdir(root):
        for name in sorted(os.listdir(root)):
            path = os.path.join(root, name)
            if os.path.isdir(path) and "-" in name:
                found.append((name.split("-", 1)[1], path))
    return found


def _evidence_scan(number=None):
    """(folders, build number) for the newest thing that actually has step evidence.

    NOT just the current log's build: a dry run logs a build number and writes no folders, so trusting the log
    would show an empty panel right after the one thing a user does while checking a step. So the log's build
    is tried first and then every build directory, newest first, until folders are found.
    """
    found = _folders_in(step_root(number))
    if found:
        return found, (number or last_build_number())
    base = os.path.join(props.repo_root(), "clothes-fit")
    numbers = []
    if os.path.isdir(base):
        for name in os.listdir(base):
            match = re.match(r"^build(\d+)$", name)
            if match:
                numbers.append(int(match.group(1)))
    for candidate in sorted(numbers, reverse=True):
        found = _folders_in(os.path.join(base, "build%d" % candidate, "steps"))
        if found:
            return found, candidate
    return [], 0


def step_folders(number=None):
    """[(step_id, path)] for every step folder that exists.

    Read from DISK, not from the log: a folder is proof a step ran, while a log line is proof it printed
    something. The two are not the same, and the folder is what Open Folder has to open.
    """
    return _evidence_scan(number)[0]


def evidence_build(number=None):
    """Which build the step folders on show belong to."""
    return _evidence_scan(number)[1]


def read_step_log(path):
    """Whichever file in a step folder is that step's primary log, in the order they are tried."""
    for name in ("log.txt", "blender.log", "source-q1024.log", "assemble.log", "skin.log", "publish.log",
                 "report.txt"):
        candidate = os.path.join(path, name)
        if os.path.isfile(candidate):
            return read_file(candidate)
    return ""


def step_evidence(path):
    """The paths the step itself recorded as produced, or [] when it recorded none."""
    text = read_file(os.path.join(path, "evidence.txt"))
    return [line.strip() for line in text.splitlines() if line.strip()]


def read_file(path):
    try:
        with open(path, "r", encoding="utf-8", errors="replace") as handle:
            return handle.read()
    except OSError:
        return ""


# -------------------------------------------------------------------------------------------- the command
class CommandError(Exception):
    """Something is wrong with the request, before any process starts. The message IS the user's advice."""


def build_command(settings):
    """(argv, items) for the current settings. Raises CommandError with an actionable message."""
    if not props.repo_ok():
        raise CommandError("pipeline.py is not under %s - fix Repository in Preferences > Add-ons"
                           % props.repo_root())
    python = resolve_python()
    if not python:
        raise CommandError("no Python found. Set one in Preferences > Add-ons > Complete Asset Pipeline")

    names = [row.name for row in settings.items if row.enabled]
    if not names:
        raise CommandError("tick at least one item")

    argv = [python,
            os.path.join(props.repo_root(), "scripts", "complete-asset", "pipeline.py"),
            "--items", ",".join(names),
            "--race", settings.race]

    # ---- which steps. Validated HERE so a step that cannot run refuses in the panel instead of spawning a
    # process that exits a second later with the same message in a log file.
    if settings.run_mode in ("until", "only"):
        if not settings.step:
            raise CommandError("no step selected - pick one in the Steps dropdown")
        try:
            step = props.repo_module("steps").by_id(settings.step)
        except Exception as exc:  # noqa: BLE001 - an unreadable steps.py must name itself
            raise CommandError(str(exc))
        if not step.implemented:
            raise CommandError("step %r cannot run: %s" % (step.id, step.why_not))
        if settings.run_mode == "only" and not step.only_ok:
            raise CommandError("step %r is the end of a full run, not an operation - use To Step" % step.id)
        argv += ["--until" if settings.run_mode == "until" else "--only", step.id]

    if settings.mode == "incremental":
        base = settings.from_build or (published_builds()[-1] if published_builds() else 0)
        if not base:
            raise CommandError("no published build to fit onto - use New build, or publish one first "
                               "(clothes-fit/build<N>.blend)")
        argv += ["--from", str(base)]
    # `--no-render` is skipped when the render step is what was asked for: passing both would make the driver
    # skip the very step the user selected.
    if not settings.render and settings.step != "render":
        argv += ["--no-render"]
    if settings.export:
        argv += ["--export"]
    if not settings.auto_build and settings.build > 0:
        argv += ["--build", str(settings.build)]
    if settings.dry_run:
        argv += ["--dry-run"]
    preference = props.prefs()
    if preference is not None and preference.limit_builds:
        argv += ["--keep-builds", str(preference.limit_builds)]
    return argv, names


def quote(argv):
    return subprocess.list2cmdline(argv)


# -------------------------------------------------------------------------------------------- run / poll
def start(settings):
    """Spawn the driver. Returns the argv it launched. Raises CommandError, never a half-started run."""
    global _proc, _handle, _started_at
    if settings.running:
        raise CommandError("a run is already in flight")
    argv, names = build_command(settings)

    path = log_path()
    os.makedirs(os.path.dirname(path), exist_ok=True)
    _handle = open(path, "wb")

    flags = 0
    startup = None
    if os.name == "nt":
        # No console flash, and a process group so a cancel can take the whole tree down - the driver spawns
        # blender.exe children and killing only the parent would leave them running.
        flags = getattr(subprocess, "CREATE_NO_WINDOW", 0) | getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0)
        startup = subprocess.STARTUPINFO()
        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = subprocess.SW_HIDE

    _proc = subprocess.Popen(argv, cwd=props.repo_root(), stdout=_handle, stderr=subprocess.STDOUT,
                             creationflags=flags, startupinfo=startup, env=dict(os.environ))

    settings.running = True
    settings.verdict = ""
    settings.gates = ""
    settings.last_line = "starting"
    settings.log_tail = ""
    settings.gates_detail = ""
    settings.log_path = path
    settings.command = quote(argv)
    settings.status = "running %s" % ", ".join(names)
    _started_at = time.time()
    settings.elapsed = 0.0

    if not bpy.app.timers.is_registered(tick):
        bpy.app.timers.register(tick, first_interval=TICK_SECONDS)
    return argv


def elapsed():
    return max(0.0, time.time() - _started_at) if _started_at else 0.0


def poll(settings=None):
    """One poll: cheap enough for a timer, and callable directly by the test harness in background mode."""
    global _proc, _handle
    settings = settings or _settings()
    if settings is None or not settings.running or _proc is None:
        return False

    code = _proc.poll()
    text = read_log()
    settings.log_tail = tail(text)
    if text:
        settings.last_line = text.rstrip().splitlines()[-1][:120]
    # Cache the gate table here, not in the panel: `draw` runs on every redraw and a finished run's log is a
    # few hundred kilobytes, so re-parsing it per frame is a file read per frame.
    settings.gates_detail = pack_gates(read_gates(text))

    if code is None:
        settings.elapsed = elapsed()
        settings.status = "running  %d:%02d" % (int(settings.elapsed) // 60, int(settings.elapsed) % 60)
        return True

    if _handle is not None:
        try:
            _handle.close()
        finally:
            _handle = None
    _proc = None

    verdict = re.findall(r"DONE_ASSET\s+verdict=(\w+)", text)
    settings.verdict = verdict[-1] if verdict else "NO VERDICT"
    tally = re.findall(r"(\d+)\s*/\s*(\d+)\s+gates passed", text)
    # A tally of 0/0 is a dry run, and showing it beside "DRY" reads like a failure. Only a run that actually
    # gated something gets a fraction.
    settings.gates = ("%s/%s gates" % tally[-1]) if tally and int(tally[-1][1]) else ""
    settings.elapsed = elapsed()
    # NO EXIT CODE HERE, deliberately. A healthy Blender run in this project exits 1 (stderr
    # DeprecationWarnings become a terminating error under PowerShell's `Stop`), so surfacing "exit=1" beside a
    # verdict is the exact misreading the seven gates exist to prevent. The code is in the log; the verdict is
    # the answer.
    settings.status = "%s finished in %d:%02d" % (settings.verdict, int(settings.elapsed) // 60,
                                                  int(settings.elapsed) % 60)
    settings.running = False
    return False


def cancel(settings=None):
    """Kill the whole process tree. The driver spawns blender.exe, so the parent alone is not enough."""
    global _proc, _handle
    settings = settings or _settings()
    if _proc is None:
        return False
    pid = _proc.pid
    try:
        if os.name == "nt":
            subprocess.run(["taskkill", "/F", "/T", "/PID", str(pid)],
                           stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=20)
        else:
            _proc.terminate()
    except Exception:  # noqa: BLE001 - a cancel that cannot kill must still leave the panel usable
        pass
    try:
        _proc.wait(timeout=10)
    except Exception:  # noqa: BLE001
        pass
    if _handle is not None:
        try:
            _handle.close()
        finally:
            _handle = None
    _proc = None
    if settings is not None:
        settings.running = False
        settings.status = "cancelled"
        settings.verdict = "CANCELLED"
        settings.elapsed = elapsed()
    return True


def tick():
    """Timer callback. Returning None unregisters it, which is what ends a finished run."""
    settings = _settings()
    if settings is None or not settings.running:
        return None
    poll(settings)
    return TICK_SECONDS if settings.running else None


# -------------------------------------------------------------------------------------------- reading it
def read_log():
    try:
        with open(log_path(), "r", encoding="utf-8", errors="replace") as handle:
            return handle.read()
    except OSError:
        return ""


def tail(text, lines=TAIL_LINES):
    if not text:
        return ""
    return "\n".join(text.rstrip().splitlines()[-lines:])


def read_gates(text):
    """The gate table out of the driver's stdout: [(name, ok, detail)] plus the items it resolved.

    The driver prints `"  %-28s %-4s  %s"` per gate, so the status token is the only `OK`/`FAIL` on the line.
    Parsing rather than reconstructing means a gate the driver did NOT run cannot appear as a pass here.
    """
    found = []
    for line in (text or "").splitlines():
        if not line.startswith("  ") or line.startswith("    "):
            continue
        m = re.match(r"^\s{2,}(\S.*?)\s+(OK|FAIL)\s+(\S.*)$", line)
        if m:
            found.append((m.group(1).strip(), m.group(2) == "OK", m.group(3).strip()))
    return found


def items_resolved(text):
    """The driver's `sources : a, b` line - what the fit actually resolved, for the panel's item column."""
    for line in (text or "").splitlines():
        if line.startswith("sources :"):
            return [n.strip() for n in line.split(":", 1)[1].split(",") if n.strip()]
    return []


def parse_gates_detail(packed):
    """Unpack `gates_detail` back into [(name, ok, detail)]."""
    rows = []
    for line in (packed or "").split("\x1e"):
        if not line:
            continue
        parts = line.split("\x1f")
        if len(parts) == 3:
            rows.append((parts[0], parts[1] == "1", parts[2]))
    return rows


def pack_gates(found):
    return "\x1e".join("%s\x1f%d\x1f%s" % (name, 1 if ok else 0, detail)
                       for name, ok, detail in found)


def load_text_block(name="complete-asset.log"):
    """Mirror the run log into a Text datablock so it can be read and searched in Blender's Text Editor."""
    text = read_log()
    block = bpy.data.texts.get(name) or bpy.data.texts.new(name)
    block.clear()
    block.write(text or "(no log yet - press Run)")
    return block


classes = ()
