import json,math,sys
from collections import defaultdict
base=r"A:\Zombera\.claude\worktrees\laughing-villani-0fb154\artifacts\offline-world\road-network\realnet"
for seed in [1,2,3,7,42]:
  print("SEED",seed)
  for arm in ["head","stack"]:
    data=json.load(open(f"{base}\\{arm}\\seed-{seed}\\roads-final.json"))
    roads=data["polylines"]
    city=[r for r in roads if r["roadClass"]!="Highway"]
    ends=[]
    for r in roads:
      if r["roadClass"]=="Highway":
        ends.append((r["id"],"S",tuple(r["pointsXZ"][0])))
        ends.append((r["id"],"E",tuple(r["pointsXZ"][-1])))
    # union find
    p=list(range(len(ends)))
    def find(x):
      while p[x]!=x:
        p[x]=p[p[x]];x=p[x]
      return x
    def union(a,b):
      a=find(a);b=find(b)
      if a!=b:p[b]=a
    for i in range(len(ends)):
      for j in range(i):
        if (ends[i][2][0]-ends[j][2][0])**2+(ends[i][2][1]-ends[j][2][1])**2 <= .25: union(i,j)
    gs=defaultdict(list)
    for i in range(len(ends)): gs[find(i)].append(i)
    def nearest(pt):
      best=(1e9,None)
      for r in city:
        pts=r["pointsXZ"]
        for k in range(len(pts)-1):
          ax,ay=pts[k];bx,by=pts[k+1]; px,py=pt
          dx,dy=bx-ax,by-ay; l=dx*dx+dy*dy
          if l<=1e-12: t=0
          else: t=max(0,min(1,((px-ax)*dx+(py-ay)*dy)/l))
          qx,qy=ax+t*dx,ay+t*dy
          d=math.hypot(px-qx,py-qy)
          if d<best[0]: best=(d,r["id"],(qx,qy),k)
      return best
    for idx,idxs in sorted(gs.items()):
      if len(idxs)<2: continue
      pts=[ends[i][2] for i in idxs]
      d,rid,q,k=nearest(pts[0])
      print(f" {arm} group {[(ends[i][0],ends[i][1]) for i in idxs]} p={pts[0][0]:.2f},{pts[0][1]:.2f} n={d:.3f} city={rid}")
