#!/usr/bin/env python3
"""Generate the static Humanoid hand-pose clips and finger AvatarMasks.

Run offline from the repository root:
    python -I src/tools/handpose/gen_hand_poses.py

The live project is read-only input. Every output path is checked to stay inside
A:\ZomberaTemp\hand-pose\src before a byte is written. GUIDs are never authored
here: they come from src/tools/handpose/guids.json, produced by PowerShell's
[guid]::NewGuid().ToString('N').
"""
from __future__ import annotations

import json
import re
from pathlib import Path

LIVE_ROOT = Path(r"A:\Zombera")


def _find_source_root() -> Path:
    """The Unity project root: the nearest ancestor that owns Assets/."""
    for parent in Path(__file__).resolve().parents:
        if (parent / "Assets").is_dir():
            return parent
    raise RuntimeError("could not find a project root with an Assets/ folder above this script")


SRC_ROOT = _find_source_root()
GUID_PATH = Path(__file__).resolve().parent / "guids.json"

REFERENCE_CLIP = (
    LIVE_ROOT
    / "Assets/02_Shared/Animations/Animation Packs/ExtractedClips/Combat/"
    "Animation_Combat_Stance.anim"
)
FIST_CLIP = (
    LIVE_ROOT
    / "Assets/02_Shared/Animations/Players/Combat/Armature_Punch_Cross.anim"
)
GRIP_CLIP = (
    LIVE_ROOT / "Assets/02_Shared/Animations/UAL_Converted/Sword_Light_A.anim"
)

HANDS_DIR = "Assets/02_Shared/Animations/Poses/Hands"
FINGERS = ("Thumb", "Index", "Middle", "Ring", "Little")

# One row per finger: (1 Stretched, 2 Stretched, 3 Stretched, Spread).
# Negative Stretched curls; the UMA rig legitimately goes past -1 on the thumb.
AUTHORED_POSES = {
    "Relaxed": {
        "Thumb": (-1.2, -0.3, -0.3, 0.0),
        "Index": (-0.15, -0.25, -0.2, 0.0),
        "Middle": (-0.25, -0.3, -0.25, 0.0),
        "Ring": (-0.35, -0.35, -0.3, 0.0),
        "Little": (-0.45, -0.4, -0.35, 0.0),
    },
    "SupportGrip": {
        "Thumb": (-1.4, -0.4, -0.3, 0.0),
        "Index": (-0.55, -0.6, -0.5, 0.0),
        "Middle": (-0.55, -0.6, -0.5, 0.0),
        "Ring": (-0.55, -0.6, -0.5, 0.0),
        "Little": (-0.55, -0.6, -0.5, 0.0),
    },
    "Reins": {
        "Thumb": (-1.6, -0.8, -0.6, 0.0),
        "Index": (-0.7, -0.8, -0.7, 0.0),
        "Middle": (-0.7, -0.8, -0.7, 0.0),
        "Ring": (-0.7, -0.8, -0.7, 0.0),
        "Little": (-0.8, -0.8, -0.7, 0.0),
    },
    "Open": {
        "Thumb": (-0.9, 0.0, 0.0, 0.0),
        "Index": (0.3, 0.2, 0.1, 0.2),
        "Middle": (0.3, 0.2, 0.1, 0.2),
        "Ring": (0.3, 0.2, 0.1, 0.2),
        "Little": (0.3, 0.2, 0.1, 0.2),
    },
}

# Index overrides applied after the source pose is mirrored.
INDEX_OVERRIDES = {
    "TriggerGrip": ("Grip", (-0.35, -0.55, -0.4)),
    "Point": ("Fist", (0.5, 0.4, 0.3)),
}

CLIP_NAMES = (
    "Relaxed",
    "Fist",
    "Grip",
    "TriggerGrip",
    "SupportGrip",
    "Reins",
    "Open",
    "Point",
)


def _inside_src(path: Path) -> Path:
    resolved = path.resolve()
    root = SRC_ROOT.resolve()
    if root != resolved and root not in resolved.parents:
        raise RuntimeError(f"refusing to write outside the lab src: {resolved}")
    return resolved


