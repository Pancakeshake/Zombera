"""
Generate a tileable chain-link (diamond-weave) texture set.

WHY PROCEDURAL: the project has no chain-link texture at all. fence_chainlinkMat
and fence_chainlink_rightMat reference NOTHING - every texture slot is
fileID 0 - and the only chain-link pixels anywhere live inside the 4096x4096
T_Fence_modular_BaseMap.png atlas, which is not tileable and not sliceable into
a clean repeat. A diamond weave is fully parametric, so generating it gives an
exact, tileable, correctly-scaling result instead.

GEOMETRY OF A REAL CHAIN-LINK FENCE (this is what fixes the numbers):
  A 50 mm mesh means the DIAMONDS are 50 mm across, not the wire spacing.
  With wires at +/-45 degrees, diamonds 50 mm wide come from a perpendicular
  wire spacing of 50/sqrt(2) = 35.4 mm. Choosing N=4 wire lines per family per
  tile therefore gives a tile of 4 * 35.4 mm = 200 mm - which makes the Unity
  material tiling exactly 5 repeats per metre. That round number is not a
  coincidence, it is the reason N=4 was chosen over 12.

Tiling: the weave is built from lines of constant (x+y) and (x-y), which are
invariant under a one-tile shift in x or y, so the result wraps seamlessly in
both axes by construction rather than by blending edges.

Outputs (into --out):
  T_FenceKit_Chainlink_AlbedoAlpha.png   RGBA, straight alpha (alpha = wire)
  T_FenceKit_Chainlink_Normal.png        RGB tangent-space normal

Run:
  python make_chainlink_texture.py --out <dir>
"""

import argparse
import math
import os
import struct
import zlib

SIZE = 1024          # texture resolution
TILE_M = 0.200       # metres covered by one tile (4 x 35.4 mm)
N = 4                # wire lines per family per tile
WIRE_R = 0.0016      # wire radius, metres (3.2 mm wire - standard)
EDGE_AA = 0.30       # softness of the wire edge, in units of wire radius
NORMAL_STRENGTH = 1.35

WIRE_RGB = (0.62, 0.645, 0.665)   # galvanised steel


def write_png(path, width, height, data, colour_type=6):
    """Minimal PNG writer - deterministic, and avoids depending on any imaging
    library being present in whichever interpreter runs this."""
    def chunk(tag, payload):
        return (struct.pack(">I", len(payload)) + tag + payload +
                struct.pack(">I", zlib.crc32(tag + payload) & 0xFFFFFFFF))

    bpp = 4 if colour_type == 6 else 3
    stride = width * bpp
    raw = bytearray()
    for y in range(height):
        raw.append(0)                                  # filter: none
        raw.extend(data[y * stride:(y + 1) * stride])

    out = b"\x89PNG\r\n\x1a\n"
    out += chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, colour_type, 0, 0, 0))
    out += chunk(b"IDAT", zlib.compress(bytes(raw), 9))
    out += chunk(b"IEND", b"")
    with open(path, "wb") as fh:
        fh.write(out)


