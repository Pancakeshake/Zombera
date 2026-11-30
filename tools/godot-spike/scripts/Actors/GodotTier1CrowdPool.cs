// GodotTier1CrowdPool.cs — Batched MultiMeshInstance3D crowd renderer for > 45 m actors
// (up to 512 zombies including 260+ stress horde, 160 civilians, 24 squad) using real dressed
// humanoid ArrayMeshes (zero CapsuleMesh!), pre-allocated flat float[] buffers uploaded in ONE
// RenderingServer.MultimeshSetBuffer call per pool (zero per-frame GC), and idle pool hiding.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GodotTier1CrowdPool
    {
        private const int MaxTier1Peds = 160;
        private const int MaxTier1Zombies = 512;
        private const int MaxTier1Squad = 24;
        private const int FloatsPerInstance = 16; // 12 row-major Transform3D + 4 RGBA Color
        private const float CrowdCullRangeM = 420f;

        private sealed class CrowdBatch
        {
            public MultiMesh MultiMesh;
            public MultiMeshInstance3D Instance;
            public Rid Rid;
            public float[] Buffer;
        }

        private CrowdBatch _pedBatch;
        private CrowdBatch _squadBatch;
        private CrowdBatch _zombieBatch;
        private float _humanBottomY;
        private float _zombieBottomY;

        public int ActiveCount { get; private set; }

        public void Initialize(
            Node3D parent,
            Node3D maleSourceScene,
            ZomberaAssetPaths paths,
            ShaderMaterial humanMat,
            ShaderMaterial squadMat,
            ShaderMaterial zombieMat)
        {
            ArrayMesh humanMesh, zombieMesh;
            if (maleSourceScene != null)
            {
                humanMesh = GodotGlbMeshExtractor.ExtractStaticHumanoidMeshFromScene(maleSourceScene, 1, out _humanBottomY, out _, out _);
                zombieMesh = GodotGlbMeshExtractor.ExtractStaticHumanoidMeshFromScene(maleSourceScene, 2, out _zombieBottomY, out _, out _);
            }
            else
            {
                var charPath = !string.IsNullOrEmpty(paths?.PlayerGlbPath) ? paths.PlayerGlbPath : paths?.FemaleGlbPath;
                humanMesh = GodotGlbMeshExtractor.ExtractStaticHumanoidMesh(charPath, 1, out _humanBottomY, out _, out _);
                zombieMesh = GodotGlbMeshExtractor.ExtractStaticHumanoidMesh(charPath, 2, out _zombieBottomY, out _, out _);
            }

            if (humanMesh == null) humanMesh = BuildFallbackBoxHumanoid(out _humanBottomY);
            if (zombieMesh == null) zombieMesh = humanMesh;

            _pedBatch = CreateBatch(parent, "Tier1Civilians", MaxTier1Peds, humanMesh, humanMat);
            _squadBatch = CreateBatch(parent, "Tier1Squad", MaxTier1Squad, humanMesh, squadMat);
            _zombieBatch = CreateBatch(parent, "Tier1Zombies", MaxTier1Zombies, zombieMesh, zombieMat);
        }

        public void SyncAll(
            GameSimFrame frame,
            HashSet<int> tier0ActiveKeys,
            int roleSquad,
            int rolePed,
            int roleZombie,
            WorldTerrainSampler terrain,
            float timeSec,
            int extraStressZombies)
        {
            var pedCount = WritePeds(frame.Pedestrians, tier0ActiveKeys, rolePed, terrain, timeSec);
            var squadCount = WriteSquad(frame.Squad, tier0ActiveKeys, roleSquad, terrain, timeSec);
            var zombieCount = WriteZombies(
                frame.Zombies, tier0ActiveKeys, roleZombie,
                frame.FocusX, frame.FocusZ, terrain, timeSec, extraStressZombies);
            ActiveCount = pedCount + squadCount + zombieCount;
        }

        public static ArrayMesh BuildFallbackBoxHumanoid(out float bottomY)
        {
            bottomY = 0f;
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            st.AppendFrom(
                new BoxMesh { Size = new Vector3(0.42f, 1.72f, 0.28f) },
                0,
                new Transform3D(Basis.Identity, new Vector3(0f, 0.86f, 0f)));
            return st.Commit();
        }

        private int WritePeds(
            List<WorldSimPedDto> peds, HashSet<int> excluded, int rolePed,
            WorldTerrainSampler terrain, float timeSec)
        {
            var buf = _pedBatch.Buffer;
            var outIdx = 0;
            var count = peds?.Count ?? 0;
            for (var i = 0; i < count && outIdx < MaxTier1Peds; i++)
            {
                var p = peds[i];
                if (excluded.Contains(PackKey(rolePed, p.Id))) continue;
                var col = p.Fleeing ? new Color(0.95f, 0.78f, 0.42f) : PickCivilianTint(p.Id);
                WriteInstance(buf, outIdx++, p.X, p.Y, p.Z, -p.Yaw, p.Speed, p.Id, _humanBottomY, terrain, timeSec, col);
            }
            FlushBatch(_pedBatch, outIdx);
            return outIdx;
        }

        private int WriteSquad(
            List<GameSimSquadDto> squad, HashSet<int> excluded, int roleSquad,
            WorldTerrainSampler terrain, float timeSec)
        {
            var buf = _squadBatch.Buffer;
            var outIdx = 0;
            var count = squad?.Count ?? 0;
            var squadCol = new Color(0.38f, 0.78f, 0.98f);
            for (var i = 0; i < count && outIdx < MaxTier1Squad; i++)
            {
                var s = squad[i];
                if (excluded.Contains(PackKey(roleSquad, s.Id))) continue;
                WriteInstance(buf, outIdx++, s.X, s.Y, s.Z, -s.Yaw, s.Speed, s.Id, _humanBottomY, terrain, timeSec, squadCol);
            }
            FlushBatch(_squadBatch, outIdx);
            return outIdx;
        }

        private int WriteZombies(
            List<GameSimZombieDto> zombies, HashSet<int> excluded, int roleZombie,
            float focusX, float focusZ, WorldTerrainSampler terrain, float timeSec, int extraStressZombies)
        {
            var buf = _zombieBatch.Buffer;
            var outIdx = 0;
            var simCount = zombies?.Count ?? 0;
            var chaseCol = new Color(0.92f, 0.44f, 0.40f);
            var roamCol = new Color(0.68f, 0.78f, 0.62f);

            for (var i = 0; i < simCount && outIdx < MaxTier1Zombies; i++)
            {
                var z = zombies[i];
                if (excluded.Contains(PackKey(roleZombie, z.Id))) continue;
                var chasing = string.Equals(z.State, "chasing", StringComparison.OrdinalIgnoreCase);
                WriteInstance(buf, outIdx++, z.X, z.Y, z.Z, -z.Yaw, z.Speed, z.Id, _zombieBottomY, terrain, timeSec, chasing ? chaseCol : roamCol);
            }

            var extra = Math.Min(Math.Max(0, extraStressZombies), MaxTier1Zombies - outIdx);
            var stressRed = new Color(0.90f, 0.42f, 0.38f);
            var stressGrn = new Color(0.64f, 0.74f, 0.56f);
            for (var k = 0; k < extra; k++)
            {
                var angle = k * 0.24f + timeSec * (0.06f + (k % 5) * 0.015f);
                var radius = 16f + (k % 20) * 3.8f;
                var wx = focusX + MathF.Cos(angle) * radius;
                var wz = focusZ + MathF.Sin(angle) * radius;
                WriteInstance(buf, outIdx++, wx, 0f, wz, -angle, 2.6f, 10000 + k, _zombieBottomY, terrain, timeSec, (k & 3) == 0 ? stressRed : stressGrn);
            }

            FlushBatch(_zombieBatch, outIdx);
            return outIdx;
        }

        private static CrowdBatch CreateBatch(Node3D parent, string name, int capacity, Mesh mesh, ShaderMaterial mat)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                UseCustomData = false,
                InstanceCount = capacity,
                VisibleInstanceCount = 0,
                Mesh = mesh
            };
            var mmi = new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = mm,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                ExtraCullMargin = 0f,
                VisibilityRangeEnd = CrowdCullRangeM,
                Visible = false
            };
            if (mat != null) mmi.MaterialOverride = mat;
            parent.AddChild(mmi);

            return new CrowdBatch
            {
                MultiMesh = mm,
                Instance = mmi,
                Rid = mm.GetRid(),
                Buffer = new float[capacity * FloatsPerInstance]
            };
        }

        private static void FlushBatch(CrowdBatch batch, int activeCount)
        {
            if (activeCount > 0)
            {
                RenderingServer.MultimeshSetBuffer(batch.Rid, batch.Buffer);
                RenderingServer.MultimeshSetVisibleInstances(batch.Rid, activeCount);
                if (!batch.Instance.Visible) batch.Instance.Visible = true;
            }
            else if (batch.Instance.Visible)
            {
                RenderingServer.MultimeshSetVisibleInstances(batch.Rid, 0);
                batch.Instance.Visible = false;
            }
        }

        // Writes row-major 3x4 Transform3D (Ry(yaw) * Rz(swayZ) + origin) and 4 RGBA floats directly into flat buffer.
        private static void WriteInstance(
            float[] buf, int idx, float x, float fallbackY, float z, float yaw, float speed, int id,
            float bottomY, WorldTerrainSampler terrain, float timeSec, Color col)
        {
            var groundY = terrain != null ? terrain.Sample(x, z) : fallbackY;
            var moving = speed > 0.15f;
            var freq = moving ? Math.Clamp(speed * 2.2f, 4.2f, 9.5f) : 1.4f;
            var phase = timeSec * freq + (id & 63) * 0.618f;
            var bobY = moving ? MathF.Abs(MathF.Sin(phase)) * 0.055f : 0f;
            var swayZ = moving ? MathF.Sin(phase) * 0.045f : 0f;

            var cy = MathF.Cos(yaw); var sy = MathF.Sin(yaw);
            var cz = MathF.Cos(swayZ); var sz = MathF.Sin(swayZ);
            var o = idx * FloatsPerInstance;

            buf[o + 0] = cy * cz;  buf[o + 1] = -cy * sz; buf[o + 2] = sy;  buf[o + 3] = x;
            buf[o + 4] = sz;       buf[o + 5] = cz;       buf[o + 6] = 0f;  buf[o + 7] = groundY - bottomY + bobY;
            buf[o + 8] = -sy * cz; buf[o + 9] = sy * sz;  buf[o + 10] = cy; buf[o + 11] = z;
            buf[o + 12] = col.R;   buf[o + 13] = col.G;   buf[o + 14] = col.B; buf[o + 15] = col.A;
        }

        private static Color PickCivilianTint(int id) =>
            (Math.Abs(id) % 5) switch
            {
                0 => new Color(0.86f, 0.86f, 0.90f),
                1 => new Color(0.82f, 0.76f, 0.70f),
                2 => new Color(0.72f, 0.82f, 0.88f),
                3 => new Color(0.84f, 0.80f, 0.72f),
                _ => new Color(0.76f, 0.84f, 0.78f)
            };

        private static int PackKey(int role, int id) => (role << 24) | (id & 0x00FFFFFF);
    }
}
