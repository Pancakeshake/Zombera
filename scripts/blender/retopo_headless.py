"""Headless open-source garment retopo (Phase C, A7/A8).

Runs under `blender --background`, so no GUI and no Quad Remesher. Backends:
  quadriflow      Blender's native QuadriFlow operator
  decimate        uniform-edge subdivide, collapse decimate, then tris-to-quads
  instant-meshes  the Instant Meshes CLI, only when a binary is already on disk
  smooth          creased Catmull-Clark subdivision with optional joint-weighted collapse

Every backend reloads the input fresh, works on the named mesh, and writes
<out-root>/<backend>/<Garment>_<quads>.blend plus record.json (backend, quads,
non-manifold count, seconds, pass/fail against the quad band). summary.json
holds all records.

Stage-1 contract (A9, what the clothes pipeline runs by default): `--output <file.blend> --keep-source`
writes ONE backend's result to that path with the unremeshed mesh kept as `<object>_source` for the
bake, and prints the `QF_DONE` / `DONE phase=done ok=...` lines quadriflow_remesh_cli.py prints.

Usage:
  blender --background --factory-startup --threads 4 --python retopo_headless.py -- \
      --input <garment.blend|.fbx> --out-root <dir> [--object N] [--quads 1250] \
      [--band 0.2] [--backend all|auto|quadriflow|decimate|instant-meshes|smooth] [--garment-type shirt|pants|hat|boots]
  python -I retopo_headless.py --self-check     (no bpy: arg parse + band + plan)
  python -I retopo_headless.py --dry-run --input ... --out-root ...  (no bpy: plan JSON)
"""
import argparse
import json
import math
import os
import shutil
import subprocess
import sys
import time

BACKENDS = ("quadriflow", "decimate", "instant-meshes", "smooth")
# A8 wave 3 critic: decimate had fewer major+critical defects than QuadriFlow on every type.
# A9b pose-fit probe: decimate creases shirts (rib trench) and pants (knee/shin buckle) at rest;
# smooth-normal QuadriFlow tracks the QR shape, so deforming cloth routes there.
GARMENT_BACKENDS = {"shirt": "quadriflow", "pants": "quadriflow", "hat": "decimate", "boots": "decimate"}
GARMENT_KEYWORDS = (("shirt", "shirt"), ("pants", "pants"), ("trouser", "pants"),
                    ("hat", "hat"), ("boot", "boots"))
IM_NAMES = ("Instant Meshes.exe", "InstantMeshes.exe", "Instant Meshes", "InstantMeshes")
# A9d: QuadriFlow caps garment openings; a face this far off the source (x target quad edge) is a cap.
CAP_SEED, CAP_OFF = 0.6, 0.25
SMOOTH_CREASE_DEG = 60.0  # A10: source edges sharper than this stay sharp through the smooth backend's subdivision
JOINT_GROUP = "joint_density"


def log(message):
    print("[retopo] %s" % message, flush=True)


# ---------------------------------------------------------------- pure python

def joint_weight(d, radius):
    t = max(0.0, min(1.0, 1.0 - d / radius))
    return t * t * (3.0 - 2.0 * t)


def parse_joint_points(value):
    if not value:
        return ()
    points = []
    for triple in value.split(";"):
        try:
            point = tuple(float(coord) for coord in triple.split(","))
        except ValueError:
            raise argparse.ArgumentTypeError("expected x,y,z coordinates") from None
        if len(point) != 3 or not all(map(math.isfinite, point)):
            raise argparse.ArgumentTypeError("each joint needs three finite coordinates")
        points.append(point)
    return tuple(points)


def smooth_args(parser, args):
    parser.add_argument("--levels", type=int, default=1, choices=range(12),
                        help="smooth backend: Catmull-Clark subdivision levels")
    parser.add_argument("--joint-points", type=parse_joint_points, default="", metavar="X,Y,Z;...",
                        help="smooth backend: joint centres in source world coordinates")
    parser.add_argument("--joint-radius", type=float, default=0.12, help="joint influence radius in metres")
    parser.add_argument("--joint-keep", type=float, default=0.9, help="Decimate vertex group factor")
    parser.add_argument("--open-fair", type=int, default=0, metavar="RINGS",
                        help="smooth backend: after subdividing, Taubin this many edge rings around each opening (0 = off)")
    parser.add_argument("--open-fair-iters", type=int, default=15, help="Taubin passes inside the --open-fair band")
    # Argparse otherwise reads a coordinate list starting with a minus sign as another option.
    for i in range(len(args) - 2, -1, -1):
        if args[i] == "--joint-points" and args[i + 1].startswith("-") and "," in args[i + 1]:
            args[i:i + 2] = ["--joint-points=" + args[i + 1]]


