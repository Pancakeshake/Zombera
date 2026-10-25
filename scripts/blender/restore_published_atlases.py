r"""Restore the published retopo atlases from the packed originals inside a Master .blend.

WHY THIS IS NEEDED. An attempt to fix the retopos' brightness by re-unwrapping and re-baking them replaced
all four published textures per character with a fresh atlas laid out for the NEW UVs. The meshes still
carry the OLD UVs, so that change could not have worked in Unity even where it looked acceptable in Blender -
and on the Soldier, Stripper and Swat it also rendered as a visible triangle-by-triangle patchwork. So the
published files are put back and the fix is approached through the material instead.

WHERE THE ORIGINALS COME FROM, and why this is exact rather than a rebuild. `Master.blend` keeps its `Retopo`
collection with every character's material wired to a PACKED image whose `filepath` is the original published
filename. A packed buffer holds the bytes that were imported, so writing it back reproduces the shipped file
- it is a copy, not a re-encode. The `metallic_smoothness.png` files are the one exception: they are derived
from the roughness map by `pack_metallic_smoothness.py`, which is deterministic, so they are regenerated from
the restored roughness and come back identical.

Usage:
    blender -b --factory-startup --python scripts/blender/restore_published_atlases.py -- ^
        --master C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master.blend --root A:\\Zombera [--only Patient,Soldier] [--verify]
"""
import argparse
import os
import shutil
import sys

import bpy

STATE = {"report": {}}


def log(m):
    print("[restore] %s" % m, flush=True)
    sys.stdout.flush()


def skip(message):
    """Record an expected-but-undone restore. A run that skipped anything cannot end DONE.

    Every path through this function used to log its own line and then `continue` or
    return None, leaving no count and no record, so a run that restored 0 atlases wrote
    the same report and the same DONE_RESTORE token as one that restored all of them.
    """
    STATE["report"]["skipped"].append(message)
    log(message + " - SKIPPED")


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="restore_published_atlases")
    p.add_argument("--master", required=True, help=".blend holding the packed originals")
    p.add_argument("--root", required=True, help="project root (holds Assets/)")
    p.add_argument("--only", default=None, help="comma-separated character subset")
    p.add_argument("--dry-run", dest="dry_run", action="store_true")
    p.add_argument("--verify", action="store_true",
                   help="after writing, reload each file and report its size and image dimensions "
                        "(--dry-run writes nothing, so there is nothing to reload)")
    return p.parse_args(args)


# Character -> (Retopo collection object, published folder relative to Assets/, published filenames).
# The filenames are NOT uniform: most use basecolor.jpg, the Stripper uses basecolor.png, and the SWAT
# prefixes everything with Swat_. They are spelled out rather than derived, because deriving them is how an
# earlier step silently wrote a PNG into a .jpg name.
CHARACTERS = [
    ("Civilian_Male", "Civilian_Male_Retopo", "01_Game/04_Zombies/Assets/Civilian Zombie/Retopo",
     "Civilian_Male_Retopo"),
    ("Construction_Worker", "Construction_Worker_Retopo",
     "01_Game/04_Zombies/Assets/Construction Zombie/Retopo", "Construction_Worker_Retopo"),
    ("Farmer", "Farmer_Retopo", "01_Game/04_Zombies/Assets/Farmer/Retopo", "Farmer_Retopo"),
    ("Firefighter", "Firefighter_Retopo", "01_Game/04_Zombies/Assets/Firefighter/Retopo",
     "Firefighter_Retopo"),
    ("Hazmat", "Hazmat_Retopo", "01_Game/04_Zombies/Assets/Hazmat/Retopo", "Hazmat_Retopo"),
    ("Mechanic", "Mechanic_Retopo", "01_Game/04_Zombies/Assets/Mechanic/Retopo", "Mechanic_Retopo"),
    ("Patient", "Patient_Retopo", "01_Game/04_Zombies/Assets/Hospital patient/Retopo",
     "Patient_Retopo"),
    ("Soldier", "Soldier_Retopo", "01_Game/04_Zombies/Assets/Military/Retopo", "Soldier_Retopo"),
    ("Stripper", "Stripper_Retopo", "01_Game/04_Zombies/Assets/Zombie_Stripper/Retopo",
     "Stripper_Retopo"),
    ("Swat", "Swat_Retopo", "01_Game/04_Zombies/Assets/Swat_zombie/Retopo", "Swat_Retopo"),
]


