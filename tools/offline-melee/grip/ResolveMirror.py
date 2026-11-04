"""Re-solve with Unity's FBX X mirror: four multi-root views = Rx(-90)*diag(-1,1,1); Katana = diag(-1,1,1)."""
import json, os, shutil, sys
import numpy as np

sys.path.insert(0, os.path.dirname(__file__))
import SolveMeleeGrips as sm

P5 = sm.OUT
M = np.diag([-1.0, 1.0, 1.0])
V = sm.RAW_TO_VIEW @ M
sm.RAW_TO_VIEW = V

data = sm.measured_data()
kat = data["Katana"]
k_pts = M @ sm.read_fbx(os.path.join(sm.MELEE, "Katana", "Model", "Katana_Blade.fbx")).T
k_pts = k_pts.T
k_axis = sm.norm(M @ (np.array(kat["ends"]["tip"]["position"]) - np.array(kat["ends"]["butt"]["position"])))
k_butt = M @ np.array(kat["ends"]["butt"]["position"])
k_edge, k_src = sm.katana_edge(k_pts, k_axis, k_butt, kat["long_axis"]["length_m"])
r_kat = sm.euler_matrix(sm.read_katana_rotation())
target_axis = r_kat @ k_axis
target_edge = r_kat @ k_edge

entries = []
for name in sm.WEAPONS:
    rec = data[name]
    pts = sm.read_fbx(os.path.join(sm.MELEE, name, "Model", name + ".fbx"))
    vpts = (V @ pts.T).T
    axis = sm.norm(V @ np.array(rec["long_axis"]["direction_butt_to_head"]))
    butt = V @ np.array(rec["ends"]["butt"]["position"])
    grip = V @ np.array(rec["right_hand"]["position"])
    length = rec["long_axis"]["length_m"]
    if name == "FryingPan": edge, src = sm.pan_edge(vpts, axis, butt, grip)
    elif name == "Fire_Axe": edge, src = sm.axe_edge(vpts, axis, butt, length)
    elif name == "SledgeHammer": edge, src = sm.sledge_edge(vpts, axis, butt, length)
    else: edge, src = None, "round shaft: roll irrelevant"
    e_ref = sm.perp_basis(axis)[0] if edge is None else edge
    t_ref = sm.perp_basis(target_axis)[0] if edge is None else target_edge
    rot = sm.align(axis, e_ref, target_axis, t_ref)
    det = float(np.linalg.det(rot))
    pos = sm.PALM - rot @ grip
    sup = rec.get("support_hand")
    sup_local = None if not sup else (rot @ (V @ np.array(sup["position"])) + pos).tolist()
    for race in sm.RACES:
        entries.append({
            "weaponName": name, "race": race, "holdStyle": None,
            "holdStyleNote": "GripHoldStyle has no melee value",
            "handLocalPosition": [round(float(x), 9) for x in pos],
            "handLocalRotation": [round(float(x), 9) for x in sm.mat_to_quat(rot)],
            "muzzleLocalPosition": [0, 0, 0], "muzzleLocalDirection": [0, 0, 0],
            "hasSupport": False, "supportLocalPosition": [0, 0, 0],
            "measuredSupportLocalPosition": None if sup_local is None else [round(float(x), 9) for x in sup_local],
            "gripPointView": [round(float(x), 9) for x in grip],
            "gripPointMesh": [round(float(x), 9) for x in np.array(rec["right_hand"]["position"])],
            "gripToPalmErrorMm": round(float(np.linalg.norm(rot @ grip + pos - sm.PALM)) * 1000, 6),
            "determinant": round(det, 9),
            "axisSource": "grip-ends.json long_axis, mirrored x", "edgeSource": src,
            "rawToViewMatrix": V.tolist()})

doc = {"version": 1, "solver": "ResolveMirror.py",
       "reference": {"katanaAxisMeshMirrored": k_axis.tolist(), "katanaEdgeMeshMirrored": k_edge.tolist(),
                     "targetAxisHandLocal": target_axis.tolist(), "targetEdgeHandLocal": target_edge.tolist(),
                     "katanaEdgeSource": k_src, "xMirror": -1},
       "entries": entries}
shutil.copyfile(os.path.join(P5, "melee-grips.json"), os.path.join(P5, "melee-grips.failed-slot1.json"))
json.dump(doc, open(os.path.join(P5, "melee-grips.json"), "w"), indent=1)
print("wrote", len(entries), "entries; dets", sorted({e["determinant"] for e in entries}))
