"""Pure decision logic for reusing an approved retopo instead of running Quad Remesher again.

No bpy and no Blender: this module decides, `retopo_probe.py` reads the facts from the base,
and `pipeline.py` acts. Keeping the rule here is what lets `--check` prove it without opening a
580 MB blend.

THE CONTRACT. `build261.blend` carries a `Clothes Retopo` library: one `<Item>_retopo` per
garment, stamped with `source_hash` (SHA1 of the `Clothes Source` object's local vertex coords to
6 dp plus polygon vertex indices), `budget`, `settings`, `retopo_kind`, `from_build`, ... . A row
may reuse that mesh only when ALL of these hold:

    source_hash == the live source object's hash
    budget      == the row's resolved poly budget
    settings    == the row's resolved settings (remesh_split, source_clean, openings,
                   density_map, symmetry)

Otherwise the retopo is stale and the source step must remesh. `--remesh <items>` forces that
even on a match; a fresh remesh never replaces the library by itself (`--promote-retopo` does).

SETTINGS ARE COMPARED IN THE STAMP'S OWN SPELLING. The library used `none` for unset, `x` for a
split pair, and `rips` / `all` for source_clean; a row's `source_clean` may be a bool (`True`
means the pre-mode spelling `rips`). `openings` is the row's DECLARED value (`none` when it
declares nothing) because that is what `retopo_manifest.resolve()` stamped - the slot default
("shirt" for Chest) is applied later by `items.resolve` and is not part of the stamp.
"""
import json
import os

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", ".."))
CLOTHES = os.path.join(REPO, "clothes-fit")
MANIFEST = os.path.join(REPO, "artifacts", "retopo-library", "manifest.json")

SETTING_KEYS = ("remesh_split", "source_clean", "openings", "density_map", "symmetry")
# 255-259 are the QuadriFlow / QuadWild bake-offs the retopo library explicitly excludes. A path or
# record naming one of them must never be selected, whatever folder it happens to be newest in.
EXCLUDED_ENGINE_BUILDS = frozenset(range(255, 260))
NON_QR_MARKERS = ("quadriflow", "quadwild")


def norm_remesh_split(value):
    """`x` for a split pair; the library also spelled it `pair` before the registry used `x`."""
    if value in (True, "x", "pair", "split"):
        return "x"
    return "none"


def norm_source_clean(value):
    """The library's spelling: `none` unset, `rips` only measured rips, `all` old fill-every-hole."""
    if value is True:
        return "rips"
    if value in (False, None, ""):
        return "none"
    text = str(value).strip().lower()
    return text or "none"


def normalise_settings(settings):
    """Canonical settings from the stamped JSON string (or an already-parsed dict)."""
    if isinstance(settings, str):
        try:
            settings = json.loads(settings)
        except ValueError:
            return {"error": "settings is not valid JSON"}
    if not isinstance(settings, dict):
        return {"error": "settings is not an object"}
    return {
        "remesh_split": norm_remesh_split(settings.get("remesh_split")),
        "source_clean": norm_source_clean(settings.get("source_clean")),
        "openings": settings.get("openings") or "none",
        "density_map": bool(settings.get("density_map", False)),
        "symmetry": settings.get("symmetry") or "X",
    }


def raw_row(name):
    """The registry row as DECLARED, before `items.resolve` applies slot defaults.

    Only `openings` needs this: the library stamped `row.get("openings") or "none"`, and applying
    the Chest/Legs slot default here would report 13 approved retopos as stale.
    """
    import items as registry
    row = registry.ITEMS.get(name)
    if row is None:
        row = registry.ITEMS.get(registry.ALIASES.get(name))
    return row or {}


def row_settings(row, raw=None):
    """The settings a source run for this row would use, in the library's spelling."""
    raw = raw if raw is not None else {}
    return {
        "remesh_split": norm_remesh_split(row.get("remesh_split")),
        "source_clean": norm_source_clean(row.get("source_clean")),
        "openings": raw.get("openings") or "none",
        "density_map": bool(raw.get("density_map", False)),
        "symmetry": raw.get("symmetry") or "X",
    }


def compare(record, row, raw=None):
    """Return (field, detail) for the first difference, or None when the retopo may be reused.

    The order is fixed so the log names ONE cause, and the most fundamental one first: a hash
    mismatch means the source geometry itself moved, so a budget difference is not worth naming.
    """
    props = (record or {}).get("props") or {}
    live = (record or {}).get("live_hash")
    stamped = props.get("source_hash")
    if not live:
        return "source_hash", "source object not found in the base"
    if stamped != live:
        return "source_hash", "%s != live %s" % (str(stamped)[:12], str(live)[:12])
    budget = int(props.get("budget") or 0)
    wanted = int(row.get("poly_budget") or 0)
    if budget != wanted:
        return "budget", "%d != row %d" % (budget, wanted)
    have = normalise_settings(props.get("settings"))
    want = row_settings(row, raw)
    if "error" in have:
        return "settings", have["error"]
    for key in SETTING_KEYS:
        if have.get(key) != want.get(key):
            return "settings.%s" % key, "%r != row %r" % (have.get(key), want.get(key))
    kind = props.get("retopo_kind")
    if kind not in ("raw", "padded"):
        return "retopo_kind", "%r is not raw or padded" % (kind,)
    return None


