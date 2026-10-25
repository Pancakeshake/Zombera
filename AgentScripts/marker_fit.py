"""FIT the shirt to the body from the marker pairs, and measure where it cannot follow.

Both sets are in hand: 20 cleaned retopo landmarks (`retopo-landmarks.json`, snapped and L/R averaged) and the
user's 24 body landmarks (`body-landmarks.json`). 19 of them pair by name.

A SINGLE SIMILARITY IS FITTED FIRST (Umeyama: rotation + uniform scale + translation, least squares over all 19
pairs). It is the most the whole garment can do with one transform, so its residuals are the honest answer to
"does a marker fit work": every pair it misses is a place the shirt's marker cannot reach the body's.

    blender -b clothes-fit/build75.blend --python AgentScripts/marker_fit.py
"""
import json
import os

import bpy
import numpy as np
from mathutils import Matrix, Vector

OUT = r"A:\Zombera\clothes-fit\markers\marker-fit.blend"
REPORT = r"A:\Zombera\clothes-fit\markers\marker-fit.txt"
RENDER = r"A:\Zombera\clothes-fit\markers\marker-fit.png"

GARMENT_JSON = r"A:\Zombera\clothes-fit\markers\retopo-landmarks.json"
BODY_JSON = r"A:\Zombera\clothes-fit\markers\body-landmarks.json"
RETOPO_BLEND = r"A:\Zombera\clothes-fit\swat-retopo\padded-armour\Swat Armour_padded.blend"

lines = []


def say(msg=""):
    lines.append(msg)
    print(msg, flush=True)


garment = {k: Vector(v) for k, v in json.load(open(GARMENT_JSON, encoding="utf-8")).items()}
body = {k: Vector(v) for k, v in json.load(open(BODY_JSON, encoding="utf-8")).items()}

pairs = []
for name, point in sorted(garment.items()):
    twin = body.get("B_" + name)
    if twin is not None:
        pairs.append((name, point, twin))

say("=" * 92)
say("MARKER FIT  -  one similarity, %d pairs" % len(pairs))
say("=" * 92)
for name, _p, _q in pairs:
    say("  %-12s paired with B_%s" % (name, name))
say("")

P = np.array([[p.x, p.y, p.z] for _n, p, _q in pairs])
Q = np.array([[q.x, q.y, q.z] for _n, _p, q in pairs])
count = len(pairs)

mu_p, mu_q = P.mean(axis=0), Q.mean(axis=0)
Pc, Qc = P - mu_p, Q - mu_q
H = Pc.T @ Qc / count
U, S, Vt = np.linalg.svd(H)
flip = np.sign(np.linalg.det(Vt.T @ U.T))
D = np.diag([1.0, 1.0, flip])
R = Vt.T @ D @ U.T
scale = np.trace(np.diag(S) @ D) / ((Pc ** 2).sum() / count)
t = mu_q - scale * (R @ mu_p)

say("similarity: scale %.4f   rotation (%s)   translation (%.4f, %.4f, %.4f)"
    % (scale, ", ".join("%.1f deg" % np.degrees(a) for a in
                        [np.arctan2(R[1, 0], R[0, 0]), np.arcsin(-R[2, 0]), np.arctan2(R[2, 1], R[2, 2])]),
       t[0], t[1], t[2]))
say("")

residuals = []
for name, p, q in pairs:
    moved = scale * (R @ np.array([p.x, p.y, p.z])) + t
    residuals.append(((Vector(moved) - q).length, name))
say("residual per pair after the fit (shirt marker -> body marker):")
for distance, name in sorted(residuals, reverse=True):
    say("  %-12s %7.4f m" % (name, distance))
worst = sorted(residuals, reverse=True)[0][0]
say("")
say("worst %.4f m   mean %.4f m   under 30 mm: %d of %d"
    % (worst, sum(d for d, _ in residuals) / len(residuals),
       sum(1 for d, _ in residuals if d <= 0.030), len(residuals)))

# ---- bring the retopo into this file, transform a COPY, and leave it beside the body
with bpy.data.libraries.load(RETOPO_BLEND, link=False) as (source, target):
    target.objects = [name for name in source.objects if name == "Swat Armour"]
retopo = target.objects[0]
if retopo is None:
    raise SystemExit("no 'Swat Armour' in %s" % RETOPO_BLEND)
retopo.name = "Swat Armour_MARKERFIT"
bpy.context.scene.collection.objects.link(retopo)

transform = (Matrix.Translation(Vector(t))
             @ Matrix([list(map(float, row)) for row in R]).to_4x4()
             @ Matrix.Scale(float(scale), 4))
retopo.matrix_world = transform @ retopo.matrix_world

fit_collection = bpy.data.collections.new("MarkerFit")
bpy.context.scene.collection.children.link(fit_collection)

say("")
say("placed %s at scale %.4f" % (retopo.name, scale))

# markers on the placed copy, so the residuals can be seen as well as read
for name, p, _q in pairs:
    moved = Vector(scale * (R @ np.array([p.x, p.y, p.z])) + t)
    bpy.ops.mesh.primitive_uv_sphere_add(radius=0.012, location=moved, segments=16, ring_count=8)
    sphere = bpy.context.active_object
    sphere.name = "FIT_" + name
    mat = bpy.data.materials.get("FIT_MARK")
    if mat is None:
        mat = bpy.data.materials.new("FIT_MARK")
        mat.use_nodes = True
        emit = mat.node_tree.nodes.new("ShaderNodeEmission")
        emit.inputs["Color"].default_value = (1.0, 0.25, 0.6, 1.0)
        emit.inputs["Strength"].default_value = 1.8
        out = mat.node_tree.nodes.new("ShaderNodeOutputMaterial")
        mat.node_tree.links.new(emit.outputs["Emission"], out.inputs["Surface"])
    sphere.data.materials.append(mat)
    sphere.show_in_front = True
    for old in list(sphere.users_collection):
        old.objects.unlink(sphere)
    fit_collection.objects.link(sphere)

os.makedirs(os.path.dirname(OUT), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=OUT)
say("SAVED %s" % OUT)

with open(REPORT, "w", encoding="utf-8") as handle:
    handle.write("\n".join(lines) + "\n")
print("DONE", flush=True)
