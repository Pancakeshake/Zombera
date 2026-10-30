p = "run_convert.py"
s = open(p).read()
s = s.replace('''        for f in os.listdir(work):
            if f.endswith("_source.blend") or f.endswith(".json"):
                pass''',
'''        for srcname, dstname in (("report.json", "report.json"),
                                 ("preview.png", "preview.png"),
                                 ("sheet.png", "comparison.png")):
            if os.path.isfile(os.path.join(work, srcname)):
                shutil.copy2(os.path.join(work, srcname), os.path.join(dst, dstname))''')
s = s.replace('''    for f in os.listdir(work):
        if f.endswith((".png", ".fbx", ".json", "_source.blend")):
            shutil.copy2(os.path.join(work, f), os.path.join(q, f))''',
'''    for f in os.listdir(work):
        if f.endswith((".png", ".fbx", ".json", "_source.blend")):
            shutil.copy2(os.path.join(work, f), os.path.join(q, f))
    if os.path.isfile(os.path.join(work, "sheet.png")):
        shutil.copy2(os.path.join(work, "sheet.png"), os.path.join(q, "comparison.png"))''')
open(p, "w").write(s)
