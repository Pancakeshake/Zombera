"""A10 wave 5: rebuild a cap procedurally from its coarse source: a smooth crown shell, a clean ear-edge
rim loop and a thin bill with a straight profile, all fitted to the source by least squares.

The 520-triangle source keeps its facets and dents through subdivision and fairing (A10 w4), so this
replaces the geometry instead: crown radius is a low-order polynomial of direction from a centre inside
the crown, the rim is a low-order Fourier curve, the bill top is a quadratic height field whose back edge
is attached where it enters the crown. The result is a quad mesh near the retopo budget; UVs and the
material come from the source by nearest-face transfer."""

import argparse
import json
import sys

import numpy as np


def sample_surface(co, tri, count, rng):
    a, b, c = co[tri[:, 0]], co[tri[:, 1]], co[tri[:, 2]]
    cross = np.cross(b - a, c - a)
    area = np.linalg.norm(cross, axis=1)
    pick = rng.choice(len(tri), count, p=area / area.sum())
    u, v = rng.random(count), rng.random(count)
    flip = u + v > 1
    u[flip], v[flip] = 1 - u[flip], 1 - v[flip]
    points = a[pick] + u[:, None] * (b - a)[pick] + v[:, None] * (c - a)[pick]
    return points, cross[pick] / area[pick, None].clip(min=1e-12)


def direction_basis(dirs, degree):
    """Monomials x^i y^j z^k (i+j+k <= degree) of unit directions: the span of spherical harmonics to `degree`."""
    terms = [(i, j, k) for i in range(degree + 1) for j in range(degree + 1 - i) for k in range(degree + 1 - i - j)]
    return np.stack([dirs[:, 0] ** i * dirs[:, 1] ** j * dirs[:, 2] ** k for i, j, k in terms], axis=1)


def ridge_fit(basis, values, ridge=1e-6):
    return np.linalg.solve(basis.T @ basis + ridge * np.eye(basis.shape[1]), basis.T @ values)


def fourier_basis(theta, degree):
    return np.stack([np.ones_like(theta)] + [f(k * theta) for k in range(1, degree + 1) for f in (np.cos, np.sin)], axis=1)


def quad_basis(x, y):
    # Even in x: the cap is mirror-symmetric, and odd terms let one side of the bill tilt.
    return np.stack([np.ones_like(x), y, x * x, y * y], axis=1)


def spherical(d):
    r = np.linalg.norm(d, axis=1)
    return r, d / r[:, None], np.arctan2(d[:, 1], d[:, 0]), np.arcsin(np.clip(d[:, 2] / r, -1, 1))


def unit(theta, elev):
    return np.stack([np.cos(elev) * np.cos(theta), np.cos(elev) * np.sin(theta), np.sin(elev)], axis=-1)


def grid_faces(rows, cols, offset, closed_cols):
    """Quads of a rows x cols vertex grid; `closed_cols` wraps the last column to the first."""
    span = cols if closed_cols else cols - 1
    return [(offset + r * cols + c, offset + r * cols + (c + 1) % cols,
             offset + (r + 1) * cols + (c + 1) % cols, offset + (r + 1) * cols + c)
            for r in range(rows - 1) for c in range(span)]


def fit_crown(points, normals, degree, rim_degree, around):
    centre = points.mean(axis=0)
    centre[2] -= 0.3 * np.ptp(points[:, 2])
    r, dirs, theta, elev = spherical(points - centre)
    outer = np.sum(normals * dirs, axis=1) > 0
    coef = ridge_fit(direction_basis(dirs[outer], degree), r[outer])
    radius = lambda d: direction_basis(d, degree) @ coef
    residual = r[outer] - radius(dirs[outer])
    bins = np.linspace(-np.pi, np.pi, 4 * around + 1)
    low = np.array([(0.5 * (lo + hi), elev[(theta >= lo) & (theta < hi)].min())
                    for lo, hi in zip(bins[:-1], bins[1:]) if np.any((theta >= lo) & (theta < hi))])
    rim_coef = ridge_fit(fourier_basis(low[:, 0], rim_degree), low[:, 1])
    return {"centre": centre, "radius": radius, "rim": lambda a: fourier_basis(a, rim_degree) @ rim_coef,
            "thickness": float(np.median(radius(dirs[~outer]) - r[~outer])),
            "rms_mm_src": float(np.sqrt(np.mean(residual ** 2)) * 1000)}


