// Resolves an already confirmed effect against the recipient's current dressed torso.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class GodotNpcTorsoContact
    {
        private readonly Skeleton3D _rig;
        private readonly List<Patch> _clothing = new(), _body = new();
        private readonly Transform3D[] _pose;
        private readonly int[] _used;

        private GodotNpcTorsoContact(Skeleton3D rig)
        {
            _rig = rig;
            _pose = new Transform3D[rig.GetBoneCount()];
            var torso = new bool[_pose.Length];
            var used = new bool[_pose.Length];
            for (int b = 0; b < torso.Length; b++) torso[b] = TorsoInfluence(b);
            for (int i = 0; i < rig.GetChildCount(); i++)
                if (rig.GetChild(i) is MeshInstance3D mesh) BindMesh(mesh, torso, used);
            var bones = new List<int>();
            for (int b = 0; b < used.Length; b++) if (used[b]) bones.Add(b);
            _used = bones.ToArray();
        }

        internal static GodotNpcTorsoContact Bind(Skeleton3D rig) =>
            rig == null || !GodotObject.IsInstanceValid(rig) ? null : new GodotNpcTorsoContact(rig);

        // The boss and rim can meet different parts of the curved torso. Find the first surface
        // under the full shield footprint from the attacking side, using one skin update per patch.
        internal float ShieldClearance(Transform3D plate, GodotNpcShieldSurface face)
        {
            foreach (int b in _used) _pose[b] = _rig.GetBoneGlobalPose(b);
            float clearance = PlateClearance(_clothing, plate, face);
            if (!float.IsFinite(clearance)) clearance = PlateClearance(_body, plate, face);
            return float.IsFinite(clearance) ? Mathf.Clamp(clearance, 0f, 0.25f) : 0f;
        }

        private float PlateClearance(List<Patch> patches, Transform3D plate, GodotNpcShieldSurface face)
        {
            float depth = float.NegativeInfinity;
            var toPlate = plate.AffineInverse() * _rig.GlobalTransform;
            foreach (var patch in patches)
            {
                if (!patch.Visible || !patch.Pose(_pose)) continue;
                depth = Mathf.Max(depth, patch.PlateDepth(toPlate, face));
            }
            return depth * plate.Basis.Z.Length();
        }

        internal bool TryResolve(Vector3 from, Vector3 simPoint, out Vector3 result)
        {
            result = simPoint;
            if (!GodotObject.IsInstanceValid(_rig) || !from.IsFinite() || !simPoint.IsFinite()) return false;
            var origin = _rig.ToLocal(from);
            var point = _rig.ToLocal(simPoint);
            if (origin.IsEqualApprox(point)) return false;
            foreach (int b in _used) _pose[b] = _rig.GetBoneGlobalPose(b);
            if (Resolve(_clothing, origin, point, out var local) || Resolve(_body, origin, point, out local))
            {
                result = _rig.ToGlobal(local);
                return true;
            }
            return false;
        }

        // Use the patches posed by the preceding contact query to keep an approaching blade outside the chest.
        internal float FrontOffset(Vector3 point, Vector3 inward)
        {
            var localPoint = _rig.ToLocal(point);
            var localAxis = _rig.GlobalBasis.Transposed() * inward;
            float front = Project(_clothing);
            if (!float.IsFinite(front)) front = Project(_body);
            return float.IsFinite(front) ? Mathf.Max(0f, localPoint.Dot(localAxis) - front) : 0f;

            float Project(List<Patch> patches)
            {
                float nearest = float.PositiveInfinity;
                foreach (var patch in patches)
                    if (patch.Visible && patch.Drawn) nearest = Mathf.Min(nearest, patch.FrontProjection(localAxis));
                return nearest;
            }
        }

        private bool Resolve(List<Patch> patches, Vector3 from, Vector3 point, out Vector3 result)
        {
            result = default;
            var direction = (point - from).Normalized();
            var query = new Query();
            foreach (var patch in patches)
            {
                if (!patch.Visible) continue;
                if (!patch.Pose(_pose)) continue;
                patch.Trace(from, direction, point, ref query, true);
            }
            if (float.IsFinite(query.Entry)) { result = from + direction * query.Entry; return true; }
            if (!float.IsFinite(query.Nearest)) return false;
            // For a line that misses the posed torso, keep the nearest patch and expose its incoming surface.
            var aim = query.Candidate;
            direction = (aim - from).Normalized();
            foreach (var patch in patches)
                if (patch.Visible && patch.Drawn) patch.Trace(from, direction, aim, ref query, false);
            result = float.IsFinite(query.Entry) ? from + direction * query.Entry : aim;
            return true;
        }

        private bool TorsoInfluence(int bone)
        {
            for (int b = bone; b >= 0; b = _rig.GetBoneParent(b))
            {
                var name = GodotCharacterRigPool.CanonicalizeUmaBoneName(_rig.GetBoneName(b));
                if (name is "LeftArm" or "RightArm" or "LeftUpLeg" or "RightUpLeg" or "Neck" or "Head") return false;
                if (name is "Hips" or "LowerBack" or "Spine" or "Spine1" or "Spine2" or "Chest" or "UpperChest"
                    or "LeftShoulder" or "RightShoulder") return true;
            }
            return false;
        }

        private void BindMesh(MeshInstance3D instance, bool[] torso, bool[] used)
        {
            if (instance.Mesh is not ArrayMesh mesh || instance.Skin is not Skin skin) return;
            var name = instance.Name.ToString();
            bool garment = name.StartsWith("G_", StringComparison.OrdinalIgnoreCase);
            if (garment && !name.StartsWith("G_Chest_", StringComparison.OrdinalIgnoreCase)
                && !name.StartsWith("G_Torso_", StringComparison.OrdinalIgnoreCase)
                && !name.StartsWith("G_Body_", StringComparison.OrdinalIgnoreCase)) return;
            var patches = garment ? _clothing : _body;
            var binds = new Bindings(_rig, skin, torso);
            for (int s = 0; s < mesh.GetSurfaceCount(); s++)
            {
                if (mesh.SurfaceGetPrimitiveType(s) != Mesh.PrimitiveType.Triangles) continue;
                var patch = Patch.Create(instance, s, binds, used, garment);
                if (patch != null) patches.Add(patch);
            }
        }

        private struct Query
        {
            internal float Entry = float.PositiveInfinity, Nearest = float.PositiveInfinity;
            internal Vector3 Candidate;
            public Query() { }
        }

        private sealed class Bindings
        {
            internal readonly int[] Bones;
            internal readonly bool[] Torso;
            internal readonly bool[] Collar;
            internal readonly Transform3D[] InverseBind;
            internal Bindings(Skeleton3D rig, Skin skin, bool[] torso)
            {
                int count = skin.GetBindCount();
                Bones = new int[count]; Torso = new bool[count]; Collar = new bool[count]; InverseBind = new Transform3D[count];
                int neck = rig.FindBone("Neck"), head = rig.FindBone("Head");
                for (int i = 0; i < count; i++)
                {
                    var name = skin.GetBindName(i);
                    int bone = name.IsEmpty ? skin.GetBindBone(i) : rig.FindBone(name);
                    Bones[i] = (uint)bone < (uint)torso.Length ? bone : -1;
                    Torso[i] = Bones[i] >= 0 && torso[Bones[i]];
                    for (int b = Bones[i]; b >= 0; b = rig.GetBoneParent(b))
                        if (b == neck || b == head) { Collar[i] = true; break; }
                    InverseBind[i] = skin.GetBindPose(i);
                }
            }
        }

        private sealed class Patch
        {
            // All shipped chest surfaces fit in this bound, including the multi-panel SWAT vest.
            private const int TriangleBudget = 8192;
            private readonly MeshInstance3D _mesh;
            private readonly Vector3[] _rest, _posed;
            private readonly int[] _triangles, _joints, _slots;
            private readonly float[] _weights;
            private readonly int _stride;
            private readonly Bindings _bindings;
            private readonly Transform3D[] _matrices;
            private readonly int _surface;
            private int _hide;
            private Transform3D _toActor;
            private float _minY, _height, _centerZ, _thighMin, _bootY;
            internal bool Drawn => _hide >= 0;
            internal bool Visible => GodotObject.IsInstanceValid(_mesh) && _mesh.IsVisibleInTree();

            internal float FrontProjection(Vector3 inward)
            {
                float value = float.PositiveInfinity;
                foreach (var point in _posed)
                    if (DrawsPoint(point)) value = Mathf.Min(value, point.Dot(inward));
                return value;
            }

            internal float PlateDepth(Transform3D toPlate, GodotNpcShieldSurface face)
            {
                float depth = float.NegativeInfinity;
                foreach (var point in _posed)
                {
                    if (!DrawsPoint(point)) continue;
                    var local = toPlate * point;
                    depth = Mathf.Max(depth, face.FrontDepth(local) - local.Z);
                }
                return depth;
            }

            private Patch(MeshInstance3D mesh, int surface, Bindings bindings, List<int> vertices, List<int> triangles,
                Vector3[] source, int[] joints, float[] weights, int stride, bool[] used)
            {
                _mesh = mesh; _surface = surface; _bindings = bindings; _stride = stride; _triangles = triangles.ToArray();
                _rest = new Vector3[vertices.Count]; _posed = new Vector3[vertices.Count];
                _joints = new int[vertices.Count * stride]; _weights = new float[_joints.Length];
                _matrices = new Transform3D[bindings.Bones.Length];
                var slots = new HashSet<int>();
                for (int i = 0; i < vertices.Count; i++)
                {
                    _rest[i] = source[vertices[i]];
                    CopyWeights(i, vertices[i], joints, weights, used, slots);
                }
                _slots = new int[slots.Count]; slots.CopyTo(_slots);
            }

            private void CopyWeights(int vertex, int source, int[] joints, float[] weights, bool[] used, HashSet<int> slots)
            {
                float sum = 0f;
                for (int j = 0; j < _stride; j++)
                {
                    int k = source * _stride + j, slot = joints[k], index = vertex * _stride + j;
                    if (weights[k] <= 0f || (uint)slot >= (uint)_bindings.Bones.Length || _bindings.Bones[slot] < 0) continue;
                    _joints[index] = slot; _weights[index] = weights[k]; sum += weights[k];
                    used[_bindings.Bones[slot]] = true; slots.Add(slot);
                }
                if (sum <= 0f) return;
                for (int j = 0; j < _stride; j++) _weights[vertex * _stride + j] /= sum;
            }

            internal static Patch Create(MeshInstance3D instance, int surface, Bindings binds, bool[] used, bool garment)
            {
                using var arrays = instance.Mesh.SurfaceGetArrays(surface);
                var pos = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                if (pos.Length == 0 || arrays[(int)Mesh.ArrayType.Bones].VariantType == Variant.Type.Nil) return null;
                var joints = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
                var weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
                int stride = joints.Length / pos.Length;
                if (stride is not (4 or 8) || pos.Length * stride != joints.Length || weights.Length != joints.Length) return null;
                var indexBuffer = arrays[(int)Mesh.ArrayType.Index];
                var idx = indexBuffer.VariantType == Variant.Type.Nil ? Array.Empty<int>() : indexBuffer.AsInt32Array();
                var selected = SelectTriangles(pos.Length, idx, joints, weights, binds, stride);
                if (selected.Count == 0) return null;
                var vertices = new List<int>(); var triangles = new List<int>();
                var welded = new Dictionary<Vector3, int>();
                int step = (selected.Count + TriangleBudget - 1) / TriangleBudget;
                for (int i = 0; i < selected.Count; i += step)
                {
                    int first = selected[i];
                    for (int j = 0; j < 3; j++) Add(idx.Length > 0 ? idx[first + j] : first + j);
                }
                if (garment) AddCollarVertices(vertices, welded, pos, joints, weights, stride, binds.Collar);
                return new Patch(instance, surface, binds, vertices, triangles, pos, joints, weights, stride, used);

                void Add(int source)
                {
                    if (!welded.TryGetValue(pos[source], out var id) || !SameWeights(source, vertices[id], joints, weights, stride))
                    { id = vertices.Count; vertices.Add(source); welded[pos[source]] = id; }
                    triangles.Add(id);
                }
            }

            // A coat collar can be weighted to the jaw. Include it in plate clearance while keeping
            // the original torso triangles for projectiles and spear traces.
            private static void AddCollarVertices(List<int> vertices, Dictionary<Vector3, int> welded, Vector3[] pos,
                int[] joints, float[] weights, int stride, bool[] collar)
            {
                for (int i = 0; i < pos.Length; i++)
                {
                    if (welded.ContainsKey(pos[i])) continue;
                    if (!InfluencedBy(i, joints, weights, stride, collar)) continue;
                    welded.Add(pos[i], vertices.Count);
                    vertices.Add(i);
                }
            }

            private static bool InfluencedBy(int vertex, int[] joints, float[] weights, int stride, bool[] group)
            {
                float weight = 0f;
                int start = vertex * stride;
                for (int i = start; i < start + stride; i++)
                    if ((uint)joints[i] < (uint)group.Length && group[joints[i]]) weight += weights[i];
                return weight >= 0.45f;
            }

            private static bool SameWeights(int a, int b, int[] joints, float[] weights, int stride)
            {
                for (int j = 0; j < stride; j++)
                    if (joints[a * stride + j] != joints[b * stride + j] || weights[a * stride + j] != weights[b * stride + j]) return false;
                return true;
            }

            private static List<int> SelectTriangles(int count, int[] idx, int[] joints, float[] weights, Bindings binds, int stride)
            {
                var trunk = new bool[count];
                for (int i = 0; i < count; i++)
                    trunk[i] = InfluencedBy(i, joints, weights, stride, binds.Torso);
                var result = new List<int>();
                int length = idx.Length > 0 ? idx.Length : count;
                for (int i = 0; i + 2 < length; i += 3)
                {
                    bool a = InTrunk(i), b = InTrunk(i + 1), c = InTrunk(i + 2);
                    if ((a && b) || (c && (a || b))) result.Add(i);
                }
                return result;
                bool InTrunk(int i) => trunk[idx.Length > 0 ? idx[i] : i];
            }

            internal bool Pose(Transform3D[] poses)
            {
                RefreshVisibility();
                if (!Drawn) return false;
                foreach (int i in _slots) _matrices[i] = poses[_bindings.Bones[i]] * _bindings.InverseBind[i];
                for (int i = 0; i < _posed.Length; i++)
                {
                    var point = Vector3.Zero;
                    for (int j = i * _stride; j < (i + 1) * _stride; j++)
                        if (_weights[j] > 0f) point += (_matrices[_joints[j]] * _rest[i]) * _weights[j];
                    _posed[i] = point;
                }
                return true;
            }

            private void RefreshVisibility()
            {
                _hide = 0;
                var material = _mesh.GetActiveMaterial(_surface);
                if (material is BaseMaterial3D standard && standard.Transparency != BaseMaterial3D.TransparencyEnum.Disabled
                    && standard.AlbedoColor.A <= 0.001f) { _hide = -1; return; }
                if (material is not ShaderMaterial shader || shader.Shader?.ResourcePath is not
                    ("res://shaders/character_skin_uma.gdshader" or "res://shaders/character_skin_aaa.gdshader")) return;
                _hide = shader.GetShaderParameter("body_hide_mask").AsInt32();
                if (_hide <= 0) return;
                _toActor = shader.GetShaderParameter("mesh_to_actor").AsTransform3D() * _mesh.Transform.AffineInverse();
                _minY = shader.GetShaderParameter("body_min_y").AsSingle();
                _height = Mathf.Max(0.0001f, shader.GetShaderParameter("body_height").AsSingle());
                _centerZ = shader.GetShaderParameter("torso_center_z").AsSingle();
                _thighMin = shader.GetShaderParameter("thigh_min_hy").AsSingle();
                _bootY = shader.GetShaderParameter("boot_hide_y").AsSingle();
            }

            private bool DrawsPoint(Vector3 posed)
            {
                if (_hide == 0) return true;
                var p = _toActor * posed;
                float height = Mathf.Clamp((p.Y - _minY) / _height, 0f, 1f);
                // The shared wardrobe evaluator conservatively excludes covered boundaries on both skin shaders.
                return !GodotCharacterRigPool.WouldHideActorPoint((UmaHideZone)_hide, p.X, height, p.Z, _centerZ, _thighMin, _bootY);
            }

            internal void Trace(Vector3 origin, Vector3 direction, Vector3 target, ref Query query, bool findNearest)
            {
                for (int i = 0; i < _triangles.Length; i += 3)
                {
                    var a = _posed[_triangles[i]]; var b = _posed[_triangles[i + 1]]; var c = _posed[_triangles[i + 2]];
                    if ((b - a).Cross(c - a).LengthSquared() <= 0.000000000001f) continue;
                    if (Entry(origin, direction, a, b, c, out float distance) && distance < query.Entry
                        && DrawsPoint(origin + direction * distance)) query.Entry = distance;
                    if (!findNearest) continue;
                    var center = (a + b + c) / 3f;
                    var delta = center - target;
                    float along = direction.Dot(delta);
                    float score = delta.Slide(direction).LengthSquared() + 0.20f * along * along;
                    if (score < query.Nearest && DrawsPoint(center)) { query.Nearest = score; query.Candidate = center; }
                }
            }

            private static bool Entry(Vector3 origin, Vector3 dir, Vector3 a, Vector3 b, Vector3 c, out float distance)
            {
                distance = 0f;
                var ab = b - a; var ac = c - a; var p = dir.Cross(ac); float det = ab.Dot(p);
                if (Mathf.Abs(det) < 0.000001f) return false;
                var offset = origin - a; float u = offset.Dot(p) / det;
                if (u < -0.00001f || u > 1.00001f) return false;
                var q = offset.Cross(ab); float v = dir.Dot(q) / det;
                if (v < -0.00001f || u + v > 1.00001f) return false;
                distance = ac.Dot(q) / det;
                return distance >= 0f;
            }
        }
    }
}
