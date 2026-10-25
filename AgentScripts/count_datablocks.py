"""Print total datablock counts for a blend, to compare a save against its snapshot.

Built because a plain save of this master once dropped 5 materials and thereby orphaned the 15 packed
images they referenced - a 289 MB master became 260 MB and nothing in the task asked for it. Two runs,
one per file, make that check a diff instead of a guess.

    blender -b <file.blend> --python count_datablocks.py
"""
import bpy

LABEL = bpy.data.filepath.rsplit("\\", 1)[-1]
PARTS = []
for name in ("materials", "images", "meshes", "armatures", "objects", "actions",
             "collections", "node_groups", "worlds", "textures"):
    coll = getattr(bpy.data, name, None)
    if coll is None:
        continue
    orphans = sum(1 for db in coll if db.users == 0)
    PARTS.append("%s=%d(orph=%d)" % (name, len(coll), orphans))

print("COUNTS %s  %s" % (LABEL, " ".join(PARTS)))
print("COUNTS_JSON %s|%s" % (LABEL, " ".join(PARTS)))
print("DONE_COUNTS")
