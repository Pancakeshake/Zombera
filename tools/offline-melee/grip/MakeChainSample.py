"""32 real polygon-referenced raw vertices and their chain predictions for the slot probe.

Every sample is a vertex that a polygon actually references: 24 evenly spaced over the
referenced vertex array, plus 8 extreme referenced vertices (argmin/argmax of x, y, z and
the two ends of the longest principal axis). Duplicates are allowed. The JSON shape is
unchanged (32 raw / predictedWithFlip / predictedNoFlip rows per weapon).
"""
import json, os, sys, types
import numpy as np

# parse_fbx without importing io_scene_fbx/__init__.py (it needs bpy). Works with the
# Blender-bundled python.exe as well as inside Blender.
ADDONS = r"C:\Program Files\Blender Foundation\Blender 5.1\5.1\scripts\addons_core"
if ADDONS not in sys.path:
    sys.path.insert(0, ADDONS)
if "io_scene_fbx" not in sys.modules:
    _pkg = types.ModuleType("io_scene_fbx")
    _pkg.__path__ = [os.path.join(ADDONS, "io_scene_fbx")]
    sys.modules["io_scene_fbx"] = _pkg
from io_scene_fbx import parse_fbx

P5=r"A:\Zombera\.claude\worktrees\melee-weapons-da2553\artifacts\melee\p5"
MELEE=r"A:\Zombera\Assets\01_Game\05_Combat\Weapons\Melee"
RX=np.array([[1.,0,0],[0,0,1],[0,-1,0]]); M=np.diag([-1.,1.,1.])

def fbx(p):
    r,_=parse_fbx.parse(p)
    for o in r.elems:
        if o.id==b"Objects":
            for g in o.elems:
                if g.id==b"Geometry":
                    verts=poly=None
                    for v in g.elems:
                        if v.id==b"Vertices": verts=np.array(v.props[0],dtype=float).reshape(-1,3)
                        elif v.id==b"PolygonVertexIndex": poly=np.array(v.props[0],dtype=np.int64)
                    if verts is not None:
                        return verts,poly
    raise ValueError(p)

def referenced(pts,poly):
    if poly is None:
        return pts
    v=poly.copy(); v[v<0]=-v[v<0]-1
    return pts[np.unique(v)]

def samples(ref):
    """24 linspace vertices + 8 extreme vertices, all drawn from polygon-referenced vertices."""
    idx=np.linspace(0,len(ref)-1,24).astype(int)
    ext=[]
    for axis in range(3):
        ext.append(ref[np.argmin(ref[:,axis])])
        ext.append(ref[np.argmax(ref[:,axis])])
    c=ref.mean(0)
    w,v=np.linalg.eigh((ref-c).T@(ref-c)/len(ref))
    ax=v[:,np.argmax(w)]
    proj=(ref-c)@ax
    ext.append(ref[np.argmin(proj)])
    ext.append(ref[np.argmax(proj)])
    return np.vstack([ref[idx],np.array(ext)])

out={"chainWithFlip":(RX@M).tolist(),"chainNoFlip":RX.tolist(),"weapons":{}}
for name in ["FryingPan","Fire_Axe","Pool_cue","SledgeHammer"]:
    raw,poly=fbx(os.path.join(MELEE,name,"Model",name+".fbx")); s=samples(referenced(raw,poly))
    out["weapons"][name]={"raw":[p.tolist() for p in s],
        "predictedWithFlip":[(RX@M@p).tolist() for p in s],
        "predictedNoFlip":[(RX@p).tolist() for p in s]}
# Katana single node: offset replaces root, only the X flip
raw,poly=fbx(os.path.join(MELEE,"Katana","Model","Katana_Blade.fbx")); s=samples(referenced(raw,poly))
out["weapons"]["Katana"]={"raw":[p.tolist() for p in s],
    "predictedWithFlip":[(M@p).tolist() for p in s],"predictedNoFlip":[p.tolist() for p in s]}
json.dump(out,open(os.path.join(P5,"chain-sample.json"),"w"),indent=1)
print("samples",len(s),"weapons",len(out["weapons"]))
