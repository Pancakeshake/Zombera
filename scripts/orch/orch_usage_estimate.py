import argparse, json, os, time; from datetime import datetime, timedelta, timezone; from pathlib import Path; from tempfile import TemporaryDirectory
# shortcut: factors fitted on one week (15 to 18 Nov 2026), refit when the "check" output is off by over 2 points
K_ALL = 0.09784
K_FABLE = 2.11872
W_ALL = {"fable": 5 * K_ALL, "opus": 5 * K_ALL, "sonnet": 3 * K_ALL, "haiku": K_ALL}
W_FABLE = {"fable": K_FABLE}
def _load(path):
    try: return json.load(open(path, encoding="utf-8"))
    except (OSError, ValueError): return None

def _when(v):
    try: d = datetime.fromisoformat(str(v).replace("Z", "+00:00"))
    except (TypeError, ValueError): return None
    return d.replace(tzinfo=timezone.utc) if d.tzinfo is None else d.astimezone(timezone.utc)

def _stamp(d): return d.astimezone(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")

LAST_BYTES_READ = 0

def _load_items(path, offset, size):
    # Only bytes appended since the cached offset are read. A partial final line stays
    # unread until its newline arrives, so a rewrite can never shift the next offset.
    global LAST_BYTES_READ
    if size <= offset: return [], offset
    try:
        with open(path, "rb") as f:
            f.seek(offset); data = f.read(size - offset)
    except OSError: return [], offset
    LAST_BYTES_READ += len(data)
    cut = data.rfind(b"\n")
    if cut < 0: return [], offset
    items = []
    for raw in data[:cut].split(b"\n"):
        if b'"usage"' not in raw: continue
        try: rec = json.loads(raw.decode("utf-8", "replace"))
        except ValueError: continue
        msg = rec.get("message"); usage = msg.get("usage") if isinstance(msg, dict) else None
        if rec.get("type") != "assistant" or not isinstance(usage, dict): continue
        mid = msg.get("id")
        model = str(msg.get("model") or "").lower(); fam = next((x for x in ("fable", "opus", "sonnet", "haiku") if x in model), None)
        units = ((usage.get("input_tokens") or 0) + 1.25 * (usage.get("cache_creation_input_tokens") or 0) + 5 * (usage.get("output_tokens") or 0)) / 1e6
        items.append([(rec.get("timestamp") or "")[:19], fam, units, mid])
    return items, offset + cut + 1

def _load_cache(path):
    try:
        data = json.load(open(path, encoding="utf-8"))
        if isinstance(data, dict) and data.get("version") == 1 and isinstance(data.get("files"), dict): return data["files"]
    except (OSError, ValueError): pass
    return {}

def _save_cache(path, files):
    try:
        path.parent.mkdir(parents=True, exist_ok=True)
        tmp = str(path) + ".new"
        with open(tmp, "w", encoding="utf-8", newline="\n") as f:
            f.write(json.dumps({"version": 1, "files": files}, ensure_ascii=False, separators=(",", ":")) + "\n")
        os.replace(tmp, path)
    except OSError: pass

def scan(projects, cache_path=None):
    global LAST_BYTES_READ
    LAST_BYTES_READ = 0
    rows, seen, cutoff = [], set(), time.time() - 8 * 86400
    old = _load_cache(cache_path) if cache_path else {}
    files = {}
    root = Path(projects)
    if not root.exists():
        if cache_path: _save_cache(cache_path, {})
        return rows
    for path in root.rglob("*.jsonl"):
        try: st = path.stat()
        except OSError: continue
        if st.st_mtime < cutoff: continue
        key = str(path)
        ent = old.get(key) if isinstance(old.get(key), dict) else None
        if ent and ent.get("size") == st.st_size and ent.get("mtime_ns") == st.st_mtime_ns:
            items, offset = list(ent.get("items") or []), int(ent.get("offset") or 0)
        else:
            offset, items = 0, []
            # shortcut: transcripts are append-only; an in-place rewrite of the same prefix
            # is only caught when the file shrinks, upgrade if a producer rewrites history.
            if ent and isinstance(ent.get("items"), list) and isinstance(ent.get("offset"), int):
                # Same length with a different mtime is an in-place rewrite: reread it all.
                if ent.get("size") == st.st_size and ent["offset"] >= st.st_size:
                    offset = 0
                elif ent.get("size", -1) <= st.st_size:
                    offset, items = ent["offset"], list(ent["items"])
            new, offset = _load_items(path, offset, st.st_size)
            items.extend(new)
        files[key] = {"size": st.st_size, "mtime_ns": st.st_mtime_ns, "offset": offset, "items": items}
        for t, fam, units, mid in items:
            if mid in seen: continue
            seen.add(mid)
            if fam is None: continue
            rows.append((t, fam, units))
    if cache_path: _save_cache(cache_path, files)
    return rows

def estimate(anchor, now, rows):
    a19, n19, out = str(anchor.get("asOfUtc") or "")[:19], _stamp(now)[:19], []
    for w in anchor.get("windows", []):
        label = w.get("label", ""); low = str(label).lower()
        if not low.startswith("weekly"): continue
        r19, wts = str(w.get("resetsAt") or "")[:19], W_FABLE if "fable" in low else W_ALL
        if n19 < r19:
            pct = (w.get("percentUsed") or 0) + sum(wts.get(f, 0) * u for t, f, u in rows if a19 < t <= n19); reset = w.get("resetsAt")
        else:
            r = _when(r19)
            while _stamp(r)[:19] <= n19: r += timedelta(days=7)
            start = _stamp(r - timedelta(days=7))[:19]
            pct = sum(wts.get(f, 0) * u for t, f, u in rows if start <= t <= n19); reset = _stamp(r)
        out.append({"label": label, "percentUsed": min(100, round(pct, 1)), "resetsAt": reset})
    return out

def run(root, projects, now):
    plan = Path(root) / "usage" / "claude-plan.json"; anchor_path = plan.with_name("claude-plan-anchor.json")
    data = _load(plan)
    if isinstance(data, dict) and data.get("source") == "local estimate":
        seen = _when(data.get("asOfUtc"))
        if seen and 0 <= (now - seen).total_seconds() < 600: return "skipped fresh"
    rows, reading = scan(projects, plan.with_name("claude-estimate-cache.json")), _load(plan)
    paid = isinstance(reading, dict) and "windows" in reading and reading.get("source") != "local estimate"
    old = _load(anchor_path) if paid else None
    if paid:
        with open(plan, "rb") as f: raw = f.read()
        with open(str(anchor_path) + ".new", "wb") as f: f.write(raw)
        os.replace(str(anchor_path) + ".new", anchor_path)
    anchor = _load(anchor_path)
    if not isinstance(anchor, dict) or "windows" not in anchor: return "skipped no anchor"
    windows = estimate(anchor, now, rows)
    tmp = str(plan) + ".new"
    with open(tmp, "w", encoding="utf-8", newline="\n") as f: f.write(json.dumps({"source": "local estimate", "asOfUtc": _stamp(now), "plan": anchor.get("plan"), "windows": windows, "extraUsage": anchor.get("extraUsage"), "anchorAsOfUtc": anchor.get("asOfUtc")}, ensure_ascii=False, separators=(",", ":")) + "\n")
    os.replace(tmp, plan)
    line = "estimate " + "; ".join(f"{w['label']}={w['percentUsed']}" for w in windows) + f" anchor={anchor.get('asOfUtc', '')}"
    if paid and isinstance(old, dict):
        then = _when(reading.get("asOfUtc"))
        if then:
            prior = {w["label"]: w["percentUsed"] for w in estimate(old, then, rows)}
            for w in reading.get("windows", []):
                label = w.get("label", "")
                if str(label).lower().startswith("weekly"): line += f" check {label} est={prior.get(label)} real={w.get('percentUsed')}"
    return line

def _self_check():
    with TemporaryDirectory() as td:
        root, proj = Path(td) / "root", Path(td) / "projects"; (root / "usage").mkdir(parents=True); proj.mkdir()
        now = datetime(2026, 11, 18, 8, 0, 0, tzinfo=timezone.utc)
        paid = {"source": "plan", "asOfUtc": "2026-11-18T07:00:00Z", "plan": "pro", "windows": [{"label": "weekly-all", "percentUsed": 10, "resetsAt": "2026-11-20T00:00:00Z"}, {"label": "weekly-fable", "percentUsed": 5, "resetsAt": "2026-11-20T00:00:00Z"}], "extraUsage": None}
        plan = root / "usage" / "claude-plan.json"; plan.write_text(json.dumps(paid), encoding="utf-8"); original = plan.read_bytes()
        req = {"type": "assistant", "timestamp": "2026-11-18T07:30:00Z", "message": {"id": "m1", "model": "claude-opus-4", "usage": {"input_tokens": 1000000}}}
        early = {"type": "assistant", "timestamp": "2026-11-18T06:00:00Z", "message": {"id": "m0", "model": "claude-opus-4", "usage": {"input_tokens": 1000000}}}
        (proj / "a.jsonl").write_text("\n".join(json.dumps(x) for x in (early, req, req)) + "\n", encoding="utf-8")
        assert len(scan(proj)) == 2
        cache_path, transcript = root / "usage" / "scan-cache.json", proj / "a.jsonl"
        first = scan(proj, cache_path)
        assert len(first) == 2 and cache_path.exists()
        assert scan(proj, cache_path) == first and LAST_BYTES_READ == 0
        with open(transcript, "a", encoding="utf-8") as f: f.write(json.dumps(dict(req, message=dict(req["message"], id="m2"))) + "\n")
        assert len(scan(proj, cache_path)) == 3 and 0 < LAST_BYTES_READ < transcript.stat().st_size
        with open(transcript, "a", encoding="utf-8") as f: f.write(json.dumps(req) + "\n")
        assert len(scan(proj, cache_path)) == 3 and LAST_BYTES_READ > 0
        transcript.write_text("\n".join(json.dumps(x) for x in (early, req)) + "\n", encoding="utf-8")
        assert len(scan(proj, cache_path)) == 2
        run(root, proj, now)
        assert (root / "usage" / "claude-plan-anchor.json").read_bytes() == original
        written = json.loads(plan.read_text(encoding="utf-8")); wins = {w["label"]: w for w in written["windows"]}
        assert written["source"] == "local estimate" and wins["weekly-all"]["percentUsed"] == 10.5 and wins["weekly-fable"]["percentUsed"] == 5
        reset = estimate({"asOfUtc": "2026-11-10T00:00:00Z", "windows": [{"label": "weekly-all", "percentUsed": 80, "resetsAt": "2026-11-12T00:00:00Z"}]}, now, [("2026-11-11T00:00:00", "opus", 1.0), ("2026-11-16T00:00:00", "opus", 1.0)])
        assert reset[0]["percentUsed"] == 0.5 and reset[0]["resetsAt"] == "2026-11-19T00:00:00Z"
        empty = Path(td) / "empty"; (empty / "root" / "usage").mkdir(parents=True); (empty / "projects").mkdir()
        assert run(empty / "root", empty / "projects", now) == "skipped no anchor" and not (empty / "root" / "usage" / "claude-plan.json").exists()

def main():
    p = argparse.ArgumentParser(); p.add_argument("--root"); p.add_argument("--projects", default=str(Path.home() / ".claude" / "projects")); p.add_argument("--now"); p.add_argument("--self-check", action="store_true"); a = p.parse_args()
    if a.self_check: _self_check(); print("self-check ok")
    # ASCII only: the caller's console code page would garble the label's middle dot.
    else: print((run(a.root, a.projects, _when(a.now) if a.now else datetime.now(timezone.utc)) if a.root else "skipped no anchor").encode("ascii", "replace").decode())

if __name__ == "__main__": main()