def parse_args(argv):
    args = argv[argv.index("--") + 1:] if "--" in argv else argv[1:]
    p = argparse.ArgumentParser(prog="retopo_headless")
    p.add_argument("--input")
    p.add_argument("--out-root")
    p.add_argument("--object", default=None)
    p.add_argument("--quads", type=int, default=1250)
    p.add_argument("--band", type=float, default=0.2,
                   help="pass when quads is within +/- this fraction of --quads")
    p.add_argument("--backend", default="all", choices=("all", "auto") + BACKENDS,
                   help="auto: pick the backend from the garment type (GARMENT_BACKENDS)")
    p.add_argument("--garment-type", default=None, choices=sorted(GARMENT_BACKENDS),
                   help="garment type for --backend auto; inferred from the name when omitted")
    p.add_argument("--instant-meshes-exe", default=None)
    p.add_argument("--threads", type=int, default=4)
    p.add_argument("--timeout", type=float, default=600.0)
    p.add_argument("--dry-run", action="store_true")
    p.add_argument("--self-check", action="store_true")
    p.add_argument("--preclean", action="store_true",
                   help="A8: drop loose edges/verts, weld, split bowtie verts before the backend")
    p.add_argument("--crease-deg", type=float, default=SMOOTH_CREASE_DEG,
                   help="smooth backend: crease source edges sharper than this; 180 = none")
    smooth_args(p, args)
    p.add_argument("--relax", type=int, default=0,
                   help="A8 fix: N smooth + reproject-to-source passes after the backend")
    p.add_argument("--densify", type=int, default=0,
                   help="A10 wave 3: Catmull-Clark the source N levels before the backend (low-poly sources)")
    p.add_argument("--densify-pull", type=float, default=1.0,
                   help="with --densify: 0 keeps the smooth subdivision, 1 snaps it back onto the source")
    p.add_argument("--armhole-loop", choices=("ring", "ridge"), default=None,
                   help="A10 wave 7 shirts: cut an armhole edge loop into the source (armhole_loop.py)")
    p.add_argument("--output", default=None, help="stage-1 contract: ONE backend's result to this .blend")
    p.add_argument("--keep-source", action="store_true", help="with --output: keep the unremeshed <object>_source")
    # Blender's own `--` args and ours share argv when run as plain python.
    opts, _unknown = p.parse_known_args(args)
    if not math.isfinite(opts.joint_radius) or opts.joint_radius <= 0:
        p.error("--joint-radius must be positive and finite")
    if not 0.0 <= opts.joint_keep <= 1000.0:
        p.error("--joint-keep must be in [0, 1000]")
    if opts.output and not opts.out_root:
        opts.out_root = os.path.dirname(os.path.abspath(opts.output))
    if not opts.self_check and not (opts.input and opts.out_root):
        p.error("--input and --out-root are required")
    if opts.relax < 0:
        p.error("--relax must be >= 0")
    if opts.quads <= 0 or not 0.0 < opts.band < 1.0:
        p.error("--quads must be > 0 and --band in (0, 1)")
    if opts.backend == "auto" and opts.input:
        opts.garment_type = opts.garment_type or infer_garment_type(garment_stem(opts))
        # An unlisted type (jacket, gloves...) takes decimate, the backend every listed type routes to (A9).
        opts.backend = GARMENT_BACKENDS.get(opts.garment_type, "decimate")
    if opts.output and opts.backend == "all":
        p.error("--output takes one backend: auto or a named one")
    return opts


def infer_garment_type(stem):
    low = stem.lower()
    return next((t for key, t in GARMENT_KEYWORDS if key in low), None)


def quad_band(quads, band):
    return int(math.floor(quads * (1.0 - band))), int(math.ceil(quads * (1.0 + band)))


def in_band(count, quads, band):
    lo, hi = quad_band(quads, band)
    return lo <= count <= hi


def resolve_instant_meshes(explicit=None, env=None):
    """Return a binary path that exists, or None. Never downloads anything."""
    env = os.environ if env is None else env
    for cand in (explicit, env.get("INSTANT_MESHES_EXE")):
        if cand and os.path.isfile(cand):
            return os.path.abspath(cand)
    for name in IM_NAMES:
        hit = shutil.which(name)
        if hit:
            return hit
    return None


def selected_backends(opts):
    return list(BACKENDS) if opts.backend == "all" else [opts.backend]


def garment_stem(opts):
    return opts.object or os.path.splitext(os.path.basename(opts.input))[0]


def output_path(opts, backend):
    if opts.output:
        return os.path.abspath(opts.output)
    name = "%s_%d.blend" % (garment_stem(opts), opts.quads)
    return os.path.join(os.path.abspath(opts.out_root), backend, name)


