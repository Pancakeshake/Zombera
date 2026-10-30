"""Backfill sha1 + source_path into published pass-through JSONs (JSON only)."""
import csv
import hashlib
import json
import os
import shutil
import sys
import time

from PIL import Image, ImageChops, ImageStat

ROOT = r"A:\Condran_Game_Assets\Condran_Cleaned_Models"
BACKUP_ROOT = r"A:\Zombera\artifacts\asset-library\discovery"
INVENTORY = r"A:\Zombera\artifacts\asset-library\inventory.csv"
EXTS = {".png", ".jpg", ".jpeg", ".tga", ".exr", ".bmp", ".tif", ".tiff"}
IMG_FIELDS = ("sha1", "source_path", "source_reason", "source_match")


def sha1(path):
    h = hashlib.sha1()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def thumb(path):
    try:
        with Image.open(path) as im:
            return im.convert("RGB").resize((24, 24), Image.LANCZOS)
    except Exception:
        return None


def pixel_diff(a, b):
    if a is None or b is None:
        return 999.0
    return ImageStat.Stat(ImageChops.difference(a, b)).mean[0]


def resolution(path):
    try:
        with Image.open(path) as im:
            return im.size
    except Exception:
        return None


def load_inventory():
    rows = {}
    if not os.path.isfile(INVENTORY):
        return rows
    with open(INVENTORY, "r", encoding="utf-8-sig", newline="") as f:
        for row in csv.DictReader(f):
            rel = (row.get("relpath") or "").replace("/", "\\").casefold()
            if rel:
                rows[rel] = row
    return rows


def candidates(src_dir, row):
    out = []
    for d in (src_dir, os.path.join(src_dir, "Textures"),
              os.path.join(src_dir, "textures")):
        if not os.path.isdir(d):
            continue
        for name in os.listdir(d):
            p = os.path.join(d, name)
            if os.path.isfile(p) and os.path.splitext(name)[1].lower() in EXTS:
                out.append(p)
    if row:
        for p in (row.get("linked_missing_found_paths") or "").split(";"):
            p = p.strip()
            if p and os.path.isfile(p) and os.path.splitext(p)[1].lower() in EXTS:
                out.append(p)
    return list(dict.fromkeys(out))


def main():
    stamp = time.strftime("%Y%m%d-%H%M%S")
    backup = os.path.join(BACKUP_ROOT, "json-backup-%s" % stamp)
    inv = load_inventory()
    files = []
    for dirpath, dirnames, names in os.walk(ROOT):
        dirnames[:] = [d for d in dirnames if d not in (".staging", "_rejected")]
        for n in names:
            if n.lower().endswith(".json"):
                files.append(os.path.join(dirpath, n))
    files.sort()
    stats = {"files": 0, "texture_entries": 0, "sha1": 0, "source_found": 0,
             "null": 0, "reasons": {}, "match_kind": {}}
    for path in files:
        try:
            with open(path, "r", encoding="utf-8") as f:
                data = json.load(f)
        except (OSError, ValueError):
            continue
        if not isinstance(data, dict) or data.get("tool") != "pass_through":
            continue
        cat = (data.get("published") or {}).get("category") or "Unknown"
        sub = (data.get("published") or {}).get("subcategory") or "Unknown"
        asset = data.get("asset_name") or os.path.splitext(os.path.basename(path))[0]
        dst = os.path.join(backup, cat, sub, "%s.json" % asset)
        os.makedirs(os.path.dirname(dst), exist_ok=True)
        shutil.copy2(path, dst)
        stats["files"] += 1

        src_fbx = ((data.get("source") or {}).get("fbx") or "")
        src_dir = os.path.dirname(src_fbx) if src_fbx else ""
        rel = ((data.get("source") or {}).get("relpath") or "").casefold()
        cand = candidates(src_dir, inv.get(rel)) if src_dir else []
        cand_info = {}
        for p in cand:
            cand_info[p] = {"sha": sha1(p), "res": resolution(p),
                            "ext": os.path.splitext(p)[1].lower()}

        tex_dir = os.path.join(os.path.dirname(path), "Textures")
        resolved = {}
        entries = list(data.get("textures") or [])
        for m in data.get("materials") or []:
            entries.extend(m.get("textures") or [])
        for t in entries:
            fname = t.get("file")
            if fname in resolved:
                t.update(resolved[fname])
                continue
            pub = os.path.join(tex_dir, fname) if fname else ""
            rec = {"sha1": None, "source_path": None, "source_reason": None}
            if not pub or not os.path.isfile(pub):
                rec["source_reason"] = "published texture file missing"
            else:
                ph = sha1(pub)
                rec["sha1"] = ph
                pub_res = resolution(pub)
                match = [p for p, ci in cand_info.items() if ci["sha"] == ph]
                kind = "sha1"
                if not match and pub_res:
                    exts = os.path.splitext(pub)[1].lower()
                    same = [p for p, ci in cand_info.items()
                            if ci["res"] == pub_res and ci["ext"] == exts]
                    if len(same) == 1:
                        match = same
                        kind = "resolution+extension"
                best = (999.0, None)
                if not match and pub_res:
                    pthumb = thumb(pub)
                    for p in cand_info:
                        if cand_info[p]["res"] != pub_res:
                            continue
                        d = pixel_diff(pthumb, thumb(p))
                        if d < best[0]:
                            best = (d, p)
                    if best[1] is not None and best[0] <= 10.0:
                        match = [best[1]]
                        kind = "pixel-mean-abs"
                if match:
                    rec["source_path"] = match[0]
                    rec["source_match"] = kind
                    rec["source_pixel_diff"] = round(best[0], 3) if kind == "pixel-mean-abs" else None
                else:
                    rec["source_reason"] = (
                        "texture is embedded in the source FBX; no external D: file "
                        "matches the published bytes"
                        if cand_info else
                        "no D: texture beside the source FBX (embedded/no external files)")
            resolved[fname] = rec
            t.update(rec)
            stats["texture_entries"] += 1
            if rec["sha1"]:
                stats["sha1"] += 1
            if rec["source_path"]:
                stats["source_found"] += 1
                stats["match_kind"][rec.get("source_match")] = \
                    stats["match_kind"].get(rec.get("source_match"), 0) + 1
            else:
                stats["null"] += 1
                stats["reasons"][rec["source_reason"]] = \
                    stats["reasons"].get(rec["source_reason"], 0) + 1
        with open(path, "w", encoding="utf-8") as f:
            json.dump(data, f, indent=2)
            f.write("\n")
    out = {"backup": backup, "stats": stats}
    print(json.dumps(out, indent=2), flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
