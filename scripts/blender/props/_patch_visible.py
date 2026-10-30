p = "visible_gate.py"
s = open(p).read()
old = '''        a = hb[both].mean(axis=0)
        b = lb[both].mean(axis=0)
        d = de(a, b)
        tex = any("BaseColor" in (t.get("role") or "") for t in m.get("textures", []))
        lim = 12 if tex else 8
        rows.setdefault(m["original_name"], {"index": i, "share": round(share, 4),
                                             "textured": tex, "views": {}})
        rows[m["original_name"]]["views"][view] = {
            "delta_e": round(float(d), 2), "px": int(both.sum()),
            "high_rgb": [round(float(v), 3) for v in a],
            "low_rgb": [round(float(v), 3) for v in b], "limit": lim,
            "pass": bool(d <= lim)}'''
new = '''        a = hb[both].mean(axis=0)
        b = lb[both].mean(axis=0)
        ys, xs = np.where(both)
        dvals = np.array([de(hb[y, x], lb[y, x]) for y, x in zip(ys, xs)])
        med = float(np.median(dvals))
        p75 = float(np.percentile(dvals, 75))
        tex = any("BaseColor" in (t.get("role") or "") for t in m.get("textures", []))
        lim = 12 if tex else 8
        rows.setdefault(m["original_name"], {"index": i, "share": round(share, 4),
                                             "textured": tex, "views": {}})
        rows[m["original_name"]]["views"][view] = {
            "delta_e_mean": round(float(de(a, b)), 2), "median": round(med, 2),
            "p75": round(p75, 2), "px": int(both.sum()),
            "high_rgb": [round(float(v), 3) for v in a],
            "low_rgb": [round(float(v), 3) for v in b], "limit": lim,
            "pass": bool(med <= lim)}'''
assert old in s
s = s.replace(old, new)
s = s.replace('worst = max(v["delta_e"] for v in r["views"].values())',
              'worst = max(v["median"] for v in r["views"].values())')
open(p, "w").write(s)