def decide(record, row, raw=None, force=False):
    """One item's decision: REUSE (kind raw/padded), STALE (field) or NONE.

    `force` is `--remesh <item>`: it wins over a match, so an operator can deliberately rebuild a
    retopo without deleting the library entry or editing the row.
    """
    item = row.get("source_object") or (record or {}).get("item") or "?"
    if force:
        return {"item": item, "action": "REMESH", "reason": "forced by --remesh",
                "field": "forced", "kind": None}
    if not record or not record.get("retopo"):
        reason = ("no _retopo in the base; the item keeps its shipped authored source"
                  if (record or {}).get("fitted_present") else
                  "no _retopo in the base")
        return {"item": item, "action": "NONE", "reason": reason, "field": None, "kind": None,
                "fitted_present": bool((record or {}).get("fitted_present"))}
    difference = compare(record, row, raw)
    if difference:
        field, detail = difference
        return {"item": item, "action": "STALE", "reason": "%s: %s" % (field, detail),
                "field": field, "kind": None}
    kind = record["props"].get("retopo_kind")
    return {"item": item, "action": "REUSE", "reason": "hash, budget and settings match",
            "field": None, "kind": kind,
            "from_build": record["props"].get("from_build")}


def decision_lines(decision):
    """The exact lines the source step writes: `RETOPO_REUSE|…`, `RETOPO_STALE|…`, `RETOPO_NONE|…`.

    A STALE retopo still remeshes; the line names the ONE field that caused it so the cause is not
    left for the next reader to diff by hand.
    """
    item, action = decision["item"], decision["action"]
    if action == "REUSE":
        return ["RETOPO_REUSE|%s|%s|from_build=%s" % (item, decision["kind"],
                                                       decision.get("from_build"))]
    if action == "STALE":
        return ["RETOPO_STALE|%s|%s" % (item, decision["field"])]
    if action == "REMESH":
        return ["RETOPO_STALE|%s|forced" % item]
    return ["RETOPO_NONE|%s" % item]


# ------------------------------------------------------------------ manifest / engine guard
def _read(path):
    try:
        with open(path, "rb") as handle:
            raw = handle.read()
    except OSError:
        return ""
    if raw[:2] in (b"\xff\xfe", b"\xfe\xff"):
        return raw.decode("utf-16", errors="replace")
    return raw.decode("utf-8", errors="replace")


def _build_from_path(path):
    """The `retopo-build<N>` number a padded/raw path lives in, or None."""
    for part in str(path).replace("/", "\\").split("\\"):
        if part.startswith("retopo-build") and part[len("retopo-build"):].isdigit():
            return int(part[len("retopo-build"):])
    return None


def build_is_quad(build_number, root=None):
    """False when a build's notes/logs record QuadriFlow/QuadWild, or it is 255-259.

    The task's rule is explicit about 255-259; the scan keeps a future experiment from slipping in
    under a number the hard-coded set does not know yet.
    """
    if build_number is None:
        return True, "no build number"
    try:
        number = int(build_number)
    except (TypeError, ValueError):
        return True, "no build number"
    if number in EXCLUDED_ENGINE_BUILDS:
        return False, "build %d is an excluded experiment (255-259)" % number
    root = root or CLOTHES
    directories = [os.path.join(root, "retopo-build%d" % number), os.path.join(root, "build%d" % number)]
    for directory in directories:
        if not os.path.isdir(directory):
            continue
        for sub in ("", "work", "steps"):
            folder = os.path.join(directory, sub) if sub else directory
            if not os.path.isdir(folder):
                continue
            for name in os.listdir(folder):
                if not (name.endswith(".log") or name.endswith(".txt")):
                    continue
                head = _read(os.path.join(folder, name))[:20000].lower()
                for marker in NON_QR_MARKERS:
                    if marker in head:
                        return False, "%s records %s" % (os.path.join(short(folder), name), marker)
    return True, "build %d is quad_remesher" % number


def short(path):
    try:
        return os.path.relpath(path, REPO)
    except ValueError:
        return path


def load_manifest(path=None):
    path = path or MANIFEST
    if not os.path.exists(path):
        return {}
    with open(path, "r", encoding="utf-8") as handle:
        return json.load(handle)


def manifest_record(item, manifest=None):
    manifest = manifest if manifest is not None else load_manifest()
    for record in manifest.get("items", []):
        if record.get("item") == item:
            return record
    return None


def manifest_padded(item, manifest=None):
    """`(path, reason)` for an item's approved padded blend, or `(None, why not)`.

    THE OLD `--skip-retopo` PICKED THE NEWEST `retopo-build*` FOLDER. After the QuadriFlow
    (255) and QuadWild (259) bake-offs that meant it picked a rejected experiment mesh. This
    function only ever answers with the manifest's approved path, after proving its build is not
    an experiment.
    """
    record = manifest_record(item, manifest)
    if record is None:
        return None, "no manifest record"
    path = record.get("padded_path") or ""
    if not path:
        return None, "manifest has no padded_path"
    build = _build_from_path(path)
    if build is None and isinstance(record.get("retopo_build"), int):
        build = record["retopo_build"]
    ok, why = build_is_quad(build)
    if not ok:
        return None, why
    if not os.path.exists(path):
        return None, "manifest padded_path is missing on disk: %s" % short(path)
    return path, "manifest approved padded path (%s)" % why


def provenance(record):
    """Where a reused retopo came from, for the report/probe: `from_build`, `from_path`, kind."""
    props = (record or {}).get("props") or {}
    return {"kind": props.get("retopo_kind"), "from_build": props.get("from_build"),
            "from_path": props.get("from_path"), "padded_path": props.get("padded_path"),
            "shipped_fit_build": props.get("shipped_fit_build"),
            "approved": props.get("approved")}
