#!/usr/bin/env python3
"""Offline (no Unity) dry run for the v3 HUD skin on WorldHUDCanvas.prefab.

Parses the text-serialized prefab as Unity YAML, locates GameObjects by
m_Name and walks m_Father / m_Children, resolves every current sprite GUID to
an asset path through the .meta files, and writes one line per intended change:

    path | field | current (asset path / rect) -> v3 (sprite name / rect)

It NEVER writes the prefab. The expected sprite files may not exist yet (the
preview slot publishes them later); a missing sprite is reported as an error,
not silently skipped.

Usage: python tools/icon-sheet/live/dryrun_offline.py
Output: artifacts/icon-sheet/live/dryrun_offline.md
"""

from __future__ import annotations

import json
import re
import struct
from dataclasses import dataclass, field as dc_field
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
PREFAB = ROOT / "Assets/02_Shared/Prefabs/Systems/UI/HUD/WorldHUDCanvas.prefab"
LAYOUT = ROOT / "tools/icon-sheet/hud_layout.json"
SPRITE_DIR = ROOT / "Assets/02_Shared/Art/UI/HudPreview/Sprites"
NAMED_ALL = ROOT / "artifacts/icon-sheet/named_all"
SHEETS = json.loads((ROOT / "tools/icon-sheet/sheets.json").read_text(encoding="utf-8"))
DERIVED = set(SHEETS.get("derived", []))
OUT = ROOT / "artifacts/icon-sheet/live/dryrun_offline.md"

# Unity's reference canvas, which the live prefab keeps. The v3 spec is in the
# 1672x940 art frame, so its pixels are converted per axis, not restated.
REF_W, REF_H = 1920.0, 1080.0
SX = REF_W / 1672.0
SY = REF_H / 940.0

# Script GUIDs read from the project's own .meta files.
G_IMAGE = "fe87c0e1cc204ed48ad3b37840f39efc"
G_BUTTON = "4e29b1a8efbd4b44bb3f3716e73f07ff"
G_TMP = "f4688fdb7df04437aeb418b961361dc5"
G_SCALER = "0cd44c1031e13a943bb63640046fad76"
G_HLG = "30649d3a9faa99c48a7b1166b86bf2a0"
G_LAYOUT = "306cc8c2b49d7114eaa3623786fc2126"
G_HUD = "c4dc00261f5e9d54db92d909a38b9030"
G_TOP = "47804ee9ffe418d4caff2b05df9d3d10"
G_STRIP = "36733c4ffc99a8846bf63e28ec1d2446"

TAB_ORDER = [
    ("Tab_F1_Squad", "Tab_Squad"),
    ("Tab_F2_Inventory", "Tab_Inventory"),
    ("Tab_F3_Crafting", "Tab_Crafting"),
    ("Tab_F4_Map", "Tab_Map"),
    ("Tab_F5_Missions", "Tab_Missions"),
    ("Tab_F6_Formations", "Tab_Formations"),
    ("Tab_F7_Jobs", "Tab_Jobs"),
    ("Tab_F8_Factions", "Tab_Factions"),
]
SPEED_ORDER = [
    ("Pause", "Btn_Pause"),
    ("Speed1x", "Btn_1x"),
    ("Speed2x", "Btn_2x"),
    ("Speed4x", "Btn_4x"),
]
ACTION_ORDER = [
    ("ActShield", "QuickFormation_DEF"),
    ("ActTarget", "QuickFormation_SPR"),
    ("ActGroup", "QuickFormation_WDG"),
    ("ActWarning", "QuickFormation_CIR"),
    ("ActGrid", "QuickFormation_SPW"),
]
ACTION_SELECTED = {
    "IconBtn_Shield": "IconBtn_Shield_Red",
    "IconBtn_Target": "IconBtn_Target_Red",
    "IconBtn_Group": "IconBtn_Group_Red",
    "IconBtn_Warning": "IconBtn_Warning_Red",
    "IconBtn_Grid": "IconBtn_Grid_Red",
}
SQ_TAB_NODES = {1: "SquadTab_1", 2: "SquadTab_2", 3: "SquadTab_3", 4: "SquadTab_4"}

DOC = re.compile(r"^--- !u!(\d+) &(-?\d+)(?: stripped)?\s*$", re.M)
HEX = re.compile(r"^#([0-9A-Fa-f]{6})([0-9A-Fa-f]{2})?$")
ROOT_NAME = "WorldHUDCanvas"


def norm(path: str) -> str:
    if path == ROOT_NAME or path.startswith(ROOT_NAME + "/"):
        return path
    return ROOT_NAME + "/" + path


# ── prefab model ──────────────────────────────────────────────────────────────

def docs(text: str):
    matches = list(DOC.finditer(text))
    for index, match in enumerate(matches):
        end = matches[index + 1].start() if index + 1 < len(matches) else len(text)
        yield int(match.group(1)), int(match.group(2)), text[match.start():end]


def field(body: str, name: str) -> str:
    match = re.search(r"^  " + re.escape(name) + r":(.*)$", body, re.M)
    return match.group(1).strip() if match else ""


def obj_ref(body: str, name: str) -> int:
    match = re.search(r"^  " + re.escape(name) + r": \{fileID: (-?\d+)\}", body, re.M)
    return int(match.group(1)) if match else 0


