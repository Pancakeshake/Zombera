"""Off-by-default per-launch timing for the garment pipeline's Blender steps.

WHY THIS EXISTS. The pipeline's cost is almost entirely Blender PROCESSES: a full 40-item fit is
~80 launches across the cut and fit stages, and each one re-reads a 300-600 MB .blend. To decide
whether to parallelise launches or the work inside one launch, the wall time of a launch has to be
split into its four real parts:

    process start   spawn -> the first line of Python in the process (binary + addons)
    blend read      -> the line immediately before the stage script runs (the CLI .blend load)
    work            the stage script itself, excluding saves
    save / exit     wm.save_as_mainfile (all of them) + interpreter teardown

HOW IT IS ATTACHED. Nothing here is imported by the stage scripts. `pipeline.blender()` inserts
this file TWICE into the Blender command line, and only when `ZOMBERA_BUILD_TIMING_DIR` is set:

    blender --background --python _build_timing.py <blend> --python _build_timing.py \
            --python <stage script> -- <stage args>

The first run is BEFORE the .blend argument, so it records the process-start timestamp; the second
is AFTER the load and immediately BEFORE the stage script, so it records the load-to-script
timestamp and installs the save handlers. Blender's argument handler processes its options in
command-line order and the stage script's own arguments are untouched, so the stage sees exactly
the same `sys.argv` it sees today.

WHEN THE ENV VAR IS ABSENT nothing is inserted and this module is never executed: the launch is
byte-for-byte the command it was before. Even when enabled it only calls time.time(), appends to
bpy.app.handlers.save_pre/save_post and writes one JSON file - it never touches bpy.data, the
scene, the console output or the saved blend.

OUTPUT (one file per launch, so concurrent launches never share a path):

    <dir>/launch-<seq>.json     the phases above, the argv, the save list, optional cProfile flag
    <dir>/launches.jsonl        one row per launch, appended by the PARENT (pipeline.py)

cProfile is opt-in per launch with `ZOMBERA_BUILD_CPROFILE_OUT=<file>`; it starts at the second
insertion (after the .blend is loaded) and dumps at interpreter exit, so the profile covers the
stage script's work and not the load.
"""

import json
import os
import sys
import time

STATE_ATTR = "_zombera_build_timing"


def _now():
    return time.time()


def _state():
    return getattr(sys, STATE_ATTR, None)


def _write_json(path, payload):
    """Atomic write: a concurrent reader never sees half a file."""
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as handle:
        json.dump(payload, handle, indent=1, sort_keys=True)
    os.replace(tmp, path)


def _start_pre():
    """Runs BEFORE Blender opens the .blend: the process-start timestamp."""
    state = {
        "pid": os.getpid(),
        "spawn_epoch": float(os.environ.get("ZOMBERA_BUILD_TIMING_SPAWN") or 0.0),
        "early_epoch": _now(),
        "script_start_epoch": None,
        "saves": [],
        "atexit_epoch": None,
        "blend": "",
        "stage": os.environ.get("ZOMBERA_BUILD_TIMING_STAGE", ""),
        "label": os.environ.get("ZOMBERA_BUILD_TIMING_LABEL", ""),
        "file": os.environ.get("ZOMBERA_BUILD_TIMING_FILE", ""),
        "argv": list(sys.argv),
        "cprofile": False,
    }
    setattr(sys, STATE_ATTR, state)
    return state


def _on_save_pre(*args):
    state = _state()
    if state is None:
        return
    state["saves"].append({"pre": _now(), "post": None,
                           "filepath": str(args[0]) if args else ""})


def _on_save_post(*args):
    state = _state()
    if state is None or not state["saves"]:
        return
    last = state["saves"][-1]
    if last["post"] is None:
        last["post"] = _now()


def _phases(state, exit_epoch):
    """Split spawn..exit into start / load / work / save / exit, by construction summing to total."""
    spawn = state.get("spawn_epoch") or 0.0
    early = state.get("early_epoch") or spawn
    start = state.get("script_start_epoch") or early
    saves = [s for s in state["saves"] if s.get("post")]
    first = saves[0]["pre"] if saves else None
    last_post = saves[-1]["post"] if saves else None
    if first is None:
        work = max(0.0, exit_epoch - start)
        save = 0.0
        tail = 0.0
    else:
        work = max(0.0, first - start)
        for prev, cur in zip(saves, saves[1:]):
            work += max(0.0, cur["pre"] - prev["post"])
        save = sum(max(0.0, s["post"] - s["pre"]) for s in saves)
        tail = max(0.0, exit_epoch - last_post)
    return {
        "process_start_s": max(0.0, early - spawn) if spawn else 0.0,
        "blend_read_s": max(0.0, start - early),
        "work_s": work,
        "save_s": save,
        "exit_s": tail,
        "total_s": max(0.0, exit_epoch - spawn) if spawn else 0.0,
    }


def _finish():
    """atexit: the stage script has returned, every save is done, Blender is tearing down."""
    state = _state()
    if state is None:
        return
    exit_epoch = _now()
    state["atexit_epoch"] = exit_epoch
    payload = dict(state)
    payload.pop("profiler", None)          # a cProfile.Profile is not JSON, and is dumped separately
    payload["saves"] = [dict(s) for s in state["saves"]]
    payload["phases"] = _phases(state, exit_epoch)
    try:
        if payload.get("file"):
            _write_json(payload["file"], payload)
    except Exception as exc:                                  # never turn timing into a failure
        sys.stderr.write("build-timing: could not write %s: %r\n" % (payload.get("file"), exc))
    out = os.environ.get("ZOMBERA_BUILD_CPROFILE_OUT")
    if out and state.get("cprofile") and state.get("profiler") is not None:
        try:
            profiler = state["profiler"]
            profiler.disable()
            profiler.dump_stats(out)
        except Exception as exc:
            sys.stderr.write("build-timing: could not dump profile %s: %r\n" % (out, exc))


def _start_post():
    """Runs AFTER the .blend load and immediately BEFORE the stage script."""
    state = _state() or _start_pre()
    state["script_start_epoch"] = _now()
    state["blend"] = os.environ.get("ZOMBERA_BUILD_TIMING_BLEND", "")
    try:
        import bpy
        bpy.app.handlers.save_pre.append(_on_save_pre)
        bpy.app.handlers.save_post.append(_on_save_post)
    except Exception as exc:
        sys.stderr.write("build-timing: save handlers not installed: %r\n" % (exc,))
    out = os.environ.get("ZOMBERA_BUILD_CPROFILE_OUT")
    if out:
        try:
            import cProfile
            state["profiler"] = cProfile.Profile()
            state["profiler"].enable()
            state["cprofile"] = True
        except Exception as exc:
            sys.stderr.write("build-timing: profile not started: %r\n" % (exc,))
    import atexit
    atexit.register(_finish)


def main():
    """Entry point for either insertion. Silent by design."""
    if not os.environ.get("ZOMBERA_BUILD_TIMING_FILE"):
        return 0
    if _state() is None:
        _start_pre()
    else:
        _start_post()
    return 0


if __name__ == "__main__":              # Blender runs a --python file as __main__
    main()