def parse_curve_values(path: Path) -> list[tuple[str, list[tuple[float, float]]]]:
    """Parse only m_FloatCurves attributes and their key list, preserving order."""
    text = path.read_text(encoding="utf-8-sig")
    start = text.index("  m_FloatCurves:")
    end = text.index("  m_PPtrCurves:", start)
    section = text[start:end]
    blocks = re.split(r"(?m)^  - serializedVersion: 2\r?\n", section)[1:]
    curves: list[tuple[str, list[tuple[float, float]]]] = []
    for block in blocks:
        match = re.search(r"(?m)^    attribute: (.+?)\r?$", block)
        if match is None:
            continue
        keys = re.findall(
            r"(?m)^        time: ([^\r\n]+)\r?\n        value: ([^\r\n]+)\r?$",
            block,
        )
        curves.append(
            (match.group(1).strip(), [(float(t), float(v)) for t, v in keys])
        )
    return curves


def finger_names() -> list[str]:
    names = [
        name
        for name, _ in parse_curve_values(REFERENCE_CLIP)
        if name.endswith(" Stretched") or name.endswith(".Spread")
    ]
    if len(names) != 40:
        raise RuntimeError(f"reference clip exposed {len(names)} finger curves, expected 40")
    return names


def right_hand_pose(path: Path) -> dict[str, float]:
    values: dict[str, float] = {}
    for name, keys in parse_curve_values(path):
        if not name.startswith("RightHand."):
            continue
        if not (name.endswith(" Stretched") or name.endswith(".Spread")):
            continue
        if not keys:
            raise RuntimeError(f"curve has no keys: {name} in {path}")
        values[name] = keys[0][1]
    if len(values) != 20:
        raise RuntimeError(f"{path} exposed {len(values)} right finger curves, expected 20")
    return values


def mirrored_pose(right_values: dict[str, float]) -> dict[str, float]:
    """Use each right-hand value for the matching channel on BOTH hands."""
    result: dict[str, float] = {}
    for name, value in right_values.items():
        left_name = "LeftHand." + name[len("RightHand.") :]
        result[left_name] = value
        result[name] = value
    return result


def authored_pose(rows: dict[str, tuple[float, float, float, float]]) -> dict[str, float]:
    result: dict[str, float] = {}
    for hand in ("Left", "Right"):
        for finger in FINGERS:
            s1, s2, s3, spread = rows[finger]
            prefix = f"{hand}Hand.{finger}."
            result[prefix + "1 Stretched"] = s1
            result[prefix + "2 Stretched"] = s2
            result[prefix + "3 Stretched"] = s3
            result[prefix + "Spread"] = spread
    return result


def build_poses() -> dict[str, dict[str, float]]:
    fist = mirrored_pose(right_hand_pose(FIST_CLIP))
    grip = mirrored_pose(right_hand_pose(GRIP_CLIP))
    poses: dict[str, dict[str, float]] = {"Fist": fist, "Grip": grip}
    for name, rows in AUTHORED_POSES.items():
        poses[name] = authored_pose(rows)
    for name, (base_name, index_values) in INDEX_OVERRIDES.items():
        base = dict(poses[base_name])
        for hand in ("Left", "Right"):
            prefix = f"{hand}Hand.Index."
            for index, suffix in enumerate(("1 Stretched", "2 Stretched", "3 Stretched")):
                base[prefix + suffix] = index_values[index]
        poses[name] = base
    return poses


def number(value: float) -> str:
    text = format(value, ".9g")
    return "0" if text == "-0" else text


def curve_block(name: str, value: float) -> str:
    key = number(value)
    return f"""  - serializedVersion: 2
    curve:
      serializedVersion: 2
      m_Curve:
      - serializedVersion: 3
        time: 0
        value: {key}
        inSlope: 0
        outSlope: 0
        tangentMode: 0
        weightedMode: 0
        inWeight: 0.33333334
        outWeight: 0.33333334
      - serializedVersion: 3
        time: 0.1
        value: {key}
        inSlope: 0
        outSlope: 0
        tangentMode: 0
        weightedMode: 0
        inWeight: 0.33333334
        outWeight: 0.33333334
      m_PreInfinity: 2
      m_PostInfinity: 2
      m_RotationOrder: 4
    attribute: {name}
    path: 
    classID: 95
    script: {{fileID: 0}}
    flags: 0
"""