def list_refs(body: str, name: str) -> list[int]:
    match = re.search(r"^  " + re.escape(name) + r":(.*?)(?=^  \w+:)", body, re.M | re.S)
    return [int(value) for value in re.findall(r"fileID: (-?\d+)", match.group(1))] if match else []


def vec(body: str, name: str) -> dict | None:
    match = re.search(r"^  " + re.escape(name) + r": \{x: ([-\d.eE]+), y: ([-\d.eE]+)\}", body, re.M)
    return {"x": float(match.group(1)), "y": float(match.group(2))} if match else None


def vec4(body: str, name: str) -> dict | None:
    match = re.search(
        r"^  " + re.escape(name) + r": \{x: ([-\d.eE]+), y: ([-\d.eE]+), z: ([-\d.eE]+), w: ([-\d.eE]+)\}",
        body, re.M)
    if not match:
        return None
    return {"x": float(match.group(1)), "y": float(match.group(2)),
            "z": float(match.group(3)), "w": float(match.group(4))}


def rgba(body: str, name: str) -> dict | None:
    match = re.search(
        r"^  " + re.escape(name) + r": \{r: ([-\d.eE]+), g: ([-\d.eE]+), b: ([-\d.eE]+), a: ([-\d.eE]+)\}",
        body, re.M)
    if not match:
        return None
    return {"r": float(match.group(1)), "g": float(match.group(2)),
            "b": float(match.group(3)), "a": float(match.group(4))}


def padding_fields(body: str) -> dict:
    match = re.search(r"^  m_Padding:(.*?)(?=^  \w+:)", body, re.M | re.S)
    block = match.group(1) if match else ""
    out = {}
    for key in ("Left", "Right", "Top", "Bottom"):
        found = re.search(r"m_" + key + r":\s*(-?\d+)", block)
        out[key] = found.group(1) if found else "0"
    return out


def png_size(path: Path):
    with path.open("rb") as handle:
        head = handle.read(24)
    if len(head) < 24 or head[:8] != b"\x89PNG\r\n\x1a\n":
        return None
    return struct.unpack(">II", head[16:24])


def sprite_ref(body: str, name: str = "m_Sprite"):
    match = re.search(
        r"^  " + re.escape(name) + r": \{fileID: (-?\d+)(?:, guid: (\w+), type: \d+)?\}", body, re.M)
    if not match or not match.group(2):
        return None
    return {"fileID": int(match.group(1)), "guid": match.group(2)}


def guid_index() -> dict[str, str]:
    index = {}
    for meta in (ROOT / "Assets").rglob("*.png.meta"):
        try:
            text = meta.read_text(encoding="utf-8", errors="ignore")
        except OSError:
            continue
        match = re.search(r"^guid:\s*(\w+)", text, re.M)
        if match:
            index[match.group(1)] = meta.relative_to(ROOT).as_posix()[:-5]
    return index


SPRITES = guid_index()


@dataclass
class Node:
    tfid: int
    goid: int
    name: str
    path: str
    parent: str | None
    active: bool
    anchor_min: dict
    anchor_max: dict
    anchored: dict
    size: dict
    pivot: dict
    rot: dict
    components: dict[str, str] = dc_field(default_factory=dict)

    def comp(self, guid: str) -> str | None:
        return self.components.get(guid)

    def image(self) -> str | None:
        return self.comp(G_IMAGE)

    def tmp(self) -> str | None:
        return self.comp(G_TMP)

    def hlg(self) -> str | None:
        return self.comp(G_HLG)

    def layout(self) -> str | None:
        return self.comp(G_LAYOUT)

    def button(self) -> str | None:
        return self.comp(G_BUTTON)


class Prefab:
    def __init__(self, path: Path):
        self.text = path.read_text(encoding="utf-8")
        self.go: dict[int, str] = {}
        self.tr: dict[int, str] = {}
        self.mono: dict[int, str] = {}
        for cls, fid, body in docs(self.text):
            if cls == 1:
                self.go[fid] = body
            elif cls in (4, 224):
                self.tr[fid] = body
            elif cls == 114:
                self.mono[fid] = body

        self.owner: dict[int, list[int]] = {}
        for fid, body in self.mono.items():
            self.owner.setdefault(obj_ref(body, "m_GameObject"), []).append(fid)

        self.nodes: dict[str, Node] = {}
        self.roots: list[str] = []
        for tfid, body in self.tr.items():
            if obj_ref(body, "m_GameObject") == 0:
                continue
            path = self._path(tfid)
            if path is None:
                continue
            if obj_ref(body, "m_Father") == 0 or obj_ref(body, "m_Father") not in self.tr:
                self.roots.append(path)
            gid = obj_ref(body, "m_GameObject")
            comps = {}
            for fid in self.owner.get(gid, []):
                match = re.search(r"m_Script: \{fileID: \d+, guid: (\w+)", self.mono[fid])
                if match:
                    comps[match.group(1)] = self.mono[fid]
            self.nodes[path] = Node(
                tfid=tfid, goid=gid, name=self._name(gid), path=path,
                parent=self._parent_path(tfid), active=field(self.go[gid], "m_IsActive") in ("1", ""),
                anchor_min=vec(body, "m_AnchorMin") or {"x": 0, "y": 0},
                anchor_max=vec(body, "m_AnchorMax") or {"x": 0, "y": 0},
                anchored=vec(body, "m_AnchoredPosition") or {"x": 0, "y": 0},
                size=vec(body, "m_SizeDelta") or {"x": 0, "y": 0},
                pivot=vec(body, "m_Pivot") or {"x": 0.5, "y": 0.5},
                rot=vec(body, "m_LocalEulerAnglesHint") or {"x": 0, "y": 0},
                components=comps)

    def _name(self, gid: int) -> str:
        match = re.search(r"^  m_Name: (.*)$", self.go[gid], re.M)
        return match.group(1).strip().strip("'") if match else "?"

    def _parent_tf(self, tfid: int) -> int:
        return obj_ref(self.tr[tfid], "m_Father")

    def _parent_path(self, tfid: int) -> str | None:
        father = self._parent_tf(tfid)
        if father == 0 or father not in self.tr:
            return None
        return self._path(father)

    def _path(self, tfid: int) -> str | None:
        if tfid not in self.tr:
            return None
        gid = obj_ref(self.tr[tfid], "m_GameObject")
        if gid not in self.go:
            return None
        father = self._parent_tf(tfid)
        own = self._name(gid)
        if father == 0 or father not in self.tr:
            return own
        parent = self._path(father)
        return (parent + "/" + own) if parent else None

    def node(self, path: str) -> Node | None:
        return self.nodes.get(norm(path))

    def asset_path(self, sprite: dict | None) -> str:
        if not sprite:
            return "(none)"
        return SPRITES.get(sprite["guid"], "(unknown guid " + sprite["guid"] + ")")


