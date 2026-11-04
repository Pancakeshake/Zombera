"""Glock Unity cloud vs raw FBX through the melee chain, with and without the X flip."""
import json, os
import numpy as np
from io_scene_fbx import parse_fbx

P5 = r"A:\Zombera\.claude\worktrees\melee-weapons-da2553\artifacts\melee\p5"
GLO = r"A:\Zombera\Assets\01_Game\05_Combat\Weapons\Pistol\Glock\Model\Glock.fbx"
CLOUD = r"A:\Zombera\.claude\worktrees\peaceful-raman-1460ce\tools\offline-weapons\grip\out\weapon-clouds.json"
RX = np.array([[1.,0,0],[0,0,1],[0,-1,0]]); M = np.diag([-1.,1.,1.])

def fbx(p):
    r,_=parse_fbx.parse(p)
    for o in r.elems:
        if o.id==b"Objects":
            for g in o.elems:
                if g.id==b"Geometry":
                    for v in g.elems:
                        if v.id==b"Vertices": return np.array(v.props[0],dtype=float).reshape(-1,3)
    raise ValueError(p)

raw=fbx(GLO); cloud=json.load(open(CLOUD)); g=next(w for w in cloud["weapons"] if w["id"]=="Glock"); pts=np.array(g["points"],dtype=float)

def nearest(a,b,chunk=400):
    ds=[]
    for i in range(0,len(a),chunk):
        d=a[i:i+chunk,None,:]-b[None,:,:]
        ds.append(np.sqrt(np.min(np.sum(d*d,axis=2),axis=1)))
    v=np.concatenate(ds); return v

def stats(chain):
    t=(chain@raw.T).T
    v=nearest(t,pts)
    return {"maxMm":round(float(v.max())*1000,3),"medianMm":round(float(np.median(v))*1000,3),"nChain":len(t),"nCloud":len(pts)}

out={
 "cloudSource":{"prefab":g["prefab"],"vertexCount":g["vertexCount"],"boundsMin":g["boundsMin"],"boundsMax":g["boundsMax"],
   "writer":"No weapon-clouds writer found in the worktree. SyntheticWeapons.BuildClouds (solver/Core/SyntheticWeapons.cs:58) writes prefab 'Synthetic/<id>.prefab' and 3000 points; this file has the real Glock.prefab path and 6779 points, so it is NOT that synthetic path. No Unity dumper source exists here to prove a Unity dump; independence is not established by file provenance.",
   "independence":"unproven by source; values match the flipped chain, so it behaves like a Unity view-root dump."},
 "chainWithXFlip":stats(RX@M),
 "chainNoXFlip":stats(RX)}
json.dump(out,open(os.path.join(P5,"vertex-control.json"),"w"),indent=1)
print(json.dumps(out,indent=1))