def make_clip(name: str, pose: dict[str, float], order: list[str]) -> str:
    curves = "".join(curve_block(attribute, pose[attribute]) for attribute in order)
    return f"""%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!74 &7400000
AnimationClip:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_Name: HandPose_{name}
  serializedVersion: 7
  m_Legacy: 0
  m_Compressed: 0
  m_UseHighQualityCurve: 1
  m_RotationCurves: []
  m_CompressedRotationCurves: []
  m_EulerCurves: []
  m_PositionCurves: []
  m_ScaleCurves: []
  m_FloatCurves:
{curves}  m_PPtrCurves: []
  m_SampleRate: 30
  m_WrapMode: 0
  m_Bounds:
    m_Center: {{x: 0, y: 0, z: 0}}
    m_Extent: {{x: 0, y: 0, z: 0}}
  m_ClipBindingConstant:
    genericBindings: []
    pptrCurveMapping: []
  m_AnimationClipSettings:
    serializedVersion: 2
    m_AdditiveReferencePoseClip: {{fileID: 0}}
    m_AdditiveReferencePoseTime: 0
    m_StartTime: 0
    m_StopTime: 0.1
    m_OrientationOffsetY: 0
    m_Level: 0
    m_CycleOffset: 0
    m_HasAdditiveReferencePose: 0
    m_LoopTime: 1
    m_LoopBlend: 0
    m_LoopBlendOrientation: 0
    m_LoopBlendPositionY: 0
    m_LoopBlendPositionXZ: 0
    m_KeepOriginalOrientation: 0
    m_KeepOriginalPositionY: 1
    m_KeepOriginalPositionXZ: 0
    m_HeightFromFeet: 0
    m_Mirror: 0
  m_EditorCurves: []
  m_EulerEditorCurves: []
  m_HasGenericRootTransform: 0
  m_HasMotionFloatCurves: 0
  m_Events: []
"""


def make_mask(name: str, body_part: int) -> str:
    parts = [0] * 13
    parts[body_part] = 1
    encoded = "".join(value.to_bytes(4, "little").hex() for value in parts)
    return f"""%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!319 &31900000
AvatarMask:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_Name: {name}
  m_Mask: {encoded}
  m_Elements: []
"""


def native_meta(guid: str, main_id: int) -> str:
    return f"""fileFormatVersion: 2
guid: {guid}
NativeFormatImporter:
  externalObjects: {{}}
  mainObjectFileID: {main_id}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""


def folder_meta(guid: str) -> str:
    return f"""fileFormatVersion: 2
guid: {guid}
folderAsset: yes
DefaultImporter:
  externalObjects: {{}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""


def code_meta(guid: str) -> str:
    return f"""fileFormatVersion: 2
guid: {guid}
MonoImporter:
  externalObjects: {{}}
  serializedVersion: 2
  defaultReferences: []
  executionOrder: 0
  icon: {{instanceID: 0}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""


def write_text(path: Path, text: str) -> None:
    resolved = _inside_src(path)
    resolved.parent.mkdir(parents=True, exist_ok=True)
    resolved.write_text(text, encoding="utf-8", newline="\n")


def guid_for(guid_map: dict[str, str], path: str) -> str:
    key = path.replace("\\", "/")
    normalized = {name.replace("\\", "/"): value for name, value in guid_map.items()}
    if key not in normalized:
        raise RuntimeError(f"guids.json has no entry for {key}")
    guid = normalized[key]
    if not re.fullmatch(r"[0-9a-f]{32}", guid):
        raise RuntimeError(f"invalid GUID for {key}: {guid!r}")
    return guid


def main() -> int:
    manifests = json.loads(GUID_PATH.read_text(encoding="utf-8"))
    folders = manifests["folders"]
    assets = manifests["assets"]
    for folder, guid in folders.items():
        meta_path = SRC_ROOT / (folder.replace("\\", "/") + ".meta")
        write_text(meta_path, folder_meta(guid_for(folders, folder)))

    order = finger_names()
    poses = build_poses()
    for name in CLIP_NAMES:
        asset_path = f"{HANDS_DIR}/HandPose_{name}.anim"
        write_text(SRC_ROOT / asset_path, make_clip(name, poses[name], order))
        write_text(
            SRC_ROOT / (asset_path + ".meta"),
            native_meta(guid_for(assets, asset_path), 7400000),
        )

    for name, body_part in (("LeftFingers", 7), ("RightFingers", 8)):
        asset_path = f"{HANDS_DIR}/HandMask_{name}.mask"
        write_text(SRC_ROOT / asset_path, make_mask(f"HandMask_{name}", body_part))
        write_text(
            SRC_ROOT / (asset_path + ".meta"),
            native_meta(guid_for(assets, asset_path), 31900000),
        )

    for asset_path in assets:
        if not asset_path.endswith(".cs"):
            continue
        write_text(
            SRC_ROOT / (asset_path + ".meta"),
            code_meta(guid_for(assets, asset_path)),
        )

    print(f"wrote {len(CLIP_NAMES)} clips, 2 masks, {len(folders)} folder metas, "
          f"{sum(1 for p in assets if p.endswith('.cs'))} script metas")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
