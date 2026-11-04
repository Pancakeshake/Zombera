"""
Placeholder horse generator - headless Blender.

Builds the R2 stand-in art for the riding slot: a low-poly bay horse (withers 1.55 m,
about 2.2 m long), one generic armature, five seamless in-place gait actions, five tack
empties, an export/re-import inspection and preview renders.

WHY A SCRIPT: the rig, the weights, the five gait cycles and the hoof-contact checks are
all derived numbers. A script is re-runnable and diffable; a hand-sculpt is neither.

OUTPUT (default A:\\Zombera\\artifacts\\riding-horses\\blender):
  Horse_Placeholder.fbx
  inspect.json
  preview_side.png, preview_front.png
  _clip_Idle_00.png ... _clip_Gallop_07.png (scripts/blender/ProbeFbxCurves.py stitches them)

Run (never during an agent session that has forbidden Blender):
  "C:\\Program Files\\Blender Foundation\\Blender 5.1\\blender.exe" --background --factory-startup \
      --python scripts\\blender\\build_horse_placeholder.py -- --out artifacts\\riding-horses\\blender
"""

import bpy
import bmesh
import json
import math
import os
import sys
from mathutils import Euler, Matrix, Quaternion, Vector

TAU = math.pi * 2.0
FPS = 30

# Geometry / rig constants, metres.
BODY_LENGTH = 2.20
WITHERS = 1.55
BODY_CENTRE_Z = 1.15
BODY_RADIUS_Z = 0.40
HIP_Z = 0.88
FOOT_Z = 0.06
LEG_UPPER = 0.42
LEG_LOWER = 0.40
LEG_HOOF = 0.04
FRONT_Y = 0.65
REAR_Y = -0.65
LEG_X = 0.22

SADDLE_WORLD = Vector((0.0, -0.10, 1.56))
STIRRUP_L = Vector((-0.52, -0.10, 0.91))
STIRRUP_R = Vector((0.52, -0.10, 0.91))
REIN_L = Vector((-0.18, 0.35, 1.71))
REIN_R = Vector((0.18, 0.35, 1.71))

# Unity's forward is Blender -Y and the rig is authored facing +Y.
HORSE_YAW = Matrix.Rotation(math.pi, 4, "Z")

# Authored in the rig's +Y-facing frame; HORSE_YAW makes it identity in file space under -Z.
TACK_BASIS = Matrix(((-1.0, 0.0, 0.0, 0.0),
                     (0.0, 0.0, 1.0, 0.0),
                     (0.0, 1.0, 0.0, 0.0),
                     (0.0, 0.0, 0.0, 1.0)))

PALETTE = [
    (0.42, 0.22, 0.09, 1.0),   # bay coat
    (0.045, 0.035, 0.025, 1.0),  # mane, tail, hooves, eyes
    (0.27, 0.13, 0.055, 1.0),  # leather saddle and straps
    (0.72, 0.62, 0.48, 1.0),   # stirrup iron / highlight
]


# ------------------------------------------------------------------ palette

def palette_uv(cell):
    return ((cell + 0.5) / len(PALETTE), 0.5)


