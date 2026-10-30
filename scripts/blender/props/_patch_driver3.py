p = "run_convert.py"
s = open(p).read()
s = s.replace('''            verdict = gate_row(row, work)
            if strategy == "decimate" and not verdict["pass"]:''',
'''            verdict = gate_row(row, work)
            # pixelwise visible check on the bake's own reference/baked whole renders
            vis_json = os.path.join(work, "visible.json")
            try:
                subprocess.run([sys.executable, os.path.join(ROOT, "scripts", "blender",
                                "props", "pb_visible_quick.py"), vis_json,
                                os.path.join(work, "reference-whole.png"),
                                os.path.join(work, "baked-whole.png")],
                               check=False, capture_output=True, timeout=120)
                if os.path.isfile(vis_json):
                    vv = json.load(open(vis_json))
                    verdict["visible_quick"] = vv
                    if not vv.get("pass", False):
                        verdict["fails"].append("visible median %.2f" % vv.get("median", -1))
            except Exception:
                verdict["fails"].append("visible check error")
            # preview with 1.8 m figure
            try:
                tex = os.path.join(work, "Textures")
                os.makedirs(tex, exist_ok=True)
                for key, suffix in (("basecolor", "BaseColor"), ("normal", "Normal"),
                                    ("MetallicSmoothness", "MetallicSmoothness")):
                    srcp = os.path.join(work, "%s_%s.png" % (stem, key))
                    if os.path.isfile(srcp):
                        shutil.copy2(srcp, os.path.join(tex, "T_%s_%s.png" % (stem, suffix)))
                subprocess.run([BLENDER, "--background", "--factory-startup", "--python",
                                os.path.join(ROOT, "scripts", "blender", "props", "pb_preview.py"),
                                "--", os.path.join(work, stem + ".fbx"), tex, work, "512"],
                               check=False, capture_output=True, timeout=300)
            except Exception:
                pass
            verdict["pass"] = not verdict["fails"]
            if strategy == "decimate" and not verdict["pass"]:''')
open(p, "w").write(s)
