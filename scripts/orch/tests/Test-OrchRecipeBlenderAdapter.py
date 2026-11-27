"""Fake-only tests for scripts/blender/OrchRecipeBlenderAudit.py.

Run with the lab's Python 3.10. No Blender, bpy or real FBX is touched: audit_batch_exports is
replaced by a stub module and every filesystem write stays under this lab's test-state.
"""
import importlib.util
import json
import os
import sys
import tempfile
import types

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
TEST_STATE = os.path.join(REPO, "test-state")
ADAPTER = os.path.join(REPO, "scripts", "blender", "OrchRecipeBlenderAudit.py")
if not REPO.lower().startswith("a:\\zomberatemp\\orch-lab"):
    raise SystemExit("refused: adapter tests run only in an orch lab")
if not os.path.isdir(TEST_STATE):
    os.makedirs(TEST_STATE)
WORK = tempfile.mkdtemp(prefix="recipe-adapter-", dir=TEST_STATE)
PASS = 0
FAIL = 0


def check(name, ok, detail=""):
    global PASS, FAIL
    if ok:
        PASS += 1
        print("  ok    %s" % name)
    else:
        FAIL += 1
        print("  FAIL  %s  %s" % (name, detail))


def load_adapter():
    spec = importlib.util.spec_from_file_location("orch_recipe_adapter", ADAPTER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def good_audit(path):
    return {
        "verts": 8,
        "polys": 10,
        "weighted": 8,
        "groups": 2,
        "bones": 3,
        "bound": True,
        "uv": True,
        "base": "body_basecolor.png",
        "base_packed": True,
        "rough": None,
        "normal": None,
    }


def make_input(name, count=2):
    folder = os.path.join(WORK, name)
    os.makedirs(folder)
    for index in range(count):
        with open(os.path.join(folder, "item%d_Retopo.fbx" % index), "wb") as handle:
            handle.write(b"fake-fbx")
    return folder


def report_path(name):
    return os.path.join(WORK, name + ".json")


def invoke(adapter, folder, report, audit=None, extra=None):
    args = ["--dir", folder, "--report", report]
    if extra:
        args.extend(extra)
    return adapter.run(args, audit_fn=audit)


def main():
    adapter = load_adapter()
    folder = make_input("positive")

    print("positive report")
    positive = report_path("positive")
    code = invoke(adapter, folder, positive, good_audit)
    check("two clean rows exit 0", code == 0, "code=%s" % code)
    with open(positive, encoding="utf-8") as handle:
        report = json.load(handle)
    check("schema is the fixed adapter schema", report.get("schema") == "orch.recipe.blender-fbx-audit/1")
    check("input count and row count agree", report["inputCount"] == 2 and len(report["files"]) == 2)
    check("allFilesPassed is true", report["checks"]["allFilesPassed"] is True)
    check("report has no absolute input path", folder.lower() not in json.dumps(report).lower())

    print("sibling audit import")
    blender_dir = os.path.dirname(ADAPTER)
    saved_path = list(sys.path)
    saved_cwd = os.getcwd()
    saved_bpy = sys.modules.get("bpy")
    sys.modules.pop("audit_batch_exports", None)
    fake_bpy = types.ModuleType("bpy")
    fake_bpy.data = types.SimpleNamespace(objects=[], images=[])
    fake_bpy.ops = types.SimpleNamespace(import_scene=types.SimpleNamespace(fbx=lambda **kwargs: None))
    sys.modules["bpy"] = fake_bpy
    sys.path[:] = [p for p in sys.path if os.path.abspath(p or ".") != os.path.abspath(blender_dir)]
    try:
        os.chdir(WORK)
        audit_fn = adapter.load_audit()
        result = audit_fn(os.path.join(folder, "item0_Retopo.fbx"))
        check("load_audit loads the sibling without sys.path", callable(audit_fn))
        check("sibling audit runs with a stub bpy", isinstance(result, dict) and result.get("error") == "no mesh in the export", str(result))
    finally:
        os.chdir(saved_cwd)
        sys.path[:] = saved_path
        sys.modules.pop("bpy", None)
        if saved_bpy is not None:
            sys.modules["bpy"] = saved_bpy

    print("negative quality")
    def bad_weight(path):
        row = good_audit(path)
        row["weighted"] = 7
        return row
    code = invoke(adapter, folder, report_path("badweight"), bad_weight)
    check("weighted < verts exits 1", code == 1, "code=%s" % code)
    with open(report_path("badweight"), encoding="utf-8") as handle:
        bad = json.load(handle)
    check("bad row is marked not ok", any(not row["ok"] for row in bad["files"]))
    check("allFilesPassed is false", bad["checks"]["allFilesPassed"] is False)

    print("expected faces is enforced")
    code = invoke(adapter, folder, report_path("faces-bad"), good_audit, ["--expected-faces", "12"])
    check("wrong expected faces exits 1", code == 1, "code=%s" % code)
    code = invoke(adapter, folder, report_path("faces-ok"), good_audit, ["--expected-faces", "10"])
    check("right expected faces exits 0", code == 0, "code=%s" % code)

    print("expected count is enforced")
    code = invoke(adapter, folder, report_path("count-bad"), good_audit, ["--expected-count", "3"])
    check("wrong expected count exits 1", code == 1, "code=%s" % code)

    print("exclusive report")
    existing = report_path("existing")
    with open(existing, "w", encoding="utf-8") as handle:
        handle.write("keep")
    code = invoke(adapter, folder, existing, good_audit)
    check("existing report exits 2", code == 2, "code=%s" % code)
    with open(existing, encoding="utf-8") as handle:
        check("existing report is not overwritten", handle.read() == "keep")

    print("bad arguments and paths")
    code = adapter.run(["--dir", "relative", "--report", report_path("rel")], audit_fn=good_audit)
    check("relative input exits 2", code == 2, "code=%s" % code)
    code = adapter.run(["--dir", folder, "--report", os.path.join(WORK, "missing", "r.json")], audit_fn=good_audit)
    check("missing report parent exits 2", code == 2, "code=%s" % code)
    code = adapter.run(["--dir", folder, "--report", report_path("unknown"), "--bogus", "1"], audit_fn=good_audit)
    check("unknown flag exits 2", code == 2, "code=%s" % code)

    print("audit exception is generic")
    def explosive(path):
        raise RuntimeError("secret path and traceback should not reach the report")
    code = invoke(adapter, folder, report_path("explosive"), explosive)
    check("audit exception exits 1", code == 1, "code=%s" % code)
    with open(report_path("explosive"), encoding="utf-8") as handle:
        text = handle.read()
    check("exception is reduced to audit-raised", "audit-raised" in text and "secret path" not in text)

    print("%d passed, %d failed. Evidence: %s" % (PASS, FAIL, WORK))
    return 1 if FAIL else 0


if __name__ == "__main__":
    sys.exit(main())
