p = "pb_bake.py"
s = open(p).read()
old = '''    fill_black(atlas["imgs"]["basecolor"][0])
    _save(atlas["imgs"]["basecolor"][0],
          os.path.join(out_dir, "%s_basecolor.png" % stem))'''
new = '''    _bb = {}
    for piece in pieces:
        d = black_by_kind(piece["low"], atlas["imgs"]["basecolor"][0],
                          atlas["imgs"]["basecolor"][0].size[0])
        for k, v in d.items():
            a = _bb.setdefault(k, {"inside_px": 0, "black_px": 0})
            a["inside_px"] += int(v.get("inside_px", 0))
            a["black_px"] += int(v.get("black_px", 0))
    _inside = sum(v["inside_px"] for v in _bb.values())
    _black = sum(v["black_px"] for v in _bb.values())
    no_hit = {"black_px": _black, "inside_px": _inside,
              "share": round(_black / max(1, _inside), 6)}
    fill_black(atlas["imgs"]["basecolor"][0])
    _save(atlas["imgs"]["basecolor"][0],
          os.path.join(out_dir, "%s_basecolor.png" % stem))'''
assert old in s
s = s.replace(old, new)
s = s.replace('''        "groups": group_log,
        "group_count": len(pieces),
    }''', '''        "groups": group_log,
        "group_count": len(pieces),
        "no_hit": no_hit,
    }''')
open(p, "w").write(s)
