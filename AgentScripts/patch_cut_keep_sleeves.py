import ast
import io

PATH = r"A:\Zombera\scripts\complete-asset\cut_transfer.py"
text = io.open(PATH, encoding="utf-8").read()

text = text.replace("def decide_source(obj, keep_sleeve_caps=False):",
                    "def decide_source(obj, keep_sleeve_caps=False, keep_sleeves=False):")

old = "        if keep_sleeve_caps and sleeve_inboard_cap(patch, points):"
new = ('''        if keep_sleeves and sleeve_cap(patch, points):
            say("SEAL_KEEP %s faces=%d ring=%d centre=(%.3f, %.3f, %.3f) - a sleeve end, kept whole"
                % (patch["id"], patch["face_count"], len(patch["ring"]),
                   patch["centre"].x, patch["centre"].y, patch["centre"].z))
            continue
        if keep_sleeve_caps and sleeve_inboard_cap(patch, points):''')
text = text.replace(old, new)

text = text.replace("    keep_sleeve_caps = False\n", "    keep_sleeve_caps = False\nkeep_sleeves = False\n", 1)
text = text.replace('''    elif key == "--keep-sleeve-caps":
        keep_sleeve_caps = True
        i += 1''',
                    '''    elif key == "--keep-sleeve-caps":
        keep_sleeve_caps = True
        i += 1
    elif key == "--keep-sleeves":
        keep_sleeves = True
        i += 1''')
text = text.replace("decide_source(source, keep_sleeve_caps)",
                    "decide_source(source, keep_sleeve_caps, keep_sleeves)")

ast.parse(text)
io.open(PATH, "w", encoding="utf-8", newline="\n").write(text)
print("patched", PATH)
for line in text.splitlines():
    if "keep_sleeves" in line or "sleeve_cap(" in line:
        print("   ", line.strip())
