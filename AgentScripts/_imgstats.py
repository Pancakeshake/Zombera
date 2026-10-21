import bpy, sys, os
d = sys.argv[sys.argv.index("--")+1]
for n in ("Shirt_Shell_basecolor_2048","Shirt_Shell_metallic_2048","Shirt_Shell_roughness_2048"):
    p = os.path.join(d, n + ".png")
    img = bpy.data.images.load(p)
    px = list(img.pixels)
    n_px = len(px) // 4
    # mean per channel + fraction of pixels that are essentially black
    sums = [0.0, 0.0, 0.0]
    black = 0
    for i in range(0, len(px), 4):
        r, g, b = px[i], px[i+1], px[i+2]
        sums[0] += r; sums[1] += g; sums[2] += b
        if r < 0.02 and g < 0.02 and b < 0.02:
            black += 1
    print("%-34s mean=(%.3f, %.3f, %.3f)  black_px=%.1f%%" % (
        n, sums[0]/n_px, sums[1]/n_px, sums[2]/n_px, 100.0*black/n_px))
