p = "visible_gate.py"
s = open(p).read()
s = s.replace(
    "    return idx, err\n",
    "    mx = arr.max(axis=2); mn = arr.min(axis=2)\n"
    "    sat = (mx - mn) / np.maximum(mx, 1e-6)\n"
    "    return idx, err, sat\n")
s = s.replace("hid, herr = decode_id(hi)\n    lid, lerr = decode_id(lo)",
              "hid, herr, hsat = decode_id(hi)\n    lid, lerr, lsat = decode_id(lo)")
s = s.replace("visible = (hid == i) & (herr < 1.0)",
              "visible = (hid == i) & (herr < 1.0) & (hsat > 0.2)")
s = s.replace("both = visible & (lid == i) & (lerr < 1.0)",
              "both = visible & (lid == i) & (lerr < 1.0) & (lsat > 0.2)")
open(p, "w").write(s)
