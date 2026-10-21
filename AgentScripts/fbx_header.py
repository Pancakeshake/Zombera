import struct, sys, os

def find_globalsettings(path):
    data = open(path, "rb").read()
    if not data.startswith(b"Kaydara FBX Binary"):
        return None, data
    # Linear scan for the node names we care about; they are stored as length-prefixed ASCII.
    hits = {}
    for key in (b"UpAxis", b"UpAxisSign", b"FrontAxis", b"FrontAxisSign", b"CoordAxis", b"CoordAxisSign",
                b"OriginalUpAxis", b"OriginalUpAxisSign", b"UnitScaleFactor", b"GlobalSettings"):
        i = data.find(key)
        hits[key.decode()] = i
    return hits, data

def read_int_after(data, key, span=24):
    i = data.find(key.encode())
    if i < 0:
        return None
    # The property follows the name: <len><name><typechar><value>
    p = i + len(key)
    for _ in range(6):
        tc = chr(data[p])
        if tc in "ICY":
            if tc == "I":
                return struct.unpack_from("<i", data, p+1)[0]
            if tc == "Y":
                return struct.unpack_from("<h", data, p+1)[0]
            if tc == "C":
                return data[p+1]
        p += 1
        if p - i > span:
            break
    return None

for label, path in (("ORIGINAL", r"A:\Zombera\Assets\01_Game\04_Zombies\Assets\Nurse\Nurse_Zombie.fbx"),
                    ("MY EXPORT", r"A:\Zombera\artifacts\export\Nurse_rigged.fbx"),
                    ("MY YUP   ", r"A:\Zombera\artifacts\export\Nurse_rigged_yup.fbx"),
                    ("GLOCK    ", r"A:\Zombera\Assets\00_Inbox\Models\Glock.fbx")):
    hits, data = find_globalsettings(path)
    print("=== %s  (%s, %.2f MB)" % (label, os.path.basename(path), len(data)/1024/1024))
    for k in ("UpAxis","UpAxisSign","FrontAxis","FrontAxisSign","CoordAxis","CoordAxisSign",
              "OriginalUpAxis","UnitScaleFactor"):
        v = read_int_after(data, k)
        print("    %-18s = %s" % (k, v))
    print("    GlobalSettings at byte %s" % hits.get("GlobalSettings"))
