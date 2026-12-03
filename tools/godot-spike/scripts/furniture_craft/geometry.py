"""Indexed, metre-based kit pieces with per-vertex shared swatch and palette bindings."""

import math
import struct
import numpy as np


class Mesh:
    def __init__(self, palette):
        self.palette = palette
        self.v, self.n, self.uv, self.keys, self.col, self.idx = [], [], [], [], [], []

    def point(self, pos, normal, mat, uv=None):
        n = np.asarray(normal, dtype=float)
        n /= max(1e-8, np.linalg.norm(n))
        if uv is None:
            axis = int(np.argmax(abs(n)))
            uv = ((pos[2], -pos[1]), (pos[0], pos[2]), (pos[0], -pos[1]))[axis]
        slot, name, style = mat
        self.v.append(pos)
        self.n.append(n)
        self.uv.append(uv)
        self.keys.append((slot, style))
        self.col.append(self.palette[name])
        return len(self.v) - 1

    def tri(self, a, b, c):
        # Godot front faces are clockwise. Orient with the supplied smooth normal.
        cross = np.cross(
            np.subtract(self.v[b], self.v[a]), np.subtract(self.v[c], self.v[a])
        )
        if np.dot(cross, self.n[a] + self.n[b] + self.n[c]) >= 0:
            self.idx.extend((a, c, b))
        else:
            self.idx.extend((a, b, c))

    def box(self, center, dims, mat, radius=0):
        h = np.array(dims) * 0.5
        r = min(radius, min(h) * 0.85)
        inner = h - r
        for axis in range(3):
            u, v = (axis + 1) % 3, (axis + 2) % 3
            for sign in (-1, 1):

                def coords(k):
                    return [-h[k], -inner[k], inner[k], h[k]] if r else [-h[k], h[k]]

                uu, vv = coords(u), coords(v)
                grid = []
                for a in uu:
                    row = []
                    for b in vv:
                        p = np.zeros(3)
                        p[axis] = h[axis] * sign
                        p[u] = a
                        p[v] = b
                        nearest = np.clip(p, -inner, inner)
                        n = p - nearest
                        if not r:
                            n[axis] = sign
                        n /= np.linalg.norm(n)
                        row.append(
                            self.point(
                                np.array(center) + nearest + n * r, n, mat, [a, b]
                            )
                        )
                    grid.append(row)
                for i in range(len(uu) - 1):
                    for j in range(len(vv) - 1):
                        a, b, c, d = (
                            grid[i][j],
                            grid[i + 1][j],
                            grid[i + 1][j + 1],
                            grid[i][j + 1],
                        )
                        self.tri(a, b, c)
                        self.tri(a, c, d)

    def pad(self, center, dims, mat, edge=None, turns=0, lean=0):
        """Crowned cushion with a woven side panel, a piped seam and a separately cut top."""
        first = len(self.v)
        w, h, d = dims
        radius = min(w, d) * 0.25
        outline = []
        for sx, sz, start in [(1, 1, 0), (-1, 1, 90), (-1, -1, 180), (1, -1, 270)]:
            for step in range(6):
                angle = math.radians(start + step * 18)
                nx, nz = math.cos(angle), math.sin(angle)
                outline.append(
                    (
                        sx * (w / 2 - radius) + radius * nx,
                        sz * (d / 2 - radius) + radius * nz,
                        nx,
                        nz,
                    )
                )
        # Duplicate the wrap vertex so the last side quad interpolates to the full perimeter.
        outline.append(outline[0])
        yaw = math.radians(turns)
        cos_yaw, sin_yaw = math.cos(yaw), math.sin(yaw)

        def ring(scale, height, ny, binding, side):
            ids = []
            perimeter = 0.0
            for i, (x, z, nx, nz) in enumerate(outline):
                if i:
                    perimeter += math.hypot(
                        x - outline[i - 1][0], z - outline[i - 1][1]
                    )
                xx, zz = (
                    scale * (x * cos_yaw + z * sin_yaw),
                    scale * (-x * sin_yaw + z * cos_yaw),
                )
                horizontal = math.sqrt(1 - ny * ny)
                normal = (
                    (nx * cos_yaw + nz * sin_yaw) * horizontal,
                    ny,
                    (-nx * sin_yaw + nz * cos_yaw) * horizontal,
                )
                uv = (perimeter, -height * h) if side else (x, z)
                ids.append(
                    self.point(
                        (center[0] + xx, center[1] + height * h, center[2] + zz),
                        normal,
                        binding,
                        uv,
                    )
                )
            return ids

        def join(lower, upper):
            for i in range(len(lower) - 1):
                self.tri(lower[i], lower[i + 1], upper[i + 1])
                self.tri(lower[i], upper[i + 1], upper[i])

        bottom = ring(0.92, -0.50, -0.75, mat, True)
        previous = bottom
        for scale, height, ny, binding in [
            (0.986, -0.33, -0.24, mat),
            (1, 0.02, 0, mat),
            (1.01, 0.085, 0, edge or mat),
            (0.996, 0.14, 0.18, edge or mat),
            (0.95, 0.395, 0.71, mat),
        ]:
            current = ring(scale, height, ny, binding, True)
            join(previous, current)
            previous = current
        shoulder = ring(0.95, 0.395, 0.71, mat, False)
        crown = ring(0.72, 0.50, 1, mat, False)
        join(shoulder, crown)
        top = self.point(
            (center[0], center[1] + h * 0.55, center[2]), (0, 1, 0), mat, (0, 0)
        )
        for i in range(len(crown) - 1):
            self.tri(crown[i], crown[i + 1], top)
        if lean:
            a = math.radians(lean)
            c = math.cos(a)
            s = math.sin(a)
            rot = np.array([[1, 0, 0], [0, c, -s], [0, s, c]])
            for index in range(first, len(self.v)):
                self.v[index] = rot @ (np.asarray(self.v[index]) - center) + center
                self.n[index] = rot @ self.n[index]

    def label(self, x, y, z, w, h, style, uv_rect=(0,0,1,1)):
        ids = []
        for dx, dy, uv in [
            (-1, -1, (0, 1)),
            (1, -1, (1, 1)),
            (1, 1, (1, 0)),
            (-1, 1, (0, 0)),
        ]:
            ids.append(
                self.point(
                    (x + dx * w / 2, y + dy * h / 2, z),
                    (0, 0, 1),
                    (4, "white", 10 + style),
                        (uv_rect[0]+(uv_rect[2]-uv_rect[0])*uv[0],uv_rect[1]+(uv_rect[3]-uv_rect[1])*uv[1]),
                )
            )
        self.tri(*ids[:3])
        self.tri(ids[0], ids[2], ids[3])

    def cylinder(self, center, profile, material, sides=8):
        prev = None
        for y, r, mat in profile:
            ring = []
            for i in range(sides):
                a = 2 * math.pi * i / sides
                x = math.cos(a)
                z = math.sin(a)
                ring.append(
                    self.point(
                        (center[0] + x * r, center[1] + y, center[2] + z * r),
                        (x, 0, z),
                        mat or material,
                        (a * r, -y),
                    )
                )
            if prev:
                for j, b in enumerate(ring):
                    k = (j + 1) % sides
                    self.tri(prev[j], prev[k], ring[k])
                    self.tri(prev[j], ring[k], b)
            prev = ring
        top = self.point(
            (center[0], center[1] + profile[-1][0], center[2]),
            (0, 1, 0),
            profile[-1][2] or material,
        )
        for j, b in enumerate(prev):
            self.tri(b, prev[(j + 1) % sides], top)

    def write(self, dest, dimensions):
        v = np.array(self.v)
        lo = v.min(axis=0)
        hi = v.max(axis=0)
        scale = np.array(dimensions) / (hi - lo)
        v = (v - np.array([(hi[0] + lo[0]) / 2, lo[1], (hi[2] + lo[2]) / 2])) * scale
        normals = np.array(self.n) / scale
        normals /= np.linalg.norm(normals, axis=1)[:, None]
        with dest.open("wb") as f:
            for field in [v, normals, self.uv, self.keys, self.col, self.idx]:
                data = np.asarray(
                    field, dtype="<i4" if field is self.idx else "<f4"
                ).tobytes()
                f.write(struct.pack("<I", len(data)))
                f.write(data)
        return len(self.idx) // 3