def lower_rim(rim, floor, taper=3):
    """Bring the rim down to `floor` (inf = no floor), tapering the change into the neighbouring columns
    so the front comes down onto the bill without a stepped notch at its ends."""
    deficit = np.maximum(rim - floor, 0)
    soft = deficit
    for _ in range(taper):
        soft = np.maximum(deficit, (np.roll(soft, 1) + 2 * soft + np.roll(soft, -1)) / 4)
    return rim - soft


def mesh_crown(crown, around, rows, floor=None, taper=3):
    centre, radius, thickness = crown["centre"], crown["radius"], crown["thickness"]
    angles = np.linspace(-np.pi, np.pi, around, endpoint=False)
    rim = crown["rim"](angles)
    if floor is not None:
        rim = lower_rim(rim, floor(angles), taper)
    s = np.linspace(0.0, 0.96, rows)[:, None]
    grid = unit(angles[None, :], rim[None, :] + s * (np.pi / 2 - rim[None, :])).reshape(-1, 3)
    out_r = radius(grid)[:, None]
    lip = unit(angles, rim - 0.5 * thickness / out_r[:around, 0])
    lip_r = radius(lip)[:, None] - 0.5 * thickness
    top = np.array([[0.0, 0.0, 1.0]])
    top_r = radius(top)[0]
    verts = np.vstack([centre + grid * out_r, centre + grid * (out_r - thickness), centre + lip * lip_r,
                       centre + top * top_r, centre + top * (top_r - thickness)])
    n = rows * around
    lip0, pole_out, pole_in = 2 * n, 2 * n + around, 2 * n + around + 1
    faces = grid_faces(rows, around, 0, True)
    faces += [tuple(reversed(f)) for f in grid_faces(rows, around, n, True)]
    for c in range(around):
        d = (c + 1) % around
        faces.append((lip0 + c, lip0 + d, d, c))
        faces.append((n + c, n + d, lip0 + d, lip0 + c))
        faces.append(((rows - 1) * around + c, (rows - 1) * around + d, pole_out))
        faces.append((pole_in, n + (rows - 1) * around + d, n + (rows - 1) * around + c))
    return verts, faces


def fit_bill(points, normals, y_join):
    top = normals[:, 2] > 0
    zt = ridge_fit(quad_basis(points[top, 0], points[top, 1]), points[top, 2])
    height = lambda x, y: quad_basis(np.ravel(x), np.ravel(y)) @ zt
    # Symmetric D outline: front edge y = a + b x^2 + c x^4 across the bill's width.
    half = np.percentile(np.abs(points[:, 0]), 99)
    bins = np.linspace(-half, half, 40)
    edge = np.array([(0.5 * (lo + hi), points[(points[:, 0] >= lo) & (points[:, 0] < hi), 1].min())
                     for lo, hi in zip(bins[:-1], bins[1:]) if np.any((points[:, 0] >= lo) & (points[:, 0] < hi))])
    front = ridge_fit(np.stack([np.ones(len(edge)), edge[:, 0] ** 2, edge[:, 0] ** 4], 1), edge[:, 1])
    return {"height": height, "half": half, "quad": [float(v) for v in zt],
            "front": lambda x: np.minimum(front[0] + front[1] * x ** 2 + front[2] * x ** 4, y_join - 0.02),
            "thickness": float(np.median(height(points[~top, 0], points[~top, 1]) - points[~top, 2]))}


def attach_line(crown, bill, x, step=0.004, reach=0.4):
    """Per bill column, march back from the front edge to where the bill top enters the crown's outer surface."""
    ys = bill["front"](x)[None, :] + np.arange(0.0, reach, step)[:, None]
    xs = np.broadcast_to(x, ys.shape)
    p = np.stack([xs, ys, bill["height"](xs, ys).reshape(ys.shape)], -1)
    r, dirs, _, _ = spherical(p.reshape(-1, 3) - crown["centre"])
    inside = (r < crown["radius"](dirs)).reshape(ys.shape)
    found = inside.any(axis=0)
    first = inside.argmax(axis=0)
    y = np.where(found, ys[first, np.arange(len(x))], np.nan)
    return np.where(found, y, np.nanmax(y)), p[first, np.arange(len(x))][found]


