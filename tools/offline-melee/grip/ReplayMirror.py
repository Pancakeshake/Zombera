"""Replay the slot-1 catalog through the real rig chain with Unity's FBX X mirror."""
import json, math, os
import numpy as np
from io_scene_fbx import parse_fbx

P5 = r"A:\Zombera\.claude\worktrees\melee-weapons-da2553\artifacts\melee\p5"
MELEE = r"A:\Zombera\Assets\01_Game\05_Combat\Weapons\Melee"
RX = np.array([[1.,0,0],[0,0,1],[0,-1,0]])   # Rx(-90)
M = np.diag([-1.,1.,1.])
CHAIN = RX @ M
PALM = np.array([-0.07,0,-0.02])

def fbx(path):
    r,_=parse_fbx.parse(path)
    for o in r.elems:
        if o.id==b"Objects":
            for g in o.elems:
                if g.id==b"Geometry":
                    for v in g.elems:
                        if v.id==b"Vertices": return np.array(v.props[0],dtype=float).reshape(-1,3)
    raise ValueError(path)

def qmat(q):
    x,y,z,w=q
    return np.array([[1-2*(y*y+z*z),2*(x*y-z*w),2*(x*z+y*w)],
                     [2*(x*y+z*w),1-2*(x*x+z*z),2*(y*z-x*w)],
                     [2*(x*z-y*w),2*(y*z+x*w),1-2*(x*x+y*y)]])

def axis(pts):
    c=pts.mean(0); q=pts-c; w,v=np.linalg.eigh(q.T@q/len(q)); return v[:,np.argmax(w)],c

def endscore(pts,ax,c,lo,hi):
    m=((pts-c)@ax>=lo)&((pts-c)@ax<=hi); p=pts[m]
    if len(p)==0: return 0
    d=p-c; return float(np.median(np.linalg.norm(d-np.outer(d@ax,ax),axis=1)))

def measure(entry, mesh, name, hs):
    R=qmat(entry["handLocalRotation"]); t=np.array(entry["handLocalPosition"]); g=np.array(entry["gripPointView"])
    pts=CHAIN@mesh.T; pts=pts.T
    g=R.T@(PALM-t); loc=PALM-R@((1/hs)*g)
    pts=hs*(loc+(R@(pts.T*(1/hs))).T)
    ax,c=axis(pts); u0=np.min((pts-c)@ax); u1=np.max((pts-c)@ax)
    lo=endscore(pts,ax,c,u0,u0+0.1*(u1-u0)); hi=endscore(pts,ax,c,u1-0.1*(u1-u0),u1)
    if (lo>=hi)!=(name=="Pool_cue"): ax=-ax
    # actual view: parent hand identity
    world=pts
    palm=hs*PALM
    slab=world[np.abs((world-palm)@ax)<=0.015]
    if len(slab)<4: slab=world[np.abs((world-palm)@ax)<=0.030]
    if len(slab)<4: return {"palmMm":None,"radiusMm":None,"axisDeg":None}
    e1=np.cross(ax,[0,0,1] if abs(ax[2])<0.9 else [1,0,0]); e1/=np.linalg.norm(e1); e2=np.cross(ax,e1)
    a=(slab-palm)@e1; b=(slab-palm)@e2
    cen=palm+e1*(a.min()+a.max())/2+e2*(b.min()+b.max())/2
    rad=float(np.max(np.linalg.norm(slab-cen,axis=1)))
    target=np.array(json.load(open(os.path.join(P5,"melee-grips.json")))["reference"]["targetAxisHandLocal"])
    deg=math.degrees(math.acos(max(-1,min(1,abs(float(ax@target))))))
    return {"palmMm":round(float(np.linalg.norm(cen-palm))*1000,3),"radiusMm":round(rad*1000,3),"axisDeg":round(deg,3)}

doc=json.load(open(os.path.join(P5,"melee-grips.json")))
out={}
for name in ["FryingPan","Fire_Axe","Pool_cue","SledgeHammer"]:
    mesh=fbx(os.path.join(MELEE,name,"Model",name+".fbx"))
    for race in ["HumanMale","HumanFemale"]:
        e=next(x for x in doc["entries"] if x["weaponName"]==name and x["race"]==race)
        out[name+"_"+race]=measure(e,mesh,name,0.968231 if race=="HumanMale" else 0.880352)
json.dump(out,open(os.path.join(P5,"mirror-replay.json"),"w"),indent=1)
print(json.dumps(out,indent=1))
