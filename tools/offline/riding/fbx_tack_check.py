#!/usr/bin/env python3
"""Offline check of the placeholder horse's tack and facing in a binary FBX.

Standard library only: parses the FBX Model graph from Connections, composes each model's
Lcl Translation + Lcl Rotation (FBX Euler XYZ, R = Rz*Ry*Rx) into a world matrix, reads
FrontAxisSign and CoordAxisSign from GlobalSettings, and maps every position and tack axis
into Unity root space before checking it there:

  Unity root space: +Z = forward, +Y = up, and -X = the horse's left (so _L is negative x).

The mapping from declared file space is (+1, +1) -> (-x, y, z) and (-1, -1) -> (x, y, -z);
any other sign pair is refused because no measurement covers it.

Run:
  python tools\\offline\\riding\\fbx_tack_check.py artifacts\\riding-horses\\blender\\Horse_Placeholder.fbx
"""

import math
import struct
import sys
import zlib

TACK_NAMES = ("Saddle", "Stirrup_L", "Stirrup_R", "Rein_L", "Rein_R")
SIDE_PAIRS = (("Rein_L", "Rein_R"), ("Stirrup_L", "Stirrup_R"))
REQUIRED_NAMES = TACK_NAMES + ("Head", "Hips")
TOLERANCE_DEGREES = 1.0
FORWARD = (0.0, 0.0, 1.0)
UP = (0.0, 1.0, 0.0)

SCALAR_TYPES = {
    b"Y": ("<h", 2),
    b"C": ("<B", 1),
    b"I": ("<i", 4),
    b"F": ("<f", 4),
    b"D": ("<d", 8),
    b"L": ("<q", 8),
}
ARRAY_TYPES = {
    b"f": ("f", 4),
    b"d": ("d", 8),
    b"l": ("q", 8),
    b"i": ("i", 4),
    b"b": ("b", 1),
}


# ------------------------------------------------------------------ binary FBX


def read_property(data, offset):
    code = data[offset:offset + 1]
    offset += 1
    if code in SCALAR_TYPES:
        fmt, size = SCALAR_TYPES[code]
        return struct.unpack_from(fmt, data, offset)[0], offset + size
    if code in ARRAY_TYPES:
        count, encoding, length = struct.unpack_from("<III", data, offset)
        offset += 12
        raw = data[offset:offset + length]
        offset += length
        if encoding == 1:
            raw = zlib.decompress(raw)
        fmt, _size = ARRAY_TYPES[code]
        return list(struct.unpack("<%d%s" % (count, fmt), raw)), offset
    if code in (b"S", b"R"):
        length = struct.unpack_from("<I", data, offset)[0]
        offset += 4
        raw = data[offset:offset + length]
        offset += length
        if code == b"S":
            return raw.decode("utf-8", "replace"), offset
        return raw, offset
    raise ValueError("unknown FBX property type %r" % code)


def read_node(data, offset, wide):
    if wide:
        end, num_props, _reserved, name_len = struct.unpack_from("<QQQB", data, offset)
        offset += 25
        sentinel = 25
    else:
        end, num_props, _reserved, name_len = struct.unpack_from("<IIIB", data, offset)
        offset += 13
        sentinel = 13
    if end == 0:
        return None, offset

    name = data[offset:offset + name_len].decode("utf-8", "replace")
    offset += name_len
    props = []
    for _ in range(num_props):
        value, offset = read_property(data, offset)
        props.append(value)

    children = []
    while offset < end - sentinel:
        child, offset = read_node(data, offset, wide)
        if child is None:
            break
        children.append(child)
    return (name, props, children), end


def read_fbx(path):
    with open(path, "rb") as handle:
        data = handle.read()
    if len(data) < 27 or not data.startswith(b"Kaydara FBX Binary"):
        raise ValueError("not a binary FBX file: " + path)
    version = struct.unpack_from("<I", data, 23)[0]
    wide = version >= 7500
    offset = 27
    top = []
    # The tail is the FBX footer, not nodes; stop before it.
    while offset < len(data) - 200:
        node, offset = read_node(data, offset, wide)
        if node is None:
            break
        top.append(node)
    return version, top


def find_child(node, name):
    if node is None:
        return None
    for child in node[2]:
        if child[0] == name:
            return child
    return None


def find_top(top, name):
    for node in top:
        if node[0] == name:
            return node
    return None


def property_table(node):
    props = find_child(node, "Properties70")
    table = {}
    for entry in (props[2] if props is not None else []):
        table[entry[1][0]] = entry[1][4:]
    return table


def read_axis_signs(top):
    table = property_table(find_top(top, "GlobalSettings"))
    front = table.get("FrontAxisSign")
    coord = table.get("CoordAxisSign")
    if not front or not coord:
        raise ValueError("GlobalSettings has no FrontAxisSign/CoordAxisSign")
    return int(front[0]), int(coord[0])


def signs_label(signs):
    if signs == (1, 1):
        return "Unity = (-x, y, z)"
    if signs == (-1, -1):
        return "Unity = (x, y, -z)"
    return "unsupported combination"


