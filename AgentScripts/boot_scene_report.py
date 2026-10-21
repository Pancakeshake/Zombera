"""Report what is authored in Boot.unity: GameObject -> components, with script GUIDs resolved.

Read-only. Parses Unity YAML by document block, which is enough to answer "which components live on
RuntimeWorldSystems, and does GameManager sit on the same root?" without opening the scene.
"""
import os
import re
import sys

PROJECT = r"A:\Zombera"
SCENE = os.path.join(PROJECT, r"Assets\00_Scenes\00_Game\Boot.unity")


def guid_to_script():
    mapping = {}
    for root, _dirs, files in os.walk(os.path.join(PROJECT, "Assets")):
        for name in files:
            if not name.endswith(".cs.meta"):
                continue
            path = os.path.join(root, name)
            try:
                with open(path, "r", encoding="utf-8", errors="replace") as handle:
                    text = handle.read()
            except OSError:
                continue
            match = re.search(r"^guid:\s*([0-9a-f]{32})", text, re.MULTILINE)
            if match:
                mapping[match.group(1)] = name[: -len(".cs.meta")]
    return mapping


def documents(text):
    """Split a Unity scene into (classId, bodyLines) documents."""
    docs = []
    current = None
    for line in text.splitlines():
        if line.startswith("--- !u!"):
            if current is not None:
                docs.append(current)
            class_id = line.split("!u!")[1].split(" ")[0]
            current = (class_id, [line])
        elif current is not None:
            current[1].append(line)
    if current is not None:
        docs.append(current)
    return docs


def field(body, name):
    match = re.search(r"^\s*" + re.escape(name) + r":\s*(.+)$", body, re.MULTILINE)
    return match.group(1).strip() if match else None


def main():
    with open(SCENE, "r", encoding="utf-8", errors="replace") as handle:
        text = handle.read()

    scripts = guid_to_script()
    docs = documents(text)

    game_objects = {}
    for class_id, lines in docs:
        if class_id != "1":
            continue
        body = "\n".join(lines)
        file_id = re.search(r"--- !u!1 &(\d+)", lines[0]).group(1)
        game_objects[file_id] = field(body, "m_Name")

    components_by_owner = {}
    for class_id, lines in docs:
        if class_id not in ("114", "4", "81", "33"):
            continue
        body = "\n".join(lines)
        owner = field(body, "m_GameObject")
        if owner is None:
            continue
        owner_id = re.search(r"fileID:\s*(\d+)", owner).group(1)
        label = class_id
        if class_id == "114":
            guid = field(body, "m_Script")
            guid_match = re.search(r"guid:\s*([0-9a-f]{32})", guid or "")
            name = scripts.get(guid_match.group(1)) if guid_match else None
            label = "SCRIPT " + (name or ("?guid:" + (guid_match.group(1) if guid_match else "none")))
        elif class_id == "4":
            label = "Transform"
        elif class_id == "81":
            label = "AudioListener"
        elif class_id == "33":
            label = "MeshRenderer/mesh"
        components_by_owner.setdefault(owner_id, []).append(label)

    print("total GameObjects: %d" % len(game_objects))
    print()
    for file_id, name in sorted(game_objects.items(), key=lambda kv: kv[1] or ""):
        comps = components_by_owner.get(file_id, [])
        scripts_only = [c for c in comps if c.startswith("SCRIPT")]
        print("ROOT/GO %-38s id=%s  scripts=%d" % (name, file_id, len(scripts_only)))

    print()
    print("=== components on RuntimeWorldSystems ===")
    target = [fid for fid, name in game_objects.items() if name == "RuntimeWorldSystems"]
    if not target:
        print("RuntimeWorldSystems NOT FOUND as a GameObject name")
    for fid in target:
        for comp in sorted(components_by_owner.get(fid, [])):
            print("  " + comp)

    print()
    print("=== every GameObject carrying a GameManager / Region / Survivor / Horde / Simulation script ===")
    interesting = ("GameManager", "RegionManager", "RegionZombieMaterializer", "SurvivorSpawner",
                   "SurvivorManager", "HordeManager", "WorldSimulationManager", "WorldEventSystem",
                   "WorldManager", "ZombieManager", "AITickManager")
    for fid, name in game_objects.items():
        for comp in components_by_owner.get(fid, []):
            short = comp.replace("SCRIPT ", "")
            if short in interesting:
                print("  %-38s on '%s' (id=%s)" % (short, name, fid))


if __name__ == "__main__":
    sys.exit(main())
