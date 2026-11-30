// GodotTier1CrowdPool.cs — Batched MultiMeshInstance3D crowd renderer for > 45 m actors
// (up to 512 zombies including 260+ night horde, 160 civilians, 24 squad) using real dressed
// humanoid ArrayMeshes (zero CapsuleMesh!), pre-allocated flat float[] buffers uploaded in ONE
// RenderingServer.MultimeshSetBuffer call per pool (zero per-frame GC), moonlit horde contrast,
// and automatic street-focused horde gathering around active focusXZ when >= 100 horde active.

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
        private const float HordeGatherRadiusSq = 28f * 28f;
        private const float GoldenAngleRad = 2.39996323f;
        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));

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

            // Moonlit-readable zombie crowd material: cool rim catchlight + subtle ambient floor lift
            // so 260 humanoid silhouettes read crisply at night without vanishing into dark ground.
            var moonlitZombieMat = CreateMoonlitZombieMaterial();

            _pedBatch = CreateBatch(parent, "Tier1Civilians", MaxTier1Peds, humanMesh, humanMat);
            _squadBatch = CreateBatch(parent, "Tier1Squad", MaxTier1Squad, humanMesh, squadMat);
            _zombieBatch = CreateBatch(parent, "Tier1Zombies", MaxTier1Zombies, zombieMesh, moonlitZombieMat);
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
                WriteInstance(buf, outIdx++, p.X, p.Y, p.Z, -p.Yaw, p.Speed, p.Id, 1f, _humanBottomY, terrain, timeSec, col);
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
                WriteInstance(buf, outIdx++, s.X, s.Y, s.Z, -s.Yaw, s.Speed, s.Id, 1f, _humanBottomY, terrain, timeSec, squadCol);
            }
            FlushBatch(_squadBatch, outIdx);
            return outIdx;
        }

        private int WriteZombies(
            List<GameSimZombieDto> zombies, HashSet<int> excluded, int roleZombie,
            float focusX, float focusZ, WorldTerrainSampler terrain, float timeSec, int extraStressZombies)
        {
            var buf = _zombieBatch.Buffer;
            var simCount = zombies?.Count ?? 0;
            var extra = Math.Min(Math.Max(0, extraStressZombies), MaxTier1Zombies);
            var totalTarget = Math.Min(MaxTier1Zombies, simCount + extra);

            var nearFocus = CountSimZombiesNear(zombies, focusX, focusZ);
            var gatherAroundFocus = totalTarget >= 100 && nearFocus < 40;
            if (gatherAroundFocus)
            {
                var count = WriteGatheredHorde(buf, totalTarget, focusX, focusZ, terrain, timeSec);
                FlushBatch(_zombieBatch, count);
                return count;
            }

            var outIdx = 0;
            for (var i = 0; i < simCount && outIdx < MaxTier1Zombies; i++)
            {
                var z = zombies[i];
                if (excluded.Contains(PackKey(roleZombie, z.Id))) continue;
                var chasing = string.Equals(z.State, "chasing", StringComparison.OrdinalIgnoreCase);
                var col = PickHordeZombieTint(z.Id, chasing);
                var scale = 0.94f + (Math.Abs(z.Id) % 7) * 0.022f;
                WriteInstance(buf, outIdx++, z.X, z.Y, z.Z, -z.Yaw, z.Speed, z.Id, scale, _zombieBottomY, terrain, timeSec, col);
            }

            var remExtra = Math.Min(Math.Max(0, extraStressZombies), MaxTier1Zombies - outIdx);
            for (var k = 0; k < remExtra; k++)
            {
                ComputeHordeSlot(k, Math.Max(1, remExtra), focusX, focusZ, timeSec, out var wx, out var wz, out var yaw);
                var col = PickHordeZombieTint(10000 + k, (k & 3) == 0);
                var scale = 0.94f + (k % 7) * 0.022f;
                WriteInstance(buf, outIdx++, wx, 0f, wz, yaw, 2.4f, 10000 + k, scale, _zombieBottomY, terrain, timeSec, col);
            }

            FlushBatch(_zombieBatch, outIdx);
            return outIdx;
        }

        private int WriteGatheredHorde(
            float[] buf, int count, float focusX, float focusZ, WorldTerrainSampler terrain, float timeSec)
        {
            var clamped = Math.Min(count, MaxTier1Zombies);
            for (var k = 0; k < clamped; k++)
            {
                ComputeHordeSlot(k, clamped, focusX, focusZ, timeSec, out var wx, out var wz, out var yaw);
                var chasing = (k % 5) == 0;
                var speed = chasing ? 3.1f : 1.75f + (k % 4) * 0.25f;
                var scale = 0.94f + (k % 7) * 0.024f;
                var col = PickHordeZombieTint(k, chasing);
                WriteInstance(buf, k, wx, 0f, wz, yaw, speed, 20000 + k, scale, _zombieBottomY, terrain, timeSec, col);
            }
            return clamped;
        }

        private static void ComputeHordeSlot(
            int k, int total, float focusX, float focusZ, float timeSec,
            out float wx, out float wz, out float yaw)
        {
            // Organic Fibonacci street-filling cluster (radius 2.5..24.0 m): clear near silhouettes + dense rear horde.
            var norm = (k + 0.5f) / MathF.Max(1f, total);
            var radius = 2.5f + MathF.Sqrt(norm) * 21.5f;
            var theta = k * GoldenAngleRad + MathF.Sin(k * 0.73f) * 0.28f;
            var drift = MathF.Sin(timeSec * (0.35f + (k % 5) * 0.07f) + k * 0.41f) * 0.45f;
            var dx = MathF.Cos(theta) * (radius + drift);
            var dz = MathF.Sin(theta) * (radius + drift) * 0.86f;
            wx = focusX + dx;
            wz = focusZ + dz;
            // Face generally inward/down-street with natural per-zombie heading scatter.
            yaw = MathF.Atan2(-dx, -dz) + MathF.Sin(k * 1.91f) * 0.42f;
        }

        private static int CountSimZombiesNear(List<GameSimZombieDto> zombies, float focusX, float focusZ)
        {
            if (zombies == null || zombies.Count == 0) return 0;
            var near = 0;
            for (var i = 0; i < zombies.Count; i++)
            {
                var dx = zombies[i].X - focusX;
                var dz = zombies[i].Z - focusZ;
                if (dx * dx + dz * dz <= HordeGatherRadiusSq) near++;
            }
            return near;
        }

        private static StandardMaterial3D CreateMoonlitZombieMaterial() => new()
        {
            VertexColorUseAsAlbedo = true,
            Roughness = 0.65f,
            Metallic = 0.04f,
            RimEnabled = true,
            Rim = 0.44f,
            RimTint = 0.35f,
            EmissionEnabled = true,
            Emission = new Color(0.11f, 0.14f, 0.16f),
            EmissionEnergyMultiplier = 0.32f
        };

        private static CrowdBatch CreateBatch(Node3D parent, string name, int capacity, Mesh mesh, Material mat)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true, UseCustomData = false,
                InstanceCount = capacity, VisibleInstanceCount = 0, Mesh = mesh
            };
            var rid = mm.GetRid();
            RenderingServer.MultimeshSetCustomAabb(rid, WorldBoundsAabb);
            var mmi = new MultiMeshInstance3D
            {
                Name = name, Multimesh = mm,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                CustomAabb = WorldBoundsAabb,
                ExtraCullMargin = 16384f,
                VisibilityRangeEnd = 0f,
                IgnoreOcclusionCulling = true,
                Visible = false
            };
            if (mat != null) mmi.MaterialOverride = mat;
            parent.AddChild(mmi);

            return new CrowdBatch { MultiMesh = mm, Instance = mmi, Rid = rid, Buffer = new float[capacity * FloatsPerInstance] };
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

        private static void WriteInstance(
            float[] buf, int idx, float x, float fallbackY, float z, float yaw, float speed, int id,
            float scale, float bottomY, WorldTerrainSampler terrain, float timeSec, Color col)
        {
            var groundY = terrain != null ? terrain.Sample(x, z) : fallbackY;
            var moving = speed > 0.15f;
            var freq = moving ? Math.Clamp(speed * 2.2f, 4.2f, 9.5f) : 1.4f;
            var phase = timeSec * freq + (id & 63) * 0.618f;
            var bobY = moving ? MathF.Abs(MathF.Sin(phase)) * 0.055f : 0f;
            var swayZ = moving ? MathF.Sin(phase) * 0.048f : 0f;

            var cy = MathF.Cos(yaw); var sy = MathF.Sin(yaw);
            var cz = MathF.Cos(swayZ); var sz = MathF.Sin(swayZ);
            var o = idx * FloatsPerInstance;

            buf[o + 0] = cy * cz * scale;  buf[o + 1] = -cy * sz * scale; buf[o + 2] = sy * scale; buf[o + 3] = x;
            buf[o + 4] = sz * scale;       buf[o + 5] = cz * scale;       buf[o + 6] = 0f;         buf[o + 7] = groundY - bottomY * scale + bobY;
            buf[o + 8] = -sy * cz * scale; buf[o + 9] = sy * sz * scale;  buf[o + 10] = cy * scale; buf[o + 11] = z;
            buf[o + 12] = col.R;           buf[o + 13] = col.G;           buf[o + 14] = col.B;     buf[o + 15] = col.A;
        }

        private static Color PickHordeZombieTint(int id, bool chasing)
        {
            if (chasing) return new Color(0.88f, 0.54f, 0.50f);
            return (Math.Abs(id) % 5) switch
            {
                0 => new Color(0.76f, 0.84f, 0.72f), // Pale olive survivor coat
                1 => new Color(0.68f, 0.78f, 0.88f), // Cool moonlit slate jacket
                2 => new Color(0.86f, 0.78f, 0.62f), // Worn ochre/tan hoodie
                3 => new Color(0.82f, 0.85f, 0.82f), // Washed pale hospital grey
                _ => new Color(0.74f, 0.72f, 0.66f)  // Dust-toned work coat
            };
        }

        private static Color PickCivilianTint(int id) =>
            (Math.Abs(id) % 5) switch
            {
                0 => new Color(0.86f, 0.86f, 0.90f), 1 => new Color(0.82f, 0.76f, 0.70f),
                2 => new Color(0.72f, 0.82f, 0.88f), 3 => new Color(0.84f, 0.80f, 0.72f),
                _ => new Color(0.76f, 0.84f, 0.78f)
            };

        private static int PackKey(int role, int id) => (role << 24) | (id & 0x00FFFFFF);
    }
}
