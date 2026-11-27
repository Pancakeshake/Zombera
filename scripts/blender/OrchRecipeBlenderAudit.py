"""Structured, validating adapter for the existing Blender batch audit.

This module owns no audit logic. It imports audit(path) from audit_batch_exports.py, runs it
over a bounded set of *_Retopo.fbx files, and writes one small JSON report. The existing
script prints a human table and exits 0 even when it reports PROBLEMS; that exit code is not
used as a success signal here.

Usage:
    blender --background --factory-startup --disable-autoexec --python <this> -- \
        --dir <absolute folder> --report <absolute private json> [--expected-count N] [--expected-faces N]

The report contains no absolute paths, raw tracebacks or Blender output. Raw stdout/stderr are
captured by the PowerShell caller in the private run directory.
"""
import argparse
import datetime
import importlib.util
import json
import os
import sys

LIMITATIONS = [
    "checks positive weight coverage, not that each vertex weight sum is 1.0",
    "does not evaluate a posed animation or deformation quality",
    "does not render or compare textures visually",
    "a sampled base-color image is present, not proven to be mapped correctly",
]
MAX_INPUTS = 200


class AdapterError(Exception):
    def __init__(self, code):
        Exception.__init__(self, code)
        self.code = code


def _is_control(value):
    return any(ord(ch) < 32 or ord(ch) == 127 for ch in value)


def _absolute(value, label):
    if not value or _is_control(value) or not os.path.isabs(value):
        raise AdapterError("bad-%s" % label)
    return os.path.abspath(value)


def parse_args(argv):
    parser = argparse.ArgumentParser(prog="OrchRecipeBlenderAudit")
    parser.add_argument("--dir", required=True)
    parser.add_argument("--report", required=True)
    parser.add_argument("--expected-count", type=int, default=0)
    parser.add_argument("--expected-faces", type=int, default=0)
    return parser.parse_args(argv)


def enumerate_inputs(directory):
    if not os.path.isdir(directory):
        raise AdapterError("input-not-directory")
    names = []
    for entry in os.scandir(directory):
        if entry.is_symlink():
            raise AdapterError("input-link")
        if not entry.is_file() or not entry.name.lower().endswith("_retopo.fbx"):
            continue
        names.append(entry.name)
    names.sort(key=lambda value: value.lower())
    if not names:
        raise AdapterError("no-inputs")
    if len(names) > MAX_INPUTS:
        raise AdapterError("too-many-inputs")
    return [os.path.join(directory, name) for name in names]


def _row(name, result, expected_faces):
    if not isinstance(result, dict):
        return {"name": name, "error": "audit-returned-no-object", "ok": False}
    if result.get("error"):
        return {"name": name, "error": str(result.get("error"))[:120], "ok": False}
    row = {
        "name": name,
        "verts": int(result.get("verts") or 0),
        "polys": int(result.get("polys") or 0),
        "weighted": int(result.get("weighted") or 0),
        "groups": int(result.get("groups") or 0),
        "bones": int(result.get("bones") or 0),
        "bound": bool(result.get("bound")),
        "uv": bool(result.get("uv")),
        "base": result.get("base"),
        "base_packed": bool(result.get("base_packed")),
        "rough": result.get("rough"),
        "normal": result.get("normal"),
    }
    ok = (
        row["verts"] > 0
        and row["polys"] > 0
        and row["weighted"] == row["verts"]
        and row["bones"] > 0
        and row["bound"]
        and row["uv"]
        and isinstance(row["base"], str)
        and len(row["base"]) > 0
    )
    if expected_faces > 0 and row["polys"] != expected_faces:
        ok = False
    row["ok"] = bool(ok)
    return row


def build_report(input_dir, expected_count, expected_faces, audit_fn):
    paths = enumerate_inputs(input_dir)
    expected = expected_count if expected_count > 0 else len(paths)
    rows = []
    for path in paths:
        name = os.path.basename(path)
        try:
            result = audit_fn(path)
        except Exception:  # noqa: BLE001 - never expose a raw traceback
            result = {"error": "audit-raised"}
        rows.append(_row(name, result, expected_faces))
    count_ok = len(paths) == expected
    faces_ok = True
    if expected_faces > 0:
        faces_ok = all(row.get("polys") == expected_faces for row in rows)
    all_passed = bool(count_ok and faces_ok and all(row.get("ok") for row in rows))
    generated = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.%f")[:-3] + "Z"
    return {
        "schema": "orch.recipe.blender-fbx-audit/1",
        "generatedUtc": generated,
        "inputCount": len(paths),
        "expectedCount": expected,
        "expectedFaces": expected_faces if expected_faces > 0 else None,
        "files": rows,
        "checks": {
            "allFilesPassed": all_passed,
            "expectedCount": bool(count_ok),
            "expectedFaces": bool(faces_ok),
        },
        "limitations": LIMITATIONS,
    }


def write_report(report_path, report):
    parent = os.path.dirname(report_path)
    if not parent or not os.path.isdir(parent):
        raise AdapterError("report-parent")
    try:
        with open(report_path, "x", encoding="utf-8") as handle:
            json.dump(report, handle, indent=2, sort_keys=True)
            handle.write("\n")
            handle.flush()
            os.fsync(handle.fileno())
    except FileExistsError:
        raise AdapterError("report-exists")
    except OSError:
        raise AdapterError("report-write")


def load_audit():
    """Load the known sibling audit module explicitly; cwd/sys.path are not trusted."""
    module_path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "audit_batch_exports.py")
    if not os.path.isfile(module_path):
        raise AdapterError("audit-module-missing")
    spec = importlib.util.spec_from_file_location("audit_batch_exports", module_path)
    if spec is None or spec.loader is None:
        raise AdapterError("audit-module-invalid")
    module = importlib.util.module_from_spec(spec)
    try:
        spec.loader.exec_module(module)
    except Exception:  # noqa: BLE001 - generic status only
        raise AdapterError("audit-module-import")
    audit_fn = getattr(module, "audit", None)
    if not callable(audit_fn):
        raise AdapterError("audit-function-missing")
    return audit_fn


def run(argv, audit_fn=None):
    try:
        opts = parse_args(argv)
    except SystemExit:
        return 2
    try:
        input_dir = _absolute(opts.dir, "dir")
        report_path = _absolute(opts.report, "report")
        if opts.expected_count < 0 or opts.expected_count > MAX_INPUTS:
            raise AdapterError("bad-expected-count")
        if opts.expected_faces < 0:
            raise AdapterError("bad-expected-faces")
        if audit_fn is None:
            audit_fn = load_audit()
        report = build_report(input_dir, opts.expected_count, opts.expected_faces, audit_fn)
        write_report(report_path, report)
        return 0 if report["checks"]["allFilesPassed"] else 1
    except AdapterError as exc:
        sys.stderr.write("orch-recipe-blender: %s\n" % exc.code)
        return 2
    except Exception:  # noqa: BLE001 - generic status only
        sys.stderr.write("orch-recipe-blender: adapter-failed\n")
        return 2


def main(argv=None):
    raw = sys.argv[1:] if argv is None else list(argv)
    if "--" in raw:
        raw = raw[raw.index("--") + 1:]
    return run(raw)


if __name__ == "__main__":
    sys.exit(main())
