"""FURPIPE tile: rebuild the seamless olive-canvas tile from the authored Fur atlas.

Pure PIL + Python (no numpy), so it runs on the system interpreter; the Blender method calls it
with explicit paths.  This is the T5_TILE recipe (offset + two-pass seam blend, low-frequency
shading flatten, mean forced to the authored outer-fabric median) expressed over plain lists.

    python furpipe_tile.py --atlas-dir <dir> --out-dir <dir>

Writes olive_canvas_{basecolor,normal,roughness,metallic}_1024.png.  Deterministic: same inputs,
same bytes.  Source rect x160..479 y1490..1809 of the 2048 atlas.
"""
import argparse
import math
import os

from PIL import Image, ImageFilter

SRC = 320
X0, Y0 = 160, 1490
INPAINT_DST = (270, 1560, 490, 1670)
INPAINT_SRC_DY = 110
N = 1024
TARGET = (66.0 / 255.0, 66.0 / 255.0, 57.0 / 255.0)
MAPS = ("basecolor", "normal", "roughness", "metallic")


def load_rgb(path):
    im = Image.open(path).convert("RGB")
    w, h = im.size
    data = list(im.getdata())
    return [[(data[y * w + x][0] / 255.0, data[y * w + x][1] / 255.0,
              data[y * w + x][2] / 255.0) for x in range(w)] for y in range(h)]