def check_paths(opts):
    """Refuse an output that would overwrite the input."""
    src = os.path.normcase(os.path.abspath(opts.input))
    for backend in selected_backends(opts):
        if os.path.normcase(output_path(opts, backend)) == src:
            raise SystemExit("output would overwrite the input: %s" % opts.input)


def plan(opts):
    check_paths(opts)
    lo, hi = quad_band(opts.quads, opts.band)
    return {
        "input": os.path.abspath(opts.input),
        "object": opts.object,
        "quads_target": opts.quads,
        "band": [lo, hi],
        "backends": selected_backends(opts),
        "outputs": {b: output_path(opts, b) for b in selected_backends(opts)},
        "instant_meshes_exe": resolve_instant_meshes(opts.instant_meshes_exe),
    }


def base_record(opts, backend):
    lo, hi = quad_band(opts.quads, opts.band)
    return {"backend": backend, "status": "error", "input": os.path.abspath(opts.input),
            "object": None, "quads_target": opts.quads, "band": [lo, hi], "faces": 0,
            "quads": 0, "tris": 0, "ngons": 0, "non_manifold_edges": 0,
            "boundary_edges": 0, "bowtie_verts": 0, "edge_cv": 0.0, "secs": 0.0, "pass": False,
            "reason": "", "preclean": None,
            "output": output_path(opts, backend)}


def write_json(path, payload):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as handle:
        json.dump(payload, handle, indent=2)


def self_check():
    opts = parse_args(["x", "--", "--input", "A:/in/Shirt.blend", "--out-root", "A:/o"])
    assert opts.quads == 1250 and opts.band == 0.2 and opts.backend == "all"
    assert opts.levels == 1 and not opts.joint_points and opts.joint_radius == 0.12 and opts.joint_keep == 0.9
    joints = parse_args(["x", "--self-check", "--levels", "2", "--joint-points", "-1,0,1;2,3,4"])
    assert joints.levels == 2 and joints.joint_points == ((-1, 0, 1), (2, 3, 4))
    weights = [joint_weight(d, 4.0) for d in range(6)]
    assert weights == [1.0, 0.84375, 0.5, 0.15625, 0.0, 0.0]
    assert quad_band(1250, 0.2) == (1000, 1500)
    assert in_band(1000, 1250, 0.2) and in_band(1500, 1250, 0.2)
    assert not in_band(999, 1250, 0.2) and not in_band(1501, 1250, 0.2)
    assert selected_backends(opts) == list(BACKENDS)
    assert output_path(opts, "decimate").endswith(os.path.join("decimate", "Shirt_1250.blend"))
    one = parse_args(["x", "--input", "a.fbx", "--out-root", "o", "--backend", "decimate",
                      "--object", "Boot"])
    assert selected_backends(one) == ["decimate"] and garment_stem(one) == "Boot"
    found = resolve_instant_meshes("Z:/no/such.exe", env={})
    assert found is None or os.path.isfile(found)
    bad = parse_args(["x", "--input", "o/quadriflow/Shirt_1250.blend", "--out-root", "o",
                      "--object", "Shirt"])
    try:
        check_paths(bad)
        raise AssertionError("overwrite guard did not fire")
    except SystemExit:
        pass
    rec = base_record(opts, "quadriflow")
    assert rec["band"] == [1000, 1500] and rec["pass"] is False
    assert opts.relax == 0 and parse_args(["x", "--", "--input", "a", "--out-root", "o", "--relax", "3"]).relax == 3
    for argv in (["x", "--input", "a"], ["x", "--input", "a", "--out-root", "o", "--band", "1.5"],
                 ["x", "--input", "a", "--out-root", "o", "--relax", "-1"]):
        try:
            parse_args(argv)
            raise AssertionError("bad args accepted: %r" % argv)
        except SystemExit:
            pass
    # Gate cases: open boundaries pass; a 3-face fin edge and a bowtie vertex fail.
    assert topology_faults([(0, 1, 2), (0, 2, 3)]) == (0, 0)
    assert topology_faults([(0, 1, 2), (0, 2, 3), (0, 3, 4), (0, 4, 1)]) == (0, 0)
    assert topology_faults([(0, 1, 2), (0, 1, 3), (0, 1, 4)])[0] == 1
    assert topology_faults([(0, 1, 2), (0, 3, 4)]) == (0, 1)
    assert topology_faults([(0, 1, 2, 3), (0, 4, 5, 6)]) == (0, 1)
    # --backend auto routing
    for name, gtype in (("White_Shirt.blend", "shirt"), ("Camo_Pants.fbx", "pants"),
                        ("Camo_Hat.fbx", "hat"), ("Camo_boots.fbx", "boots")):
        routed = parse_args(["x", "--input", name, "--out-root", "o", "--backend", "auto"])
        assert routed.garment_type == gtype and selected_backends(routed) == [GARMENT_BACKENDS[gtype]]
    flagged = parse_args(["x", "--input", "a.fbx", "--out-root", "o", "--backend", "auto",
                          "--garment-type", "hat"])
    assert selected_backends(flagged) == ["decimate"]
    pinned = parse_args(["x", "--input", "Camo_Pants.fbx", "--out-root", "o", "--backend", "quadriflow"])
    assert selected_backends(pinned) == ["quadriflow"]
    assert selected_backends(parse_args(["x", "--input", "Thing.fbx", "--out-root", "o", "--backend", "auto"])) == ["decimate"]
    staged = parse_args(["x", "--input", "a.blend", "--object", "White_Shirt", "--output", "w/White_Shirt_1250.blend",
                         "--keep-source", "--backend", "auto"])
    assert staged.out_root == os.path.abspath("w") and selected_backends(staged) == ["quadriflow"]
    assert output_path(staged, "quadriflow") == os.path.abspath("w/White_Shirt_1250.blend") and staged.keep_source
    try:
        parse_args(["x", "--input", "a.blend", "--output", "w/x.blend"])
        raise AssertionError("--output accepted every backend at once")
    except SystemExit:
        pass
    print("SELF_CHECK ok=True instant_meshes_exe=%s" % resolve_instant_meshes())
    return 0