def build_palette_image():
    width = 8
    image = bpy.data.images.new("T_HorsePalette", width=width, height=8, alpha=True)
    pixels = []
    for _y in range(8):
        for x in range(width):
            cell = min(len(PALETTE) - 1, x // 2)
            pixels.extend(PALETTE[cell])
    image.pixels = pixels
    image.pack()
    return image


def build_palette_material():
    image = build_palette_image()
    mat = bpy.data.materials.new("M_HorsePalette")
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    links = mat.node_tree.links
    bsdf = nodes.get("Principled BSDF")
    tex = nodes.new("ShaderNodeTexImage")
    tex.image = image
    tex.interpolation = "Closest"
    tex.extension = "EXTEND"
    links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.86
    bsdf.inputs["Metallic"].default_value = 0.0
    return mat


# ------------------------------------------------------------------ mesh builder

class MeshBuilder:
    """One mesh, one palette material, per-face palette UVs and named vertex ranges."""

    def __init__(self):
        self.verts = []
        self.faces = []
        self.cells = []
        self.parts = {}
        self._part_name = None
        self._part_start = 0

    def begin(self, name):
        self._part_name = name
        self._part_start = len(self.verts)

    def end(self):
        if self._part_name is not None:
            self.parts[self._part_name] = (self._part_start, len(self.verts))
        self._part_name = None

    def vert(self, co):
        self.verts.append((float(co[0]), float(co[1]), float(co[2])))
        return len(self.verts) - 1

    def face(self, indices, cell):
        self.faces.append(tuple(indices))
        self.cells.append(cell)

    def quad(self, a, b, c, d, cell):
        self.face((a, b, c, d), cell)

    def tri(self, a, b, c, cell):
        self.face((a, b, c), cell)

    def add_box(self, centre, size, cell, rotation=None):
        cx, cy, cz = centre
        sx, sy, sz = (size[0] * 0.5, size[1] * 0.5, size[2] * 0.5)
        local = [
            Vector((-sx, -sy, -sz)), Vector((sx, -sy, -sz)),
            Vector((sx, sy, -sz)), Vector((-sx, sy, -sz)),
            Vector((-sx, -sy, sz)), Vector((sx, -sy, sz)),
            Vector((sx, sy, sz)), Vector((-sx, sy, sz)),
        ]
        if rotation is not None:
            local = [rotation.to_matrix() @ p for p in local]
        base = len(self.verts)
        for p in local:
            self.vert((cx + p.x, cy + p.y, cz + p.z))
        self.face((base + 0, base + 3, base + 2, base + 1), cell)
        self.face((base + 4, base + 5, base + 6, base + 7), cell)
        self.face((base + 0, base + 1, base + 5, base + 4), cell)
        self.face((base + 2, base + 3, base + 7, base + 6), cell)
        self.face((base + 3, base + 0, base + 4, base + 7), cell)
        self.face((base + 1, base + 2, base + 6, base + 5), cell)

    def loft(self, rings, cell, cap_start=True, cap_end=True):
        """Bridge equal-length rings of points; caps are triangle fans around the ring centre."""
        indices = []
        for ring in rings:
            indices.append([self.vert(p) for p in ring])
        n = len(indices[0])
        for i in range(len(indices) - 1):
            a, b = indices[i], indices[i + 1]
            for j in range(n):
                k = (j + 1) % n
                self.quad(a[j], a[k], b[k], b[j], cell)
        if cap_start:
            self.cap(indices[0], cell)
        if cap_end:
            self.cap(indices[-1], cell)
        return indices

    def cap(self, ring, cell):
        centre = Vector((0.0, 0.0, 0.0))
        for index in ring:
            centre += Vector(self.verts[index])
        centre /= len(ring)
        c = self.vert(centre)
        for i in range(len(ring)):
            self.tri(c, ring[i], ring[(i + 1) % len(ring)], cell)


def ellipse_ring(centre, radius_x, radius_z, segments):
    ring = []
    for i in range(segments):
        angle = TAU * i / segments
        ring.append(Vector((centre[0] + math.cos(angle) * radius_x,
                            centre[1],
                            centre[2] + math.sin(angle) * radius_z)))
    return ring


def body_rings():
    segments = 24
    sections = 24
    rings = []
    for i in range(sections + 1):
        t = i / sections
        y = -BODY_LENGTH * 0.5 + BODY_LENGTH * t
        swell = math.sin(math.pi * t)
        # 0.27 m is the widest half-width: the seated rider's thigh and knee must clear the barrel.
        rx = 0.25 + 0.02 * (swell ** 0.65)
        rz = 0.33 + 0.07 * (swell ** 1.2)
        cz = BODY_CENTRE_Z - 0.02 * math.sin(math.pi * t)
        rings.append(ellipse_ring((0.0, y, cz), rx, rz, segments))
    return rings


def neck_rings():
    segments = 20
    sections = 9
    rings = []
    for i in range(sections + 1):
        t = i / sections
        y = 0.84 + 0.34 * t
        z = 1.34 + 0.30 * t
        rx = 0.20 - 0.055 * t
        rz = 0.18 - 0.045 * t
        rings.append(ellipse_ring((0.0, y, z), rx, rz, segments))
    return rings


def head_rings():
    segments = 18
    sections = 7
    rings = []
    for i in range(sections + 1):
        t = i / sections
        y = 1.18 + 0.52 * t
        z = 1.66 - 0.035 * t
        rx = 0.135 - 0.045 * t
        rz = 0.175 - 0.060 * t
        rings.append(ellipse_ring((0.0, y, z), rx, rz, segments))
    return rings


def leg_rings(x, y):
    segments = 14
    sections = 7
    rings = []
    for i in range(sections + 1):
        t = i / sections
        z = HIP_Z - 0.02 - (HIP_Z - FOOT_Z - 0.02) * t
        rx = 0.105 - 0.050 * t
        ry = 0.115 - 0.055 * t
        ring = []
        for j in range(segments):
            angle = TAU * j / segments
            ring.append(Vector((x + math.cos(angle) * rx, y + math.sin(angle) * ry, z)))
        rings.append(ring)
    return rings


def tail_rings():
    segments = 10
    sections = 6
    rings = []
    for i in range(sections + 1):
        t = i / sections
        y = -1.00 - 0.30 * t
        z = 1.24 - 0.46 * t
        radius = 0.085 - 0.060 * t
        ring = []
        for j in range(segments):
            angle = TAU * j / segments
            ring.append(Vector((math.cos(angle) * radius,
                                y + math.sin(angle) * radius * 0.45,
                                z)))
        rings.append(ring)
    return rings


def mane_rings():
    sections = 12
    rings = []
    for i in range(sections + 1):
        t = i / sections
        y = 0.86 + 0.34 * t
        top = 1.34 + 0.30 * t + 0.175
        ring = [
            Vector((-0.024, y, top - 0.02)),
            Vector((0.024, y, top - 0.02)),
            Vector((0.024, y - 0.05, top + 0.12)),
            Vector((-0.024, y - 0.05, top + 0.12)),
        ]
        rings.append(ring)
    return rings


def build_horse_mesh(material):
    b = MeshBuilder()

    b.begin("Body")
    b.loft(body_rings(), 0, cap_start=True, cap_end=True)
    b.end()

    b.begin("Neck")
    b.loft(neck_rings(), 0, cap_start=True, cap_end=True)
    b.end()

    b.begin("Head")
    b.loft(head_rings(), 0, cap_start=True, cap_end=True)
    b.end()

    b.begin("Ears")
    b.add_box((-0.075, 1.30, 1.80), (0.055, 0.12, 0.17), 0,
              Euler((math.radians(-8), 0, math.radians(12))))
    b.add_box((0.075, 1.30, 1.80), (0.055, 0.12, 0.17), 0,
              Euler((math.radians(-8), 0, math.radians(-12))))
    b.end()

    b.begin("Eyes")
    b.add_box((-0.137, 1.37, 1.69), (0.025, 0.055, 0.045), 1)
    b.add_box((0.137, 1.37, 1.69), (0.025, 0.055, 0.045), 1)
    b.end()

    b.begin("Mane")
    b.loft(mane_rings(), 1, cap_start=True, cap_end=True)
    b.end()

    b.begin("Tail")
    b.loft(tail_rings(), 1, cap_start=True, cap_end=True)
    b.end()

    legs = [("Leg_FL", -LEG_X, FRONT_Y), ("Leg_FR", LEG_X, FRONT_Y),
            ("Leg_BL", -LEG_X, REAR_Y), ("Leg_BR", LEG_X, REAR_Y)]
    for name, x, y in legs:
        b.begin(name)
        b.loft(leg_rings(x, y), 0, cap_start=True, cap_end=True)
        b.end()

        b.begin(name + "_Hoof")
        b.add_box((x, y, 0.04), (0.15, 0.18, 0.08), 1)
        b.end()

    b.begin("Saddle")
    saddle_rings = []
    for i in range(7):
        t = i / 6
        y = -0.36 + 0.50 * t
        rx = 0.25 + 0.05 * math.sin(math.pi * t)
        rz = 0.055 + 0.018 * math.sin(math.pi * t)
        ring = ellipse_ring((0.0, y, 1.535), rx, rz, 16)
        saddle_rings.append(ring)
    b.loft(saddle_rings, 2, cap_start=True, cap_end=True)
    # The slab spans both stirrup straps (x +/-0.50), so they still hang from the saddle.
    b.add_box((0.0, -0.10, 1.50), (1.07, 0.52, 0.035), 2)
    b.end()

    b.begin("StirrupStraps")
    for side_x in (-0.50, 0.50):
        b.add_box((side_x, -0.10, 1.18), (0.035, 0.035, 0.68), 2)
        b.add_box((side_x, -0.10, 0.84), (0.13, 0.045, 0.035), 3)
        b.add_box((side_x, -0.10, 0.76), (0.10, 0.040, 0.035), 3)
    b.end()

    b.begin("Reins")
    for side_x in (-0.18, 0.18):
        b.add_box((side_x, 0.34, 1.68), (0.025, 0.52, 0.020), 2)
    b.end()

    me = bpy.data.meshes.new("Horse_Placeholder")
    me.from_pydata(b.verts, [], b.faces)
    me.validate(verbose=False)
    me.update()

    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(me)
    bm.free()
    me.update()

    me.materials.append(material)
    uv = me.uv_layers.new(name="UVMap")
    for poly in me.polygons:
        poly.use_smooth = False
        cell = b.cells[poly.index] if poly.index < len(b.cells) else 0
        u, v = palette_uv(cell)
        for loop_index in poly.loop_indices:
            uv.data[loop_index].uv = (u, v)

    obj = bpy.data.objects.new("Horse_Placeholder", me)
    bpy.context.collection.objects.link(obj)
    return obj, b


# ------------------------------------------------------------------ armature

def make_armature():
    data = bpy.data.armatures.new("Horse_Rig")
    arm = bpy.data.objects.new("Horse_Rig", data)
    bpy.context.collection.objects.link(arm)
    bpy.context.view_layer.objects.active = arm
    arm.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")

    bones = {}

    def add(name, head, tail, parent=None, connect=False, deform=True):
        bone = data.edit_bones.new(name)
        bone.head = Vector(head)
        bone.tail = Vector(tail)
        bone.use_connect = connect
        bone.use_deform = deform
        if parent is not None:
            bone.parent = bones[parent]
        bones[name] = bone
        return bone

    add("Root", (0, 0, 0), (0, 0, 0.18), deform=False)
    add("Hips", (0, -0.05, 1.10), (0, -0.05, 1.25), "Root", False)
    add("Spine", (0, -0.05, 1.25), (0, 0.25, 1.35), "Hips", True)
    add("Chest", (0, 0.25, 1.35), (0, 0.66, 1.32), "Spine", True)
    add("Neck", (0, 0.66, 1.32), (0, 1.04, 1.62), "Chest", True)
    add("Head", (0, 1.04, 1.62), (0, 1.46, 1.58), "Neck", True)

    for name, x, y in (("FL", -LEG_X, FRONT_Y), ("FR", LEG_X, FRONT_Y),
                       ("BL", -LEG_X, REAR_Y), ("BR", LEG_X, REAR_Y)):
        add("Leg_%s_Upper" % name, (x, y, HIP_Z), (x, y, HIP_Z - LEG_UPPER), "Hips", False)
        add("Leg_%s_Lower" % name, (x, y, HIP_Z - LEG_UPPER),
            (x, y, HIP_Z - LEG_UPPER - LEG_LOWER), "Leg_%s_Upper" % name, True)
        add("Leg_%s_Hoof" % name, (x, y, HIP_Z - LEG_UPPER - LEG_LOWER),
            (x, y, HIP_Z - LEG_UPPER - LEG_LOWER - LEG_HOOF), "Leg_%s_Lower" % name, True)

    add("Tail_1", (0, -1.00, 1.24), (0, -1.18, 1.02), "Hips", False)
    add("Tail_2", (0, -1.18, 1.02), (0, -1.30, 0.78), "Tail_1", True)

    bpy.ops.object.mode_set(mode="OBJECT")
    for bone in data.bones:
        bone.use_deform = bone.name != "Root"
    return arm


# ------------------------------------------------------------------ skinning

def point_segment_distance(point, head, tail):
    segment = tail - head
    length_sq = segment.length_squared
    if length_sq <= 1e-12:
        return (point - head).length
    t = max(0.0, min(1.0, (point - head).dot(segment) / length_sq))
    return (point - (head + segment * t)).length


def skin_mesh(obj, arm, builder):
    bones = [b for b in arm.data.bones if b.use_deform]
    groups = {}
    for bone in bones:
        groups[bone.name] = obj.vertex_groups.new(name=bone.name)

    sums = []
    no_weight = 0
    for vertex in obj.data.vertices:
        point = vertex.co
        best = None
        second = None
        for bone in bones:
            distance = point_segment_distance(point, bone.head_local, bone.tail_local)
            if best is None or distance < best[0]:
                second = best
                best = (distance, bone.name)
            elif second is None or distance < second[0]:
                second = (distance, bone.name)

        if best is None:
            no_weight += 1
            continue

        if second is None or second[0] > best[0] * 1.8 or best[0] <= 1e-6:
            groups[best[1]].add([vertex.index], 1.0, "REPLACE")
            sums.append(1.0)
            continue

        w1 = 1.0 / best[0]
        w2 = 1.0 / second[0]
        total = w1 + w2
        groups[best[1]].add([vertex.index], w1 / total, "REPLACE")
        groups[second[1]].add([vertex.index], w2 / total, "REPLACE")
        sums.append(1.0)

    modifier = obj.modifiers.new("Armature", "ARMATURE")
    modifier.object = arm
    obj.parent = arm
    return {
        "weighted_vertices": len(sums),
        "unweighted_vertices": no_weight,
        "min_sum": min(sums) if sums else 0.0,
        "max_sum": max(sums) if sums else 0.0,
        "parts": dict(builder.parts),
    }


# ------------------------------------------------------------------ tack empties

def make_tack(arm):
    tack = {}
    specs = [
        ("Saddle", SADDLE_WORLD, "Spine"),
        ("Stirrup_L", STIRRUP_L, "Spine"),
        ("Stirrup_R", STIRRUP_R, "Spine"),
        ("Rein_L", REIN_L, "Chest"),
        ("Rein_R", REIN_R, "Chest"),
    ]
    for name, position, bone_name in specs:
        empty = bpy.data.objects.new(name, None)
        empty.empty_display_type = "PLAIN_AXES"
        empty.empty_display_size = 0.08
        bpy.context.collection.objects.link(empty)
        empty.parent = arm
        empty.parent_type = "BONE"
        empty.parent_bone = bone_name
        # Authored in the rig's +Y-facing frame; HORSE_YAW then makes it identity in the -Z file.
        empty.matrix_world = Matrix.Translation(position) @ TACK_BASIS
        empty["tack_position"] = list(position)
        empty["tack_bone"] = bone_name
        tack[name] = empty
    return tack


# ------------------------------------------------------------------ gaits

GAITS = {
    "Idle": {
        "frames": 120, "stride": 0.0, "duty": 1.0, "lift": 0.0, "bob": 0.010,
        "pitch": 0.012, "nod": 0.035, "sway": 0.05,
        "offsets": {"FL": 0.0, "FR": 0.0, "BL": 0.0, "BR": 0.0},
    },
    "Walk": {
        "frames": 33, "stride": 0.52, "duty": 0.68, "lift": 0.10, "bob": 0.018,
        "pitch": 0.020, "nod": 0.060, "sway": 0.10,
        "offsets": {"BL": 0.00, "FL": 0.25, "BR": 0.50, "FR": 0.75},
    },
    "Trot": {
        "frames": 21, "stride": 0.74, "duty": 0.46, "lift": 0.15, "bob": 0.035,
        "pitch": 0.030, "nod": 0.045, "sway": 0.12,
        "offsets": {"FL": 0.00, "BR": 0.00, "FR": 0.50, "BL": 0.50},
    },
    "Canter": {
        "frames": 18, "stride": 0.96, "duty": 0.42, "lift": 0.18, "bob": 0.045,
        "pitch": 0.055, "nod": 0.070, "sway": 0.15,
        "offsets": {"BL": 0.00, "BR": 0.333, "FL": 0.333, "FR": 0.666},
    },
    "Gallop": {
        "frames": 14, "stride": 1.20, "duty": 0.36, "lift": 0.22, "bob": 0.055,
        "pitch": 0.080, "nod": 0.095, "sway": 0.18,
        "offsets": {"BL": 0.00, "BR": 0.15, "FL": 0.30, "FR": 0.45},
    },
}

LEG_NAMES = ("FL", "FR", "BL", "BR")


def leg_angles(target_y, target_z, upper, lower, hind):
    """Planar two-bone solve: returns (upper pitch, lower relative pitch) in radians."""
    dy = target_y
    dz = target_z - HIP_Z
    distance = math.hypot(dy, dz)
    distance = max(abs(upper - lower) + 1e-4, min(upper + lower - 1e-4, distance))
    phi = math.atan2(dy, -dz)
    cosine = (upper * upper + lower * lower - distance * distance) / (2.0 * upper * lower)
    cosine = max(-1.0, min(1.0, cosine))
    knee = math.acos(cosine)
    relative = (math.pi - knee) * (1.0 if hind else -1.0)
    alpha = math.atan2(lower * math.sin(relative), upper + lower * math.cos(relative))
    return phi - alpha, relative


def foot_target(gait, leg, phase):
    config = GAITS[gait]
    if gait == "Idle":
        return 0.0, FOOT_Z, True

    offset = config["offsets"][leg]
    local = (phase - offset) % 1.0
    duty = config["duty"]
    stride = config["stride"]
    if local < duty:
        s = local / duty
        return stride * (0.5 - s), FOOT_Z, True

    s = (local - duty) / max(1e-6, 1.0 - duty)
    return -stride * 0.5 + stride * s, FOOT_Z + config["lift"] * math.sin(math.pi * s), False


def clear_pose(arm):
    for bone in arm.pose.bones:
        bone.rotation_mode = "XYZ"
        bone.location = (0.0, 0.0, 0.0)
        bone.rotation_euler = (0.0, 0.0, 0.0)
        bone.scale = (1.0, 1.0, 1.0)


def pose_frame(arm, gait, phase):
    config = GAITS[gait]
    hips = arm.pose.bones["Hips"]
    hips.location = (0.0, -config["bob"] * (0.5 - 0.5 * math.cos(TAU * phase)), 0.0)

    body_swing = math.sin(TAU * phase)
    arm.pose.bones["Spine"].rotation_euler.x = config["pitch"] * body_swing
    arm.pose.bones["Chest"].rotation_euler.x = -config["pitch"] * 0.55 * body_swing
    arm.pose.bones["Neck"].rotation_euler.x = config["nod"] * math.sin(TAU * phase + 0.7)
    arm.pose.bones["Head"].rotation_euler.x = -config["nod"] * 0.6 * math.sin(TAU * phase + 0.7)
    arm.pose.bones["Head"].rotation_euler.z = 0.02 * math.sin(TAU * phase)

    arm.pose.bones["Tail_1"].rotation_euler.y = config["sway"] * math.sin(TAU * phase + 0.4)
    arm.pose.bones["Tail_2"].rotation_euler.y = config["sway"] * 1.4 * math.sin(TAU * phase + 0.1)

    hips_bob = -config["bob"] * (0.5 - 0.5 * math.cos(TAU * phase))
    for leg in LEG_NAMES:
        offset = config["offsets"][leg]
        local = (phase - offset) % 1.0
        target_y, target_z, _stance = foot_target(gait, leg, local)
        # The hip is HIP_Z above the ground; the target z is world, so subtract the bob.
        upper, lower = leg_angles(target_y, target_z - hips_bob, LEG_UPPER, LEG_LOWER,
                                  leg.startswith("B"))
        arm.pose.bones["Leg_%s_Upper" % leg].rotation_euler.x = upper
        arm.pose.bones["Leg_%s_Lower" % leg].rotation_euler.x = lower
        arm.pose.bones["Leg_%s_Hoof" % leg].rotation_euler.x = -(upper + lower)

    return hips_bob


def key_pose(arm, frame):
    for bone in arm.pose.bones:
        if bone.name == "Root":
            bone.keyframe_insert("location", frame=frame, group="Root")
            continue
        bone.keyframe_insert("rotation_euler", frame=frame, group=bone.name)
        if bone.name == "Hips":
            bone.keyframe_insert("location", frame=frame, group="Hips")


def action_fcurves(action):
    # Blender 5 removed Action.fcurves; curves live in per-slot channel bags.
    for layer in action.layers:
        for strip in layer.strips:
            for bag in strip.channelbags:
                yield from bag.fcurves


def build_action(arm, gait):
    config = GAITS[gait]
    frames = config["frames"]
    scene = bpy.context.scene
    scene.render.fps = FPS
    clear_pose(arm)

    if arm.animation_data is None:
        arm.animation_data_create()
    action = bpy.data.actions.new(gait)
    action.use_fake_user = True
    arm.animation_data.action = action

    for frame in range(frames + 1):
        phase = 0.0 if frame == frames else frame / frames
        pose_frame(arm, gait, phase)
        key_pose(arm, frame)

    for fcurve in action_fcurves(action):
        for point in fcurve.keyframe_points:
            point.interpolation = "LINEAR"
    return action


# ------------------------------------------------------------------ measurement

def evaluated_min_z(obj, start, end):
    depsgraph = bpy.context.evaluated_depsgraph_get()
    evaluated = obj.evaluated_get(depsgraph)
    mesh = evaluated.to_mesh()
    matrix = evaluated.matrix_world
    low = 1e9
    for index in range(start, end):
        if index >= len(mesh.vertices):
            break
        z = (matrix @ mesh.vertices[index].co).z
        low = min(low, z)
    evaluated.to_mesh_clear()
    return low


def hoof_ranges(builder):
    ranges = {}
    for leg in LEG_NAMES:
        key = "Leg_%s_Hoof" % leg
        ranges[leg] = builder.parts.get(key, (0, 0))
    return ranges


BARREL_Z_SAMPLES = (1.50, 1.40, 1.30, 1.20, 1.10, 1.00)


def body_ring_points(obj, builder, target_y):
    """Body vertices of the shell ring nearest target_y; the two cap centres appended by loft are skipped."""
    start, end = builder.parts.get("Body", (0, 0))
    if end - start <= 3:
        return None
    rings = {}
    for index in range(start, end - 2):
        co = obj.data.vertices[index].co
        rings.setdefault(round(co.y, 6), []).append((co.x, co.z))
    if not rings:
        return None
    nearest = min(rings, key=lambda y: abs(y - target_y))
    return rings[nearest]


def ring_half_width(points, z):
    """Half-width where z cuts one ring's polygon, interpolated between its left and right vertices."""
    widths = []
    for sign in (1.0, -1.0):
        side = sorted((vertex_z, abs(x)) for x, vertex_z in points if x * sign > 0.0)
        for (z0, w0), (z1, w1) in zip(side, side[1:]):
            if z0 <= z <= z1 and z1 > z0:
                widths.append(w0 + (w1 - w0) * (z - z0) / (z1 - z0))
                break
    if not widths:
        return None
    return sum(widths) / len(widths)


def barrel_half_widths(obj, builder, target_y=-0.10):
    """Measured barrel half-widths at BARREL_Z_SAMPLES, from the Body mesh, not from the ring constants."""
    points = body_ring_points(obj, builder, target_y)
    if points is None:
        return [{"z": z, "half_width": None} for z in BARREL_Z_SAMPLES]
    measured = []
    for z in BARREL_Z_SAMPLES:
        width = ring_half_width(points, z)
        measured.append({"z": z, "half_width": None if width is None else round(width, 6)})
    return measured


def action_curve(action, data_path, index):
    for fcurve in action_fcurves(action):
        if fcurve.data_path == data_path and fcurve.array_index == index:
            return fcurve
    return None


def adjust_key(fcurve, frame, delta):
    if fcurve is None:
        return
    for point in fcurve.keyframe_points:
        if abs(point.co[0] - frame) < 0.01:
            point.co[1] += delta
            point.handle_left[1] += delta
            point.handle_right[1] += delta
            return
    fcurve.keyframe_points.insert(frame, fcurve.evaluate(frame) + delta)


def correct_floor(arm, obj, action, builder, frames):
    """Lift the hips on any frame whose lowest hoof is below z=0; two passes are enough."""
    ranges = hoof_ranges(builder)
    arm.animation_data.action = action
    curve = action_curve(action, 'pose.bones["Hips"].location', 1)
    scene = bpy.context.scene
    for _pass in range(2):
        deltas = {}
        for frame in range(frames + 1):
            scene.frame_set(frame)
            bpy.context.view_layer.update()
            low = 1e9
            for leg in LEG_NAMES:
                start, end = ranges[leg]
                low = min(low, evaluated_min_z(obj, start, end))
            deltas[frame] = max(0.0, 0.001 - low)
        if max(deltas.values()) <= 0.0:
            break
        for frame, delta in deltas.items():
            if delta > 0.0:
                adjust_key(curve, frame, delta)
        bpy.context.view_layer.update()


def make_loop_seamless(action, frames):
    for fcurve in action_fcurves(action):
        first = fcurve.evaluate(0.0)
        for point in fcurve.keyframe_points:
            if abs(point.co[0] - frames) < 0.01:
                point.co[1] = first
                point.handle_left[1] = first
                point.handle_right[1] = first


def measure_clip(arm, obj, action, gait, builder, rest_z):
    config = GAITS[gait]
    frames = config["frames"]
    ranges = hoof_ranges(builder)
    scene = bpy.context.scene
    arm.animation_data.action = action
    action_frame_min = 1e9
    stance_slip = 0.0

    for frame in range(frames + 1):
        scene.frame_set(frame)
        bpy.context.view_layer.update()
        phase = 0.0 if frame == frames else frame / frames
        for leg in LEG_NAMES:
            start, end = ranges[leg]
            low = evaluated_min_z(obj, start, end)
            action_frame_min = min(action_frame_min, low)
            stance = gait == "Idle"
            if not stance:
                local = (phase - config["offsets"][leg]) % 1.0
                stance = local < config["duty"]
            if stance:
                stance_slip = max(stance_slip, abs(low - rest_z[leg]))

    scene.frame_set(0)
    bpy.context.view_layer.update()
    pose_zero = {bone.name: bone.matrix.copy() for bone in arm.pose.bones}
    scene.frame_set(frames)
    bpy.context.view_layer.update()
    loop_error = 0.0
    for bone in arm.pose.bones:
        a = pose_zero[bone.name]
        b = bone.matrix
        for row in range(4):
            for column in range(4):
                loop_error = max(loop_error, abs(a[row][column] - b[row][column]))

    return {
        "frames": frames,
        "seconds": round(frames / FPS, 4),
        "fps": FPS,
        "hoof_min_z": round(action_frame_min, 5),
        "stance_slip_m": round(stance_slip, 5),
        "loop_error": round(loop_error, 8),
    }


def rest_hoof_z(obj, ranges):
    result = {}
    for leg in LEG_NAMES:
        start, end = ranges[leg]
        result[leg] = evaluated_min_z(obj, start, end)
    return result


# ------------------------------------------------------------------ export / inspect / preview

def export_fbx(path, objects):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in objects:
        if obj is not None:
            obj.select_set(True)
    bpy.context.view_layer.objects.active = objects[0] if objects else None
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        object_types={"ARMATURE", "MESH", "EMPTY"},
        apply_unit_scale=True,
        global_scale=1.0,
        apply_scale_options="FBX_SCALE_ALL",
        bake_space_transform=False,
        axis_forward="-Z",
        axis_up="Y",
        mesh_smooth_type="FACE",
        use_mesh_modifiers=True,
        bake_anim=True,
        bake_anim_use_all_actions=True,
        bake_anim_force_startend_keying=True,
        bake_anim_step=1.0,
        bake_anim_simplify_factor=0.0,
        add_leaf_bones=False,
        embed_textures=True,
        path_mode="COPY",
    )


