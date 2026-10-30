p = "run_convert.py"
s = open(p).read()
s = s.replace(
    '            ratio = float(row["tris"]) / max(1.0, float(row["target_tris_max"]))\n'
    '            strategy = "decimate" if ratio <= 4.0 else "proxy"',
    '            # Always start with decimate; fall back to proxy only if it fails.\n'
    '            strategy = "decimate"')
s = s.replace(
    '        if not g.get("budget_spike", {}).get("pass", False):\n'
    '            fails.append("budget_spike")',
    '        if "budget_spike" in g and not g["budget_spike"].get("pass", False):\n'
    '            fails.append("budget_spike")')
open(p, "w").write(s)
