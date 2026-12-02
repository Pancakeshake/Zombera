// GodotTier1CrowdPool.cs — Batched MultiMeshInstance3D crowd renderer for > 26 m actors
// (up to 600 zombies split across 3 posed clothed MultiMesh variants, 160 clothed civilians,
// 24 SWAT squad) with single-call RenderingServer.MultimeshSetBuffer (zero per-frame GC),
// world-bounds AABB culling safety, organic street pockets, and storefront footprint clearance.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTier1CrowdPool
    {
        private const int MaxTier1Peds = 160;
        private const int MaxTier1Squad = 24;
        private const int ZombieVariantCount = GodotGlbMeshExtractor.ZombiePoseVariantCount;
        private const int MaxZombiesPerVariant = 68;
        private const int MaxTier1Zombies = ZombieVariantCount * MaxZombiesPerVariant;
        private const int MaxContactShadows = MaxTier1Peds + MaxTier1Squad + MaxTier1Zombies;
        private const int MaxForegroundTracked = 260;
        private const int FloatsPerInstance = 16; // 12 row-major Transform3D + 4 RGBA Color
        private const float HordeGatherRadiusSq = 28f * 28f;
        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));

        private sealed class CrowdBatch
        {
            public MultiMesh MultiMesh;
            public MultiMeshInstance3D Instance;
            public Rid Rid;
            public float[] Buffer;
        }

        private readonly CrowdBatch[] _zombieBatches = new CrowdBatch[ZombieVariantCount];
        private readonly float[] _zombieBottomY = new float[ZombieVariantCount];
        private readonly int[] _variantCounts = new int[ZombieVariantCount];
        private readonly float[] _nearestVarDistSq = new float[ZombieVariantCount];
        private readonly Vector2[] _fgPos = new Vector2[MaxForegroundTracked];
        private readonly int[] _fgVar = new int[MaxForegroundTracked];
        private readonly List<WorldSimBuildingMeta> _nearbyBuildings = new(32);
        private readonly Dictionary<int, (float X, float Z, float Yaw)> _prevActorFacing = new(192);

        private CrowdBatch _pedBatch;
        private CrowdBatch _squadBatch;
        private CrowdBatch _contactShadowBatch;
        private float _humanBottomY;
        private int _contactShadowCount;
        private bool _lastCastDirShadows = true;

        public int ActiveCount { get; private set; }

        public void CopyZombieXZ(List<Vector2> dest)
        {
            if (dest == null) return;
            for (var v = 0; v < ZombieVariantCount; v++)
            {
                var buf = _zombieBatches[v]?.Buffer;
                var cnt = _variantCounts[v];
                if (buf == null || cnt <= 0) continue;
                for (var i = 0; i < cnt; i++) { var o = i * FloatsPerInstance; dest.Add(new Vector2(buf[o + 3], buf[o + 11])); }
            }
        }

        public void Initialize(
            Node3D parent,
            Node3D maleSourceScene,
            ZomberaAssetPaths paths,
            GodotGarmentLibrary garments)
        {
            BuildClothedCrowdMeshes(maleSourceScene, paths, garments, out var humanMesh, out var squadMesh, out var zombieMeshes);

            var civilianMat = CreateClothedCrowdMaterial(false);
            var moonlitZombieMat = CreateClothedCrowdMaterial(true);

            _pedBatch = CreateBatch(parent, "Tier1Civilians", MaxTier1Peds, humanMesh, civilianMat, true);
            _squadBatch = CreateBatch(parent, "Tier1Squad", MaxTier1Squad, squadMesh, civilianMat, true);
            for (var v = 0; v < ZombieVariantCount; v++)
                _zombieBatches[v] = CreateBatch(parent, $"Tier1Zombies_{(char)('A' + v)}", MaxZombiesPerVariant, zombieMeshes[v], moonlitZombieMat, true);

            var shadowQuad = new PlaneMesh { Size = new Vector2(1.42f, 1.42f) };
            var shadowMat = new StandardMaterial3D
            {
                AlbedoTexture = CreateSoftRadialShadowTexture(),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            };
            _contactShadowBatch = CreateBatch(parent, "Tier1ContactShadows", MaxContactShadows, shadowQuad, shadowMat, false);
        }

        private static ImageTexture CreateSoftRadialShadowTexture()
        {
            const int size = 64;
            var img = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
            var half = (size - 1) * 0.5f;
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    var nx = (x - half) / half; var ny = (y - half) / half;
                    var r2 = nx * nx + ny * ny;
                    var a = r2 >= 1f ? 0f : MathF.Pow(1f - r2, 1.65f) * 0.80f;
                    img.SetPixel(x, y, new Color(0.01f, 0.01f, 0.015f, a));
                }
            return ImageTexture.CreateFromImage(img);
        }

        public void BeginContactShadows() => _contactShadowCount = 0;

        public void SyncAll(
            GameSimFrame frame, HashSet<int> tier0ActiveKeys, int roleSquad, int rolePed, int roleZombie,
            WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface, IReadOnlyList<WorldSimBuildingMeta> buildings,
            float timeSec, int extraStressZombies)
        {
            CollectNearbyBuildings(buildings, frame.FocusX, frame.FocusZ, 75f, _nearbyBuildings);
            var pedCount = WritePeds(frame.Pedestrians, tier0ActiveKeys, rolePed, frame.FocusX, frame.FocusZ, terrain, surface, timeSec);
            var squadCount = WriteSquad(frame.Squad, tier0ActiveKeys, roleSquad, terrain, surface, timeSec);
            var stage3Horde = extraStressZombies > 0 || frame.Outbreak >= 0.55f || string.Equals(frame.OutbreakPhase, "saturated", StringComparison.OrdinalIgnoreCase);
            var zombieCount = WriteZombies(frame.Zombies, tier0ActiveKeys, roleZombie, frame.FocusX, frame.FocusZ, terrain, surface, timeSec, extraStressZombies, stage3Horde);
            SyncDirectionalShadowMode(zombieCount <= 65);
            FlushBatch(_contactShadowBatch, _contactShadowCount);
            ActiveCount = pedCount + squadCount + zombieCount;
        }

        private void SyncDirectionalShadowMode(bool enableShadows)
        {
            if (_lastCastDirShadows == enableShadows) return;
            _lastCastDirShadows = enableShadows;
            var mode = enableShadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
            if (_pedBatch?.Instance != null) _pedBatch.Instance.CastShadow = mode;
            for (var v = 0; v < ZombieVariantCount; v++)
                if (_zombieBatches[v]?.Instance != null) _zombieBatches[v].Instance.CastShadow = mode;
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
            float focusX, float focusZ, WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface, float timeSec)
        {
            var buf = _pedBatch.Buffer;
            var outIdx = 0;
            var count = peds?.Count ?? 0;
            for (var i = 0; i < count && outIdx < MaxTier1Peds; i++)
            {
                var p = peds[i];
                if (excluded.Contains(PackKey(rolePed, p.Id))) continue;
                var wx = p.X; var wz = p.Z;
                TryPushOutsideBuildings(_nearbyBuildings, ref wx, ref wz, 1.9f, p.Id);
                surface?.TryNudgeOffElevatedPaint(terrain, _nearbyBuildings, null, 0, ref wx, ref wz, focusX, focusZ, 0f, 0.055f);
                var dx = wx - focusX; var dz = wz - focusZ;
                var nearClash = dx * dx + dz * dz < 26f * 26f;
                var yaw = nearClash ? MathF.Atan2(dx, dz) + (Hash01(p.Id + 5) - 0.5f) * 0.65f : ResolveTier1FacingYaw(PackKey(rolePed, p.Id), wx, wz, p.Yaw);
                var pedSpd = p.Speed > 0.15f ? p.Speed : (!p.Paused && !string.IsNullOrEmpty(p.Gait) && !p.Gait.Equals("Idle", StringComparison.OrdinalIgnoreCase) ? 1.35f : 0f);
                var spd = nearClash ? MathF.Max(pedSpd, 2.3f) : pedSpd;
                var scaleY = 0.93f + (Math.Abs(p.Id) % 7) * 0.022f;
                var scaleXZ = 0.94f + (Math.Abs(p.Id * 7 + 3) % 7) * 0.020f;
                var col = p.Fleeing ? new Color(0.88f, 0.78f, 0.66f) : PickCivilianTint(p.Id);
                ApplyCivilianGunfirePanic(p.Id, ref wx, ref wz, p.Y, ref yaw, ref spd, ref col, timeSec);
                WriteInstance(buf, outIdx++, wx, p.Y, wz, yaw, spd, p.Id, scaleXZ, scaleY, _humanBottomY, terrain, surface, timeSec, col);
            }
            FlushBatch(_pedBatch, outIdx);
            return outIdx;
        }

        private int WriteSquad(
            List<GameSimSquadDto> squad, HashSet<int> excluded, int roleSquad,
            WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface, float timeSec)
        {
            var buf = _squadBatch.Buffer;
            var outIdx = 0;
            var count = squad?.Count ?? 0;
            var squadCol = new Color(0.95f, 0.98f, 1.0f);
            for (var i = 0; i < count && outIdx < MaxTier1Squad; i++)
            {
                var s = squad[i];
                if (excluded.Contains(PackKey(roleSquad, s.Id))) continue;
                var wx = s.X; var wz = s.Z;
                TryPushOutsideBuildings(_nearbyBuildings, ref wx, ref wz, 1.8f, s.Id);
                var yaw = ResolveTier1FacingYaw(PackKey(roleSquad, s.Id), wx, wz, s.Yaw);
                WriteInstance(buf, outIdx++, wx, s.Y, wz, yaw, s.Speed, s.Id, 1f, 1f, _humanBottomY, terrain, surface, timeSec, squadCol);
            }
            FlushBatch(_squadBatch, outIdx);
            return outIdx;
        }

        private int WriteZombies(
            List<GameSimZombieDto> zombies, HashSet<int> excluded, int roleZombie,
            float focusX, float focusZ, WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface, float timeSec, int extraStressZombies, bool stage3Horde = false)
        {
            for (var v = 0; v < ZombieVariantCount; v++) _variantCounts[v] = 0;

            var simCount = zombies?.Count ?? 0;
            var extra = Math.Min(Math.Max(0, extraStressZombies), MaxTier1Zombies);
            var totalTarget = Math.Min(MaxTier1Zombies, simCount + extra);

            var nearFocus = CountSimZombiesNear(zombies, focusX, focusZ);
            if (totalTarget >= 100 && nearFocus < 40)
            {
                WriteGatheredHorde(totalTarget, focusX, focusZ, terrain, surface, timeSec);
                return FlushZombieBatches();
            }

            var written = 0;
            var fgCount = 0;
            for (var i = 0; i < simCount && written < MaxTier1Zombies; i++)
            {
                var z = zombies[i];
                if (excluded.Contains(PackKey(roleZombie, z.Id))) continue;
                var wx = z.X; var wz = z.Z;
                TryPushOutsideBuildings(_nearbyBuildings, ref wx, ref wz, 2.0f, z.Id);
                var dx = focusX - wx; var dz = focusZ - wz;
                var dSq = dx * dx + dz * dz;
                // Keep ambient zombies outside the 6.4 m showcase skirmish ring so bystanders never crowd the melee exchanges.
                if (totalTarget < 100 && dSq < 6.4f * 6.4f)
                {
                    var ang = dSq > 1e-3f ? MathF.Atan2(-dz, -dx) : Hash01(z.Id) * MathF.PI * 2f;
                    var r = 6.7f + Hash01(z.Id + 29) * 2.2f;
                    wx = focusX + MathF.Cos(ang) * r; wz = focusZ + MathF.Sin(ang) * r;
                    dx = focusX - wx; dz = focusZ - wz; dSq = dx * dx + dz * dz;
                }
                var nearClash = dSq < 38f * 38f;
                var variant = PickVariantIndex(z.Id, wx, wz);
                if (nearClash)
                {
                    RepelForegroundZombie(ref wx, ref wz, fgCount, z.Id, totalTarget < 100 ? 2.4f : 1.65f);
                    if (totalTarget < 100) surface?.TryNudgeOffElevatedPaint(terrain, _nearbyBuildings, _fgPos, fgCount, ref wx, ref wz, focusX, focusZ, 6.6f, 0.005f);
                    variant = PickNonRepeatingNearbyVariant(variant, wx, wz, fgCount, totalTarget < 100);
                    if (fgCount < MaxForegroundTracked) { _fgPos[fgCount] = new Vector2(wx, wz); _fgVar[fgCount] = variant; fgCount++; }
                }
                var yaw = nearClash ? MathF.Atan2(focusX - wx, focusZ - wz) + (Hash01(z.Id + 11) - 0.5f) * 0.88f : z.Yaw;
                var spd = nearClash ? MathF.Max(z.Speed, 1.55f + Hash01(z.Id * 37 + 5) * 1.65f) : z.Speed;
                var chasing = nearClash || string.Equals(z.State, "chasing", StringComparison.OrdinalIgnoreCase);
                var scaleY = 0.90f + Hash01(z.Id * 13 + 7) * 0.18f;
                var scaleXZ = 0.90f + Hash01(z.Id * 29 + 3) * 0.18f;
                var habitId = stage3Horde && z.Speed < 1.15f ? (15000 + (z.Id & 0x1FFF)) : z.Id;
                if (WriteZombieToVariant(variant, wx, z.Y, wz, yaw, spd, habitId, scaleXZ, scaleY, terrain, surface, timeSec, PickHordeZombieTint(z.Id, chasing))) written++;
            }

            var remExtra = Math.Min(Math.Max(0, extraStressZombies), MaxTier1Zombies - written);
            for (var k = 0; k < remExtra; k++)
            {
                var posSeed = 10000 + k;
                var id = totalTarget < 100 ? ComputeShowcaseExtraZombieId(k) : posSeed;
                if (excluded.Contains(PackKey(roleZombie, id))) continue;
                ComputeOrganicHordeSlot(k, Math.Max(1, remExtra), focusX, focusZ, timeSec, _nearbyBuildings, out var wx, out var wz, out var yaw);
                var variant = PickVariantIndex(id, wx, wz);
                if (totalTarget < 100)
                {
                    var ex = wx - focusX; var ez = wz - focusZ;
                    if (ex * ex + ez * ez < 6.4f * 6.4f)
                    {
                        var ang = (ex * ex + ez * ez > 1e-3f) ? MathF.Atan2(ez, ex) : Hash01(posSeed) * MathF.PI * 2f;
                        var r = 6.7f + Hash01(posSeed + 37) * 2.4f;
                        wx = focusX + MathF.Cos(ang) * r; wz = focusZ + MathF.Sin(ang) * r;
                    }
                    RepelForegroundZombie(ref wx, ref wz, fgCount, id, 2.4f);
                    surface?.TryNudgeOffElevatedPaint(terrain, _nearbyBuildings, _fgPos, fgCount, ref wx, ref wz, focusX, focusZ, 6.6f, 0.005f);
                    variant = PickNonRepeatingNearbyVariant(variant, wx, wz, fgCount, smallSkirmish: true);
                    if (fgCount < MaxForegroundTracked) { _fgPos[fgCount] = new Vector2(wx, wz); _fgVar[fgCount] = variant; fgCount++; }
                    yaw = MathF.Atan2(focusX - wx, focusZ - wz) + (Hash01(id * 29 + 17) - 0.5f) * 0.92f;
                }
                var spd = 1.45f + Hash01(id * 43 + 7) * 1.75f;
                var scaleY = 0.90f + Hash01(k * 17 + 5) * 0.18f;
                var scaleXZ = 0.90f + Hash01(k * 31 + 11) * 0.18f;
                WriteZombieToVariant(variant, wx, 0f, wz, yaw, spd, id, scaleXZ, scaleY, terrain, surface, timeSec, PickHordeZombieTint(id, (k & 3) == 0));
            }
            return FlushZombieBatches();
        }

        private void WriteGatheredHorde(int count, float focusX, float focusZ, WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface, float timeSec)
        {
            var clamped = Math.Min(count, MaxTier1Zombies);
            PrepareSeparatedHordeSlots(clamped, focusX, focusZ, terrain, surface, timeSec);
            for (var k = 0; k < clamped; k++)
            {
                var id = 20000 + k;
                var chasing = (k % 5) == 0;
                var speed = chasing ? 3.1f : 1.55f + (k % 5) * 0.28f;
                var scaleY = 0.90f + Hash01(k * 19 + 3) * 0.18f;
                var scaleXZ = 0.90f + Hash01(k * 37 + 9) * 0.18f;
                WriteZombieToVariant(_hordeVar[k], _hordeX[k], 0f, _hordeZ[k], _hordeYaw[k], speed, id, scaleXZ, scaleY, terrain, surface, timeSec, PickHordeZombieTint(id, chasing));
            }
        }

        private void RepelForegroundZombie(ref float wx, ref float wz, int fgCount, int id, float minSep = 1.65f)
        {
            var minSepSq = minSep * minSep;
            for (var i = 0; i < fgCount; i++)
            {
                var dx = wx - _fgPos[i].X; var dz = wz - _fgPos[i].Y;
                var dSq = dx * dx + dz * dz;
                if (dSq >= minSepSq) continue;
                var ang = dSq > 1e-4f ? MathF.Atan2(dz, dx) : Hash01(id + i * 19) * MathF.PI * 2f;
                var push = minSep - MathF.Sqrt(MathF.Max(1e-4f, dSq)) + 0.12f;
                wx += MathF.Cos(ang) * push; wz += MathF.Sin(ang) * push;
            }
        }

        private int PickNonRepeatingNearbyVariant(int preferred, float wx, float wz, int fgCount, bool smallSkirmish = false)
        {
            for (var v = 0; v < ZombieVariantCount; v++) _nearestVarDistSq[v] = 1e9f;
            for (var i = 0; i < fgCount; i++)
            {
                var dx = wx - _fgPos[i].X; var dz = wz - _fgPos[i].Y;
                var dSq = dx * dx + dz * dz;
                var v = _fgVar[i];
                if (dSq < _nearestVarDistSq[v]) _nearestVarDistSq[v] = dSq;
                // Keep both dual-arm reach variants (0: ShamblerArmsOut, 9: DoubleHighGrab) apart so neighbors never mirror-reach.
                if (v == 0 && dSq * 0.55f < _nearestVarDistSq[9]) _nearestVarDistSq[9] = dSq * 0.55f;
                else if (v == 9 && dSq * 0.55f < _nearestVarDistSq[0]) _nearestVarDistSq[0] = dSq * 0.55f;
                if (smallSkirmish && dSq < 64f)
                {
                    var peer = (v + 5) % ZombieVariantCount;
                    if (dSq * 0.45f < _nearestVarDistSq[peer]) _nearestVarDistSq[peer] = dSq * 0.45f;
                    var hairPeer = v == 3 ? 7 : (v == 7 ? 3 : (v == 5 ? 9 : (v == 9 ? 5 : -1)));
                    if (hairPeer >= 0 && dSq * 0.40f < _nearestVarDistSq[hairPeer]) _nearestVarDistSq[hairPeer] = dSq * 0.40f;
                }
            }
            var best = preferred;
            var bestDistSq = -1f;
            for (var probe = 0; probe < ZombieVariantCount; probe++)
            {
                var cand = (preferred + probe) % ZombieVariantCount;
                if (_variantCounts[cand] >= MaxZombiesPerVariant) continue;
                var dSq = _nearestVarDistSq[cand];
                if (dSq > bestDistSq) { bestDistSq = dSq; best = cand; }
            }
            return best;
        }

        private bool WriteZombieToVariant(
            int variant, float x, float fallbackY, float z, float yaw, float speed,
            int id, float scaleXZ, float scaleY, WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface, float timeSec, Color col)
        {
            for (var probe = 0; probe < ZombieVariantCount; probe++)
            {
                var v = (variant + probe) % ZombieVariantCount;
                if (_variantCounts[v] >= MaxZombiesPerVariant) continue;
                WriteInstance(_zombieBatches[v].Buffer, _variantCounts[v]++, x, fallbackY, z, yaw, speed, id, scaleXZ, scaleY, _zombieBottomY[v], terrain, surface, timeSec, col);
                return true;
            }
            return false;
        }

        private int FlushZombieBatches()
        {
            var total = 0;
            for (var v = 0; v < ZombieVariantCount; v++) { FlushBatch(_zombieBatches[v], _variantCounts[v]); total += _variantCounts[v]; }
            return total;
        }

        private static int CountSimZombiesNear(List<GameSimZombieDto> zombies, float focusX, float focusZ)
        {
            if (zombies == null || zombies.Count == 0) return 0;
            var near = 0;
            for (var i = 0; i < zombies.Count; i++) { float dx = zombies[i].X - focusX, dz = zombies[i].Z - focusZ; if (dx * dx + dz * dz <= HordeGatherRadiusSq) near++; }
            return near;
        }

        private static CrowdBatch CreateBatch(Node3D parent, string name, int capacity, Mesh mesh, Material mat, bool castShadow)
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
                CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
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

        private void WriteInstance(
            float[] buf, int idx, float x, float fallbackY, float z, float yaw, float speed, int id,
            float scaleXZ, float scaleY, float bottomY, WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface, float timeSec, Color col)
        {
            ApplyTier1HabitAdjustments(surface, ref x, ref z, ref yaw, ref speed, id, bottomY, timeSec);
            var groundY = surface != null ? surface.SampleActorGroundY(terrain, x, z) : (terrain != null ? terrain.Sample(x, z) : fallbackY);
            var moving = speed > 0.20f;
            var freq = moving ? Math.Clamp(speed * (2.15f + Hash01(id * 23 + 9) * 0.45f), 3.6f, 10.2f) : 1.4f;
            var phase = timeSec * freq + Hash01(id * 73 + 29) * MathF.Tau;
            var bobY = moving ? MathF.Abs(MathF.Sin(phase)) * 0.042f : 0f;
            var leanRoll = (Hash01(id * 41 + 13) - 0.5f) * 0.34f;
            var swayZ = leanRoll + (moving ? MathF.Sin(phase) * 0.085f : 0f);
            var pitchX = (Hash01(id * 59 + 17) - 0.5f) * 0.34f + (moving ? 0.085f + MathF.Sin(phase * 2f) * 0.045f : 0f);
            var cy = MathF.Cos(yaw); var sy = MathF.Sin(yaw);
            if (moving) { var latShift = MathF.Sin(phase) * 0.045f; x += cy * latShift; z -= sy * latShift; }
            var cz = MathF.Cos(swayZ); var sz = MathF.Sin(swayZ);
            var cx = MathF.Cos(pitchX); var sx = MathF.Sin(pitchX);
            var o = idx * FloatsPerInstance;

            buf[o + 0] = cy * cz * scaleXZ;
            buf[o + 1] = (-cy * sz * cx + sy * sx) * scaleY;
            buf[o + 2] = (cy * sz * sx + sy * cx) * scaleXZ;
            buf[o + 3] = x;
            buf[o + 4] = sz * scaleXZ;
            buf[o + 5] = cz * cx * scaleY;
            buf[o + 6] = -cz * sx * scaleXZ;
            buf[o + 7] = groundY - bottomY * scaleY + (MathF.Abs(sx) * 0.18f + MathF.Abs(sz) * 0.10f) * scaleXZ + bobY;
            buf[o + 8] = -sy * cz * scaleXZ;
            buf[o + 9] = (sy * sz * cx + cy * sx) * scaleY;
            buf[o + 10] = (-sy * sz * sx + cy * cx) * scaleXZ;
            buf[o + 11] = z;
            buf[o + 12] = col.R; buf[o + 13] = col.G; buf[o + 14] = col.B; buf[o + 15] = col.A;
            AppendContactShadow(x, groundY, z, yaw, scaleXZ);
        }

        public void AppendContactShadow(float x, float groundY, float z, float yaw, float scaleXZ)
        {
            if (_contactShadowBatch == null || _contactShadowCount >= MaxContactShadows) return;
            var so = _contactShadowCount++ * FloatsPerInstance;
            var sb = _contactShadowBatch.Buffer;
            var cy = MathF.Cos(yaw); var sy = MathF.Sin(yaw);
            var sxFoot = scaleXZ * 0.94f; var szFoot = scaleXZ * 1.12f;
            sb[so + 0] = cy * sxFoot;  sb[so + 1] = 0f; sb[so + 2] = sy * szFoot;  sb[so + 3] = x;
            sb[so + 4] = 0f;           sb[so + 5] = 1f; sb[so + 6] = 0f;           sb[so + 7] = groundY + 0.024f;
            sb[so + 8] = -sy * sxFoot; sb[so + 9] = 0f; sb[so + 10] = cy * szFoot; sb[so + 11] = z;
            sb[so + 12] = 1f;          sb[so + 13] = 1f; sb[so + 14] = 1f;         sb[so + 15] = 1f;
        }

        private static Color PickHordeZombieTint(int id, bool chasing)
        {
            var baseCol = (int)(HashU(id * 11 + 5) % 6u) switch
            {
                0 => new Color(0.66f, 0.78f, 0.94f), 1 => new Color(0.64f, 0.66f, 0.70f), 2 => new Color(0.74f, 0.84f, 0.68f),
                3 => new Color(0.92f, 0.70f, 0.62f), 4 => new Color(0.90f, 0.84f, 0.68f), _ => new Color(0.62f, 0.76f, 0.66f)
            };
            return chasing ? baseCol.Lerp(new Color(0.92f, 0.68f, 0.64f), 0.25f) : baseCol;
        }

        private static Color PickCivilianTint(int id) => (Math.Abs(id) % 5) switch
        {
            0 => new Color(0.76f, 0.82f, 0.90f), 1 => new Color(0.88f, 0.76f, 0.66f),
            2 => new Color(0.72f, 0.84f, 0.76f), 3 => new Color(0.82f, 0.72f, 0.76f), _ => new Color(0.74f, 0.76f, 0.78f)
        };

        private float ResolveTier1FacingYaw(int key, float x, float z, float simYaw)
        {
            if (_prevActorFacing.TryGetValue(key, out var prev))
            {
                float dx = x - prev.X, dz = z - prev.Z, dSq = dx * dx + dz * dz;
                if (dSq > 16f) { _prevActorFacing[key] = (x, z, simYaw); return simYaw; } // respawn teleport: snap clean
                var moving = dSq > 0.02f * 0.02f;
                var target = moving && dSq <= 4.0f * 4.0f ? MathF.Atan2(dx, dz) : simYaw;
                var yaw = Mathf.LerpAngle(prev.Yaw, target, 1f - MathF.Exp(-(moving ? 9f : 5f) * _habitStepDt)); // exp damping: frame-rate-independent, no jitter
                _prevActorFacing[key] = (x, z, yaw); return yaw;
            }
            if (_prevActorFacing.Count > 512) _prevActorFacing.Clear();
            _prevActorFacing[key] = (x, z, simYaw); return simYaw;
        }

        private static int PackKey(int role, int id) => (role << 24) | (id & 0x00FFFFFF);
    }
}
