import sys

for label, path in (
    ("ORIGINAL ", r"A:\Zombera\Assets\01_Game\04_Zombies\Assets\Nurse\Nurse_Zombie.fbx"),
    ("MY-EXPORT", r"A:\Zombera\artifacts\export\Nurse_rigged.fbx"),
):
    d = open(path, "rb").read()
    i = d.find(b"UpAxis")
    seg = d[i:i + 56]
    print("=== %s  UpAxis at byte %d" % (label, i))
    print("    hex:", " ".join("%02x" % c for c in seg))
    print("    txt:", "".join(chr(c) if 32 <= c < 127 else "." for c in seg))