def mesh_bill(bill, y_back, x, rows):
    v = np.linspace(0.0, 1.0, rows)[:, None]
    xy = np.stack([np.broadcast_to(x, (rows, len(x))), y_back + v * (bill["front"](x) - y_back)], -1).reshape(-1, 2)
    z = bill["height"](xy[:, 0], xy[:, 1])
    verts = np.vstack([np.column_stack([xy, z]), np.column_stack([xy, z - bill["thickness"]])])
    cols, n = len(x), rows * len(x)
    faces = [tuple(reversed(f)) for f in grid_faces(rows, cols, 0, False)] + grid_faces(rows, cols, n, False)
    ring = ([(0, c) for c in range(cols)] + [(r, cols - 1) for r in range(1, rows)]
            + [(rows - 1, c) for c in range(cols - 2, -1, -1)] + [(r, 0) for r in range(rows - 2, 0, -1)])
    ids = [r * cols + c for r, c in ring]
    for a, b in zip(ids, ids[1:] + ids[:1]):
        faces.append((a, b, n + b, n + a))
    return verts, faces


def rebuild(co, tri, opts, rng):
    points, normals = sample_surface(co, tri, opts.samples, rng)
    # The bill is a near-flat plate; sideways samples past --bill-y (bill edge, crown front corners) fit neither part.
    front = points[:, 1] < opts.bill_y
    # The bill sits in the lower half: a peaked cap's flat top (Police_Hat) is also flat and front-facing.
    low = points[:, 2] < 0.5 * (co[:, 2].min() + co[:, 2].max())
    bill_part = front & low & (np.abs(normals[:, 2]) > opts.bill_flat)
    crown = fit_crown(points[~front], normals[~front], opts.degree, opts.rim_degree, opts.around)
    bill = fit_bill(points[bill_part], normals[bill_part], opts.bill_y)
    x = np.linspace(-bill["half"], bill["half"], opts.bill_cols)
    y_attach, hits = attach_line(crown, bill, x)
    if opts.bill_slope != 1.0:
        # Pitch the bill about its mean attach line: <1 lifts the front edge (critic: bill steeper than QR).
        y0, fitted = float(y_attach.mean()), bill["height"]
        bill["height"] = lambda x_, y_: fitted(x_, np.full(np.size(y_), y0)) + opts.bill_slope * (fitted(x_, y_) - fitted(x_, np.full(np.size(y_), y0)))
        y_attach, hits = attach_line(crown, bill, x)
    # The crown front comes down to just under the bill top where they meet; the bill tucks in by --overlap.
    r, _, theta, elev = spherical(hits - crown["centre"])
    order = np.argsort(theta)
    drop = 0.5 * bill["thickness"] / r[order]
    floor = lambda a: np.interp(a, theta[order], elev[order] - drop, left=np.inf, right=np.inf)
    cv, cf = mesh_crown(crown, opts.around, opts.rows, floor, opts.rim_taper)
    bv, bf = mesh_bill(bill, y_attach + opts.overlap, x, opts.bill_rows)
    faces = cf + [tuple(i + len(cv) for i in f) for f in bf]
    stats = {"crown_rms_mm_src": crown["rms_mm_src"], "thickness": crown["thickness"], "bill_thickness": bill["thickness"],
             "bill_quad": bill["quad"], "attach_y": [round(float(v), 4) for v in y_attach]}
    return np.vstack([cv, bv]), faces, stats