def find_imported(name):
    direct = bpy.data.objects.get(name)
    if direct is not None:
        return direct
    for obj in bpy.data.objects:
        if obj.name == name or obj.name.endswith("|" + name) or obj.name.endswith(":" + name):
            return obj
        if obj.type == "EMPTY" and obj.name.endswith("_" + name):
            return obj
    return None


def find_action(name):
    direct = bpy.data.actions.get(name)
    if direct is not None:
        return direct
    for action in bpy.data.actions:
        if action.name.endswith(name) or action.name.endswith("|" + name):
            return action
    return None


def inspect_import(armature):
    if armature is not None:
        armature.data.pose_position = "REST"
    bpy.context.view_layer.update()

    armature_scale = list(armature.matrix_world.to_scale()) if armature is not None else None
    tack = {}
    for name in ("Saddle", "Stirrup_L", "Stirrup_R", "Rein_L", "Rein_R"):
        obj = find_imported(name)
        if obj is None:
            tack[name] = {"missing": True}
            continue
        matrix = obj.matrix_world
        tack[name] = {
            "position": [round(value, 6) for value in matrix.translation],
            "scale": [round(value, 6) for value in matrix.to_scale()],
            "rotation_euler_degrees": [round(math.degrees(value), 4)
                                       for value in matrix.to_euler("XYZ")],
            "rotation_quaternion": [round(value, 6) for value in matrix.to_quaternion()],
        }

    actions = {}
    for action in bpy.data.actions:
        if action.name.startswith("__"):
            continue
        start, end = action.frame_range
        actions[action.name] = {"frame_start": round(start, 3), "frame_end": round(end, 3)}

    return {
        "armature_object_scale": armature_scale,
        "tack": tack,
        "actions": actions,
    }