def to_unity(vector, signs):
    x, y, z = vector
    if signs == (1, 1):
        return (-x, y, z)
    if signs == (-1, -1):
        return (x, y, -z)
    raise ValueError("no measurement covers FrontAxisSign=%+d CoordAxisSign=%+d "
                     "(expected (+1, +1) or (-1, -1))" % signs)


# ------------------------------------------------------------------ model graph


def model_name(model):
    return model[1][1].split("\0")[0]


def model_properties(model):
    return property_table(model)


def triplet(values, fallback=(0.0, 0.0, 0.0)):
    if not values or len(values) < 3:
        return fallback
    return (float(values[0]), float(values[1]), float(values[2]))


def models_by_name(objects):
    names = {}
    for node in objects[2]:
        if node[0] == "Model":
            names.setdefault(model_name(node), node[1][0])
    return names


def parents_from_connections(connections, model_ids):
    parents = {}
    for connection in connections[2]:
        props = connection[1]
        if len(props) < 3 or props[0] != "OO":
            continue
        if props[1] in model_ids and props[2] in model_ids:
            parents[props[1]] = props[2]
    return parents


# ------------------------------------------------------------------ matrices


def mat4_multiply(a, b):
    return [[sum(a[row][k] * b[k][col] for k in range(4)) for col in range(4)]
            for row in range(4)]


def rotation_x(radians):
    c, s = math.cos(radians), math.sin(radians)
    return [[1.0, 0.0, 0.0, 0.0],
            [0.0, c, -s, 0.0],
            [0.0, s, c, 0.0],
            [0.0, 0.0, 0.0, 1.0]]


def rotation_y(radians):
    c, s = math.cos(radians), math.sin(radians)
    return [[c, 0.0, s, 0.0],
            [0.0, 1.0, 0.0, 0.0],
            [-s, 0.0, c, 0.0],
            [0.0, 0.0, 0.0, 1.0]]


def rotation_z(radians):
    c, s = math.cos(radians), math.sin(radians)
    return [[c, -s, 0.0, 0.0],
            [s, c, 0.0, 0.0],
            [0.0, 0.0, 1.0, 0.0],
            [0.0, 0.0, 0.0, 1.0]]


def euler_matrix(degrees):
    rx, ry, rz = (math.radians(value) for value in triplet(degrees))
    return mat4_multiply(mat4_multiply(rotation_z(rz), rotation_y(ry)), rotation_x(rx))


def inverse_rotation(matrix):
    return [[matrix[0][0], matrix[1][0], matrix[2][0], 0.0],
            [matrix[0][1], matrix[1][1], matrix[2][1], 0.0],
            [matrix[0][2], matrix[1][2], matrix[2][2], 0.0],
            [0.0, 0.0, 0.0, 1.0]]


def translation_matrix(values):
    x, y, z = triplet(values)
    return [[1.0, 0.0, 0.0, x],
            [0.0, 1.0, 0.0, y],
            [0.0, 0.0, 1.0, z],
            [0.0, 0.0, 0.0, 1.0]]


def local_matrix(model):
    props = model_properties(model)
    rotation = euler_matrix(triplet(props.get("Lcl Rotation")))
    pre = props.get("PreRotation")
    post = props.get("PostRotation")
    if pre is not None:
        rotation = mat4_multiply(euler_matrix(triplet(pre)), rotation)
    if post is not None:
        rotation = mat4_multiply(rotation, inverse_rotation(euler_matrix(triplet(post))))
    return mat4_multiply(translation_matrix(triplet(props.get("Lcl Translation"))), rotation)


def world_matrix(model_id, models, parents, cache):
    if model_id in cache:
        return cache[model_id]
    world = local_matrix(models[model_id])
    parent_id = parents.get(model_id)
    if parent_id is not None:
        world = mat4_multiply(world_matrix(parent_id, models, parents, cache), world)
    cache[model_id] = world
    return world


def world_position(matrix):
    return (matrix[0][3], matrix[1][3], matrix[2][3])


def world_axis(matrix, column):
    return (matrix[0][column], matrix[1][column], matrix[2][column])


def angle_degrees(a, b):
    length = math.sqrt(sum(value * value for value in a) * sum(value * value for value in b))
    if length == 0.0:
        return 180.0
    cosine = sum(x * y for x, y in zip(a, b)) / length
    return math.degrees(math.acos(max(-1.0, min(1.0, cosine))))


def unity_frame(world, signs):
    return {
        "position": to_unity(world_position(world), signs),
        "forward": to_unity(world_axis(world, 2), signs),
        "up": to_unity(world_axis(world, 1), signs),
    }


def unity_frames(worlds, signs):
    return {name: unity_frame(world, signs) for name, world in worlds.items()}


# ------------------------------------------------------------------ checks


