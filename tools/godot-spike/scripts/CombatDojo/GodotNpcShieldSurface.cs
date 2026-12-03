// Samples the two physical surfaces beneath a projected tip on the shipped shield mesh.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class GodotNpcShieldSurface
    {
        private readonly Vector3[] _faces;
        private const int Grid = 32;
        private float[] _front;
        private Vector2 _min, _max, _cell;
        internal Vector2 HalfSize
        {
            get { if (_front == null) BakeFront(); return (_max - _min) * 0.5f; }
        }
        internal GodotNpcShieldSurface(Vector3[] faces) => _faces = faces;

        internal float FrontDepth(Vector3 point)
        {
            if (_front == null) BakeFront();
            var xy = new Vector2(point.X, point.Y);
            if (xy.X < _min.X || xy.X > _max.X || xy.Y < _min.Y || xy.Y > _max.Y)
                return float.NegativeInfinity;
            var uv = (xy - _min) / _cell;
            int x = Mathf.Clamp(Mathf.FloorToInt(uv.X), 0, Grid - 1);
            int y = Mathf.Clamp(Mathf.FloorToInt(uv.Y), 0, Grid - 1);
            int i = y * (Grid + 1) + x;
            var low = Mathf.Lerp(_front[i], _front[i + 1], uv.X - x);
            var high = Mathf.Lerp(_front[i + Grid + 1], _front[i + Grid + 2], uv.X - x);
            var depth = Mathf.Lerp(low, high, uv.Y - y);
            return float.IsFinite(depth) ? depth : SampleFace(xy);
        }

        private void BakeFront()
        {
            _min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            _max = -_min;
            foreach (var vertex in _faces)
            {
                var xy = new Vector2(vertex.X, vertex.Y);
                _min = _min.Min(xy);
                _max = _max.Max(xy);
            }
            _cell = (_max - _min) / Grid;
            _front = new float[(Grid + 1) * (Grid + 1)];
            for (int y = 0; y <= Grid; y++)
                for (int x = 0; x <= Grid; x++)
                    _front[y * (Grid + 1) + x] = SampleFace(_min + new Vector2(x, y) * _cell);
        }

        private float SampleFace(Vector2 xy) =>
            TryLimitTip(new Vector3(xy.X, xy.Y, -1f), 1f, out var hit) ? hit.Z : float.NegativeInfinity;

        internal bool TryLimitTip(Vector3 tip, float side, out Vector3 near)
        {
            float low = float.PositiveInfinity, high = float.NegativeInfinity;
            for (int i = 0; i + 2 < _faces.Length; i += 3)
            {
                var a = _faces[i]; var ab = _faces[i + 1] - a; var ac = _faces[i + 2] - a;
                float det = ab.X * ac.Y - ab.Y * ac.X;
                if (MathF.Abs(det) < 0.0000001f) continue;
                var delta = tip - a;
                float u = (delta.X * ac.Y - delta.Y * ac.X) / det;
                float v = (ab.X * delta.Y - ab.Y * delta.X) / det;
                if (u < -0.00001f || v < -0.00001f || u + v > 1.00001f) continue;
                float depth = (a.Z + u * ab.Z + v * ac.Z) * side;
                low = Mathf.Min(low, depth); high = Mathf.Max(high, depth);
            }
            near = tip;
            if (!float.IsFinite(low) || tip.Z * side >= low - 0.0015f) return false;
            near.Z = high * side;
            return true;
        }

        internal static Vector3 SpearTip(Mesh mesh, Vector3 boxTip, int axis, float towardGrip)
        {
            if (mesh.GetSurfaceCount() < 2) return boxTip;
            var vertices = mesh.SurfaceGetArrays(1)[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var sum = Vector3.Zero; int count = 0;
            foreach (var vertex in vertices)
            {
                if ((vertex[axis] - boxTip[axis]) * towardGrip > 0.00005f) continue;
                sum += vertex; count++;
            }
            return count > 0 ? sum / count : boxTip;
        }
    }
}
