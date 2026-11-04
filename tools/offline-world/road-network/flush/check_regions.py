#!/usr/bin/env python3
"""Per-join uncovered-region diagnostic + meshlook-style PNG for STACK seed 1."""
import json, math, os, struct, sys, zlib
from collections import deque
import measure as m

CAP = json.load(open(r"A:\ZomberaTemp\flush\captures\STACK\seed-1.json"))
ROADS = CAP["roads"]
CITY = []
for rr in ROADS:
    if rr["cls"] == "Highway": continue
    p = rr["p"]
    for i in range(len(p) - 1):
        CITY.append((p[i][0], p[i][1], p[i + 1][0], p[i + 1][1]))
OUT = r"A:\Zombera\.claude\worktrees\laughing-villani-0fb154\artifacts\offline-world\road-network\flush"
W = m.N


def endpos(rid, end):
    for rr in ROADS:
        if rr["cls"] == "Highway" and rr["id"] == rid:
            return tuple(rr["p"][0] if end == "start" else rr["p"][-1])
    raise SystemExit("no road " + str(rid))


def png(path, px, w, h):
    raw = bytearray()
    for y in range(h):
        raw.append(0); raw += px[y * w * 3:(y + 1) * w * 3]
    def chunk(t, d):
        c = t + d
        return struct.pack(">I", len(d)) + c + struct.pack(">I", zlib.crc32(c) & 0xffffffff)
    open(path, "wb").write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0)) +
                           chunk(b"IDAT", zlib.compress(bytes(raw), 6)) + chunk(b"IEND", b""))


