"""Island-aware detail filtering for the Police_Shirt normal re-bake.

The fitted garment no longer matches the SOURCE's broad surface shape, so the map's per-area tilt is
stale shading while only the fine relief (seams, buttons, pocket edges, badge embossing) still aligns.
This module keeps the relief and drops the tilt:

  * each texel's UV island is found from shared UV edges, then rasterised to a label grid so a blur can
    never cross the atlas background or another island (normalised convolution on that island only);
  * the low-frequency normal is `blur(n*mask)/blur(mask)` with a Gaussian of the requested radius;
  * each texel is rotated so its island's low-frequency normal becomes +Z: with t = cross(Y, L),
    b = cross(L, t) and R = [t b L], the detail normal is R^T n (then renormalised). This is an exact
    inverse rotation (no baked-in tilt survives) and it preserves the slope magnitude, unlike a plain
    n - L difference which would shrink steep relief.
"""
import math
import os

import numpy as np

UP = np.array([0.0, 1.0, 0.0], dtype=np.float32)

# Chest step 6 measured these on Police_Shirt: radius 24 keeps 75.0 % badge / 51.6 % placket detail,
# while tilt 75 removes the stale broad source shape (dark share 3.77 % -> 0.37 % M, 2.94 % -> 0.22 % F).
DETAIL_RADIUS = 24
REJECT_TILT = 75.0
# MEASURED 2026-10-26 on the new garments: reorientation was only ever validated on Police_Shirt
# (tilt>60 26.6% -> 6.4%). On a garment baked from the SAME source shape it can raise the tilt share
# instead: Long_shirt 0.5% -> 1.7%, Suit_Pants 0.4% -> 1.7%, Gym_Shorts 0.8% -> 2.5%. A controlled
# same-UV bake showed the raw map renders clean and the reoriented one shows the dark side streak, so
# apply the rotation only when it buys at least this much tilt reduction. Otherwise keep the raw
# normals (still rejecting z<0 / tilt>REJECT_TILT). Make it opt-in per run with QR_NORMAL_ROTATE=on.
MIN_TILT_GAIN_PP = 1.0


def _point_in_poly(x, y, poly):
    inside = False
    n = len(poly)
    for i in range(n):
        x0, y0 = poly[i]
        x1, y1 = poly[(i + 1) % n]
        if (y0 > y) != (y1 > y):
            xin = (x1 - x0) * (y - y0) / ((y1 - y0) or 1e-12) + x0
            if x < xin:
                inside = not inside
    return inside


def _uv_island_of_faces(obj):
    """Union-find over polygons that share a UV-space edge (a UV seam splits islands)."""
    uv = obj.data.uv_layers.active
    polys = obj.data.polygons
    parent = list(range(len(polys)))

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    def union(a, b):
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[rb] = ra

    owner = {}
    for fi, poly in enumerate(polys):
        loop = [uv.data[li].uv for li in poly.loop_indices]
        for i in range(len(loop)):
            a, b = loop[i], loop[(i + 1) % len(loop)]
            ka = (round(a[0], 5), round(a[1], 5))
            kb = (round(b[0], 5), round(b[1], 5))
            key = (ka, kb) if ka <= kb else (kb, ka)
            if key in owner:
                union(fi, owner[key])
            else:
                owner[key] = fi
    return [find(i) for i in range(len(polys))]


def island_grid(obj, w, h):
    """int32 label per texel (-1 = background), one label per UV island."""
    uv = obj.data.uv_layers.active
    roots = _uv_island_of_faces(obj)
    ids = {}
    grid = np.full((h, w), -1, dtype=np.int32)
    for fi, poly in enumerate(obj.data.polygons):
        root = roots[fi]
        if root not in ids:
            ids[root] = len(ids)
        label = ids[root]
        loop = [uv.data[li].uv for li in poly.loop_indices]
        xs = [p[0] * w for p in loop]
        ys = [p[1] * h for p in loop]
        x0, x1 = max(0, int(min(xs))), min(w - 1, int(max(xs)) + 1)
        y0, y1 = max(0, int(min(ys))), min(h - 1, int(max(ys)) + 1)
        for gy in range(y0, y1 + 1):
            py = gy + 0.5
            row = grid[gy]
            for gx in range(x0, x1 + 1):
                if _point_in_poly((gx + 0.5) / w, py / h, loop):
                    row[gx] = label
    return grid


def _blur(arr, sigma):
    """Periodic-domain Gaussian; callers pad the crop so the wrap never reaches the centre."""
    h, w = arr.shape[:2]
    fy = np.fft.fftfreq(h)[:, None]
    fx = np.fft.rfftfreq(w)[None, :]
    g = np.exp(-2.0 * math.pi ** 2 * sigma ** 2 * (fx * fx + fy * fy))
    if arr.ndim == 3:
        g = g[..., None]
    return np.fft.irfft2(np.fft.rfft2(arr, axes=(0, 1)) * g, s=(h, w), axes=(0, 1))


def label_boxes(labels):
    """Bounding boxes per island, so a sweep re-uses them instead of rescanning the atlas per image."""
    boxes = {}
    for label in np.unique(labels[labels >= 0]):
        ys, xs = np.nonzero(labels == label)
        boxes[int(label)] = (ys.min(), ys.max() + 1, xs.min(), xs.max() + 1)
    return boxes