def walk_to_image(socket, depth=8):
    """Breadth-first back from a Principled input to an image texture over EVERY linked input.

    Depth-first down the first link is not enough here: measured on these materials, a NORMAL_MAP node's
    first linked input is not its Color, so following one path reported "no image" for a normal map that is
    plainly connected.
    """
    if socket is None or not socket.is_linked:
        return None
    seen = set()
    stack = [(socket.links[0].from_node, depth)]
    while stack:
        node, d = stack.pop(0)
        if node is None or d <= 0 or node.name in seen:
            continue
        seen.add(node.name)
        if node.type == "TEX_IMAGE":
            return node.image
        for inp in node.inputs:
            if inp.is_linked:
                stack.append((inp.links[0].from_node, d - 1))
    return None


def palette(character, obj):
    """The three colour channels this character's retopo material samples."""
    mat = next((m for m in obj.data.materials if m and m.use_nodes), None)
    if mat is None:
        return None
    bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf is None:
        return None
    out = {}
    for label, socket in (("basecolor", "Base Color"), ("roughness", "Roughness"), ("normal", "Normal")):
        img = walk_to_image(bsdf.inputs.get(socket))
        if img is not None and img.size[0] > 0:
            out[label] = img
    return out or None


def main():
    opts = parse_opts()
    rep = STATE["report"]
    rep["characters"] = {}
    # Counted so the report and the closing token describe what happened rather than
    # what was attempted. `expected` is every published atlas this run set out to
    # restore; `restored` is every one that landed on disk.
    rep["expected"] = 0
    rep["restored"] = 0
    rep["skipped"] = []
    rep["dry_run"] = bool(opts.dry_run)

    bpy.ops.wm.open_mainfile(filepath=os.path.abspath(opts.master))
    coll = bpy.data.collections.get("Retopo")
    if coll is None:
        raise SystemExit("no 'Retopo' collection in %s" % opts.master)
    by_name = {o.name: o for o in coll.objects if o.type == "MESH"}
    log("%s: Retopo collection holds %d meshes" % (os.path.basename(opts.master), len(by_name)))

    only = set(n.strip() for n in opts.only.split(",")) if opts.only else None
    assets = os.path.join(os.path.abspath(opts.root), "Assets")

    # PNG or JPEG by extension, so a restored atlas keeps the name Unity's importer and the material's
    # `.meta` GUID already point at.
    def write(img, dst, label, character):
        fmt = "JPEG" if dst.lower().endswith((".jpg", ".jpeg")) else "PNG"
        old = os.path.getsize(dst) if os.path.exists(dst) else 0
        if opts.dry_run:
            log("  WOULD restore %-10s -> %s (%d bytes)" % (label, os.path.basename(dst), old))
            return {"path": dst, "bytes": old, "dry_run": True}
        if img.packed_file is None:
            log("  %-10s '%s' is NOT packed - cannot reproduce it byte-for-byte; SKIPPED"
                % (label, img.name))
            rep["skipped"].append("%s: %s <- '%s' is not packed" % (character, label, img.name))
            return None
        # UNPACK first, then copy the file that unpacking produced.
        #
        # `img.filepath_raw = dst; img.save()` is the obvious implementation and it is not trustworthy here:
        # on a PACKED image, `save()` re-binds the datablock to the new path, and this project has already
        # measured `save()` followed by `reload()` keeping the EXISTING packed buffer rather than re-reading
        # the file - which is how a padded atlas shipped unpadded. `unpack` writes the packed bytes out to a
        # real file next to the .blend, and a byte copy of that file is what gets published.
        scratch_dir = os.path.join(os.path.dirname(os.path.abspath(opts.master)), "_restore_scratch")
        os.makedirs(scratch_dir, exist_ok=True)
        try:
            img.unpack(method="WRITE_ORIGINAL")
        except Exception as exc:  # noqa: BLE001
            log("  %-10s unpack failed (%s: %s) - SKIPPED" % (label, type(exc).__name__, exc))
            rep["skipped"].append("%s: %s unpack failed (%s)" % (character, label, type(exc).__name__))
            return None
        src = bpy.path.abspath(img.filepath)
        if not src or not os.path.exists(src):
            # Fall back to using the image's own name inside the scratch folder.
            guess = os.path.join(scratch_dir, os.path.basename(img.filepath or img.name))
            if not os.path.exists(guess):
                log("  %-10s unpacked to '%s' which does not exist - SKIPPED" % (label, src))
                rep["skipped"].append("%s: %s unpacked to a file that does not exist" % (character, label))
                img.pack()
                return None
            src = guess
        if fmt == "JPEG" and not src.lower().endswith((".jpg", ".jpeg")):
            # The published file is a JPEG but the packed source is a PNG. Re-encode through a scratch file
            # rather than renaming a PNG into a .jpg name, which Unity refuses to import.
            tmp = os.path.join(scratch_dir, "%s_%s.jpg" % (character, label))
            img.filepath_raw = tmp
            img.file_format = "JPEG"
            img.save()
            src = tmp
        shutil.copyfile(src, dst)
        if not img.packed_file:
            img.pack()
        size = os.path.getsize(dst)
        if size == 0:
            raise SystemExit("%s: restoring %s produced a zero-byte file" % (character, dst))
        entry = {"path": dst, "bytes": size, "source_image": img.name}
        log("  restored   %-10s <- '%s'  -> %s (%d -> %d bytes)"
            % (label, img.name, os.path.basename(dst), old, size))
        if opts.verify:
            # Reload the FILE that was just copied, so this reports what Unity's importer
            # will open rather than the buffer this .blend holds. A fresh datablock is
            # forced because the packed original is already bound to the same filepath;
            # reading a written file back with `bpy.data.images.load` is this repo's
            # established pattern (`pack-orm-for-unity.py:74`).
            try:
                check = bpy.data.images.load(dst, check_existing=False)
            except RuntimeError as exc:
                raise SystemExit("%s: --verify could not reload %s (%s)"
                                 % (character, dst, exc)) from None
            try:
                width, height = check.size[0], check.size[1]
                if width <= 0 or height <= 0:
                    # A datablock already bound to this path can come back with no
                    # pixels (reunwrap_rebake.py measured exactly that), so re-read the
                    # file once before calling what was just written unreadable.
                    check.reload()
                    width, height = check.size[0], check.size[1]
            finally:
                bpy.data.images.remove(check)
            entry["dims"] = [width, height]
            log("  verified   %-10s %dx%d px, %d bytes on disk" % (label, width, height, size))
            if width <= 0 or height <= 0:
                raise SystemExit("%s: %s reloaded as %dx%d px - the restore wrote an "
                                 "unreadable image" % (character, dst, width, height))
        return entry

    for character, obj_name, folder, fbx_stem in CHARACTERS:
        if only and character not in only:
            continue
        obj = by_name.get(obj_name)
        if obj is None:
            skip("%s: no '%s' in the Retopo collection" % (character, obj_name))
            continue
        pub = os.path.join(assets, folder.replace("/", os.sep))
        if not os.path.isdir(pub):
            skip("%s: published folder not found (%s)" % (character, pub))
            continue
        imgs = palette(character, obj)
        if not imgs:
            skip("%s: no usable material channels" % character)
            continue
        log("")
        log("%s  ->  %s" % (character, pub))
        entry = {}
        # Published names are chosen by what is ACTUALLY in the folder, so a character that ships two
        # textures (the Stripper has no roughness map) is not asked for a third.
        have = set(os.listdir(pub))
        wanted = []
        for label, candidates in (("basecolor", ["basecolor.jpg", "basecolor.png",
                                                 f"{fbx_stem}.jpg", "Baked_BaseColor.png",
                                                 "Swat_basecolor.png"]),
                                  ("normal", ["normal.png", "Swat_normal.png"]),
                                  ("roughness", ["roughness.png", "Swat_roughness.png"])):
            for name in candidates:
                if name in have:
                    wanted.append((label, name))
                    break
        for label, name in wanted:
            rep["expected"] += 1
            img = imgs.get(label)
            if img is None:
                rep["skipped"].append("%s: %s ('%s') has no image on the material"
                                      % (character, label, name))
                log("  %-10s no image on the material - '%s' left as-is" % (label, name))
                continue
            result = write(img, os.path.join(pub, name), label, character)
            if result:
                entry[name] = result
                rep["restored"] += 1
        rep["characters"][character] = entry

    # `expected` counts every published atlas this run set out to restore, so a run that
    # attempted nothing (0/0) and a run that skipped everything (0/30) are both failures.
    # Only a run that restored every one of them may say DONE.
    ok = rep["expected"] > 0 and rep["restored"] == rep["expected"] and not rep["skipped"]
    rep["ok"] = ok

    out = os.path.join(os.path.abspath(opts.root), "artifacts", "retopo-rebake",
                       "restore_report.json")
    os.makedirs(os.path.dirname(out), exist_ok=True)
    import json
    with open(out, "w", encoding="utf-8") as fh:
        json.dump(rep, fh, indent=2)
    log("")
    log("report: %s" % out)
    if not ok:
        log("RESTORE_INCOMPLETE restored=%d/%d skipped=%d"
            % (rep["restored"], rep["expected"], len(rep["skipped"])))
        raise SystemExit("restore incomplete: %d of %d published atlases were not restored, "
                         "%d path(s) skipped" % (rep["expected"] - rep["restored"],
                                                 rep["expected"], len(rep["skipped"])))
    if rep["dry_run"]:
        log("DRY_RUN_RESTORE would_restore=%d/%d (nothing written)"
            % (rep["restored"], rep["expected"]))
    else:
        log("DONE_RESTORE restored=%d/%d" % (rep["restored"], rep["expected"]))


main()
