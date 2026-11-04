"""Read-only: check real generated prefabs + their same-name ledgers. Writes nothing under Assets."""
import glob, os, re, sys, json
from collections import Counter, deque

ROOT = r"A:/Zombera"
OUT = ROOT + "/Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete"


def instances(path):
    """yield name, x, y, z, parent per PrefabInstance"""
    text = open(path, encoding="utf-8", errors="replace").read()
    for chunk in text.split("--- !u!")[1:]:
        if not chunk.startswith("1001 "):
            continue
        name = re.search(r"propertyPath: m_Name\s+value: (.+)", chunk)
        if not name:
            continue
        pos = {}
        for ax in "xyz":
            m = re.search(r"propertyPath: m_LocalPosition\.%s\s+value: (\S+)" % ax, chunk)
            pos[ax] = float(m.group(1)) if m else 0.0
        par = re.search(r"m_TransformParent: \{fileID: (\d+)", chunk)
        yield name.group(1).strip(), pos["x"], pos["y"], pos["z"], par.group(1) if par else ""


def parse_ledger(path):
    levels = {}
    cur = None
    lines = open(path, encoding="utf-8", errors="replace").read().splitlines()
    i = 0
    while i < len(lines):
        ln = lines[i]
        m = re.match(r"L(\d+) grid=(\d+)x(\d+).*frontDoorCells=(.*)", ln)
        if m:
            cur = {"w": int(m[2]), "d": int(m[3]), "front": m[4], "grid": {}, "legend": {}, "pairs": []}
            levels[int(m[1])] = cur
        elif cur is not None and ln.strip().startswith("pair=") and "walls=" in ln:
            mm = re.search(r"doorways=(\d+)\s+archTiles=(\d+)\s+walls=(\d+)", ln)
            cur["pairs"].append(tuple(int(x) for x in mm.groups()))
        elif cur is not None and re.match(r"\s+iz=\d+", ln):
            iz = int(re.search(r"iz=(\d+)", ln)[1])
            for ix, c in enumerate(ln.split()[1:]):
                cur["grid"][(ix, iz)] = c
        elif cur is not None and ln.strip().startswith("legend:"):
            for k, v in re.findall(r"(\S)=(\w+)", ln):
                cur["legend"][k] = v
        i += 1
    return levels


def edge_of(x, z, w, d):
    """Interior seam edge at a position, or None. Cell centre (3ix,3iz)."""
    fx, fz = (x + 1.5) / 3, (z + 1.5) / 3
    # AlongZ piece: x on a seam (3ix+1.5), z on a centre
    nx, nz = round(x / 3), round(z / 3)
    near_seam_x = abs(fx - round(fx)) < 0.1
    near_seam_z = abs(fz - round(fz)) < 0.1
    if near_seam_x and not near_seam_z:
        ix = round(fx) - 1
        return ((ix, nz), (ix + 1, nz)) if 0 <= ix < w - 1 and 0 <= nz < d else None
    if near_seam_z and not near_seam_x:
        iz = round(fz) - 1
        return ((nx, iz), (nx, iz + 1)) if 0 <= iz < d - 1 and 0 <= nx < w else None
    return None


def arch_edge(x, z, w, d):
    """Arch pivot: seam axis carries the 0.05 pull, run axis sits exactly on the tile's low end."""
    pulled_x = abs(abs((x + 1.5) / 3 - round((x + 1.5) / 3)) * 3 - 0.05) < 0.02
    if pulled_x:
        ix = round((x + 1.5) / 3) - 1; iz = round((z + 1.5) / 3)
        return ((ix, iz), (ix + 1, iz)) if 0 <= ix < w - 1 and 0 <= iz < d else None
    iz = round((z + 1.5) / 3) - 1; ix = round((x + 1.5) / 3)
    return ((ix, iz), (ix, iz + 1)) if 0 <= iz < d - 1 and 0 <= ix < w else None


