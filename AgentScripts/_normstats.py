import bpy, sys, os
d = sys.argv[sys.argv.index("--")+1]
img = bpy.data.images.load(os.path.join(d, "Shirt_Shell_normal_2048.png"))
px = list(img.pixels)
n_px = len(px)//4
s=[0.0,0.0,0.0]
hist = {}
for i in range(0,len(px),4):
    r,g,b = px[i],px[i+1],px[i+2]
    s[0]+=r; s[1]+=g; s[2]+=b
    k = (round(r,1), round(g,1), round(b,1))
    hist[k] = hist.get(k,0)+1
print("NORMAL mean=(%.3f, %.3f, %.3f)" % (s[0]/n_px, s[1]/n_px, s[2]/n_px))
top = sorted(hist.items(), key=lambda kv:-kv[1])[:5]
for k,v in top:
    print("   rgb%s -> %.1f%%" % (k, 100.0*v/n_px))