# ── report model ──────────────────────────────────────────────────────────────

@dataclass
class Change:
    path: str
    field: str
    current: str
    target: str


class Report:
    def __init__(self, prefab: Prefab):
        self.prefab = prefab
        self.changes: list[Change] = []
        self.mapped: set[str] = set()
        self.created: set[str] = set()
        self.errors: list[str] = []
        self.notes: list[str] = []
        self.status: dict[str, str] = {}

    def change(self, path: str, name: str, current: str, target: str) -> None:
        path = norm(path)
        self.changes.append(Change(path, name, current, target))
        self.mapped.add(path)

    def error(self, message: str) -> None:
        self.errors.append(message)

    def note(self, message: str) -> None:
        self.notes.append(message)

    def create(self, path: str, kind: str, target: str) -> None:
        path = norm(path)
        self.changes.append(Change(path, "CREATE " + kind, "(absent)", target))
        self.created.add(path)
        self.mapped.add(path)

    # ── formatting ────────────────────────────────────────────────────────────

    def rect_text(self, node: Node) -> str:
        return ("anchors=(%.4f,%.4f)-(%.4f,%.4f) size=(%.2f,%.2f) pos=(%.2f,%.2f) rot=%.1f"
                % (node.anchor_min["x"], node.anchor_min["y"], node.anchor_max["x"], node.anchor_max["y"],
                   node.size["x"], node.size["y"], node.anchored["x"], node.anchored["y"], node.rot["y"]))

    def image_text(self, body: str) -> str:
        sprite = sprite_ref(body)
        if not sprite:
            return "(none)"
        path = self.prefab.asset_path(sprite)
        name = Path(path).stem
        return "%s (%s)" % (name, path)

    def color_text(self, body: str) -> str:
        color = rgba(body, "m_Color")
        if not color:
            return "(none)"
        return "rgba(%.2f,%.2f,%.2f,%.2f)" % (color["r"], color["g"], color["b"], color["a"])

    def tmp_text(self, body: str) -> str:
        color = rgba(body, "m_fontColor")
        return "text='%s' size=%s color=%s align=%s bold=%s" % (
            field(body, "m_text"), field(body, "m_fontSize"),
            "(%.2f,%.2f,%.2f,%.2f)" % (color["r"], color["g"], color["b"], color["a"]) if color else "(none)",
            field(body, "m_HorizontalAlignment"), field(body, "m_fontStyle"))

    def layout_text(self, body: str) -> str:
        return "min=(%s,%s) preferred=(%s,%s)" % (
            field(body, "m_MinWidth"), field(body, "m_MinHeight"),
            field(body, "m_PreferredWidth"), field(body, "m_PreferredHeight"))


# ── v3 operations ─────────────────────────────────────────────────────────────

def split_state(sprite: str) -> tuple[str, str]:
    """A spec sprite may already be the selected tile; the mechanism needs both."""
    if sprite.endswith("_Selected"):
        return sprite[:-len("_Selected")], sprite
    return sprite, sprite + "_Selected"


def expected_path(sprite: str) -> str:
    return "Assets/02_Shared/Art/UI/HudPreview/Sprites/%s.png" % sprite


def sprite_aspect(sprite: str, element: dict) -> float:
    """Use the spec's aspect offline; the Unity tool uses the imported rect."""
    path = ROOT / expected_path(sprite)
    if path.exists():
        size = png_size(path)
        if size and size[1]:
            return size[0] / size[1]
    if element.get("h"):
        return element["w"] / element["h"]
    return 1.0


def hex_color(value: str):
    match = HEX.match(value or "")
    if not match:
        return None
    rgb = match.group(1)
    alpha = match.group(2) or "FF"
    return (int(rgb[0:2], 16) / 255.0, int(rgb[2:4], 16) / 255.0,
            int(rgb[4:6], 16) / 255.0, int(alpha, 16) / 255.0)


