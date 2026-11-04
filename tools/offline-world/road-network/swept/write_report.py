import json
from pathlib import Path

TMP = Path(r"A:\ZomberaTemp\rn10")
OUT = Path(r"A:\Zombera\.claude\worktrees\laughing-villani-0fb154\artifacts\offline-world\road-network\rn10")
rows = json.loads((TMP / "rows.json").read_text())


def p50(v):
    s = sorted(v)
    return s[min(len(s) - 1, int(round((len(s) - 1) * 0.5)))] if s else 0.0


def f(x, n=1):
    return ("%." + str(n) + "f") % x


lines = []
lines.append("# RN-10 — what a moved highway end sweeps over")
lines.append("2 m stations, nearest 15 m grid node (manifest origin 0,0, 801x801). Overlap excludes a junction disc r=max(30, 2*half-sum-widths). New crossing = road the old last segment never crossed. Building/lot positions are the recorded-street replica (city-layout artifacts), not a live mesh rebuild. **STACK+WELD is simulated** by `weld_from_stack.py` from recorded STACK using RN-06's 20 listed city vertices; the `realnet-weld` DLL rebuilds STACK, not WELD, so it is **unchecked against a real WELD dump**.")
lines.append("| transition | moved | >5 m | last seg p50/max m | sweep p50/max m | terrain diff p50/max m | max grade old→new % | overlap m | new crossings | bldg/lots |")
lines.append("|---|---:|---:|---|---|---|---:|---:|---:|---:|")
for t in ["nojoin->HEAD", "HEAD->STACK", "STACK->WELD"]:
    rs = [r for r in rows if r["transition"] == t]
    lines.append("| %s | %d | %d | %s/%s | %s/%s | %s/%s | %s→%s | %s | %d | %d/%d |" % (
        t, len(rs), sum(1 for r in rs if r["sweep"] > 5),
        f(p50([r["new_len"] for r in rs])), f(max(r["new_len"] for r in rs)),
        f(p50([r["sweep"] for r in rs])), f(max(r["sweep"] for r in rs)),
        f(p50([r["max_dh"] for r in rs])), f(max(r["max_dh"] for r in rs)),
        f(max(r["old_grade"] for r in rs)), f(max(r["new_grade"] for r in rs)),
        f(sum(r["overlap"] for r in rs)), sum(len(r["crossings"]) for r in rs),
        sum(len(r["buildings"]) for r in rs), sum(len(r["lots"]) for r in rs)))
lines.append("Max grade is raw nearest-cell terrain; the 575 m pad-edge cell step makes the five-digit values. The 575.6 m terrain max is signed +575.6 m (new line above the corridor), on seed 7 road 200015 end. The only lots hit are seed 42/200002 start: area 5005 lot 3971, area 5006 lot 3975, area 5007 lot 3976; no building rect is hit.")
lines.append("## Every STACK→STACK+WELD end, sharpest first")
lines.append("| seed | road | end | rot° | sweep m | last seg old→new m | dh p50/max m | overlap m | cross | bldg/lots | off-pad |")
lines.append("|---:|---:|---|---:|---:|---|---:|---:|---:|---:|---:|")
for r in sorted([r for r in rows if r["transition"] == "STACK->WELD"], key=lambda r: -r["rotation"]):
    lines.append("| %d | %d | %s | %s | %s | %s→%s | %s/%s | %s | %d | %d/%d | %d%% |" % (
        r["seed"], r["road"], r["end"], f(r["rotation"]), f(r["sweep"]),
        f(r["old_len"], 0), f(r["new_len"], 0), f(r["p50_dh"]), f(r["max_dh"]),
        f(r["overlap"]), len(r["crossings"]), len(r["buildings"]), len(r["lots"]),
        round(100 * r["pad_out"])))
lines.append("## Seed 1, HEAD→STACK")
hs = [r for r in rows if r["transition"] == "HEAD->STACK" and r["seed"] == 1]
for r in sorted(hs, key=lambda r: -r["rotation"]):
    lines.append("| 1 | %d | %s | rot %s | sweep %s | %s→%s | dh %s/%s | overlap %s | cross %d |" % (
        r["road"], r["end"], f(r["rotation"]), f(r["sweep"]), f(r["old_len"], 0), f(r["new_len"], 0),
        f(r["p50_dh"]), f(r["max_dh"]), f(r["overlap"]), len(r["crossings"])))
lines.append("## Verdict")
lines.append("The patch's 40 ends are mixed, not uniformly worse than today's 122 ends: sweep p50 21.1 vs 15.3 m, but terrain p50 5.2 vs 13.8 m, overlap 865 vs 2,209 m and 11 vs 54 new crossings. Visibly wrong: **42/200002 start** (29.8 m sweep, 66.9 m band overlap, 3 lots, 3 roads), **7/200015 end** (575.6 m terrain step), **42/200012 start/end** (59.7/57.9 m step, 92% off-pad), **3/200005 start** (81.9 m overlap) and **2/200012 end** (72.0 m overlap). The fix is a short final piece: keep the old terminal as a bend and add one vertex on the city point, so the join moves only the short piece. The existing join accepts that geometry (it only snaps the terminal) but no current rule inserts the bend.")
OUT.mkdir(parents=True, exist_ok=True)
(OUT / "RN-10.md").write_text("\n".join(lines) + "\n")
(OUT / "rows.json").write_text((TMP / "rows.json").read_text())
print("lines", len(lines))


