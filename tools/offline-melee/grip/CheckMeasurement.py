"""Offline check of the probe measurement on real FBX vertices through the raw->view chain."""
import json
import math
import os
import sys

import numpy as np
from io_scene_fbx import parse_fbx

P5 = r"A:\Zombera\.claude\worktrees\melee-weapons-da2553\artifacts\melee\p5"
MELEE = r"A:\Zombera\Assets\01_Game\05_Combat\Weapons\Melee"
RAW_TO_VIEW = np.array([[1.0, 0, 0], [0, 0, 1], [0, -1, 0]]) @ np.diag([-1.0, 1.0, 1.0])
PALM = np.array([-0.07, 0.0, -0.02])
TARGET = None


def fbx(path):
    root, _ = parse_fbx.parse(path)
    for e in root.elems:
        if e.id == b"Objects":
            for g in e.elems:
                if g.id == b"Geometry":
                    for v in g.elems:
                        if v.id == b"Vertices":
                            return np.array(v.props[0], dtype=float).reshape(-1, 3)
    raise ValueError(path)


def euler(q):
    x, y, z, w = q
    return np.array([
        [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
        [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
        [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def pca_axis(pts):
    c = pts.mean(axis=0)
    q = pts - c
    w, v = np.linalg.eigh(q.T @ q / len(q))
    ax = v[:, np.argmax(w)]
    return ax, c


def end_score(pts, ax, c, lo, hi):
    p = pts[(pts - c) @ ax >= lo]
    p = p[(p - c) @ ax <= hi]
    if len(p) == 0:
        return 0
    d = p - c
    r = np.linalg.norm(d - np.outer(d @ ax, ax), axis=1)
    return float(np.median(r))


def world_points(entry, mesh_pts, scale):
    rc = euler(entry["rotation"])
    t = np.array(entry["position"])
    grip = rc.T @ (PALM - t)
    loc = PALM - rc @ (scale * grip)
    return (loc + (rc @ (mesh_pts.T * scale)).T) * 1.0 if False else loc + (rc @ (mesh_pts.T)).T * scale + 0.0


def measure(entry, mesh_pts, hand_scale):
    # probe chain: world = handPos + Rh*(localPos + Rc*(localScale * v)); handPos=0, Rh=I, handLossy=s
    rc = euler(entry["rotation"])
    t = np.array(entry["position"])
    local_scale = 1.0 / hand_scale
    grip = rc.T @ (PALM - t)
    loc = PALM - rc @ (local_scale * grip)
    pts = hand_scale * (loc + (rc @ (mesh_pts.T * local_scale)).T)
    palm = hand_scale * PALM
    ax, c = pca_axis(pts)
    u0 = np.min((pts - c) @ ax); u1 = np.max((pts - c) @ ax)
    lo = end_score(pts, ax, c, u0, u0 + 0.1 * (u1 - u0))
    hi = end_score(pts, ax, c, u1 - 0.1 * (u1 - u0), u1)
    if (lo >= hi) != (entry["weapon"] == "Pool_cue"):
        ax = -ax
    slab = pts[np.abs((pts - palm) @ ax) <= 0.015]
    if len(slab) < 4:
        slab = pts[np.abs((pts - palm) @ ax) <= 0.030]
    if len(slab) < 4:
        return {"palmMm": None, "radiusMm": None, "axisDeg": None, "slabMm": 30}
    e1 = np.cross(ax, [0, 0, 1] if abs(ax[2]) < 0.9 else [1, 0, 0]); e1 /= np.linalg.norm(e1)
    e2 = np.cross(ax, e1)
    a = (slab - palm) @ e1; b = (slab - palm) @ e2
    centre = palm + e1 * (a.min() + a.max()) / 2 + e2 * (b.min() + b.max()) / 2
    rad = float(np.max(np.linalg.norm(slab - centre, axis=1)))
    target = np.array(TARGET)
    deg = math.degrees(math.acos(max(-1, min(1, abs(float(ax @ target))))))
    return {"palmMm": round(float(np.linalg.norm(centre - palm)) * 1000, 3),
            "radiusMm": round(rad * 1000, 3), "axisDeg": round(deg, 3),
            "slabMm": 15 if len(pts[np.abs((pts - palm) @ ax) <= 0.015]) >= 4 else 30}


new = json.load(open(os.path.join(P5, "melee-grips.json")))
old = json.load(open(os.path.join(P5, "melee-grips.before-chain.json")))
failed = json.load(open(os.path.join(P5, "melee-grips.failed-slot1.json")))
TARGET = new["reference"]["targetAxisHandLocal"]
out = {"targetAxisHandLocal": TARGET, "scales": [1.0, 0.531], "new": {}, "failedSlot1": {}, "beforeChain": {}}
for name in ["FryingPan", "Fire_Axe", "Pool_cue", "SledgeHammer"]:
    mesh = fbx(os.path.join(MELEE, name, "Model", name + ".fbx"))
    mesh = (RAW_TO_VIEW @ mesh.T).T
    for label, doc in (("new", new), ("failedSlot1", failed), ("beforeChain", old)):
        e = next(x for x in doc["entries"] if x["weaponName"] == name and x["race"] == "HumanMale")
        entry = {"weapon": name, "position": e["handLocalPosition"], "rotation": e["handLocalRotation"]}
        out[label][name] = {"handScale1": measure(entry, mesh, 1.0), "handScale0531": measure(entry, mesh, 0.531)}
json.dump(out, open(os.path.join(P5, "offline-check.json"), "w"), indent=1)
print(json.dumps(out, indent=1))