# ---------------------------------------------------------------- blender side

def topology_faults(faces):
    """(edges on more than 2 faces, bowtie verts) for faces as vertex-index sequences.
    Bowtie: the faces around a vertex form more than one fan when joined only across
    their shared 2-face edges. Open boundary edges are allowed."""
    edge_faces = {}
    for fi, f in enumerate(faces):
        f = tuple(f)
        for a, b in zip(f, f[1:] + f[:1]):
            edge_faces.setdefault((min(a, b), max(a, b)), []).append(fi)
    parent = {}

    def root(k):
        while parent.setdefault(k, k) != k:
            parent[k] = parent[parent[k]]
            k = parent[k]
        return k

    for fi, f in enumerate(faces):
        for v in f:
            root((v, fi))
    for (a, b), fs in edge_faces.items():
        if len(fs) == 2:
            for v in (a, b):
                parent[root((v, fs[0]))] = root((v, fs[1]))
    fans = {}
    for v, fi in list(parent):
        fans.setdefault(v, set()).add(root((v, fi)))
    over = sum(1 for fs in edge_faces.values() if len(fs) > 2)
    return over, sum(1 for roots in fans.values() if len(roots) > 1)


def mesh_counts(mesh):
    import bmesh
    bm = bmesh.new()
    bm.from_mesh(mesh)
    quads = sum(1 for f in bm.faces if len(f.verts) == 4)
    tris = sum(1 for f in bm.faces if len(f.verts) == 3)
    boundary = sum(1 for e in bm.edges if len(e.link_faces) == 1)
    # Open garments have boundary edges by design; count only wire and >2-face edges.
    wire = sum(1 for e in bm.edges if not e.link_faces)
    over, bowtie = topology_faults([tuple(p.vertices) for p in mesh.polygons])
    non_manifold = wire + over
    faces = len(bm.faces)
    lengths = [e.calc_length() for e in bm.edges]
    bm.free()
    mean = sum(lengths) / max(1, len(lengths))
    # Edge-length spread: lower means more even quads (the A8 relax A/B metric).
    edge_cv = math.sqrt(sum((x - mean) ** 2 for x in lengths) / max(1, len(lengths))) / mean if mean else 0.0
    return {"faces": faces, "quads": quads, "tris": tris, "ngons": faces - quads - tris,
            "non_manifold_edges": non_manifold, "boundary_edges": boundary,
            "bowtie_verts": bowtie, "edge_cv": round(edge_cv, 4)}


def load_target(qf, opts):
    qf.load_input(os.path.abspath(opts.input))
    obj = qf.pick_object(opts.object)
    # Remesh destroys weights anyway (findings #6); the raw rest mesh is the input.
    obj.modifiers.clear()
    qf.select_only(obj)
    return obj


def run_quadriflow(bpy, qf, obj, opts):
    original = obj.data.copy()
    for attempt in range(2):
        result = bpy.ops.object.quadriflow_remesh(
            mode="FACES", target_faces=int(opts.quads), use_mesh_symmetry=False,
            use_preserve_boundary=True, use_preserve_sharp=True, smooth_normals=True, seed=0)
        if "FINISHED" in result and len(obj.data.polygons) > 0:
            return
        if attempt == 0:
            log("quadriflow returned %s, retrying after weld + normals fix" % (result,))
            obj.data = original.copy()
            qf.preprocess(obj)
    raise RuntimeError("quadriflow returned no faces")