def look_at(obj, target):
    direction = Vector(target) - obj.location
    obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()


def setup_workbench(width, height):
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "MATERIAL"
    scene.display.shading.show_shadows = True
    scene.display.shading.show_cavity = True
    scene.display.shading.cavity_type = "BOTH"
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.view_transform = "Standard"
    if scene.world is None:
        scene.world = bpy.data.worlds.new("PreviewWorld")
    scene.world.color = (0.055, 0.060, 0.070)


def add_ground():
    bpy.ops.mesh.primitive_plane_add(size=20.0, location=(0.0, 0.0, 0.0))
    ground = bpy.context.active_object
    ground.name = "PreviewGround"
    mat = bpy.data.materials.new("M_PreviewGround")
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    if bsdf is not None:
        bsdf.inputs["Base Color"].default_value = (0.12, 0.13, 0.15, 1.0)
        bsdf.inputs["Roughness"].default_value = 0.95
    ground.data.materials.append(mat)
    return ground


def imported_bounds():
    low = Vector((1e9, 1e9, 1e9))
    high = Vector((-1e9, -1e9, -1e9))
    for obj in bpy.data.objects:
        if obj.type != "MESH" or obj.name == "PreviewGround":
            continue
        for corner in obj.bound_box:
            point = obj.matrix_world @ Vector(corner)
            for i in range(3):
                low[i] = min(low[i], point[i])
                high[i] = max(high[i], point[i])
    return low, high


