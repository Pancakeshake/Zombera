// GodotFireThrowAndFoamVfx.cs — Milestone G33 (Lane A18):
// Zero-GC pooled 3D Molotov parabolic flame trail + impact ignition burst ring, and pressurized
// white-mist fire-extinguisher spray cone (3 MultiMesh batches, CastShadow=Off, .SrgbToLinear()).

using System;
using Godot;

namespace Zombera.GodotSpike.Fire
{
    public sealed class GodotFireThrowAndFoamVfx
    {
        private const int MaxTrailInstances = 128;
        private const int MaxBurstInstances = 112;
        private const int MaxFoamInstances = 112;
        private const int MaxImpactBursts = 4;
        private const float MolotovGravity = -14.5f;

        private static readonly Color WickCoreYellow = new(1.00f, 0.92f, 0.42f, 0.95f);
        private static readonly Color TrailMidOrange = new(0.98f, 0.46f, 0.10f, 0.84f);
        private static readonly Color TrailEndCrimson = new(0.84f, 0.14f, 0.06f, 0.25f);
        private static readonly Color ArcGuideGold = new(0.98f, 0.72f, 0.24f, 0.34f);
        private static readonly Color FoamNozzleWhite = new(0.94f, 0.98f, 1.00f, 0.84f);
        private static readonly Color FoamCloudMist = new(0.86f, 0.93f, 0.98f, 0.28f);

        private struct MolotovImpactBurst
        {
            public bool Active;
            public Vector3 Center;
            public float Radius;
            public float AgeSec;
            public float DurationSec;
        }

        private readonly MolotovImpactBurst[] _bursts = new MolotovImpactBurst[MaxImpactBursts];
        private Node3D _root;
        private MultiMesh _trailMm, _burstMm, _foamMm;
        private MultiMeshInstance3D _trailNode, _burstNode, _foamNode;
        private int _burstCursor;

        public int ActiveTrailInstances => _trailMm?.VisibleInstanceCount ?? 0;
        public int ActiveBurstInstances => _burstMm?.VisibleInstanceCount ?? 0;
        public int ActiveFoamInstances => _foamMm?.VisibleInstanceCount ?? 0;
        public int TotalImpactBursts { get; private set; }
        public bool AllShadowless =>
            IsOff(_trailNode) && IsOff(_burstNode) && IsOff(_foamNode);

        public void Initialize(Node3D parent)
        {
            if (parent == null || _root != null) return;
            _root = new Node3D { Name = "FireThrowAndFoamVfxRoot" };
            parent.AddChild(_root);

            var additiveMat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            };
            var foamMat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            };