def uniform_subdivide(bm, target_quads, passes=4):
    """Split edges longer than the target quad edge so decimate starts from even triangles."""
    import bmesh
    area = sum(f.calc_area() for f in bm.faces)
    edge = math.sqrt(area / max(1, target_quads))
    for _ in range(passes):
        long_edges = [e for e in bm.edges if e.calc_length() > edge]
        if not long_edges:
            break
        bmesh.ops.subdivide_edges(bm, edges=long_edges, cuts=1, use_grid_fill=True)
    bmesh.ops.triangulate(bm, faces=bm.faces[:])


def decimate_to_quads(bpy, source_mesh, obj, ratio, group_name="", group_factor=0.0):
    import bmesh
    obj.data = source_mesh.copy()
    mod = obj.modifiers.new("retopo_decimate", "DECIMATE")
    mod.decimate_type = "COLLAPSE"
    mod.ratio = max(0.0001, min(1.0, ratio))
    if group_name:
        mod.vertex_group = group_name
        mod.invert_vertex_group = False
        mod.vertex_group_factor = group_factor
    evaluated = obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
    mesh = bpy.data.meshes.new_from_object(evaluated)
    obj.modifiers.remove(mod)
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bmesh.ops.join_triangles(bm, faces=bm.faces[:], cmp_seam=False, cmp_sharp=False,
                             cmp_uvs=False, cmp_vcols=False, cmp_materials=True,
                             angle_face_threshold=math.radians(40),
                             # Collapse-decimated tris are irregular: a 40 deg shape limit paired only ~25% (A7 wave 2).
                             angle_shape_threshold=math.radians(180))
    bm.to_mesh(mesh)
    bm.free()
    obj.data = mesh


def trim_caps(obj, source_mesh, quads):
    """A9d: QuadriFlow caps waist, cuff and neck openings, and the caps chord through the body (A9c pants: 37 faces
    through in A-pose, 0 verts). Deletes faces off the source surface; returns how many."""
    import bmesh
    from mathutils.bvhtree import BVHTree
    tree = BVHTree.FromPolygons([v.co.copy() for v in source_mesh.vertices],
                                [tuple(p.vertices) for p in source_mesh.polygons])
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    edge = math.sqrt(sum(f.calc_area() for f in bm.faces) / max(1, quads))
    off = {f: max(tree.find_nearest(c)[3] for c in [f.calc_center_median()] +
                  [e.verts[0].co.lerp(e.verts[1].co, .5) for e in f.edges]) for f in bm.faces}
    # Seed on clearly-off faces and grow over mildly-off neighbours, so a lone fold face stays cloth.
    caps = {f for f in bm.faces if off[f] > CAP_SEED * edge}
    grow = list(caps)
    while grow:
        for g in {g for e in grow.pop().edges for g in e.link_faces}:
            if g not in caps and off[g] > CAP_OFF * edge:
                caps.add(g)
                grow.append(g)
    bmesh.ops.delete(bm, geom=list(caps), context="FACES")
    for v in [v for v in bm.verts if v.link_faces and not v.is_manifold]:
        bmesh.utils.vert_separate(v, v.link_edges)  # two caps meeting at one vert leave a bowtie
    bm.to_mesh(obj.data)
    bm.free()
    return len(caps)


def run_decimate(bpy, obj, opts):
    import bmesh
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    uniform_subdivide(bm, opts.quads)
    dense = bpy.data.meshes.new(obj.data.name + "_dense")
    bm.to_mesh(dense)
    bm.free()
    collapse_to_budget(bpy, dense, obj, opts)


def collapse_to_budget(bpy, dense, obj, opts, group_name=""):
    tris = max(1, sum(len(p.vertices) - 2 for p in dense.polygons))  # collapse ratio counts a quad as 2 tris
    ratio = 2.0 * opts.quads / tris
    # Tris-to-quads leaves some triangles, so correct the ratio from the measured count.
    for _ in range(3):
        decimate_to_quads(bpy, dense, obj, ratio, group_name, opts.joint_keep)
        quads = mesh_counts(obj.data)["quads"]
        if in_band(quads, opts.quads, opts.band) or quads == 0:
            return
        ratio *= float(opts.quads) / quads


def nearest_joint_distance(world_co, points):
    return min(math.dist(world_co, point) for point in points)


