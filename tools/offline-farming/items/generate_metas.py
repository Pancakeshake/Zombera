#!/usr/bin/env python3
"""Write missing Unity .meta files for everything this branch adds under Assets/.

The branch baseline is the merge-base of HEAD and chore/deepseek-bridge-blender-pipeline.
Both added tracked files and untracked files count, and a folder counts when it did not exist
at the baseline. An existing .meta is never touched, so the script is safe to re-run.

GUIDs are deterministic:

    guid = md5("zombera.farming.meta:" + Assets-relative path)

The importer block copies the field set of existing metas in this repository:
.cs -> MonoImporter, .json -> TextScriptImporter, .asmdef -> AssemblyDefinitionImporter,
.asset -> NativeFormatImporter, folders -> folderAsset + DefaultImporter.

`--check` exits 1 when an added path has no .meta, or when a GUID we would assign is already
owned by a different meta under Assets/01_Game, Assets/02_Shared/ScriptableObjects or
Assets/Tests. Those three roots are the only ones scanned; the full Assets tree is huge.

Python 3, standard library only.
"""
from __future__ import annotations

import argparse
import hashlib
import re
import subprocess
from pathlib import PurePosixPath
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
BASE_REF = "chore/deepseek-bridge-blender-pipeline"
GUID_SEED = "zombera.farming.meta:"
COLLISION_ROOTS = (
    "Assets/01_Game",
    "Assets/02_Shared/ScriptableObjects",
    "Assets/Tests",
)
GUID_LINE = re.compile(r"^guid:\s*([0-9a-f]{32})\s*$", re.MULTILINE)


def git(*args):
    result = subprocess.run(
        ["git", *args],
        cwd=ROOT,
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
    )
    if result.returncode != 0:
        raise SystemExit("git " + " ".join(args) + " failed: " + result.stderr.strip())
    return result.stdout


def merge_base():
    return git("merge-base", "HEAD", BASE_REF).strip()


def added_files(base):
    """Tracked additions relative to the baseline plus untracked, non-ignored files."""
    paths = []
    for line in git("diff", "--name-status", "--diff-filter=A", base, "--", "Assets").splitlines():
        parts = line.split("\t")
        if len(parts) >= 2:
            paths.append(parts[-1])
    paths.extend(git("ls-files", "--others", "--exclude-standard", "--", "Assets").splitlines())

    unique = {path.replace("\\", "/") for path in paths if path}
    return sorted(path for path in unique if not path.endswith(".meta"))


def tree_exists(base, path):
    result = subprocess.run(
        ["git", "cat-file", "-e", base + ":" + path],
        cwd=ROOT,
        capture_output=True,
        text=True,
    )
    return result.returncode == 0


def added_directories(base, files):
    """Ancestors of added files that did not exist as a tree at the baseline."""
    candidates = set()
    for path in files:
        parent = PurePosixPath(path).parent
        while str(parent) not in (".", "Assets") and str(parent).startswith("Assets/"):
            candidates.add(str(parent))
            parent = parent.parent

    return [path for path in sorted(candidates) if not tree_exists(base, path)]


def targets(base):
    files = added_files(base)
    directories = added_directories(base, files)
    return sorted(set(files) | set(directories))


def guid_for(path):
    return hashlib.md5((GUID_SEED + path).encode("utf-8")).hexdigest()


def importer_for(path, is_directory):
    if is_directory:
        return "folder"

    suffix = PurePosixPath(path).suffix.lower()
    if suffix == ".cs":
        return "cs"
    if suffix == ".json":
        return "json"
    if suffix == ".asmdef":
        return "asmdef"
    if suffix == ".asset":
        return "asset"
    return "default"


