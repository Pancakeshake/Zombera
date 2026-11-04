import json,sys,os
sys.path.insert(0, r"A:\Zombera\.claude\worktrees\laughing-villani-0fb154\tools\offline-world\road-network")
import measure
root=r"A:\ZomberaTemp\rn06"
for arm in ["head","stack","weld","deadonly"]:
 print("ARM",arm)
 for s in [1,2,3,7,42]:
  j=json.load(open(f"{root}\\out\\{arm}-s{s}.json"))["polylines"]
  ps=[measure.Poly(r["id"],r["roadClass"],[tuple(map(float,q)) for q in r["pointsXZ"]],"x") for r in j]
  comps,_,_=measure.components(ps); sm=measure.summarize(ps,comps,(0,0,12000,12000))
  met=json.load(open(f"{root}\\out\\{arm}-s{s}-metrics.json"))
  print(s,len(j),sm["components"],round(100*sm["largest_share_len"],2),met["WeakComponents"],met["StrongComponents"],met["LargestWeakShare"],met["LargestStrongShare"],str(met["CitiesInLargestStrong"])+"/"+str(met["Cities"]))
