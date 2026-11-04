import json
from pathlib import Path

TMP = Path(r"A:\ZomberaTemp\rn10")
rows = json.loads((TMP / "rows.json").read_text())
TR = ["nojoin->HEAD", "HEAD->STACK", "STACK->WELD"]


def p50(v, q=0.5):
    s = sorted(v)
    if not s:
        return 0.0
    return s[min(len(s) - 1, int(round((len(s) - 1) * q)))]


def fmt(x, n=1):
    return ("%." + str(n) + "f") % x


print("SUMMARY")
for t in TR:
    rs = [r for r in rows if r["transition"] == t]
    print(t, "ends", len(rs), ">5", sum(1 for r in rs if r["sweep"] > 5.0),
          "len p50/max", fmt(p50([r["new_len"] for r in rs])), fmt(max(r["new_len"] for r in rs)),
          "sweep p50/max", fmt(p50([r["sweep"] for r in rs])), fmt(max(r["sweep"] for r in rs)),
          "dh p50/max", fmt(p50([r["max_dh"] for r in rs])), fmt(max(r["max_dh"] for r in rs)),
          "grade old/new max", fmt(max(r["old_grade"] for r in rs)), fmt(max(r["new_grade"] for r in rs)),
          "overlap sum", fmt(sum(r["overlap"] for r in rs)),
          "cross", sum(len(r["crossings"]) for r in rs),
          "bld/lots", sum(len(r["buildings"]) for r in rs), sum(len(r["lots"]) for r in rs))

print("\nWELD LIST sharpest")
for r in sorted([r for r in rows if r["transition"] == "STACK->WELD"],
                key=lambda r: -r["rotation"]):
    print("%d %d %s rot=%.1f sweep=%.1f len=%.0f->%.0f dh=%.1f p50=%.1f ov=%.1f cross=%d bld=%d lots=%d padout=%.0f%%" %
          (r["seed"], r["road"], r["end"], r["rotation"], r["sweep"], r["old_len"], r["new_len"],
           r["max_dh"], r["p50_dh"], r["overlap"], len(r["crossings"]), len(r["buildings"]),
           len(r["lots"]), 100 * r["pad_out"]))

print("\nSEED1 HEAD->STACK")
for r in sorted([r for r in rows if r["transition"] == "HEAD->STACK" and r["seed"] == 1],
                key=lambda r: -r["rotation"]):
    print("%d %d %s rot=%.1f sweep=%.1f len=%.0f->%.0f dh=%.1f ov=%.1f cross=%d" %
          (r["seed"], r["road"], r["end"], r["rotation"], r["sweep"], r["old_len"], r["new_len"],
           r["max_dh"], r["overlap"], len(r["crossings"])))

print("\nTOP BY SWEEP")
for r in sorted(rows, key=lambda r: -r["sweep"])[:12]:
    print("%s %d %d %s sweep=%.1f rot=%.1f dh=%.1f ov=%.1f cross=%d bld=%d lots=%d padout=%.0f%%" %
          (r["transition"], r["seed"], r["road"], r["end"], r["sweep"], r["rotation"], r["max_dh"],
           r["overlap"], len(r["crossings"]), len(r["buildings"]), len(r["lots"]), 100 * r["pad_out"]))

print("\nTOP BY SCORE")
for r in sorted(rows, key=lambda r: -(r["sweep"] + 0.5 * min(r["max_dh"], 60) + 0.1 * r["overlap"] +
                                      5 * (len(r["buildings"]) + len(r["lots"]) + len(r["crossings"]))))[:12]:
    print("%s %d %d %s sweep=%.1f rot=%.1f dh=%.1f ov=%.1f cross=%d bld=%d lots=%d padout=%.0f%%" %
          (r["transition"], r["seed"], r["road"], r["end"], r["sweep"], r["rotation"], r["max_dh"],
           r["overlap"], len(r["crossings"]), len(r["buildings"]), len(r["lots"]), 100 * r["pad_out"]))

print("\nHITS")
for r in rows:
    if r["buildings"] or r["lots"] or r["crossings"]:
        print(r["transition"], r["seed"], r["road"], r["end"], "b", [x.get("entry") for x in r["buildings"]],
              "lots", [(x.get("area"), x.get("i")) for x in r["lots"]],
              "cross", [(x.get("road"), x.get("class"), round(x.get("angle", 0), 1)) for x in r["crossings"]])