def render_still(path, camera, scene, frame):
    scene.frame_set(frame)
    scene.camera = camera
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


def make_camera(name, location, target, lens=55.0):
    bpy.ops.object.camera_add(location=location)
    camera = bpy.context.active_object
    camera.name = name
    camera.data.lens = lens
    look_at(camera, target)
    return camera


def render_previews(out_dir, armature):
    scene = bpy.context.scene
    add_ground()
    low, high = imported_bounds()
    centre = (low + high) * 0.5
    length = max(1.0, high.y - low.y)

    setup_workbench(900, 620)
    side = make_camera("PreviewSide", (centre.x + max(4.0, length * 2.0), centre.y, 1.05),
                       (centre.x, centre.y, 0.98))
    render_still(os.path.join(out_dir, "preview_side.png"), side, scene, 0)

    # HORSE_YAW turns the rig to face Blender -Y, so the face is on the -Y side.
    front = make_camera("PreviewFront", (centre.x, centre.y - max(4.0, length * 2.0), 1.05),
                        (centre.x, centre.y, 0.98))
    render_still(os.path.join(out_dir, "preview_front.png"), front, scene, 0)

    if armature is not None:
        armature.data.pose_position = "POSE"
        if armature.animation_data is None:
            armature.animation_data_create()

    for gait in GAITS:
        action = next((a for a in bpy.data.actions if a.name.endswith("|" + gait)), find_action(gait))
        if armature is not None and action is not None:
            armature.animation_data.action = action
            if action.slots:
                armature.animation_data.action_slot = action.slots[0]
        frame_paths = []
        for i in range(8):
            frame = round(GAITS[gait]["frames"] * i / 8)
            path = os.path.join(out_dir, "_clip_%s_%02d.png" % (gait, i))
            render_still(path, side, scene, frame)
            frame_paths.append(path)
        print("PREVIEW_CLIP %s -> _clip_%s_NN.png" % (gait, gait))