def check_tack_rotations(frames, lines, failures):
    lines.append("tack rotation in Unity root space (0 deg = +Z forward, +Y up):")
    for name in TACK_NAMES:
        frame = frames.get(name)
        if frame is None:
            continue
        forward = angle_degrees(frame["forward"], FORWARD)
        up = angle_degrees(frame["up"], UP)
        if name == "Saddle":
            lines.append("  Saddle: saddle_forward_degrees=%.2f saddle_up_degrees=%.2f"
                         % (forward, up))
        else:
            lines.append("  %-10s forward=%.2f up=%.2f" % (name, forward, up))
        if forward > TOLERANCE_DEGREES or up > TOLERANCE_DEGREES:
            failures.append("%s Unity-root rotation is not identity (forward=%.2f deg from +Z, "
                            "up=%.2f deg from +Y, max %.1f)"
                            % (name, forward, up, TOLERANCE_DEGREES))


def check_head_direction(frames, lines, failures):
    head = frames.get("Head")
    hips = frames.get("Hips")
    if head is None or hips is None:
        return
    head_z = head["position"][2]
    hips_z = hips["position"][2]
    lines.append("head direction in Unity root space: Head z=%.4f Hips z=%.4f "
                 "(head must be toward +Z)" % (head_z, hips_z))
    if head_z <= hips_z:
        failures.append("Head is not ahead of Hips in Unity root space "
                        "(Head z=%.4f <= Hips z=%.4f)" % (head_z, hips_z))


def check_sides(frames, lines, failures):
    lines.append("left/right in Unity root space (_L must be -X, _R +X):")
    for left, right in SIDE_PAIRS:
        if left not in frames or right not in frames:
            continue
        left_x = frames[left]["position"][0]
        right_x = frames[right]["position"][0]
        lines.append("  %-10s x=%+.4f   %-10s x=%+.4f" % (left, left_x, right, right_x))
        if left_x >= 0.0:
            failures.append("%s Unity x=%+.4f is not negative (Unity left is -X)"
                            % (left, left_x))
        if right_x <= 0.0:
            failures.append("%s Unity x=%+.4f is not positive (Unity right is +X)"
                            % (right, right_x))


def check_layout(frames, lines, failures):
    saddle = frames.get("Saddle")
    if saddle is None:
        return
    saddle_y, saddle_z = saddle["position"][1], saddle["position"][2]
    lines.append("layout in Unity root space: Saddle y=%.4f z=%.4f" % (saddle_y, saddle_z))
    for name in ("Stirrup_L", "Stirrup_R"):
        if name not in frames:
            continue
        y = frames[name]["position"][1]
        lines.append("  %-10s y=%.4f (below Saddle y=%.4f)" % (name, y, saddle_y))
        if y >= saddle_y:
            failures.append("%s Unity y=%.4f is not below Saddle y=%.4f" % (name, y, saddle_y))
    for name in ("Rein_L", "Rein_R"):
        if name not in frames:
            continue
        z = frames[name]["position"][2]
        lines.append("  %-10s z=%.4f (ahead of Saddle z=%.4f)" % (name, z, saddle_z))
        if z <= saddle_z:
            failures.append("%s Unity z=%.4f is not ahead of Saddle z=%.4f"
                            % (name, z, saddle_z))


def check(fbx_path):
    version, top = read_fbx(fbx_path)
    objects = find_top(top, "Objects")
    connections = find_top(top, "Connections")
    lines = ["FBX: " + fbx_path, "version: %d" % version]
    failures = []
    if objects is None or connections is None:
        failures.append("FBX has no Objects/Connections block")
        return lines, failures

    models = {}
    for node in objects[2]:
        if node[0] == "Model":
            models[node[1][0]] = node
    names = models_by_name(objects)
    parents = parents_from_connections(connections, set(models))

    lines.append("models: %d" % len(models))
    try:
        signs = read_axis_signs(top)
    except ValueError as error:
        failures.append(str(error))
        return lines, failures
    lines.append("axis signs: FrontAxisSign=%+d CoordAxisSign=%+d (%s)"
                 % (signs[0], signs[1], signs_label(signs)))

    worlds = {}
    cache = {}
    for name in REQUIRED_NAMES:
        model_id = names.get(name)
        if model_id is None:
            failures.append(name + " model is missing")
            continue
        worlds[name] = world_matrix(model_id, models, parents, cache)

    try:
        frames = unity_frames(worlds, signs)
    except ValueError as error:
        failures.append(str(error))
        return lines, failures

    check_tack_rotations(frames, lines, failures)
    check_head_direction(frames, lines, failures)
    check_sides(frames, lines, failures)
    check_layout(frames, lines, failures)
    return lines, failures


def main(argv):
    if len(argv) != 2:
        print("FAIL: usage: fbx_tack_check.py <Horse_Placeholder.fbx>")
        return 1
    try:
        lines, failures = check(argv[1])
    except (OSError, ValueError, struct.error) as error:
        print("FAIL: could not read %s: %s" % (argv[1], error))
        return 1

    for line in lines:
        print(line)
    if failures:
        print("FAIL: " + "; ".join(failures))
        return 1
    print("PASS")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
