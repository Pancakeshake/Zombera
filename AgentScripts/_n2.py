import bpy, sys, os
d = sys.argv[sys.argv.index("--")+1]
img = bpy.data.images.load(os.path.join(d, "Shirt_Shell_normal_2048.png"))
px = list(img.pixels); n = len(px)//4
flat=0; bad=0
for i in range(0,len(px),4):
    b = px[i+2]
    if b > 0.9: flat += 1
    elif b < 0.05: bad += 1
print("RESULT flat=%.1f%% brokenB0=%.1f%%" % (100.0*flat/n, 100.0*bad/n))