def render(rid, end, tag):
    cx, cz = endpos(rid, end)
    r = m.Raster(cx, cz)
    for road in ROADS:
        hw = max(1.0, road["w"]) * 0.5 - 0.15
        p = road["p"]
        for i in range(len(p) - 1):
            r.rect(p[i][0], p[i][1], p[i + 1][0], p[i + 1][1], hw, r.band)
    for oi, o in enumerate(CAP["main"]):
        if o["folder"] not in ("Asphalt", "Junctions"): continue
        tgt = r.asp if o["folder"] == "Asphalt" else r.fill
        r.cur_obj = oi + 1
        v, t = o["v"], o["t"]
        for i in range(0, len(t), 3):
            p0, p1, p2 = v[t[i]], v[t[i + 1]], v[t[i + 2]]
            if max(p0[0], p1[0], p2[0]) < r.x0 - 1 or min(p0[0], p1[0], p2[0]) > r.x0 + 2 * m.HALF + 1: continue
            if max(p0[2], p1[2], p2[2]) < r.z0 - 1 or min(p0[2], p1[2], p2[2]) > r.z0 + 2 * m.HALF + 1: continue
            r.tri(p0, p1, p2, tgt, surf=True)
    paved = bytearray(W * W)
    for i in range(W * W):
        if r.asp[i] or r.fill[i]: paved[i] = 1
    unc = bytearray(W * W)
    for i in range(W * W):
        if r.band[i] and not paved[i]: unc[i] = 1
    seen = bytearray(W * W); comps = []
    for i in range(W * W):
        if not unc[i] or seen[i]: continue
        q = deque([i]); seen[i] = 1; cells = []
        while q:
            j = q.popleft(); cells.append(j)
            gx, gz = j % W, j // W
            for nx, nz in ((gx-1,gz),(gx+1,gz),(gx,gz-1),(gx,gz+1)):
                if 0 <= nx < W and 0 <= nz < W:
                    k = nz * W + nx
                    if unc[k] and not seen[k]: seen[k] = 1; q.append(k)
        if len(cells) * m.CELL * m.CELL < 0.05: continue
        xs = [(j % W + 0.5) * m.CELL + r.x0 for j in cells]
        zs = [(j // W + 0.5) * m.CELL + r.z0 for j in cells]
        comps.append({"area": round(len(cells) * m.CELL * m.CELL, 2),
                      "x": round(sum(xs)/len(xs), 1), "z": round(sum(zs)/len(zs), 1),
                      "dist": round(math.hypot(sum(xs)/len(xs)-cx, sum(zs)/len(zs)-cz), 2),
                      "w": round(max(xs)-min(xs), 2), "l": round(max(zs)-min(zs), 2)})
    comps.sort(key=lambda c: c["area"], reverse=True)
    # lanes crossing each component (use largest = the one measured)
    lanes = []
    if comps:
        c = comps[0]
        # rebuild its mask by distance? re-run BFS nearest join as measure does; for the PNG mark
        # every component, and report lanes crossing the largest.
        for lane in CAP["lanes"]:
            P = lane["p"]
            if not P: continue
            if max(q[0] for q in P) < r.x0 or min(q[0] for q in P) > r.x0 + 2*m.HALF: continue
            if max(q[2] for q in P) < r.z0 or min(q[2] for q in P) > r.z0 + 2*m.HALF: continue
            for i in range(len(P)-1):
                ax, az, bx, bz = P[i][0], P[i][2], P[i+1][0], P[i+1][2]
                L = math.hypot(bx-ax, bz-az); n = max(1, int(L/0.25))
                hit = False
                for s in range(n+1):
                    t = s/n; x = ax+(bx-ax)*t; z = az+(bz-az)*t
                    if abs(x-c["x"]) <= c["w"]/2+0.3 and abs(z-c["z"]) <= c["l"]/2+0.3:
                        gx, gz = int((x-r.x0)/m.CELL), int((z-r.z0)/m.CELL)
                        if 0 <= gx < W and 0 <= gz < W and unc[gz*W+gx]:
                            hit = True; break
                if hit: lanes.append(lane["id"]); break
    # PNG: terrain background + asphalt/fill + every uncovered component red, lanes cyan
    w, h = W, W
    px = bytearray(w*h*3)
    terr = m.make_terrain(1)
    for gy in range(h):
        for gx in range(w):
            wz = r.z0 + (gy+0.5)*m.CELL; wx = r.x0 + (gx+0.5)*m.CELL
            shade = max(0.4, min(1.0, 0.7 - (terr(wx+2, wz)-terr(wx-2, wz))*0.05))
            o = ((h-1-gy)*w+gx)*3
            px[o] = int(40*shade); px[o+1] = int(46*shade); px[o+2] = int(42*shade)
    for gy in range(h):
        for gx in range(w):
            i = gy*w+gx; o = ((h-1-gy)*w+gx)*3
            if r.fill[i]: px[o:o+3] = bytes((196,132,46))
            elif r.asp[i]: px[o:o+3] = bytes((140,140,140))
            if unc[i]:
                px[o:o+3] = bytes((220,40,40))
    for lane in CAP["lanes"]:
        P = lane["p"]
        for i in range(len(P)-1):
            ax, az, bx, bz = P[i][0], P[i][2], P[i+1][0], P[i+1][2]
            if max(ax,bx) < r.x0 or min(ax,bx) > r.x0+2*m.HALF: continue
            if max(az,bz) < r.z0 or min(az,bz) > r.z0+2*m.HALF: continue
            L = math.hypot(bx-ax, bz-az); n = max(1, int(L/0.2))
            for s in range(n+1):
                t = s/n; gx = int((ax+(bx-ax)*t-r.x0)/m.CELL); gy = int((az+(bz-az)*t-r.z0)/m.CELL)
                if 0 <= gx < w and 0 <= gy < h:
                    o = ((h-1-gy)*w+gx)*3; px[o:o+3] = bytes((60,180,210))
    # join marker
    jx, jy = int((cx-r.x0)/m.CELL), int((cz-r.z0)/m.CELL)
    for dy in range(-6,7):
        for dx in range(-6,7):
            if dx*dx+dy*dy <= 36 and 0 <= jx+dx < w and 0 <= jy+dy < h:
                o = ((h-1-(jy+dy))*w+jx+dx)*3; px[o:o+3] = bytes((255,255,0))
    png(os.path.join(OUT, "check-%s.png" % tag), px, w, h)
    return {"road": rid, "end": end, "join": [round(cx,2), round(cz,2)],
            "components": comps, "lanes": lanes}


if __name__ == "__main__":
    out = []
    for rid, end, tag in ((200001,"start","s1-200001-start"),(200002,"end","s1-200002-end"),
                          (200005,"start","s1-200005-start"),(200014,"end","s1-200014-end"),
                          (200001,"end","s1-200001-end"),(200005,"end","s1-200005-end")):
        out.append(render(rid, end, tag))
    print(json.dumps(out, indent=1))
    open(os.path.join(OUT, "check-regions.json"), "w").write(json.dumps(out, indent=1))