def rgba_text(value) -> str:
    return "rgba(%.2f,%.2f,%.2f,%.2f)" % value


def main() -> int:
    prefab = Prefab(PREFAB)
    layout = json.loads(LAYOUT.read_text(encoding="utf-8"))
    elements = {element["name"]: element for element in layout["elements"]}
    report = Report(prefab)
    report.status = {name: "no live node" for name in elements}
    sprite_exists: dict[str, bool] = {}

    def sprite_file(name: str):
        """Derived sprites are written to named_all and copied in by the Unity cutter."""
        direct = ROOT / expected_path(name)
        if direct.exists():
            return direct
        if name in DERIVED:
            derived = NAMED_ALL / (name + ".png")
            if derived.exists():
                return derived
        return None

    def want_sprite(name: str):
        if name not in sprite_exists:
            sprite_exists[name] = sprite_file(name) is not None
            if not sprite_exists[name]:
                report.error("missing sprite asset: " + expected_path(name))
            elif name in DERIVED and not (ROOT / expected_path(name)).exists():
                report.note(name + " is derived in artifacts/icon-sheet/named_all; the Unity cutter copies "
                                 "it into HudPreview/Sprites")
        return name

    def remap_image(path: str, sprite: str, field_name: str = "Image.sprite"):
        node = prefab.node(path)
        if node is None:
            report.error("missing node: " + path)
            return
        body = node.image()
        if body is None:
            report.error("node has no Image: " + path)
            return
        want_sprite(sprite)
        report.change(path, field_name, report.image_text(body), "%s (%s)" % (sprite, expected_path(sprite)))

    def remap_selected(path: str, sprite: str):
        remap_image(path + "/Selected", sprite, "Selected/Image.sprite")

    def remap_rect(path: str, anchor: str, x: float, y: float, w: float, h: float, rot: float = 0.0):
        node = prefab.node(path)
        if node is None:
            report.error("missing node: " + path)
            return
        report.change(path, "RectTransform", report.rect_text(node),
                      design_rect_text(anchor, x, y, w, h, rot))

    def remap_rotation(path: str, rot: float):
        node = prefab.node(path)
        if node is None:
            report.error("missing node: " + path)
            return
        report.change(path, "RectTransform.localEulerAngles.z", "%.1f" % node.rot["y"], "%.1f" % rot)

    def remap_layout(path: str, width: float, height: float):
        node = prefab.node(path)
        if node is None:
            report.error("missing node: " + path)
            return
        body = node.layout()
        if body is None:
            report.error("node has no LayoutElement: " + path)
            return
        report.change(path, "LayoutElement", report.layout_text(body),
                      "min=(%.2f,%.2f) preferred=(%.2f,%.2f)" % (width, height, width, height))

    def remap_color(path: str, color, field_name: str = "Image.color"):
        node = prefab.node(path)
        body = node.image() if node else None
        if body is None:
            report.error("node has no Image: " + path)
            return
        report.change(path, field_name, report.color_text(body), rgba_text(color))

    def remap_tmp(path: str, **values):
        node = prefab.node(path)
        body = node.tmp() if node else None
        if body is None:
            report.error("node has no TMP label: " + path)
            return
        current = report.tmp_text(body)
        target = "text='%s' size=%.1f color=%s align=%s bold=%s" % (
            values["text"], values["size"], rgba_text(values["color"]),
            values["align"], "bold" if values["bold"] else "normal")
        report.change(path, "TMP", current, target)

    def serialized(path: str, component: str, name: str, current: str, target: str):
        node = prefab.node(path)
        body = node.comp(component) if node else None
        if body is None:
            report.error("missing component on " + path + ": " + component)
            return
        report.change(path, name, current, target)

    def group(path: str, spacing: float, padding, alignment: str):
        node = prefab.node(path)
        body = node.hlg() if node else None
        if body is None:
            report.error("node has no HorizontalLayoutGroup: " + path)
            return
        pad = padding_fields(body)
        current = "spacing=%s padding=(l=%s,r=%s,t=%s,b=%s) align=%s" % (
            field(body, "m_Spacing"), pad["Left"], pad["Right"], pad["Top"], pad["Bottom"],
            field(body, "m_ChildAlignment"))
        target = "spacing=%.2f padding=(l=%d,r=%d,t=%d,b=%d) align=%s" % (
            spacing, padding[0], padding[1], padding[2], padding[3], alignment)
        report.change(path, "HorizontalLayoutGroup", current, target)

    # ── top bar ──────────────────────────────────────────────────────────────
    top = elements["Backplate_Top"]
    remap_image("TopBar", top["sprite"])
    remap_rect("TopBar", "TS", top["x"], top["y"], top["w"], top["h"], top["rot"])
    report.status["Backplate_Top"] = "mapped"

    tab_height = 98 * SY
    tab_spacing = -6.0 * SX
    group("TopBar/TabsGroup", tab_spacing, (13, 0, 2, 2), "MiddleLeft")
    report.change("TopBar/TabsGroup", "RectTransform", "region -> 0.70694",
                  "anchorMax.x=%.5f (TimeGroup starts at x=%d)" % (1182 / 1672.0, 1182))

    for spec_name, node_name in TAB_ORDER:
        element = elements[spec_name]
        path = "TopBar/TabsGroup/" + node_name
        resting, selected = split_state(element["sprite"])
        remap_image(path, resting)
        remap_selected(path, selected)
        width = element["w"] * SX
        remap_layout(path, width, tab_height)
        report.status[spec_name] = "mapped"

    speed_height = 67 * SY
    group("TopBar/TimeGroup", 0.67 * SX, (0, 0, 12, 0), "MiddleLeft")
    report.change("TopBar/TimeGroup", "RectTransform", "region -> 0.70694..1",
                  "anchorMin.x=%.5f anchorMax.x=1 (region starts at x=%d)" % (1182 / 1672.0, 1182))
    for spec_name, node_name in SPEED_ORDER:
        element = elements[spec_name]
        path = "TopBar/TimeGroup/" + node_name
        resting, selected = split_state(element["sprite"])
        remap_image(path, resting)
        remap_selected(path, selected)
        width = element["w"] * SX
        remap_layout(path, width, speed_height)
        report.status[spec_name] = "mapped"

    # ── bottom bar ───────────────────────────────────────────────────────────
    bottom = elements["Backplate_Bottom"]
    color = hex_color(bottom["color"])
    report.change("BottomBar", "Image.sprite", report.image_text(prefab.node("BottomBar").image()), "(none)")
    report.change("BottomBar", "Image.color", report.color_text(prefab.node("BottomBar").image()),
                  rgba_text(color) if color else "(none)")
    remap_rect("BottomBar", "BS", bottom["x"], bottom["y"], bottom["w"], bottom["h"], bottom["rot"])
    report.mapped.add("BottomBar")
    report.status["Backplate_Bottom"] = "mapped"

    row_height = 36 * SY
    add = elements["AddSquad"]
    add_resting, add_selected = split_state(add["sprite"])
    remap_image("BottomBar/SquadPageTabs/AddSquadTab", add["sprite"])
    add_node = prefab.node("BottomBar/SquadPageTabs/AddSquadTab")
    if add_node and add_node.button():
        report.change("BottomBar/SquadPageTabs/AddSquadTab", "Button.spriteState.highlightedSprite",
                      report.image_text(add_node.button()), "%s (%s)" % (add["sprite"], expected_path(add["sprite"])))
    remap_layout("BottomBar/SquadPageTabs/AddSquadTab", add["w"] * SX, row_height)
    report.status["AddSquad"] = "mapped"

    arrow = elements["CollapseArrow"]
    remap_image("BottomBar/SquadPageTabs/BarToggle", arrow["sprite"])
    remap_rotation("BottomBar/SquadPageTabs/BarToggle", arrow["rot"])
    remap_layout("BottomBar/SquadPageTabs/BarToggle", arrow["w"] * SX, row_height)
    report.change("WorldHUDCanvas", "WorldHUDController.bottomSquadsTabHeight", "(current)",
                  "%.2f" % row_height)
    report.change("WorldHUDCanvas", "WorldHUDController.bottomBarCollapsedHeight", "(current)",
                  "%.2f" % (row_height + 6))
    report.change("WorldHUDCanvas", "WorldHUDController.bottomBarCollapsePlate", "(current sprite)",
                  "%s (%s)" % (arrow["sprite"], expected_path(arrow["sprite"])))
    report.change("WorldHUDCanvas", "WorldHUDController.bottomBarExpandPlate", "(current sprite)",
                  "%s (%s)" % (arrow["sprite"], expected_path(arrow["sprite"])))
    report.status["CollapseArrow"] = "mapped"

    nxt = elements["NextArrow"]
    next_path = "BottomBar/SquadPageTabs/NextArrow"
    if prefab.node(next_path) is None:
        report.create(next_path, "Image+Button",
                      "%s %.1fx%.1f canvas, no onClick listener, interactable=false" %
                      (nxt["sprite"], nxt["w"] * SX, row_height))
        report.note("NextArrow is new; its Button has no listener and is authored interactable=false")
    else:
        report.change(next_path, "Image.sprite", report.image_text(prefab.node(next_path).image()),
                      "%s (%s)" % (nxt["sprite"], expected_path(nxt["sprite"])))
    want_sprite(nxt["sprite"])
    report.status["NextArrow"] = "new"

    # THE TABS CARRY LIVE LABELS, so the plates are blank. One shared pair is all the strip
    # serializes; the runtime repaints every tab from it. TopBtn_Plate_A is the closest aspect to
    # the 133x41 v3 tab rect (2.46 against 3.22; Button_Blank_B 4.12, Button_Primary 4.67).
    tab_plate = "TopBtn_Plate_A"
    tab_plate_selected = "TopBtn_Plate_A_Selected"
    for index in (1, 2, 3, 4):
        spec_name = "SquadTab%d" % index
        element = elements[spec_name]
        path = "BottomBar/SquadPageTabs/" + SQ_TAB_NODES[index]
        remap_image(path, tab_plate)
        remap_layout(path, element["w"] * SX, row_height)
        report.status[spec_name] = "mapped"

    tab1 = elements["SquadTab1"]
    report.change("BottomBar/PortraitStrip", "SquadPortraitStrip.squadTabPlate", "(current)",
                  "%s (%s)" % (tab_plate, expected_path(tab_plate)))
    report.change("BottomBar/PortraitStrip", "SquadPortraitStrip.squadTabPlateSelected", "(current)",
                  "%s (%s)" % (tab_plate_selected, expected_path(tab_plate_selected)))
    report.change("BottomBar/PortraitStrip", "SquadPortraitStrip.squadTabHeight", "(current)",
                  "%.2f" % row_height)
    report.change("BottomBar/PortraitStrip", "SquadPortraitStrip.squadTabWidth", "(current)",
                  "%.2f" % (tab1["w"] * SX))
    report.change("BottomBar/PortraitStrip", "SquadPortraitStrip.portraitSlotWidth", "(current)",
                  "%.2f" % (180 * SX))
    report.change("BottomBar/PortraitStrip", "SquadPortraitStrip.portraitSlotHeight", "(current)",
                  "%.2f" % (128 * SY))
    report.change("BottomBar/PortraitStrip", "SquadPortraitStrip.slotsPerSquadTab", "(current)", "9")
    want_sprite(tab_plate)
    want_sprite(tab_plate_selected)
    report.note("squad tabs share one blank plate pair; the four live labels carry the squad names")

    # THE CLOCK TEXT IS LIVE, so the plate must be blank. Clock_Plate_Blank is derived from
    # Clock_Plate with the baked "DAY 3 | 11:11" erased (sun divider kept).
    clock = elements["Clock"]
    remap_image("BottomBar/DayTimePlate", "Clock_Plate_Blank")
    remap_rect("BottomBar/DayTimePlate", clock["anchor"], clock["x"], clock["y"], clock["w"], clock["h"])
    report.change("BottomBar/DayTimeBottomRight", "RectTransform",
                  report.rect_text(prefab.node("BottomBar/DayTimeBottomRight")),
                  clock_text_rect_text(clock))
    report.change("WorldHUDCanvas", "WorldHUDController.dayTimePlateAspect", "(current)",
                  "%.4f" % (clock["w"] / clock["h"]))
    want_sprite("Clock_Plate_Blank")
    report.status["Clock"] = "mapped"
    report.note("the runtime re-pins the clock plate and label to one full rect 12 px from the right, "
                "overriding the authored text-region rect")

    for spec_name, node_name in ACTION_ORDER:
        element = elements[spec_name]
        path = "BottomBar/SquadPageTabs/QuickFormationStrip/" + node_name
        remap_image(path, element["sprite"])
        selected = ACTION_SELECTED.get(element["sprite"], element["sprite"])
        report.change(path, "QuickFormationBinding.selected", "(current)",
                      "%s (%s)" % (selected, expected_path(selected)))
        want_sprite(selected)
        remap_layout(path, element["w"] * SX, row_height)
        report.status[spec_name] = "mapped"

    report.change("BottomBar/PortraitStrip", "SquadPortraitStrip.quickFormationButtonHeight", "(current)",
                  "%.2f" % row_height)
    report.change("BottomBar/PortraitStrip", "SquadPortraitStrip.quickFormationButtonWidth", "(current)",
                  "%.2f (widest of the five v3 widths)" % (max(
                      elements[name]["w"] * SX for name, _ in ACTION_ORDER)))

    # Decorative plate.
    deco = elements["DecorativePlate"]
    deco_path = "BottomBar/DecorativePlate"
    if prefab.node(deco_path) is None:
        report.create(deco_path, "Image", "%s %.1fx%.1f canvas at design (%d,%d), no wiring" %
                      (deco["sprite"], deco["w"] * SX, deco["h"] * SY, deco["x"], deco["y"]))
    want_sprite(deco["sprite"])
    report.status["DecorativePlate"] = "new"

    # ── cards ────────────────────────────────────────────────────────────────
    def card_frame(index: int) -> dict:
        return elements["Card%d_Frame" % index]

    def rel_rect(index: int, element: dict):
        frame = card_frame(index)
        return (element["x"] - frame["x"], element["y"] - frame["y"], element["w"], element["h"])

    report.change("BottomBar/PortraitStrip", "HorizontalLayoutGroup.spacing", "(current)", "4.00")
    report.change("BottomBar/PortraitStrip", "RectTransform", report.rect_text(prefab.node("BottomBar/PortraitStrip")),
                  "cards x=%d..%d y=%d..%d design, bottom-anchored" %
                  (card_frame(0)["x"], card_frame(8)["x"] + card_frame(8)["w"],
                   card_frame(0)["y"], card_frame(0)["y"] + card_frame(0)["h"]))

    report.note("the strip discovers slots with GetComponentsInChildren<SquadPortraitSlot>; authoring "
                "Portrait_5..Portrait_8 keeps the runtime clone path off")

    for index in range(9):
        frame = elements["Card%d_Frame" % index]
        fill = elements["Card%d_Fill" % index]
        node_path = "BottomBar/PortraitStrip/Portrait_%d" % index
        existed = prefab.node(node_path) is not None
        if not existed:
            report.create(node_path, "duplicate of Portrait_1",
                          "full card subtree, own SquadPortraitSlot children (authored slot %d/9)"
                          % (index + 1))

        # All nine base frames are the plain card; the crown is a separate node.
        frame_sprite = "Card_L_Plain_C"
        glow = "Card_L_Plain_C_Glow"
        crown = "Crown_Red"
        want_sprite(frame_sprite)
        want_sprite(glow)
        want_sprite(crown)
        if existed:
            remap_image(node_path + "/Border", frame_sprite)
            remap_layout(node_path, 180 * SX, 128 * SY)
            remap_image(node_path + "/SelectOverlay", glow)
            remap_image(node_path + "/Crown", crown)
            report.change(node_path, "Image.color", report.color_text(prefab.node(node_path).image()),
                          "rgba(0.00,0.00,0.00,0.00) (transparent root; the fill is a child)")
        else:
            # The duplicate arrives wearing Portrait_1's art; these are the writes that change it.
            for child, sprite in (("Border", frame_sprite), ("SelectOverlay", glow), ("Crown", crown)):
                report.change(node_path + "/" + child, "Image.sprite", "(from Portrait_1)",
                              "%s (%s)" % (sprite, expected_path(sprite)))
            report.change(node_path, "Image.color", "(from Portrait_1)",
                          "rgba(0.00,0.00,0.00,0.00) (transparent root; the fill is a child)")

        # The flat interior is an inset child: Card_L_Plain_C has transparent corners, so a
        # full-card rectangle would show square corners around the octagonal frame.
        fill_rx, fill_ry, fill_rw, fill_rh = rel_rect(index, fill)
        interior = node_path + "/Interior"
        if prefab.node(interior) is None:
            report.create(interior, "Image",
                          "%s %dx%d design at card-local (%d,%d), before Border/Silhouette/PortraitImage"
                          % (fill["color"], fill["w"], fill["h"], fill_rx, fill_ry))
        else:
            report.change(interior, "Image.color",
                          report.color_text(prefab.node(interior).image()), fill["color"])
        report.status["Card%d_Frame" % index] = "mapped" if existed else "new"
        report.status["Card%d_Fill" % index] = "mapped" if existed else "new"

        portrait = elements.get("Card%d_Portrait" % index)
        if portrait:
            want_sprite(portrait["sprite"])
            if existed:
                remap_image(node_path + "/PortraitImage", portrait["sprite"])
                rx, ry, rw, rh = rel_rect(index, portrait)
                remap_rect(node_path + "/PortraitImage", "CARD", rx, ry, rw, rh)
            report.status[portrait["name"]] = "mapped"
        else:
            # Empty cards: the runtime portrait image is transparent, so the silhouette shows.
            if existed:
                report.change(node_path + "/PortraitImage", "Image",
                              report.image_text(prefab.node(node_path + "/PortraitImage").image()),
                              "(none) rgba(0.00,0.00,0.00,0.00)")
                remap_rect(node_path + "/PortraitImage", "CARD", 57, 37, 72, 61)
            else:
                report.change(node_path + "/PortraitImage", "Image", "(from Portrait_1)",
                              "(none) rgba(0.00,0.00,0.00,0.00)")

        # The silhouette is an EARLIER sibling than PortraitImage, so a bound portrait draws over it.
        silhouette = "Card_Silhouette"
        want_sprite(silhouette)
        sil_path = node_path + "/Silhouette"
        if prefab.node(sil_path) is None:
            report.create(sil_path, "Image",
                          "%s 72x61 design at card-local (57,37), an earlier sibling than PortraitImage"
                          % silhouette)
        else:
            report.change(sil_path, "Image.sprite", report.image_text(prefab.node(sil_path).image()),
                          "%s (%s)" % (silhouette, expected_path(silhouette)))
        sil_element = elements.get("Card%d_Silhouette" % index)
        if sil_element:
            report.status[sil_element["name"]] = "new" if prefab.node(sil_path) is None else "mapped"

        for key, target in (("Bar_Red", "HPBarBG"), ("Bar_Yellow", "StaminaBarBG")):
            # v3 only draws the filled card's bars; the same sub-part exists on every card.
            element2 = elements["Card0_" + key]
            want_sprite(element2["sprite"])
            fill_node = node_path + "/" + target + ("/HPFill" if target == "HPBarBG" else "/StaminaFill")
            if existed:
                # Card0's bar rect is expressed against Card0's frame; every card shares that local layout.
                remap_rect(node_path + "/" + target, "CARD", *rel_rect(0, element2))
                remap_image(fill_node, element2["sprite"])
            else:
                report.change(fill_node, "Image.sprite", "(from Portrait_1)",
                              "%s (%s)" % (element2["sprite"], expected_path(element2["sprite"])))
            if index == 0:
                report.status[element2["name"]] = "mapped"

        for key in ("Badge_Heart", "Badge_Coin", "Chip", "Plus"):
            element2 = elements.get("Card%d_%s" % (index, key))
            if not element2:
                continue
            child = node_path + "/" + key
            rx, ry, rw, rh = rel_rect(index, element2)
            if prefab.node(child) is None:
                report.create(child, "Image", "%s %dx%d design at card-local (%d,%d), non-raycast" %
                              (element2["sprite"], element2["w"], element2["h"], rx, ry))
                report.status[element2["name"]] = "new"
            else:
                report.change(child, "Image.sprite", report.image_text(prefab.node(child).image()),
                              "%s (%s)" % (element2["sprite"], expected_path(element2["sprite"])))
                report.status[element2["name"]] = "mapped"
                remap_rect(child, "CARD", rx, ry, rw, rh)
            want_sprite(element2["sprite"])

    name = elements["Card0_Name"]
    remap_tmp("BottomBar/PortraitStrip/Portrait_0/NamePlate/NameLabel",
              text=name["text"], size=name["fontSize"] * SY,
              color=hex_color(name["color"]), align="Left", bold=True)
    rx, ry, rw, rh = rel_rect(0, name)
    remap_rect("BottomBar/PortraitStrip/Portrait_0/NamePlate/NameLabel", "CARD", rx, ry, rw, rh)
    report.status["Card0_Name"] = "mapped"

    # ── deliberately not applied ─────────────────────────────────────────────
    report.status["Backdrop_World"] = "no live node"
    report.note("Backdrop_World is the mock's world plate; it is not applied over the live game")
    report.note("card Chip/Plus/Badge parts are decorative, non-raycast Images (no Button)")
    report.note("BuildToggle has no v3 element and still occupies the tab row")
    report.note("Crown, PowerBadge, SelectOverlay and NamePlate have no v3 element and remain")
    report.note("the runtime flattens the bottom row to one height (childForceExpandHeight)")
    report.note("scene overrides in World.unity / Quick Play.unity are not cleared")
    report.note("AddSquad has one art for both states")

    # ── counts ───────────────────────────────────────────────────────────────
    mapped_elements = [key for key, value in report.status.items() if value == "mapped"]
    new_elements = [key for key, value in report.status.items() if value == "new"]
    unmapped_elements = [key for key, value in report.status.items() if value == "no live node"]

    chrome_roots = ("WorldHUDCanvas/TopBar", "WorldHUDCanvas/BottomBar",
                    "WorldHUDCanvas/Backdrop", "WorldHUDCanvas/DimOverlay")
    chrome = [p for p in prefab.nodes if p.startswith(chrome_roots)]
    unmapped_existing = sorted(p for p in chrome if p not in report.mapped)

    # ── write ────────────────────────────────────────────────────────────────
    out = []
    out.append("# Offline dry run — WorldHUDCanvas v3 skin")
    out.append("")
    out.append("Generated by `tools/icon-sheet/live/dryrun_offline.py`; no Unity, no prefab write.")
    out.append("Design frame **1672x940**; live canvas is kept at **1920x1080**, so x/w use")
    out.append("`%.6f` and y/h use `%.6f`. The scaler is deliberately NOT changed (it would" % (SX, SY))
    out.append("rescale the eight panels that are outside this skin).")
    out.append("")
    out.append("## Counts")
    out.append("")
    out.append("| item | count |")
    out.append("|---|---|")
    out.append("| v3 elements | %d |" % len(elements))
    out.append("| mapped to an existing node | %d |" % len(mapped_elements))
    out.append("| v3 elements authored as new | %d |" % len(new_elements))
    out.append("| CREATE lines (nodes authored) | %d |" % len(report.created))
    out.append("| v3 elements with no live node | %d |" % len(unmapped_elements))
    out.append("| existing chrome nodes with no v3 element | %d |" % len(unmapped_existing))
    out.append("| change lines | %d |" % len(report.changes))
    out.append("| errors | %d |" % len(report.errors))
    out.append("| notes (decisions + open items) | %d |" % len(report.notes))
    out.append("")
    out.append("## Changes")
    out.append("")
    out.append("```")
    for change in report.changes:
        out.append("%s | %s | %s -> %s" % (change.path, change.field, change.current, change.target))
    out.append("```")
    out.append("")
    out.append("## Existing chrome nodes with no v3 element (left untouched)")
    out.append("")
    out.append("```")
    out.extend(unmapped_existing)
    out.append("```")
    out.append("")
    out.append("## Errors / open items")
    out.append("")
    out.append("```")
    out.extend(report.errors if report.errors else ["(no errors)"])
    out.append("")
    out.extend(report.notes if report.notes else ["(no open items)"])
    out.append("```")
    out.append("")

    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_text("\n".join(out), encoding="utf-8")
    print("wrote", OUT)
    print("elements", len(elements), "mapped", len(mapped_elements), "new", len(new_elements),
          "no-live", len(unmapped_elements), "unmapped-existing", len(unmapped_existing),
          "changes", len(report.changes), "errors", len(report.errors))
    return 0


def design_rect_text(anchor: str, x: float, y: float, w: float, h: float, rot: float) -> str:
    return ("anchor=%s design=(%d,%d,%d,%d) rot=%d -> canvas size=(%.2f,%.2f)"
            % (anchor, int(x), int(y), int(w), int(h), int(rot), w * SX, h * SY))


def clock_text_rect_text(clock: dict) -> str:
    """The live label over Clock_Plate_Blank's text region (x 89..260, y 13..46 of 281x58)."""
    x0 = clock["x"] + clock["w"] * (89.0 / 281.0)
    x1 = clock["x"] + clock["w"] * (260.0 / 281.0)
    top = clock["y"] + clock["h"] * (13.0 / 58.0)
    bottom = clock["y"] + clock["h"] * (46.0 / 58.0)
    return ("anchor=BR text-region design=(%.1f,%.1f)-(%.1f,%.1f) -> canvas pos=(%.2f,%.2f) "
            "size=(%.2f,%.2f)" % (x0, top, x1, bottom, x1 * SX - 1920, (940 - bottom) * SY,
                                   (x1 - x0) * SX, (bottom - top) * SY))


if __name__ == "__main__":
    raise SystemExit(main())