def feather_1d(n, pad=28):
    p = min(pad, n // 2)
    vals = [1.0] * n
    for i in range(p):
        r = (1 - math.cos(math.pi * i / p)) / 2
        vals[i] = r
        vals[n - 1 - i] = r
    return vals


def inpaint(img):
    x0, y0, x1, y1 = INPAINT_DST
    fy = feather_1d(y1 - y0)
    fx = feather_1d(x1 - x0)
    out = [row[:] for row in img]
    for y in range(y0, y1):
        a_y = fy[y - y0]
        src_row = img[y + INPAINT_SRC_DY]
        for x in range(x0, x1):
            a = a_y * fx[x - x0]
            dst = img[y][x]
            src = src_row[x]
            out[y][x] = (src[0] * a + dst[0] * (1 - a),
                         src[1] * a + dst[1] * (1 - a),
                         src[2] * a + dst[2] * (1 - a))
    return out


def crop(img):
    return [[img[Y0 + y][X0 + x] for x in range(SRC)] for y in range(SRC)]


def median(vals):
    s = sorted(vals)
    n = len(s)
    return s[n // 2] if n % 2 else 0.5 * (s[n // 2 - 1] + s[n // 2])


def flatten(crop_rgb):
    lum = [[p[0] * 0.2126 + p[1] * 0.7152 + p[2] * 0.0722 for p in row] for row in crop_rgb]
    flat = bytes(max(0, min(255, int(v * 255))) for row in lum for v in row)
    blur_im = Image.frombytes("L", (SRC, SRC), flat).filter(ImageFilter.GaussianBlur(48))
    blur = [v / 255.0 for v in blur_im.getdata()]
    med = median([v for row in lum for v in row])
    gain = [min(1.45, max(0.72, med / max(b, 1e-4))) for b in blur]
    out = []
    k = 0
    for y in range(SRC):
        row = []
        for x in range(SRC):
            g = gain[k]
            p = crop_rgb[y][x]
            row.append((min(1.0, max(0.0, p[0] * g)),
                        min(1.0, max(0.0, p[1] * g)),
                        min(1.0, max(0.0, p[2] * g))))
            k += 1
        out.append(row)
    mean = [sum(out[y][x][c] for y in range(SRC) for x in range(SRC)) / (SRC * SRC) for c in range(3)]
    scale = [min(1.25, max(0.80, TARGET[c] / max(mean[c], 1e-4))) for c in range(3)]
    return [[(min(1.0, max(0.0, p[0] * scale[0])),
              min(1.0, max(0.0, p[1] * scale[1])),
              min(1.0, max(0.0, p[2] * scale[2]))) for p in row] for row in out]


def up(img, n):
    raw = bytes(int(min(255, max(0, round(v * 255)))) for row in img for p in row for v in p)
    im = Image.frombytes("RGB", (SRC, SRC), raw).resize((n, n), Image.LANCZOS)
    data = list(im.getdata())
    return [[(data[y * n + x][0] / 255.0, data[y * n + x][1] / 255.0,
              data[y * n + x][2] / 255.0) for x in range(n)] for y in range(n)]


def smoothstep(a, b, x):
    t = min(1.0, max(0.0, (x - a) / (b - a)))
    return t * t * (3 - 2 * t)


def blend_seam(img):
    n = len(img)
    m = []
    for x in range(n):
        t = (1 - math.cos(2 * math.pi * x / n)) / 2
        m.append(smoothstep(0.18, 0.82, t))
    t1 = []
    for y in range(n):
        row = img[y]
        jrow = img[y]
        t1.append([(row[x][0] * m[x] + jrow[(x - n // 2) % n][0] * (1 - m[x]),
                    row[x][1] * m[x] + jrow[(x - n // 2) % n][1] * (1 - m[x]),
                    row[x][2] * m[x] + jrow[(x - n // 2) % n][2] * (1 - m[x]))
                   for x in range(n)])
    out = []
    for y in range(n):
        jy = t1[(y - n // 2) % n]
        out.append([(min(1.0, max(0.0, t1[y][x][0] * m[y] + jy[x][0] * (1 - m[y]))),
                     min(1.0, max(0.0, t1[y][x][1] * m[y] + jy[x][1] * (1 - m[y]))),
                     min(1.0, max(0.0, t1[y][x][2] * m[y] + jy[x][2] * (1 - m[y]))))
                    for x in range(n)])
    return out


def save_png(img, path):
    raw = bytes(int(min(255, max(0, round(v * 255)))) for row in img for p in row for v in p)
    Image.frombytes("RGB", (N, N), raw).save(path, optimize=True)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--atlas-dir", required=True)
    ap.add_argument("--out-dir", required=True)
    args = ap.parse_args()
    src = {}
    for key in MAPS:
        src[key] = load_rgb(os.path.join(args.atlas_dir, "Fur_Rimmed_Jacket_%s_2048.png" % key))
    base = flatten(crop(inpaint(src["basecolor"])))
    normal = crop(inpaint(src["normal"]))
    rough = crop(inpaint(src["roughness"]))
    metal = crop(inpaint(src["metallic"]))
    rgb_up = up(base, N)
    nrm_up = up(normal, N)
    rgh_up = up(rough, N)
    mtl_up = up(metal, N)
    rgb = blend_seam(rgb_up)
    nrm = blend_seam(nrm_up)
    rgh = blend_seam(rgh_up)
    mtl = blend_seam(mtl_up)
    v = [[[p[0] * 2 - 1, p[1] * 2 - 1, max(p[2] * 2 - 1, 1e-3)] for p in row] for row in nrm]
    norm = []
    for row in v:
        out = []
        for q in row:
            ln = math.sqrt(q[0] * q[0] + q[1] * q[1] + q[2] * q[2])
            ln = max(ln, 1e-6)
            out.append((min(1.0, max(0.0, q[0] / ln * 0.5 + 0.5)),
                        min(1.0, max(0.0, q[1] / ln * 0.5 + 0.5)),
                        min(1.0, max(0.0, q[2] / ln * 0.5 + 0.5))))
        norm.append(out)
    os.makedirs(args.out_dir, exist_ok=True)
    for key, arr in (("basecolor", rgb), ("normal", norm), ("roughness", rgh), ("metallic", mtl)):
        save_png(arr, os.path.join(args.out_dir, "olive_canvas_%s_1024.png" % key))
    print("TILE_SAVED", args.out_dir, flush=True)


if __name__ == "__main__":
    main()