def set_joint_density(obj, opts):
    group = obj.vertex_groups.get(JOINT_GROUP) or obj.vertex_groups.new(name=JOINT_GROUP)
    world = obj.matrix_world
    for vertex in obj.data.vertices:
        d = nearest_joint_distance(world @ vertex.co, opts.joint_points)
        group.add([vertex.index], joint_weight(d, opts.joint_radius), "REPLACE")


def joint_collapse_mesh(obj):
    obj.data = obj.data.copy()
    group = obj.vertex_groups[JOINT_GROUP]
    for vertex in obj.data.vertices:
        # COLLAPSE protects zero-weight vertices, so its working copy uses 1 - joint density.
        group.add([vertex.index], 1.0 - group.weight(vertex.index), "REPLACE")
    return obj.data


def joint_face_share(obj, opts):
    faces = obj.data.polygons
    if not opts.joint_points or not len(faces):
        return 0.0
    world = obj.matrix_world
    inside = sum(nearest_joint_distance(world @ face.center, opts.joint_points) <= opts.joint_radius
                 for face in faces)
    return inside / len(faces)


def densify_source(bpy, obj, source_mesh, opts):
    """A10 wave 3: Catmull-Clark the coarse source, then pull it part way back onto the original surface."""
    from mathutils.bvhtree import BVHTree
    # The smooth backend with a budget it can never exceed only creases and subdivides.
    run_smooth(bpy, obj, argparse.Namespace(**dict(vars(opts), levels=opts.densify, quads=10 ** 9, joint_points=[])))
    tree = BVHTree.FromPolygons([v.co.copy() for v in source_mesh.vertices],
                                [tuple(p.vertices) for p in source_mesh.polygons])
    for vertex in obj.data.vertices:
        hit = tree.find_nearest(vertex.co)[0]
        if hit is not None:
            vertex.co = vertex.co.lerp(hit, opts.densify_pull)
    return {"levels": opts.densify, "pull": opts.densify_pull, "verts": len(obj.data.vertices)}


def open_fair(obj, opts):
    """A10 wave 6: the shirt's rest cuff fold is the source's rolled cuff, which subdivision keeps and
    source_fair's 6 mm max-dev clamp pins back; Taubin the band around each opening after subdividing."""
    import numpy as np
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import source_fair
    mesh = obj.data
    co = np.empty(len(mesh.vertices) * 3)
    mesh.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3)
    faces = [tuple(p.vertices) for p in mesh.polygons]
    edges = np.array([tuple(e.vertices) for e in mesh.edges], dtype=int).reshape(-1, 2)
    out, loops, band = source_fair.fair_openings(co, faces, edges, opts.open_fair, opts.open_fair_iters)
    mesh.vertices.foreach_set("co", out.astype(np.float32).ravel())
    mesh.update()
    log("smooth open_fair rings=%d iters=%d loops=%d band_verts=%d moved_max_mm=%.1f"
        % (opts.open_fair, opts.open_fair_iters, len(loops), band,
           float(np.linalg.norm(out - co, axis=1).max(initial=0.0)) * 1000))


def run_smooth(bpy, obj, opts):
    """Subdivide the creased source and collapse only when the result exceeds the quad band."""
    import bmesh
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.join_triangles(bm, faces=bm.faces[:], cmp_seam=False, cmp_sharp=False, cmp_uvs=False,
                             cmp_vcols=False, cmp_materials=True, angle_face_threshold=math.radians(40),
                             angle_shape_threshold=math.radians(180))
    crease = bm.edges.layers.float.get("crease_edge") or bm.edges.layers.float.new("crease_edge")
    for e in bm.edges:
        if len(e.link_faces) == 2 and e.calc_face_angle() > math.radians(opts.crease_deg):
            e[crease] = 1.0
    bm.to_mesh(obj.data)
    bm.free()
    mod = obj.modifiers.new("retopo_smooth", "SUBSURF")
    mod.levels = mod.render_levels = opts.levels
    evaluated = obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
    mesh = bpy.data.meshes.new_from_object(evaluated)
    obj.modifiers.remove(mod)
    obj.data = mesh
    if getattr(opts, "open_fair", 0):
        open_fair(obj, opts)
    if opts.joint_points:
        set_joint_density(obj, opts)
    if sum(len(face.vertices) == 4 for face in mesh.polygons) <= quad_band(opts.quads, opts.band)[1]:
        return
    if not opts.joint_points:
        collapse_to_budget(bpy, mesh, obj, opts)
        return
    collapse_to_budget(bpy, joint_collapse_mesh(obj), obj, opts, JOINT_GROUP)
    set_joint_density(obj, opts)