def analyse(prefab):
    name = os.path.basename(prefab)[:-7]
    led = ROOT + "/artifacts/house-plan-%s.txt" % name
    levels = parse_ledger(led)
    pieces = list(instances(prefab))
    res = {"name": name, "levels": []}
    for lv, L in levels.items():
        w, d, g = L["w"], L["d"], L["grid"]
        if not g:
            continue
        solid, door, arch, name_ok, name_bad, off = {}, {}, {}, 0, 0, 0
        for n, x, y, z, _ in pieces:
            m = re.match(r"IntWall_(\d+)_(\d+)_\d+$", n)
            kind = "wall" if m else None
            md = re.match(r"IntWall_DoorFrame_(\d+)_(\d+)", n)
            ma = re.match(r"Arch(?:Header)?_(\d+)_(\d+)_", n)
            if md: kind = "door"
            if ma: kind = "arch"
            if not kind:
                continue
            lvl = round(y / 3.0) if abs(y) > 0.5 else 0
            res.setdefault("ys", Counter())[round(y, 2)] += 1
            if len(levels) > 1:
                continue  # multi-level parents unresolved; single-level only
            e = arch_edge(x, z, w, d) if kind == "arch" else edge_of(x, z, w, d)
            if e is None:
                off += 1
                continue
            {"wall": solid, "door": door, "arch": arch}[kind].setdefault(e, []).append(n)
        boundary = []
        for (ix, iz), r in g.items():
            for o in ((ix + 1, iz), (ix, iz + 1)):
                if o in g and g[o] != r:
                    boundary.append(((ix, iz), o))
        holes = [e for e in boundary if e not in solid and e not in door and e not in arch]
        same_room_walls = [e for e in solid if g.get(e[0]) == g.get(e[1])]
        both = [e for e in solid if e in door or e in arch]
        fm = re.match(r"\((\d+),(\d+)\)", L["front"])
        start = (int(fm[1]), int(fm[2])) if fm else (0, 0)
        if start not in g:
            start = sorted(g)[0]
        def flood(block_holes):
            seen = {start}; q = deque([start])
            while q:
                c = q.popleft()
                for o in ((c[0]+1,c[1]),(c[0]-1,c[1]),(c[0],c[1]+1),(c[0],c[1]-1)):
                    if o not in g or o in seen: continue
                    e = (min(c,o), max(c,o))
                    if e in solid and e not in door and e not in arch: continue
                    if block_holes and g[c] != g[o] and e not in door and e not in arch: continue
                    seen.add(o); q.append(o)
            return set(g[c] for c in seen)
        rooms = set(g.values())
        res["levels"].append(dict(holesAll=holes, level=lv, w=w, d=d, rooms=len(rooms), single=len(levels) == 1,
            boundary=len(boundary), holes=len(holes), solid=len(solid), door=len(door), arch=len(arch),
            off=off, sameRoomWalls=len(same_room_walls), wallAndOpening=len(both),
            unreachable=len(rooms - flood(False)), unreachableNoHoles=len(rooms - flood(True)),
            holeSample=holes[:3], pairs=len(L["pairs"]), pairsWalls0=sum(1 for p in L["pairs"] if p[2] == 0)))
    return res


def main():
    results = [analyse(p) for p in sorted(glob.glob(OUT + "/**/*.prefab", recursive=True))]
    for r in results:
        for l in r["levels"]:
            if not l["single"]:
                print(r["name"], "L%d multi-level, skipped" % l["level"], "ys", dict(r.get("ys", {})))
                continue
            print("%-36s %2dx%-2d rooms=%2d bnd=%2d holes=%2d solid=%2d door=%2d arch=%2d off=%d sameRoom=%d both=%d unreach=%d unreachNoHoles=%d" % (
                r["name"], l["w"], l["d"], l["rooms"], l["boundary"], l["holes"], l["solid"], l["door"], l["arch"], l["off"],
                l["sameRoomWalls"], l["wallAndOpening"], l["unreachable"], l["unreachableNoHoles"]))
    single = [l for r in results for l in r["levels"] if l["single"]]
    for r in results:
        for l in r["levels"]:
            if l["single"] and (l["holes"] or l["unreachable"] or l["off"]):
                print("DETAIL", r["name"], "holes", l["holesAll"])
    print("SINGLE-LEVEL", len(single), "with holes", sum(1 for l in single if l["holes"]),
          "unreach", sum(1 for l in single if l["unreachable"]), "unreachNoHoles", sum(1 for l in single if l["unreachableNoHoles"]))
    # ledger-wide: every ledger's boundary accounting
    tot = Counter()
    for p in glob.glob(ROOT + "/artifacts/house-plan-*.txt"):
        for L in parse_ledger(p).values():
            tot["pairs"] += len(L["pairs"])
            tot["walls0"] += sum(1 for x in L["pairs"] if x[2] == 0)
    print("LEDGERS pairs/walls=0", dict(tot))


main()
