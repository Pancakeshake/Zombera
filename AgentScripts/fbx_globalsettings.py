import zlib, os
for label, path in (("ORIGINAL", r"A:\Zombera\Assets\01_Game\04_Zombies\Assets\Nurse\Nurse_Zombie.fbx"),
                    ("MY EXPORT", r"A:\Zombera\artifacts\export\Nurse_rigged.fbx")):
    data = open(path, "rb").read()
    found = {}
    for key in (b"UpAxis", b"UpAxisSign", b"UnitScaleFactor", b"FrontAxis"):
        i = data.find(key)
        found[key.decode()] = i
    print("=== %s" % label)
    print("   ", found)
    # GlobalSettings node body: read a window of bytes after it and look for the ASCII keys
    g = data.find(b"GlobalSettings")
    if g > 0:
        window = data[g:g+400]
        print("    raw window printable:", "".join(chr(c) if 32 <= c < 127 else "." for c in window[:200]))
