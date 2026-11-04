import json,math
from collections import defaultdict,Counter
base=r"A:\Zombera\.claude\worktrees\laughing-villani-0fb154\artifacts\offline-world\road-network\realnet\stack"
allgroups={}
for seed in [1,2,3,7,42]:
 data=json.load(open(f"{base}\\seed-{seed}\\roads-final.json")); roads=data["polylines"]
 city=[r for r in roads if r["roadClass"]!="Highway"]
 ends=[]
 for r in roads:
  if r["roadClass"]=="Highway":
   for isstart,pt in [(True,tuple(r["pointsXZ"][0])),(False,tuple(r["pointsXZ"][-1]))]:
    ends.append((r["id"],isstart,pt))
 p=list(range(len(ends)))
 def find(x):
  while p[x]!=x:p[x]=p[p[x]];x=p[x]
  return x
 def union(a,b):
  a=find(a);b=find(b)
  if a!=b:p[b]=a
 for i in range(len(ends)):
  for j in range(i):
   if (ends[i][2][0]-ends[j][2][0])**2+(ends[i][2][1]-ends[j][2][1])**2 <= .25:union(i,j)
 gs=defaultdict(list)
 for i in range(len(ends)):gs[find(i)].append(i)
 def nearest(pt):
  best=1e9
  for r in city:
   pts=r["pointsXZ"]
   for k in range(len(pts)-1):
    ax,ay=pts[k];bx,by=pts[k+1];px,py=pt;dx,dy=bx-ax,by-ay;l=dx*dx+dy*dy
    t=0 if l<=1e-12 else max(0,min(1,((px-ax)*dx+(py-ay)*dy)/l))
    d=math.hypot(px-(ax+t*dx),py-(ay+t*dy))
    if d<best:best=d
  return best
 for idxs in gs.values():
  if len(idxs)>=2:
   d=nearest(ends[idxs[0]][2]); allgroups.setdefault(round(d,3),[]).append((seed,[(ends[i][0],'S' if ends[i][1] else 'E') for i in idxs]))
print("weld group distances:",sorted((k,len(v)) for k,v in allgroups.items()))
for k in sorted(allgroups):
 if k>1: print(k,allgroups[k])
# all highway ends distance distribution
D=[]
for seed in [1,2,3,7,42]:
 data=json.load(open(f"{base}\\seed-{seed}\\roads-final.json")); roads=data["polylines"]
 city=[r for r in roads if r["roadClass"]!="Highway"]
 for r in roads:
  if r["roadClass"]!="Highway":continue
  for pt in [r["pointsXZ"][0],r["pointsXZ"][-1]]:
   best=1e9
   for c in city:
    pts=c["pointsXZ"]
    for k in range(len(pts)-1):
     ax,ay=pts[k];bx,by=pts[k+1];px,py=pt;dx,dy=bx-ax,by-ay;l=dx*dx+dy*dy
     t=0 if l<=1e-12 else max(0,min(1,((px-ax)*dx+(py-ay)*dy)/l))
     d=math.hypot(px-(ax+t*dx),py-(ay+t*dy))
     if d<best:best=d
   D.append(round(best,3))
print("all end distance counts <=40:",Counter(x for x in D if x<=40))
print("next smallest >34:",sorted(set(x for x in D if x>34))[:10])
