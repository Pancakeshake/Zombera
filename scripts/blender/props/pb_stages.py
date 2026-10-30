"""Named conversion stages: one JSON per stage, stop at the first failure."""
import json
import os
import time
import traceback


class StageFail(RuntimeError):
    def __init__(self, stage, message):
        self.stage = stage
        self.message = message
        super().__init__("%s: %s" % (stage, message))


class Stages:
    def __init__(self, out_dir, report):
        self.dir = os.path.join(out_dir, "stages")
        os.makedirs(self.dir, exist_ok=True)
        self.report = report
        self.records = []
        report["stages"] = self.records

    def write(self, key, data, status="PASS", seconds=0.0, warnings=None):
        rec = {"stage": key, "status": status, "seconds": round(seconds, 3),
               "warnings": list(warnings or [])}
        rec.update(data or {})
        tmp = os.path.join(self.dir, key + ".json")
        with open(tmp + ".tmp", "w", encoding="utf-8") as f:
            json.dump(rec, f, indent=2, default=_default)
        os.replace(tmp + ".tmp", tmp)
        self.records[:] = [r for r in self.records if r.get("stage") != key]
        self.records.append(rec)
        return rec

    def check(self, key, ok, message, data, seconds, warnings=None):
        if not ok:
            self.write(key, data, status="FAIL", seconds=seconds,
                       warnings=list(warnings or []) + [message])
            raise StageFail(key, message)
        return self.write(key, data, status="PASS", seconds=seconds,
                          warnings=warnings)

    def fail(self, key, message, data=None, seconds=0.0, warnings=None):
        self.write(key, data or {}, status="FAIL", seconds=seconds,
                   warnings=list(warnings or []) + [message])
        raise StageFail(key, message)


def _default(value):
    if hasattr(value, "tolist"):
        return value.tolist()
    if hasattr(value, "item"):
        return value.item()
    return str(value)


def record_exception(report, stages, stage, exc):
    report["failed_stage"] = stage
    report["stage_error"] = "%s: %s" % (type(exc).__name__, exc)
    stages.write(stage, {"error": report["stage_error"],
                         "traceback": traceback.format_exc()},
                 status="FAIL", seconds=0.0)
