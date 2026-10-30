p = "pilot_contact.py"
s = open(p).read()
s = s.replace(
    "def load(p):\n    im = Image.open(p).convert(\"RGB\")\n    im.thumbnail((TILE, TILE - LAB), Image.LANCZOS)\n    return im",
    "def load(p, w=TILE // 2):\n    im = Image.open(p).convert(\"RGB\")\n    im.thumbnail((w, TILE - LAB), Image.LANCZOS)\n    return im")
open(p, "w").write(s)