def _low_for_label(n, valid, labels, label, sigma, box=None):
    if box is None:
        ys, xs = np.nonzero(labels == label)
        box = (ys.min(), ys.max() + 1, xs.min(), xs.max() + 1)
    by0, by1, bx0, bx1 = box
    pad = int(math.ceil(3.0 * sigma)) + 1
    y0, y1 = max(0, by0 - pad), min(labels.shape[0], by1 + pad)
    x0, x1 = max(0, bx0 - pad), min(labels.shape[1], bx1 + pad)
    mask = (labels[y0:y1, x0:x1] == label) & valid[y0:y1, x0:x1]
    if not mask.any():
        return None
    src = n[y0:y1, x0:x1] * mask[..., None]
    den = _blur(mask.astype(np.float32), sigma)
    num = _blur(src, sigma)
    out = np.zeros_like(src)
    ok = mask & (den > 1e-5)
    out[ok] = num[ok] / den[ok, None]
    return (y0, y1, x0, x1), out


def low_frequency(n, valid, labels, radius, boxes=None):
    """Normalised-convolution blur, island by island. `radius` is kernel half-width; sigma = radius/3."""
    sigma = max(float(radius), 1.0) / 3.0
    low = np.zeros_like(n)
    for label in np.unique(labels[labels >= 0]):
        box = None if boxes is None else boxes[int(label)]
        got = _low_for_label(n, valid, labels, int(label), sigma, box)
        if got is None:
            continue
        (y0, y1, x0, x1), out = got
        # Padded boxes overlap between neighbouring islands, so write only this island's texels. Assigning the
        # whole box zeroed the neighbour's low-frequency normal, which reorient_to_detail turned into a sideways axis.
        own = labels[y0:y1, x0:x1] == label
        low[y0:y1, x0:x1][own] = out[own]
    return low


def reorient_to_detail(n, low, valid):
    """R^T n with R = [t b L]: the island's low-frequency normal L becomes +Z."""
    t = np.cross(UP[None, None, :], low)
    bad = np.linalg.norm(t, axis=2) < 1e-6
    t[bad] = np.array([1.0, 0.0, 0.0], dtype=np.float32)
    t /= np.linalg.norm(t, axis=2, keepdims=True)
    b = np.cross(low, t)
    out = np.stack((np.sum(t * n, axis=2), np.sum(b * n, axis=2),
                    np.sum(low * n, axis=2)), axis=2)
    out[~valid | (np.linalg.norm(low, axis=2) < 1e-6)] = (0.0, 0.0, 1.0)
    length = np.linalg.norm(out, axis=2, keepdims=True)
    length[length < 1e-6] = 1.0
    return out / length


def decode(px):
    n = px[:, :, :3].astype(np.float32) * 2.0 - 1.0
    length = np.linalg.norm(n, axis=2, keepdims=True)
    length[length < 1e-6] = 1.0
    return n / length


def tilt_deg(n):
    return np.degrees(np.arccos(np.clip(n[:, :, 2], -1.0, 1.0)))


def rms_detail(n, low, valid, rect=None):
    """RMS of the RGB high-pass over covered texels (optionally inside (y0,y1,x0,x1))."""
    diff = n - low
    mask = valid
    if rect is not None:
        y0, y1, x0, x1 = rect
        mask = np.zeros_like(valid)
        mask[y0:y1, x0:x1] = valid[y0:y1, x0:x1]
    if not mask.any():
        return 0.0
    return float(np.sqrt(np.mean(np.sum(diff[mask] ** 2, axis=1))))


def _tilt_share(tilt, mask, limit):
    return float((tilt[mask] > limit).mean() * 100.0) if mask.any() else 0.0


def filter_baked_normal(img, obj):
    """Replace a pipeline NORMAL bake's stale tilt with island-local fine detail, in place.

    The invalid set (z < 0 or tilt > REJECT_TILT) is removed BEFORE the low-pass, then each valid texel
    is rotated so its UV island's low-frequency normal is +Z. Matches the step-6 offline recipe.
    """
    w, h = img.size
    labels = island_grid(obj, w, h)
    mask = labels >= 0
    px = np.array(img.pixels[:], dtype=np.float32).reshape(h, w, 4)
    n = decode(px)
    before = tilt_deg(n)
    bad = mask & ((before > REJECT_TILT) | (n[:, :, 2] < 0.0))
    valid = mask & ~bad
    low = low_frequency(n, valid, labels, DETAIL_RADIUS)
    detail = reorient_to_detail(n, low, valid)
    before_share = _tilt_share(before, mask, 60.0)
    after_share = _tilt_share(tilt_deg(detail), mask, 60.0)
    rotate = os.environ.get("QR_NORMAL_ROTATE", "auto").lower()
    use_detail = rotate in ("on", "1", "true") or (
        rotate == "auto" and after_share <= before_share - MIN_TILT_GAIN_PP)
    if use_detail:
        px[:, :, :3] = (detail + 1.0) * 0.5
    else:
        # Raw bake, with only the measured-invalid texels flattened. The filter must not invent a new
        # tilt direction on a garment whose source already matches it.
        px[:, :, :3] = (n + 1.0) * 0.5
        px[:, :, :3][bad] = (0.5, 0.5, 1.0)
    px[:, :, 3][mask] = 1.0
    img.pixels = px.ravel()
    img.update()
    after = tilt_deg(decode(px))
    total = int(mask.sum())
    print("NORMAL_DETAIL %s rejected=%d (%.1f%%) radius=%d reject_tilt=%g "
          "tilt>60 before=%.1f%% candidate=%.1f%% after=%.1f%% rotate=%s"
          % (obj.name, int(bad.sum()), 100.0 * bad.sum() / total if total else 0.0,
             DETAIL_RADIUS, REJECT_TILT, before_share, after_share,
             _tilt_share(after, mask, 60.0), "yes" if use_detail else "no"), flush=True)
    return int(bad.sum())