# ------------------------------------------------------------------ main

def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    default_out = r"A:\Zombera\artifacts\riding-horses\blender"
    out_dir = default_out
    if "--out" in argv:
        out_dir = os.path.abspath(argv[argv.index("--out") + 1])
    os.makedirs(out_dir, exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.render.fps = FPS
    scene.frame_start = 0
    scene.frame_end = 120

    material = build_palette_material()
    mesh_obj, builder = build_horse_mesh(material)
    armature = make_armature()
    skinning = skin_mesh(mesh_obj, armature, builder)
    make_tack(armature)

    bpy.context.view_layer.objects.active = armature
    armature.select_set(True)
    mesh_obj.select_set(True)

    actions = {}
    for gait in GAITS:
        actions[gait] = build_action(armature, gait)

    # Correct any hoof below the floor, then force frame N to equal frame 0.
    ranges = hoof_ranges(builder)
    armature.animation_data.action = actions["Idle"]
    scene.frame_set(0)
    bpy.context.view_layer.update()
    rest_z = rest_hoof_z(mesh_obj, ranges)

    for gait in ("Idle", "Walk", "Trot", "Canter", "Gallop"):
        correct_floor(armature, mesh_obj, actions[gait], builder, GAITS[gait]["frames"])
        make_loop_seamless(actions[gait], GAITS[gait]["frames"])

    clips = {}
    for gait in GAITS:
        clips[gait] = measure_clip(armature, mesh_obj, actions[gait], gait, builder, rest_z)

    # No pose left over, but pose_position must stay POSE: the exporter bakes each action by evaluating
    # the pose, so REST writes every curve flat. Measured 0 moving curves of 945 with REST.
    armature.animation_data.action = None
    clear_pose(armature)
    armature.data.pose_position = "POSE"
    scene.frame_set(0)
    bpy.context.view_layer.update()

    armature.matrix_world = HORSE_YAW @ armature.matrix_world
    bpy.context.view_layer.update()

    fbx_path = os.path.join(out_dir, "Horse_Placeholder.fbx")
    export_fbx(fbx_path, [armature, mesh_obj] + list(
        obj for obj in bpy.data.objects if obj.type == "EMPTY" and obj.name in
        ("Saddle", "Stirrup_L", "Stirrup_R", "Rein_L", "Rein_R")))

    tris = sum(len(poly.vertices) - 2 for poly in mesh_obj.data.polygons)
    bones = len(armature.data.bones)
    vertex_count = len(mesh_obj.data.vertices)
    material_name = material.name
    barrel_widths = barrel_half_widths(mesh_obj, builder)

    # Re-import the exported FBX into an empty scene and inspect the round trip.
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=fbx_path, use_manual_orientation=True,
                             axis_forward="-Z", axis_up="Y")
    imported_armature = next((obj for obj in bpy.data.objects if obj.type == "ARMATURE"), None)
    imported = inspect_import(imported_armature)

    warnings = []
    if skinning["min_sum"] < 0.999 or skinning["max_sum"] > 1.001:
        warnings.append("weight sums outside 1.000")
    if imported["armature_object_scale"] is not None and any(
            abs(scale - 1.0) > 0.01 for scale in imported["armature_object_scale"]):
        warnings.append("imported armature object scale is not 1")
    expected_tack_rotation = (HORSE_YAW @ TACK_BASIS).to_quaternion()
    for name, entry in imported["tack"].items():
        if entry.get("missing"):
            warnings.append("tack %s missing after import" % name)
            continue
        if any(abs(scale - 1.0) > 0.01 for scale in entry["scale"]):
            warnings.append("tack %s world scale is not 1" % name)
        actual = Quaternion(entry["rotation_quaternion"]).normalized()
        difference = math.degrees(expected_tack_rotation.rotation_difference(actual).angle)
        if difference > 1.0:
            warnings.append("tack %s world rotation is %.2f deg from HORSE_YAW @ TACK_BASIS"
                            % (name, difference))

    report = {
        "model": {
            "path": fbx_path,
            "bytes": os.path.getsize(fbx_path) if os.path.exists(fbx_path) else -1,
            "vertices": vertex_count,
            "triangles": tris,
            "bones": bones,
            "material": material_name,
            "barrel_half_width_at_saddle": barrel_widths,
            "weight_sums": {
                "count": skinning["weighted_vertices"],
                "min": round(skinning["min_sum"], 6),
                "max": round(skinning["max_sum"], 6),
                "unweighted": skinning["unweighted_vertices"],
            },
        },
        "import": imported,
        "clips": clips,
        "warnings": warnings,
    }
    with open(os.path.join(out_dir, "inspect.json"), "w") as handle:
        json.dump(report, handle, indent=2)

    render_previews(out_dir, imported_armature)

    print("HORSE_VERTS=%d TRIS=%d BONES=%d" % (report["model"]["vertices"], tris, bones))
    print("HORSE_WEIGHTS min=%.6f max=%.6f unweighted=%d" % (
        skinning["min_sum"], skinning["max_sum"], skinning["unweighted_vertices"]))
    print("HORSE_SCALE armature=%s" % (imported["armature_object_scale"],))
    for gait, clip in clips.items():
        print("HORSE_CLIP %s frames=%d hoofMinZ=%.5f stanceSlip=%.5f loopErr=%.8f" % (
            gait, clip["frames"], clip["hoof_min_z"], clip["stance_slip_m"], clip["loop_error"]))
    print("HORSE_FBX=" + fbx_path)
    print("HORSE_OUT=" + out_dir)
    print("HORSE_DONE")


main()
