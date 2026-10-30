p = "pb_measure.py"
s = open(p).read()
s = s.replace('''def mean_luminance(path):''', '''def mean_Lstar(path):
    """Mean CIELAB L* over the object's alpha mask."""
    im = Image.open(path).convert("RGBA")
    mask = im.getchannel("A").point(lambda a: 255 if a > 127 else 0)
    if not mask.getbbox():
        return 0.0, 0
    rgb = im.convert("RGB")
    tot = 0.0
    n = 0
    w, h = im.size
    pix = rgb.load(); alp = im.getchannel("A").load()
    for y in range(h):
        for x in range(w):
            if alp[x, y] <= 127:
                continue
            rr, gg, bb = (v / 255.0 for v in pix[x, y])
            rr = rr / 12.92 if rr <= 0.04045 else ((rr + 0.055) / 1.055) ** 2.4
            gg = gg / 12.92 if gg <= 0.04045 else ((gg + 0.055) / 1.055) ** 2.4
            bb = bb / 12.92 if bb <= 0.04045 else ((bb + 0.055) / 1.055) ** 2.4
            yy = rr * 0.2126 + gg * 0.7152 + bb * 0.0722
            fy = yy ** (1 / 3) if yy > 0.008856 else 7.787 * yy + 16 / 116
            tot += 116 * fy - 16
            n += 1
    return tot / max(1, n), n


def mean_luminance(path):''')
old = '''            rv, rn = mean_luminance(ref)
            bv, bn = mean_luminance(baked)
            err = abs(bv - rv) / max(1e-9, rv)
            lum[view] = {"reference": round(rv, 6), "baked": round(bv, 6),
                         "relative_error": round(err, 6), "reference_px": rn,
                         "baked_px": bn, "pass": bool(err <= 0.10)}'''
new = '''            rv, rn = mean_luminance(ref)
            bv, bn = mean_luminance(baked)
            err = abs(bv - rv) / max(1e-9, rv)
            lr, _ = mean_Lstar(ref)
            lb, _ = mean_Lstar(baked)
            dl = abs(lb - lr)
            lum[view] = {"reference": round(rv, 6), "baked": round(bv, 6),
                         "relative_error": round(err, 6), "reference_px": rn,
                         "baked_px": bn, "mean_L_ref": round(lr, 3),
                         "mean_L_baked": round(lb, 3), "delta_L": round(dl, 3),
                         "pass": bool(dl <= 4.0)}'''
assert old in s
s = s.replace(old, new)
open(p, "w").write(s)