            (_trailNode, _trailMm) = CreateBatch("MolotovParabolicTrailBatch", MaxTrailInstances,
                new SphereMesh { Radius = 0.14f, Height = 0.28f, RadialSegments = 6, Rings = 4 }, additiveMat);
            (_burstNode, _burstMm) = CreateBatch("MolotovImpactBurstRingBatch", MaxBurstInstances,
                new CylinderMesh { TopRadius = 0.08f, BottomRadius = 0.34f, Height = 0.85f, RadialSegments = 6, Rings = 1 }, additiveMat);
            (_foamNode, _foamMm) = CreateBatch("ExtinguisherMistSprayBatch", MaxFoamInstances,
                new SphereMesh { Radius = 0.28f, Height = 0.56f, RadialSegments = 7, Rings = 4 }, foamMat);
        }

        public void TriggerMolotovImpactBurst(Vector3 center, float impactRadius)
        {
            var idx = _burstCursor;
            _burstCursor = (_burstCursor + 1) % MaxImpactBursts;
            _bursts[idx] = new MolotovImpactBurst
            {
                Active = true,
                Center = center,
                Radius = Math.Clamp(impactRadius, 2.0f, 6.5f),
                AgeSec = 0f,
                DurationSec = 0.85f
            };
            TotalImpactBursts++;
        }

        public void Sync(float dt, float clockSec, ActiveMolotov[] molotovs, in SuppressionStreamState suppression)
        {
            if (_root == null) return;
            SyncMolotovParabolicTrails(clockSec, molotovs);
            SyncImpactBurstRings(dt, clockSec);
            SyncExtinguisherMistCone(clockSec, in suppression);
        }

        public void Clear()
        {
            Array.Clear(_bursts, 0, MaxImpactBursts);
            if (_trailMm != null) _trailMm.VisibleInstanceCount = 0;
            if (_burstMm != null) _burstMm.VisibleInstanceCount = 0;
            if (_foamMm != null) _foamMm.VisibleInstanceCount = 0;
        }

        public void Dispose()
        {
            if (_root != null && GodotObject.IsInstanceValid(_root)) _root.QueueFree();
            _root = null;
            _trailNode = _burstNode = _foamNode = null;
            _trailMm = _burstMm = _foamMm = null;
        }

        private void SyncMolotovParabolicTrails(float clockSec, ActiveMolotov[] molotovs)
        {
            var idx = 0;
            if (molotovs != null)
            {
                for (var i = 0; i < molotovs.Length; i++)
                {
                    var m = molotovs[i];
                    if (m == null || !m.Active) continue;
                    EmitBottleWickAndParabola(ref idx, m, clockSec);
                }
            }
            _trailMm.VisibleInstanceCount = idx;
        }

        private void EmitBottleWickAndParabola(ref int idx, ActiveMolotov m, float clockSec)
        {
            // Bright burning rag wick at bottle position
            var wickPulse = 0.85f + 0.30f * MathF.Sin(clockSec * 19f + m.Id);
            WriteTrail(ref idx, m.Position + new Vector3(0f, 0.16f, 0f), 0.95f * wickPulse, WickCoreYellow);

            // Reconstruct initial throw velocity from Origin -> Target over TotalDuration
            var dur = MathF.Max(0.2f, m.TotalDuration);
            var disp = m.Target - m.Origin;
            var v0 = new Vector3(disp.X / dur, (disp.Y - 0.5f * MolotovGravity * dur * dur) / dur, disp.Z / dur);

            // 12 fiery ember/flame beads trailing behind bottle along exact throw parabola
            const int trailBeads = 12;
            for (var k = 1; k <= trailBeads && idx < MaxTrailInstances; k++)
            {
                var frac = k / (float)trailBeads;
                var tSample = MathF.Max(0f, m.FlightTime - frac * 0.34f);
                var p = EvalParabola(m.Origin, v0, tSample);
                var jitter = new Vector3(
                    MathF.Sin(clockSec * 14f + k * 2.1f) * 0.08f * frac,
                    0.06f * frac,
                    MathF.Cos(clockSec * 12f + k * 1.7f) * 0.08f * frac);
                var col = frac < 0.45f
                    ? WickCoreYellow.Lerp(TrailMidOrange, frac / 0.45f)
                    : TrailMidOrange.Lerp(TrailEndCrimson, (frac - 0.45f) / 0.55f);
                col.A *= 1f - frac * 0.72f;
                WriteTrail(ref idx, p + jitter, (1.05f - frac * 0.62f), col);
            }

            // 10 subtle golden parabolic throw-arc ticks ahead of bottle toward landing zone
            const int guideTicks = 10;
            for (var g = 1; g <= guideTicks && idx < MaxTrailInstances; g++)
            {
                var tAhead = Mathf.Lerp(m.FlightTime, dur, g / (float)(guideTicks + 1));
                var p = EvalParabola(m.Origin, v0, tAhead);
                WriteTrail(ref idx, p, 0.36f, ArcGuideGold);
            }
        }

        private void SyncImpactBurstRings(float dt, float clockSec)
        {
            var idx = 0;
            for (var b = 0; b < MaxImpactBursts; b++)
            {
                if (!_bursts[b].Active) continue;
                _bursts[b].AgeSec += dt;
                if (_bursts[b].AgeSec >= _bursts[b].DurationSec) { _bursts[b].Active = false; continue; }

                var prog = Math.Clamp(_bursts[b].AgeSec / _bursts[b].DurationSec, 0f, 1f);
                var eased = 1f - MathF.Pow(1f - prog, 2.4f);
                var ringR = MathF.Max(0.35f, _bursts[b].Radius * (0.18f + 0.96f * eased));
                var fade = Math.Clamp(1f - prog * prog, 0f, 1f);
                const int spokes = 22;

                for (var s = 0; s < spokes && idx < MaxBurstInstances; s++)
                {
                    var ang = (Mathf.Tau * s / spokes) + b * 0.4f;
                    var pos = _bursts[b].Center + new Vector3(MathF.Cos(ang) * ringR, 0.28f + MathF.Sin(prog * MathF.PI) * 0.65f, MathF.Sin(ang) * ringR);
                    var tilt = new Basis(Vector3.Up, -ang) * new Basis(Vector3.Forward, 0.35f + prog * 0.45f);
                    var sc = new Vector3(0.75f + (1f - prog) * 0.85f, (0.55f + (1f - prog) * 1.45f) * (0.85f + 0.25f * MathF.Sin(clockSec * 16f + s)), 0.75f + (1f - prog) * 0.85f);
                    var col = prog < 0.35f ? WickCoreYellow.Lerp(TrailMidOrange, prog / 0.35f) : TrailMidOrange.Lerp(TrailEndCrimson, (prog - 0.35f) / 0.65f);
                    col.A = fade * 0.92f;
                    _burstMm.SetInstanceTransform(idx, new Transform3D(tilt * Basis.FromScale(sc), pos));
                    _burstMm.SetInstanceColor(idx, col.SrgbToLinear());
                    idx++;
                }
            }
            _burstMm.VisibleInstanceCount = idx;
        }

        private void SyncExtinguisherMistCone(float clockSec, in SuppressionStreamState sup)
        {
            if (!sup.Active || sup.RemainingSec <= 0f)
            {
                _foamMm.VisibleInstanceCount = 0;
                return;
            }

            var fwd = sup.Forward.LengthSquared() > 1e-4f ? sup.Forward.Normalized() : Vector3.Forward;
            var right = (MathF.Abs(fwd.Y) < 0.92f ? Vector3.Up : Vector3.Right).Cross(fwd).Normalized();
            var up = right.Cross(fwd).Normalized();
            var halfTan = MathF.Sqrt(MathF.Max(0.05f, 1f - sup.ConeCos * sup.ConeCos)) / MathF.Max(0.25f, sup.ConeCos);
            var maxSpread = Math.Clamp(halfTan * 0.58f, 0.16f, 0.52f);

            const int mistCount = 64;
            var idx = 0;
            for (var i = 0; i < mistCount && idx < MaxFoamInstances; i++)
            {
                var cycle = (clockSec * 2.85f + (i / (float)mistCount)) % 1f;
                var dist = 0.35f + cycle * sup.RangeMeters;
                var swirl = i * 2.39996f + clockSec * 5.2f;
                var radialFrac = 0.22f + ((i % 7) / 7f) * 0.78f;
                var r = dist * maxSpread * radialFrac;
                var pos = sup.Origin + fwd * dist + right * (MathF.Cos(swirl) * r) + up * (MathF.Sin(swirl) * r * 0.72f - cycle * cycle * 0.35f);

                var sc = (0.34f + cycle * 1.65f) * (0.82f + (i % 3) * 0.14f);
                var col = FoamNozzleWhite.Lerp(FoamCloudMist, cycle);
                col.A = Math.Clamp(MathF.Sin(Math.Clamp(cycle * 1.15f, 0f, 1f) * MathF.PI) * 0.74f, 0.08f, 0.85f);
                _foamMm.SetInstanceTransform(idx, new Transform3D(Basis.FromScale(new Vector3(sc, sc * 0.82f, sc)), pos));
                _foamMm.SetInstanceColor(idx, col.SrgbToLinear());
                idx++;
            }
            _foamMm.VisibleInstanceCount = idx;
        }

        private void WriteTrail(ref int idx, Vector3 pos, float scale, Color col)
        {
            if (idx >= MaxTrailInstances) return;
            _trailMm.SetInstanceTransform(idx, new Transform3D(Basis.FromScale(Vector3.One * scale), pos));
            _trailMm.SetInstanceColor(idx, col.SrgbToLinear());
            idx++;
        }

        private static Vector3 EvalParabola(Vector3 origin, Vector3 v0, float t) =>
            new(origin.X + v0.X * t, origin.Y + v0.Y * t + 0.5f * MolotovGravity * t * t, origin.Z + v0.Z * t);

        private (MultiMeshInstance3D, MultiMesh) CreateBatch(string name, int capacity, Mesh mesh, Material mat)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = capacity, VisibleInstanceCount = 0, Mesh = mesh };
            var mmi = new MultiMeshInstance3D { Name = name, Multimesh = mm, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            _root.AddChild(mmi);
            return (mmi, mm);
        }

        private static bool IsOff(MultiMeshInstance3D node) =>
            node == null || node.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off;
    }
}
