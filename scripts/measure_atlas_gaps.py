"""Measure how far the black background sits from the nearest island, and what fill distance clears it.

The pad step is a BFS bounded by max_dist = passes * 8 texels, so any gap wider than twice that
survives as black. This measures the actual gap distribution and simulates the fill at several
distances so the required budget is a number rather than a guess.

Usage:
    python scripts/measure_atlas_gaps.py <image> [--res 2048]
"""
import sys
from collections import deque

from PIL import Image


def load_mask(path, res):
    img = Image.open(path).convert("RGB")
    if img.size != (res, res):
        img = img.resize((res, res), Image.BOX)
    px = img.load()
    filled = bytearray(res * res)
    for i in range(res * res):
        x, y = i % res, i // res
        r, g, b = px[x, y]
        filled[i] = 1 if (r + g + b) > 6 else 0
    return filled


def distance_to_filled(filled, res):
    """Chebyshev-ish BFS distance from every texel to the nearest filled texel."""
    dist = [-1] * (res * res)
    q = deque()
    for i in range(res * res):
        if filled[i]:
            dist[i] = 0
            q.append(i)
    while q:
        i = q.popleft()
        d = dist[i]
        y, x = divmod(i, res)
        for dx, dy in ((-1, 0), (1, 0), (0, -1), (0, 1)):
            nx, ny = x + dx, y + dy
            if 0 <= nx < res and 0 <= ny < res:
                j = ny * res + nx
                if dist[j] == -1:
                    dist[j] = d + 1
                    q.append(j)
    return dist


def main():
    args = sys.argv[1:]
    if not args:
        print(__doc__)
        return 1
    path = args[0]
    res = int(args[args.index("--res") + 1]) if "--res" in args else 2048

    filled = load_mask(path, res)
    total = res * res
    empty = total - sum(filled)
    print("== %s" % path)
    print("   resolution      %dx%d" % (res, res))
    print("   island texels   %d (%.2f%%)" % (sum(filled), 100.0 * sum(filled) / total))
    print("   empty texels    %d (%.2f%%)" % (empty, 100.0 * empty / total))

    dist = distance_to_filled(filled, res)
    empties = [dist[i] for i in range(total) if not filled[i]]
    if not empties:
        print("   no empty texels at all")
        return 0

    empties.sort()
    n = len(empties)
    print("   empty-texel distance to nearest island (texels):")
    for p in (50, 90, 95, 99, 100):
        print("     p%-3d %6d" % (p, empties[min(n - 1, int(n * p / 100.0))]))
    print()
    print("   fill budget vs residual black (budget = passes * 8):")
    for passes in (16, 32, 64, 128, 256, 512, 1024, 2048):
        budget = min(res, passes * 8)
        left = sum(1 for d in empties if d > budget)
        print("     passes=%-5d reach=%-5d  black left %8d texels (%.2f%%)"
              % (passes, budget, left, 100.0 * left / total))
    return 0


if __name__ == "__main__":
    sys.exit(main())
