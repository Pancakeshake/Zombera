// GodotWaypointBreadcrumbChevrons.cs — Lane A21 / G30 pooled 3D crimson directional ground
// breadcrumb chevrons leading from player/focus toward the active GPS waypoint.
// Strict compliance: CastShadow = Off, .SrgbToLinear() inline, zero new lights, zero per-frame GC,
// 100% idle-hidden when no waypoint is active or during menu / QA HideHud captures.

using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotWaypointBreadcrumbChevrons : Node3D
    {
        public const int MaxChevrons = 24;
        private const float SpacingM = 6.5f;
        private const float StartOffsetM = 5.0f;
        private const float EndClearanceM = 4.5f;

        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color CrimsonBase = new(0.85f, 0.17f, 0.23f, 0.62f);
        private static readonly Color CrimsonPulse = new(1.00f, 0.36f, 0.38f, 0.96f);

        private ZomberaMain _host;
        private WorldTerrainSampler _terrain;
        private MultiMesh _mm;
        private MultiMeshInstance3D _mmi;
        private float _animTime;
        private int _visibleCount;

        public int VisibleChevronCount => _visibleCount;

        public void Bind(ZomberaMain host, WorldTerrainSampler terrain)
        {
            Name = "G30WaypointBreadcrumbChevrons";
            _host = host;
            _terrain = terrain;
            if (_mm != null) return;

            var mesh = BuildGroundChevronMesh();
            _mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = MaxChevrons,
                VisibleInstanceCount = 0,
                Mesh = mesh
            };
            RenderingServer.MultimeshSetCustomAabb(_mm.GetRid(), WorldBoundsAabb);
            var mat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled
            };
            _mmi = new MultiMeshInstance3D
            {
                Name = "WaypointBreadcrumbsMM",
                Multimesh = _mm,
                CustomAabb = WorldBoundsAabb,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Visible = false
            };
            AddChild(_mmi);
        }

        public override void _Process(double delta)
        {
            if (_mm == null || _mmi == null || _host == null) return;
            var wp = _host.Waypoints;
            var pt = _host.Subsystems?.GameplaySystem as GodotPlaytestController;
            var hidden = wp == null || !wp.HasWaypoint || _host.HideHud || _host.IsQaHudHidden || pt?.IsMenuActive == true;
            if (hidden)
            {
                HideChevrons();
                return;
            }

            _animTime += Math.Clamp((float)delta, 0f, 0.1f);
            var fromXZ = ResolveOriginXZ();
            var toXZ = wp.WorldXZ;
            UpdateRouteChevrons(fromXZ, toXZ);
        }

        public bool RunHeadlessSelfCheck(Vector2 fromXZ, Vector2 toXZ)
        {
            if (_mm == null || _mmi == null) return false;
            UpdateRouteChevrons(fromXZ, toXZ);
            var shown = _visibleCount;
            HideChevrons();
            var cleared = _visibleCount;
            return shown >= 4 && cleared == 0;
        }

        private void UpdateRouteChevrons(Vector2 fromXZ, Vector2 toXZ)
        {
            var delta = toXZ - fromXZ;
            var totalDist = delta.Length();
            if (totalDist <= StartOffsetM + EndClearanceM)
            {
                HideChevrons();
                return;
            }

            var dir = delta / totalDist;
            var yaw = MathF.Atan2(dir.X, dir.Y);
            var usableDist = MathF.Min(totalDist - EndClearanceM, StartOffsetM + MaxChevrons * SpacingM);
            var count = Math.Clamp((int)MathF.Floor((usableDist - StartOffsetM) / SpacingM) + 1, 0, MaxChevrons);
            if (count <= 0) { HideChevrons(); return; }

            var waveHead = (_animTime * 4.5f) % (count + 3f);
            for (var i = 0; i < count; i++)
            {
                var dist = StartOffsetM + i * SpacingM;
                var pt = fromXZ + dir * dist;
                var y = SampleY(pt.X, pt.Y);
                var yAhead = SampleY(pt.X + dir.X * 1.0f, pt.Y + dir.Y * 1.0f);
                var slopePitch = Math.Clamp(-MathF.Atan2(yAhead - y, 1.0f), -0.45f, 0.45f);

                var distToWave = MathF.Abs(i - waveHead);
                var pulse = Math.Clamp(1f - distToWave * 0.45f, 0f, 1f);
                var edgeFade = Math.Clamp(1f - (i / (float)Math.Max(1, count)) * 0.45f, 0.35f, 1f);
                var scale = 0.88f + pulse * 0.24f;
                var col = CrimsonBase.Lerp(CrimsonPulse, pulse);
                col.A *= edgeFade;

                var basis = Basis.FromEuler(new Vector3(0f, yaw, 0f))
                    * Basis.FromEuler(new Vector3(slopePitch, 0f, 0f))
                    * Basis.FromScale(new Vector3(scale, 1f, scale));
                _mm.SetInstanceTransform(i, new Transform3D(basis, new Vector3(pt.X, y + 0.11f, pt.Y)));
                _mm.SetInstanceColor(i, col.SrgbToLinear());
            }

            _visibleCount = count;
            _mm.VisibleInstanceCount = count;
            _mmi.Visible = true;
        }

        private void HideChevrons()
        {
            if (_visibleCount == 0 && (_mmi == null || !_mmi.Visible)) return;
            _visibleCount = 0;
            if (_mm != null) _mm.VisibleInstanceCount = 0;
            if (_mmi != null) _mmi.Visible = false;
        }

        private Vector2 ResolveOriginXZ()
        {
            var pr = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            if (pr != null && GodotObject.IsInstanceValid(pr))
                return new Vector2(pr.GlobalPosition.X, pr.GlobalPosition.Z);
            var p = _host?.LastFrame?.Player;
            if (p != null) return new Vector2(p.X, p.Z);
            return _host?.CameraController?.TargetXZ ?? _host?.CityCenter ?? Vector2.Zero;
        }

        private float SampleY(float x, float z) => _terrain != null ? _terrain.Sample(x, z) : 0f;

        private static ArrayMesh BuildGroundChevronMesh()
        {
            // Sleek flat V-chevron pointing toward +Z (two crisp angled arms, 4 triangles, Y=0)
            var verts = new Vector3[]
            {
                new(0.00f, 0f,  0.58f), new(-0.56f, 0f, -0.26f), new(-0.34f, 0f, -0.44f),
                new(0.00f, 0f,  0.58f), new(-0.34f, 0f, -0.44f), new(0.00f,  0f,  0.14f),
                new(0.00f, 0f,  0.58f), new(0.00f,  0f,  0.14f), new(0.34f,  0f, -0.44f),
                new(0.00f, 0f,  0.58f), new(0.34f,  0f, -0.44f), new(0.56f,  0f, -0.26f)
            };
            var normals = new Vector3[verts.Length];
            for (var i = 0; i < normals.Length; i++) normals[i] = Vector3.Up;

            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts;
            arrays[(int)Mesh.ArrayType.Normal] = normals;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }
    }
}
