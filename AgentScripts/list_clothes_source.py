"""LIST what is in the master's clothes collections, so the extract stage can be given a name that exists.

    blender -b "…/Master_with_UMA.blend" --python AgentScripts/list_clothes_source.py

The extract stage matches an object by EXACT name and reports "object not found" without listing what it did find,
which is how a registry name and a master name can disagree for a whole session.
"""

import bpy

WANTED = ("loth", "ource")


def say(message=""):
    print(message, flush=True)


say("LIST collections=%d objects=%d" % (len(bpy.data.collections), len(bpy.data.objects)))
for collection in bpy.data.collections:
    if not any(word in collection.name for word in WANTED):
        continue
    say("LIST_COLL %s objects=%d" % (collection.name, len(collection.objects)))
    for obj in collection.objects:
        say("  LIST_OBJ %-28s type=%-8s verts=%s"
            % (obj.name, obj.type, len(obj.data.vertices) if obj.type == "MESH" else "-"))

for obj in bpy.data.objects:
    if "rmour" in obj.name or "helmet" in obj.name.lower():
        say("LIST_ANY %-28s type=%-8s in=%s"
            % (obj.name, obj.type, ",".join(c.name for c in obj.users_collection)))
say("LIST_DONE")