def self_check():
    rng = np.random.default_rng(3)
    dirs = rng.normal(size=(500, 3))
    dirs /= np.linalg.norm(dirs, axis=1)[:, None]
    # An ellipsoid's radius is smooth in direction, so a degree-4 fit is near exact.
    radius = 1 / np.sqrt((dirs[:, 0] / 0.3) ** 2 + (dirs[:, 1] / 0.4) ** 2 + (dirs[:, 2] / 0.25) ** 2)
    fit = direction_basis(dirs, 4) @ ridge_fit(direction_basis(dirs, 4), radius)
    assert np.abs(fit - radius).max() < 0.01, np.abs(fit - radius).max()
    faces = grid_faces(3, 4, 0, True)
    assert len(faces) == 8 and faces[3] == (3, 0, 4, 7), faces
    # A closed hat crown: every edge is shared by exactly two faces.
    sphere = rng.normal(size=(4000, 3))
    sphere = sphere[sphere[:, 2] > -0.2]
    sphere /= np.linalg.norm(sphere, axis=1)[:, None]
    crown = fit_crown(np.vstack([sphere, 0.9 * sphere]), np.vstack([sphere, -sphere]), 3, 2, 12)
    assert abs(crown["thickness"] - 0.1) < 0.02, crown["thickness"]
    verts, faces = mesh_crown(crown, 12, 5)
    count = {}
    for f in faces:
        for a, b in zip(f, f[1:] + f[:1]):
            count[(min(a, b), max(a, b))] = count.get((min(a, b), max(a, b)), 0) + 1
    assert set(count.values()) == {2}, set(count.values())
    # A one-column floor dip is kept in full and tapered into its neighbours, never a step.
    rim = lower_rim(np.zeros(12), np.where(np.arange(12) == 5, -0.4, np.inf))
    assert rim[5] == -0.4 and -0.4 < rim[4] < 0 and rim[0] == 0, rim
    print("SELF_CHECK ok=True", flush=True)


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    p = argparse.ArgumentParser()
    p.add_argument("--input")
    p.add_argument("--object")
    p.add_argument("--out")
    # shortcut: bill/crown split is a plane at y in the source frame of Camo_Hat; make it a fitted split for other caps.
    p.add_argument("--bill-y", type=float, default=-0.22)
    p.add_argument("--bill-flat", type=float, default=0.6, help="bill samples have |normal z| above this")
    p.add_argument("--overlap", type=float, default=0.015, help="bill reaches this far back past where it meets the crown")
    p.add_argument("--bill-slope", type=float, default=1.0, help="scale the bill's pitch about its attach line")
    p.add_argument("--rim-taper", type=int, default=3, help="columns over which the lowered crown front blends back to the rim")
    p.add_argument("--around", type=int, default=24)
    p.add_argument("--rows", type=int, default=8)
    p.add_argument("--degree", type=int, default=4)
    p.add_argument("--rim-degree", type=int, default=3)
    p.add_argument("--bill-cols", type=int, default=13)
    p.add_argument("--bill-rows", type=int, default=6)
    p.add_argument("--samples", type=int, default=20000)
    p.add_argument("--self-check", action="store_true")
    opts = p.parse_args(argv)
    if opts.self_check:
        return self_check()

    import bpy
    bpy.ops.wm.open_mainfile(filepath=opts.input)
    src = bpy.data.objects[opts.object]
    co = np.array([v.co for v in src.data.vertices])
    tri = np.array([(f.vertices[0], f.vertices[i], f.vertices[i + 1]) for f in src.data.polygons
                    for i in range(1, len(f.vertices) - 1)])
    verts, faces, stats = rebuild(co, tri, opts, np.random.default_rng(0))
    mesh = bpy.data.meshes.new(opts.object + "_rebuilt")
    mesh.from_pydata(verts.tolist(), [], faces)
    mesh.update()
    for poly in mesh.polygons:
        poly.use_smooth = True
    for mat in src.data.materials:
        mesh.materials.append(mat)
    obj = bpy.data.objects.new(opts.object + "_rebuilt", mesh)
    obj.matrix_world = src.matrix_world
    bpy.context.scene.collection.objects.link(obj)
    mesh.uv_layers.new(name=src.data.uv_layers[0].name if src.data.uv_layers else "UVMap")
    mod = obj.modifiers.new("uv_from_source", "DATA_TRANSFER")
    mod.object = src
    mod.use_loop_data = True
    mod.data_types_loops = {"UV"}
    mod.loop_mapping = "POLYINTERP_NEAREST"
    with bpy.context.temp_override(object=obj, active_object=obj):
        bpy.ops.object.modifier_apply(modifier=mod.name)
    bpy.data.objects.remove(src)
    obj.name = mesh.name = opts.object
    bpy.ops.wm.save_as_mainfile(filepath=opts.out, copy=True)
    stats.update(verts=len(verts), quads=sum(len(f) == 4 for f in faces), tris=sum(len(f) == 3 for f in faces))
    print("HAT " + json.dumps(stats), flush=True)


if __name__ == "__main__":
    main()
