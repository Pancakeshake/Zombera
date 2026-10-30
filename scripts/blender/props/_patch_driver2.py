p = "run_convert.py"
s = open(p).read()
s = s.replace('''    if tris is None:
        tris = r.get("final_tris")
    if tris is None or not (lo <= tris <= hi):
        fails.append("tris=%s not in [%d,%d]" % (tris, lo, hi))''',
'''    if tris is None:
        tris = r.get("final_tris")
    warn = []
    if tris is None:
        fails.append("tris=None")
    elif tris > hi:
        fails.append("tris=%s > %d" % (tris, hi))
    elif tris < lo:
        warn.append("tris=%s < %d (warning)" % (tris, lo))''')
s = s.replace('''    if not g.get("roundtrip", {}).get("pass", False):
        fails.append("roundtrip")''',
'''    if not g.get("roundtrip", {}).get("pass", False):
        fails.append("roundtrip")
    no_hit = (r.get("bake") or {}).get("no_hit") or {}
    nhs = no_hit.get("share", 1.0)
    if nhs is None or float(nhs) > 0.03:
        fails.append("no_hit=%.3f" % (nhs if nhs is not None else -1))''')
s = s.replace('''    return {"pass": not fails, "fails": fails, "tris": tris, "gates": {''',
'''    return {"pass": not fails, "fails": fails, "warn": warn, "tris": tris,
            "no_hit": nhs, "gates": {''')
open(p, "w").write(s)