def meta_text(kind, guid):
    head = "fileFormatVersion: 2\nguid: " + guid + "\n"
    if kind == "folder":
        return head + (
            "folderAsset: yes\n"
            "DefaultImporter:\n"
            "  externalObjects: {}\n"
            "  userData: \n"
            "  assetBundleName: \n"
            "  assetBundleVariant: \n"
        )
    if kind == "cs":
        return head + (
            "MonoImporter:\n"
            "  externalObjects: {}\n"
            "  serializedVersion: 2\n"
            "  defaultReferences: []\n"
            "  executionOrder: 0\n"
            "  icon: {instanceID: 0}\n"
            "  userData: \n"
            "  assetBundleName: \n"
            "  assetBundleVariant: \n"
        )
    if kind == "json":
        return head + (
            "TextScriptImporter:\n"
            "  externalObjects: {}\n"
            "  userData: \n"
            "  assetBundleName: \n"
            "  assetBundleVariant: \n"
        )
    if kind == "asmdef":
        return head + (
            "AssemblyDefinitionImporter:\n"
            "  externalObjects: {}\n"
            "  userData: \n"
            "  assetBundleName: \n"
            "  assetBundleVariant: \n"
        )
    if kind == "asset":
        return head + (
            "NativeFormatImporter:\n"
            "  externalObjects: {}\n"
            "  mainObjectFileID: 11400000\n"
            "  userData: \n"
            "  assetBundleName: \n"
            "  assetBundleVariant: \n"
        )
    return head + (
        "DefaultImporter:\n"
        "  externalObjects: {}\n"
        "  userData: \n"
        "  assetBundleName: \n"
        "  assetBundleVariant: \n"
    )


def write_missing(paths):
    written = 0
    for path in paths:
        meta_path = ROOT / (path + ".meta")
        if meta_path.exists():
            continue
        target = ROOT / path
        kind = importer_for(path, target.is_dir())
        meta_path.parent.mkdir(parents=True, exist_ok=True)
        meta_path.write_text(meta_text(kind, guid_for(path)), encoding="utf-8", newline="\n")
        written += 1

    return written


def scan_guids():
    """GUID -> meta path under the three scan roots, plus any pre-existing duplicate pairs."""
    owners = {}
    duplicates = []
    for root_rel in COLLISION_ROOTS:
        root = ROOT / root_rel
        if not root.is_dir():
            continue
        for meta_path in root.rglob("*.meta"):
            try:
                text = meta_path.read_text(encoding="utf-8", errors="ignore")
            except OSError:
                continue
            match = GUID_LINE.search(text)
            if not match:
                continue
            guid = match.group(1)
            rel = meta_path.relative_to(ROOT).as_posix()
            previous = owners.get(guid)
            if previous is not None and previous != rel:
                duplicates.append((guid, previous, rel))
            else:
                owners[guid] = rel

    return owners, duplicates


def check(paths):
    owners, problems = scan_guids()
    problems = list(problems)

    for path in paths:
        meta_path = ROOT / (path + ".meta")
        if not meta_path.exists():
            problems.append(("missing", path, meta_path.relative_to(ROOT).as_posix()))
            continue

        guid = guid_for(path)
        owner = owners.get(guid)
        expected = meta_path.relative_to(ROOT).as_posix()
        if owner is not None and owner != expected:
            problems.append(("collision", guid, expected + " -> " + owner))

    if not problems:
        print("OK: {0} added path(s) have metas; no GUID collisions in {1}".format(
            len(paths), ", ".join(COLLISION_ROOTS)))
        return 0

    for problem in problems:
        print("FAIL {0}: {1} {2}".format(problem[0], problem[1], problem[2]))
    return 1


def main():
    parser = argparse.ArgumentParser(description="Write or check Unity metas for this branch's additions.")
    parser.add_argument("--check", action="store_true", help="verify only; exit 1 on a missing meta or GUID collision")
    args = parser.parse_args()

    base = merge_base()
    paths = targets(base)
    if args.check:
        return check(paths)

    written = write_missing(paths)
    print("wrote {0} meta file(s) for {1} added path(s) (baseline {2})".format(
        written, len(paths), base[:12]))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