def run_instant_meshes(bpy, obj, opts, exe):
    work = os.path.join(os.path.abspath(opts.out_root), "instant-meshes", "work")
    os.makedirs(work, exist_ok=True)
    src_obj = os.path.join(work, "in.obj")
    out_obj = os.path.join(work, "out.obj")
    bpy.ops.wm.obj_export(filepath=src_obj, export_selected_objects=True,
                          apply_modifiers=False, export_uv=False, export_normals=False,
                          export_materials=False, forward_axis="Y", up_axis="Z")
    # shortcut: -f is Instant Meshes' face target, not measured against our quad count yet; calibrate in A8.
    cmd = [exe, src_obj, "-o", out_obj, "-f", str(opts.quads), "-d", "-b",
           "-t", str(opts.threads)]
    log("instant meshes: %s" % " ".join(cmd))
    proc = subprocess.run(cmd, capture_output=True, text=True, timeout=opts.timeout)
    if proc.returncode != 0 or not os.path.isfile(out_obj):
        raise RuntimeError("instant meshes exit=%s %s" % (proc.returncode, proc.stderr[-300:]))
    before = set(bpy.data.objects)
    bpy.ops.wm.obj_import(filepath=out_obj, forward_axis="Y", up_axis="Z")
    imported = [o for o in bpy.data.objects if o not in before and o.type == "MESH"]
    if not imported:
        raise RuntimeError("instant meshes output imported no mesh")
    obj.data = imported[0].data
    for o in imported:
        bpy.data.objects.remove(o, do_unlink=True)


def preclean(obj, merge_dist=1e-6):
    """A8 pre-clean of the in-memory working copy (the source file is never written).
    Welds before splitting bowties, because a weld afterwards would rejoin the split copies."""
    import bmesh
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    loose_edges = [e for e in bm.edges if not e.link_faces]
    bmesh.ops.delete(bm, geom=loose_edges, context="EDGES")
    loose_verts = [v for v in bm.verts if not v.link_faces]
    bmesh.ops.delete(bm, geom=loose_verts, context="VERTS")
    before = len(bm.verts)
    bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=merge_dist)
    welded = before - len(bm.verts)
    bad = [v for v in bm.verts if not v.is_manifold]
    for v in bad:
        # Empty edge list still separates disjoint fans; >2-face edges are cut too.
        bmesh.utils.vert_separate(v, [e for e in v.link_edges if len(e.link_faces) > 2])
    bm.to_mesh(obj.data)
    bm.free()
    over, bowtie = topology_faults([tuple(p.vertices) for p in obj.data.polygons])
    return {"loose_edges": len(loose_edges), "loose_verts": len(loose_verts), "welded": welded,
            "split_verts": len(bad), "left_over2_edges": over, "left_bowties": bowtie}


def relax_to_source(obj, source_mesh, passes):
    """A8 fix: even out face sizes, then snap every moved vertex back onto the source surface."""
    import bmesh
    from mathutils.bvhtree import BVHTree
    # FromPolygons, not FromBMesh: a tree built on a freed temp bmesh crashes Blender.
    tree = BVHTree.FromPolygons([v.co.copy() for v in source_mesh.vertices],
                                [tuple(p.vertices) for p in source_mesh.polygons])
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    inner = [v for v in bm.verts if not v.is_boundary]  # hems and cuffs stay put
    for _ in range(passes):
        bmesh.ops.smooth_vert(bm, verts=inner, factor=0.5, use_axis_x=True, use_axis_y=True, use_axis_z=True)
        for v in inner:
            hit = tree.find_nearest(v.co)[0]
            if hit is not None:
                v.co = hit
    bm.to_mesh(obj.data)
    bm.free()


def save_result(bpy, qf, obj, opts, backend):
    target = output_path(opts, backend)
    os.makedirs(os.path.dirname(target), exist_ok=True)
    qf.select_only(obj)
    bpy.ops.wm.save_as_mainfile(filepath=target, copy=True)
    return target


def run_mesh_backend(bpy, qf, obj, opts, backend, im_exe, rec):
    source = obj.data.copy()
    if opts.densify:
        rec["densify"] = densify_source(bpy, obj, source, opts)
    if opts.armhole_loop:
        import armhole_loop
        rec["armhole_cut"] = armhole_loop.cut(obj, opts.armhole_loop, log)
    if backend == "quadriflow":
        run_quadriflow(bpy, qf, obj, opts)
        if opts.armhole_loop == "ridge":
            rec["ridge_snap_mm"] = armhole_loop.snap(obj, source)
        rec["caps_trimmed"] = trim_caps(obj, source, opts.quads)
    elif backend == "decimate":
        run_decimate(bpy, obj, opts)
    elif backend == "smooth":
        rec.update(levels=opts.levels, joint_points=len(opts.joint_points))
        run_smooth(bpy, obj, opts)
    else:
        run_instant_meshes(bpy, obj, opts, im_exe)
    if opts.relax:
        relax_to_source(obj, source, opts.relax)
    if backend == "smooth":
        rec["joint_face_share"] = joint_face_share(obj, opts)
    if opts.armhole_loop:
        rec["armpit_poles"] = armhole_loop.pole_report(obj)
        log("armpit_poles %s" % json.dumps(rec["armpit_poles"]))