def build_lut(count, period, to_metres, wire_r):
    """
    Distance-to-nearest-wire over one period, precomputed. Doing this per pixel
    instead would put a round() and two divisions inside a million-iteration
    loop for no benefit - the function only depends on the phase.
    """
    lut = [0.0] * count
    for i in range(count):
        phase = (i + 0.5) / count * period
        d = min(phase, period - phase) * to_metres
        lut[i] = d / wire_r
    return lut


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=r"A:\Zombera\artifacts\blender\fence-kit")
    ap.add_argument("--size", type=int, default=SIZE)
    args = ap.parse_args()
    os.makedirs(args.out, exist_ok=True)

    size = args.size
    period = 1.0 / N
    # Normalised (x+y) units -> perpendicular metres.
    to_metres = TILE_M / math.sqrt(2.0)

    lut_count = 4096
    lut = build_lut(lut_count, period, to_metres, WIRE_R)

    # ---- height field -----------------------------------------------------
    height = [0.0] * (size * size)
    for j in range(size):
        y = (j + 0.5) / size
        row = j * size
        for i in range(size):
            x = (i + 0.5) / size
            ta = lut[int(((x + y) % period) / period * lut_count) & (lut_count - 1)]
            tb = lut[int(((x - y) % period) / period * lut_count) & (lut_count - 1)]
            a = 1.0 - ta * ta
            b = 1.0 - tb * tb
            ha = math.sqrt(a) if a > 0.0 else 0.0
            hb = math.sqrt(b) if b > 0.0 else 0.0
            height[row + i] = ha if ha > hb else hb

    # ---- albedo + alpha ---------------------------------------------------
    rgba = bytearray(size * size * 4)
    for p in range(size * size):
        t_eff = 1.0 - height[p] * height[p]
        t = math.sqrt(t_eff) if t_eff > 0.0 else 1.0     # distance / radius
        cov = (1.0 - t) / EDGE_AA
        if cov < 0.0:
            cov = 0.0
        elif cov > 1.0:
            cov = 1.0

        # Cylindrical shading across the wire. Alpha is driven by coverage so the
        # silhouette is clean; colour is shaded so the wire reads as round.
        shade = 0.46 + 0.54 * height[p]
        o = p * 4
        # RGB is filled EVERYWHERE, including the holes. Leaving holes black is
        # what produces dark halos once the texture is mipped and alpha-clipped.
        rgba[o + 0] = int(max(0.0, min(1.0, WIRE_RGB[0] * shade)) * 255.0 + 0.5)
        rgba[o + 1] = int(max(0.0, min(1.0, WIRE_RGB[1] * shade)) * 255.0 + 0.5)
        rgba[o + 2] = int(max(0.0, min(1.0, WIRE_RGB[2] * shade)) * 255.0 + 0.5)
        rgba[o + 3] = int(cov * 255.0 + 0.5)

    write_png(os.path.join(args.out, "T_FenceKit_Chainlink_AlbedoAlpha.png"),
              size, size, rgba, colour_type=6)

    # ---- normal map -------------------------------------------------------
    # Finite differences of the height field. Cheaper to reason about than an
    # analytic normal per wire family, and it handles the crossings for free.
    rgb = bytearray(size * size * 3)
    inv = 1.0 / (2.0 * (1.0 / size))
    for j in range(size):
        jm = (j - 1) % size
        jp = (j + 1) % size
        for i in range(size):
            im = (i - 1) % size
            ip = (i + 1) % size
            dx = (height[j * size + ip] - height[j * size + im]) * inv
            dy = (height[jp * size + i] - height[jm * size + i]) * inv

            nx = -dx * NORMAL_STRENGTH
            ny = -dy * NORMAL_STRENGTH
            nz = 1.0
            ln = math.sqrt(nx * nx + ny * ny + nz * nz)
            o = (j * size + i) * 3
            rgb[o + 0] = int((nx / ln * 0.5 + 0.5) * 255.0 + 0.5)
            rgb[o + 1] = int((ny / ln * 0.5 + 0.5) * 255.0 + 0.5)
            rgb[o + 2] = int((nz / ln * 0.5 + 0.5) * 255.0 + 0.5)

    write_png(os.path.join(args.out, "T_FenceKit_Chainlink_Normal.png"),
              size, size, rgb, colour_type=2)

    wire_px = WIRE_R / TILE_M * size * 2.0
    print("CHAINLINK_SIZE=%d" % size)
    print("CHAINLINK_TILE_M=%.4f" % TILE_M)
    print("CHAINLINK_TILING_PER_METRE=%.4f" % (1.0 / TILE_M))
    print("CHAINLINK_WIRE_PIXELS=%.1f" % wire_px)
    print("CHAINLINK_DONE")


main()