def run_backend(bpy, qf, opts, backend, im_exe):
    rec = base_record(opts, backend)
    if backend == "instant-meshes" and not im_exe:
        rec.update(status="skipped", reason="no Instant Meshes binary on disk")
        return rec
    t0 = time.time()
    try:
        obj = load_target(qf, opts)
        if opts.output and opts.keep_source:
            qf.make_source(obj)         # before preclean: the bake samples the authored mesh
        if opts.preclean:
            rec["preclean"] = preclean(obj)
            log("%s preclean %s" % (backend, rec["preclean"]))
        rec["object"] = obj.name
        before_lo, before_hi = qf.world_bounds(obj)
        run_mesh_backend(bpy, qf, obj, opts, backend, im_exe, rec)
        rec["secs"] = round(time.time() - t0, 3)
        rec.update(mesh_counts(obj.data))
        rec["reason"] = drift_reason(qf, obj, before_lo, before_hi)
        save_result(bpy, qf, obj, opts, backend)
        rec["status"] = "ok"
        rec["pass"] = not rec["reason"] and rec["ngons"] == 0 and rec["non_manifold_edges"] == 0 \
            and rec["bowtie_verts"] == 0 and in_band(
            rec["quads"], opts.quads, opts.band)
        if not rec["pass"] and not rec["reason"]:
            rec["reason"] = "quads %d band %s, ngons %d, non-manifold %d, bowtie %d" % (
                rec["quads"], rec["band"], rec["ngons"], rec["non_manifold_edges"],
                rec["bowtie_verts"])
    except Exception as exc:  # noqa: BLE001 - one backend failing must not stop the others
        rec["secs"] = round(time.time() - t0, 3)
        rec["reason"] = "%s: %s" % (type(exc).__name__, exc)
    return rec


def drift_reason(qf, obj, before_lo, before_hi):
    """Same refusal as quadriflow_remesh_cli: a result that moved or rescaled is corrupt."""
    after_lo, after_hi = qf.world_bounds(obj)
    size_before = before_hi - before_lo
    size_after = after_hi - after_lo
    delta = ((after_lo + after_hi) - (before_lo + before_hi)) * 0.5
    span = max(size_before) or 1.0
    ratios = [size_after[i] / max(1e-9, size_before[i]) for i in range(3)]
    if delta.length > span * 0.02 or any(r > 1.5 or r < 0.67 for r in ratios):
        return "output moved/scaled: centre delta %.3f m, size ratios %s" % (
            delta.length, [round(r, 2) for r in ratios])
    return ""


def run_blender(opts):
    import bpy
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import quadriflow_remesh_cli as qf
    info = plan(opts)
    log("Blender %s input=%s plan=%s" % (bpy.app.version_string, opts.input, json.dumps(info)))
    records = []
    for backend in info["backends"]:
        rec = run_backend(bpy, qf, opts, backend, info["instant_meshes_exe"])
        write_json(os.path.join(os.path.dirname(rec["output"]), "record.json"), rec)
        log("%s status=%s quads=%d pass=%s %s" % (
            backend, rec["status"], rec["quads"], rec["pass"], rec["reason"]))
        records.append(rec)
    write_json(os.path.join(os.path.abspath(opts.out_root), "summary.json"),
               {"plan": info, "blender": bpy.app.version_string, "records": records})
    errors = [r for r in records if r["status"] == "error"]
    print("RETOPO_DONE backends=%d ok=%d pass=%d errors=%d" % (
        len(records), sum(r["status"] == "ok" for r in records),
        sum(r["pass"] for r in records), len(errors)), flush=True)
    if opts.output:     # the lines run_clothes_source_remesh.ps1 and gates.gate_retopo read
        rec = records[0]
        print("QF_DONE object=%s backend=%s quads=%d tris=%d ngons=%d secs=%.2f"
              % (rec["object"], rec["backend"], rec["quads"], rec["tris"], rec["ngons"], rec["secs"]), flush=True)
        log("DONE phase=done ok=%s backend=%s reason=%s" % (rec["pass"], rec["backend"], rec["reason"] or "-"))
    return 1 if errors else 0


def main():
    opts = parse_args(sys.argv)
    if opts.self_check:
        return self_check()
    if opts.dry_run:
        print(json.dumps(plan(opts), indent=2))
        return 0
    return run_blender(opts)


if __name__ == "__main__":
    sys.exit(main())
