// GodotTier1CrowdPool.Meshes.cs — Clothed static MultiMesh variant builders (3 distinct aggressively
// posed clothed zombie variants + clothed civilians & SWAT squad from uma_garments_male.glb),
// organic 5-pocket street horde layout (zero single-file wall edge), and randomized OBB clearance.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTier1CrowdPool
    {
        private static readonly string[] CivilianOutfit =
            { "G_Chest_Button_Up_Shirt", "G_Legs_Police_Pants" };
        private static readonly string[] SquadOutfit =
            { "G_Chest_Swat_Armour", "G_Legs_Swat_Pants", "G_Helmet_Swat_Helmet", "G_Cape_Backpack" };
        // 10 distinct everyday civilian zombie silhouettes (5 Male + 5 Female, zero duplicate poses,
        // armMode 2..11 covering shamblers, hunchers, sprinters, limpers, high-reachers, backward staggerers & crawlers).
        private readonly record struct ZombieVariantSpec(
            string CacheKey, bool IsFemale, int ArmMode, string[] Outfits,
            Color Skin, Color Shirt, Color Pants, Color? Hair);

        private static readonly ZombieVariantSpec[] ZombieVariants =
        {
            new("zomb_v6_m0", false,  2, new[] { "G_Chest_Plaid_Jacket", "G_Legs_Police_Pants" },
                new(0.46f, 0.51f, 0.42f), new(0.36f, 0.19f, 0.18f), new(0.16f, 0.18f, 0.22f), new Color(0.18f, 0.14f, 0.11f)),
            new("zomb_v6_m1", false,  3, new[] { "G_Chest_Denim_Jacket", "G_Legs_Suit_Pants" },
                new(0.44f, 0.48f, 0.44f), new(0.22f, 0.29f, 0.37f), new(0.28f, 0.26f, 0.21f), new Color(0.14f, 0.14f, 0.14f)),
            new("zomb_v7_m2", false,  4, new[] { "G_Chest_Button_Up_Shirt", "G_Legs_Camo_Pants" },
                new(0.49f, 0.46f, 0.40f), new(0.26f, 0.31f, 0.22f), new(0.17f, 0.17f, 0.16f), new Color(0.20f, 0.16f, 0.12f)),
            new("zomb_v6_m3", false,  5, new[] { "G_Chest_White_Shirt", "G_Legs_Gym_Shorts" },
                new(0.43f, 0.47f, 0.40f), new(0.46f, 0.44f, 0.39f), new(0.16f, 0.19f, 0.25f), new Color(0.34f, 0.26f, 0.18f)),
            new("zomb_v6_m4", false,  6, new[] { "G_Chest_Button_Up_Shirt", "G_Legs_Leather_Pants" },
                new(0.45f, 0.49f, 0.41f), new(0.38f, 0.30f, 0.18f), new(0.15f, 0.15f, 0.17f), new Color(0.24f, 0.18f, 0.14f)),
            new("zomb_v6_f0", true,   7, new[] { "G_Chest_Button_Up_Shirt", "G_Legs_Denim_Shorts" },
                new(0.47f, 0.50f, 0.43f), new(0.21f, 0.32f, 0.31f), new(0.20f, 0.25f, 0.32f), new Color(0.28f, 0.14f, 0.11f)),
            new("zomb_v6_f1", true,   8, new[] { "G_Chest_Brown_Leather_Jacket", "G_Legs_Leather_Pants" },
                new(0.45f, 0.46f, 0.41f), new(0.32f, 0.22f, 0.16f), new(0.15f, 0.15f, 0.16f), new Color(0.22f, 0.15f, 0.11f)),
            new("zomb_v6_f2", true,   9, new[] { "G_Chest_Plaid_Jacket", "G_Legs_Suit_Pants" },
                new(0.48f, 0.47f, 0.42f), new(0.40f, 0.33f, 0.19f), new(0.16f, 0.18f, 0.23f), new Color(0.46f, 0.39f, 0.26f)),
            new("zomb_v6_f3", true,  10, new[] { "G_Chest_Singlet_Shirt", "G_Legs_Camo_Pants" },
                new(0.43f, 0.49f, 0.42f), new(0.34f, 0.22f, 0.25f), new(0.20f, 0.22f, 0.18f), new Color(0.12f, 0.11f, 0.11f)),
            new("zomb_v6_f4", true,  11, new[] { "G_Chest_Denim_Jacket", "G_Legs_Police_Pants" },
                new(0.46f, 0.48f, 0.43f), new(0.24f, 0.31f, 0.38f), new(0.18f, 0.19f, 0.21f), new Color(0.36f, 0.21f, 0.14f))
        };

        private static readonly Vector2[] HordePocketOffsets =
        {
            new(0.0f, 0.5f),
            new(-4.8f, -9.2f),
            new(4.6f, -6.5f),
            new(-4.4f, 10.4f),
            new(4.8f, 11.2f)
        };

        // 13 staggered alternating-lane pockets spanning 78 m (-17..+60.5 m): 8 near/mid pockets (160 zombies,
        // filling the open foreground-left bay beside the brown sedan) + 5 far pockets (100 zombies, pulled off
        // the far-right clump at -3.6..+1.4 m) so every far-right zombie stands cleanly separated (08 #14).
        private static readonly Vector2[] AvenueHordePockets =
        {
            new(-17.0f, -2.8f), new(-11.5f,  3.8f),
            new(-10.5f, -4.6f), new( -4.5f,  4.0f),
            new( -2.0f, -4.8f), new(  3.5f,  3.8f),
            new( 10.0f, -3.6f), new( 15.5f,  3.2f),
            new( 22.5f, -3.2f), new( 30.0f,  1.2f),
            new( 39.0f, -3.6f), new( 49.0f,  1.4f),
            new( 60.5f, -2.2f)
        };

        // Compact non-piercing poses (no wide forward/lateral arm reach) preferred when any neighbor is close.
        private static readonly int[] CompactZombieVariants = { 1, 2, 3, 4, 7, 8 };
        private readonly float[] _hordeX = new float[MaxTier1Zombies];
        private readonly float[] _hordeZ = new float[MaxTier1Zombies];
        private readonly float[] _hordeYaw = new float[MaxTier1Zombies];
        private readonly int[] _hordeVar = new int[MaxTier1Zombies];

        private void BuildClothedCrowdMeshes(
            Node3D maleSourceScene, ZomberaAssetPaths paths, GodotGarmentLibrary garments,
            out ArrayMesh humanMesh, out ArrayMesh squadMesh, out ArrayMesh[] zombieMeshes)
        {
            var maleGlb = !string.IsNullOrEmpty(paths?.PlayerGlbPath) ? paths.PlayerGlbPath : paths?.FemaleGlbPath;
            var femaleGlb = !string.IsNullOrEmpty(paths?.FemaleGlbPath) ? paths.FemaleGlbPath : maleGlb;
            var maleGarmGlb = paths?.MaleGarmentsGlbPath;
            var femaleGarmGlb = !string.IsNullOrEmpty(paths?.FemaleGarmentsGlbPath) ? paths.FemaleGarmentsGlbPath : maleGarmGlb;

            Node3D maleBody = maleSourceScene, femaleBody = null;
            bool ownedMale = false, ownedFemale = false;
            Node3D GetBody(bool isFemale)
            {
                if (isFemale)
                {
                    if (femaleBody == null) { femaleBody = GodotGlbMeshExtractor.LoadScene(femaleGlb); ownedFemale = femaleBody != null; }
                    if (femaleBody != null) return femaleBody;
                }
                if (maleBody == null) { maleBody = GodotGlbMeshExtractor.LoadScene(maleGlb); ownedMale = maleBody != null; }
                return maleBody;
            }
            zombieMeshes = new ArrayMesh[ZombieVariantCount];

            try
            {
                humanMesh = GodotGlbMeshExtractor.GetOrBuildClothedCrowdMesh(maleGlb, maleGarmGlb, "civ_v1", () =>
                    GodotGlbMeshExtractor.ExtractClothedHumanoidMesh(
                        GetBody(false), garments, CivilianOutfit, 1,
                        new Color(0.66f, 0.50f, 0.41f), new Color(0.28f, 0.33f, 0.39f),
                        new Color(0.16f, 0.18f, 0.22f), new Color(0.11f, 0.10f, 0.10f), out _), out _humanBottomY);

                squadMesh = GodotGlbMeshExtractor.GetOrBuildClothedCrowdMesh(maleGlb, maleGarmGlb, "squad_v1", () =>
                    GodotGlbMeshExtractor.ExtractClothedHumanoidMesh(
                        GetBody(false), garments, SquadOutfit, 1,
                        new Color(0.66f, 0.50f, 0.41f), new Color(0.20f, 0.25f, 0.22f),
                        new Color(0.15f, 0.18f, 0.17f), new Color(0.10f, 0.10f, 0.10f), out _), out _);

                var zBoots = new Color(0.11f, 0.10f, 0.10f);
                for (var v = 0; v < ZombieVariantCount; v++)
                {
                    var spec = ZombieVariants[v];
                    var bGlb = spec.IsFemale ? femaleGlb : maleGlb;
                    var gGlb = spec.IsFemale ? femaleGarmGlb : maleGarmGlb;
                    zombieMeshes[v] = GodotGlbMeshExtractor.GetOrBuildClothedCrowdMesh(bGlb, gGlb, spec.CacheKey, () =>
                        GodotGlbMeshExtractor.ExtractClothedHumanoidMesh(
                            GetBody(spec.IsFemale), garments, spec.Outfits, spec.ArmMode,
                            spec.Skin, spec.Shirt, spec.Pants, zBoots, out _, spec.IsFemale, spec.Hair), out _zombieBottomY[v]);
                }
            }
            finally
            {
                if (ownedMale) maleBody.Free();
                if (ownedFemale) femaleBody.Free();
            }

            if (humanMesh == null) humanMesh = BuildFallbackBoxHumanoid(out _humanBottomY);
            if (squadMesh == null) squadMesh = humanMesh;
            for (var v = 0; v < ZombieVariantCount; v++)
                if (zombieMeshes[v] == null) { zombieMeshes[v] = humanMesh; _zombieBottomY[v] = _humanBottomY; }
        }

        private static StandardMaterial3D CreateClothedCrowdMaterial(bool moonlitZombie) => new()
        {
            VertexColorUseAsAlbedo = true,
            Roughness = moonlitZombie ? 0.90f : 0.78f,
            Metallic = 0.01f,
            RimEnabled = moonlitZombie,
            Rim = moonlitZombie ? 0.14f : 0f,
            RimTint = 0.48f,
            EmissionEnabled = moonlitZombie,
            Emission = moonlitZombie ? new Color(0.022f, 0.028f, 0.034f) : Colors.Black,
            EmissionEnergyMultiplier = moonlitZombie ? 0.11f : 0f
        };

        private static void ComputeOrganicHordeSlot(
            int k, int total, float focusX, float focusZ, float timeSec,
            List<WorldSimBuildingMeta> nearbyBuildings, out float wx, out float wz, out float yaw,
            float alongX = 0.07f, float alongZ = 0.997f)
        {
            // Re-hash up to 5 times if a candidate lands inside a building footprint so zombies
            // scatter naturally into the open street center instead of lining up along a wall edge!
            wx = focusX; wz = focusZ;
            var hasBldgs = nearbyBuildings != null && nearbyBuildings.Count > 0;
            var useAvenueWave = total >= 100;
            var acrossX = -alongZ; var acrossZ = alongX;
            for (var attempt = 0; attempt < 5; attempt++)
            {
                var seed = k * 37 + attempt * 1013 + 11;
                var u1 = Hash01(seed * 31 + 7);
                var u2 = Hash01(seed * 53 + 19);
                var shrink = 1f - attempt * 0.14f;
                var ang = u2 * MathF.PI * 2f + (k / MathF.Max(1f, total)) * 0.85f;
                var drift = MathF.Sin(timeSec * (0.32f + (k % 5) * 0.06f) + k * 0.57f) * 0.38f;

                if (useAvenueWave)
                {
                    var pocket = AvenueHordePockets[k % AvenueHordePockets.Length];
                    var r = MathF.Sqrt(0.22f + u1 * 0.78f);
                    var along = pocket.X * shrink + MathF.Cos(ang) * (r * 7.2f * shrink + drift);
                    var across = pocket.Y * shrink + MathF.Sin(ang) * (r * 3.6f * shrink + drift * 0.4f);
                    wx = focusX + alongX * along + acrossX * across;
                    wz = focusZ + alongZ * along + acrossZ * across;
                }
                else
                {
                    var pocketIdx = (int)(HashU(seed + 3) % (uint)HordePocketOffsets.Length);
                    var pocket = HordePocketOffsets[pocketIdx];
                    var spreadX = (pocketIdx == 0 ? 7.5f : 8.8f) * shrink;
                    var spreadZ = (pocketIdx == 0 ? 11.5f : 13.8f) * shrink;
                    var r = MathF.Sqrt(0.05f + u1 * 0.95f);
                    wx = focusX + pocket.X * shrink + MathF.Cos(ang) * (r * spreadX + drift);
                    wz = focusZ + pocket.Y * shrink + MathF.Sin(ang) * (r * spreadZ + drift);
                }
                if (!hasBldgs || !IsInsideAnyBuilding(nearbyBuildings, wx, wz, 2.2f)) break;
            }

            // Fallback: push outside with a per-zombie hash-randomized inward scatter (0.8..8.3 m, NEVER a single line!).
            if (hasBldgs && IsInsideAnyBuilding(nearbyBuildings, wx, wz, 2.2f))
                TryPushOutsideBuildings(nearbyBuildings, ref wx, ref wz, 2.2f, k * 97 + 13, 7.5f);

            var u3 = Hash01(k * 89 + 41);
            var u4 = Hash01(k * 131 + 17);
            var inward = MathF.Atan2(focusX - wx, focusZ - wz);
            var scatter = (u3 - 0.5f) * 2.55f; // Wide +/- 73 deg organic milling & flanking headings
            yaw = (k % 4 == 0) ? (u4 * MathF.Tau) : (inward + scatter);
        }

        // Bijective per-8-block ID mapping so Male (even k) & Female (odd k) each cycle all 4 Tier-0 outfits/hairs
        // AND bottom-edge combat-camera neighbors (k=0,6,23) get 3 distinct hair colors + 3 distinct jackets (05 #11).
        public static int ComputeShowcaseExtraZombieId(int k)
        {
            var block = k >> 3;
            var pair = (k >> 1) & 3;
            var odd = k & 1;
            return 10000 + (block << 3) + (odd << 2) + (((pair ^ (block & 1)) + block + 2 + odd) & 3);
        }

        public static void ComputeShowcaseExtraSlot(
            int k, int total, float focusX, float focusZ, float timeSec,
            List<WorldSimBuildingMeta> nearbyBuildings, out int id, out float wx, out float wz, out float yaw, out float speed)
        {
            var posSeed = 10000 + k;
            id = ComputeShowcaseExtraZombieId(k);
            ComputeOrganicHordeSlot(k, Math.Max(1, total), focusX, focusZ, timeSec, nearbyBuildings, out wx, out wz, out _);
            var ex = wx - focusX; var ez = wz - focusZ;
            if (ex * ex + ez * ez < 6.4f * 6.4f)
            {
                var ang = (ex * ex + ez * ez > 1e-3f) ? MathF.Atan2(ez, ex) : Hash01(posSeed) * MathF.PI * 2f;
                var r = 6.7f + Hash01(posSeed + 37) * 2.4f;
                wx = focusX + MathF.Cos(ang) * r; wz = focusZ + MathF.Sin(ang) * r;
            }
            yaw = MathF.Atan2(focusX - wx, focusZ - wz) + (Hash01(id * 29 + 17) - 0.5f) * 0.92f;
            speed = 1.45f + Hash01(id * 43 + 7) * 1.75f;
        }

        public static void CollectNearbyBuildings(
            IReadOnlyList<WorldSimBuildingMeta> all, float fx, float fz, float radiusM, List<WorldSimBuildingMeta> dst)
        {
            dst.Clear();
            if (all == null || all.Count == 0) return;
            var rSq = radiusM * radiusM;
            for (var i = 0; i < all.Count; i++)
            {
                var b = all[i];
                var dx = b.X - fx; var dz = b.Z - fz;
                if (dx * dx + dz * dz <= rSq) dst.Add(b);
            }
        }

        public static bool IsInsideAnyBuilding(List<WorldSimBuildingMeta> nearby, float x, float z, float padM)
        {
            if (nearby == null || nearby.Count == 0) return false;
            for (var i = 0; i < nearby.Count; i++)
            {
                var b = nearby[i];
                var hw = MathF.Max(2.5f, b.Width * 0.5f) + padM;
                var hd = MathF.Max(2.5f, b.Depth * 0.5f) + padM;
                var dx = x - b.X; var dz = z - b.Z;
                var c = MathF.Cos(b.YawRad); var s = MathF.Sin(b.YawRad);
                var lx = dx * c - dz * s;
                var lz = dx * s + dz * c;
                if (MathF.Abs(lx) < hw && MathF.Abs(lz) < hd) return true;
            }
            return false;
        }

        public static bool TryPushOutsideBuildings(
            List<WorldSimBuildingMeta> nearby, ref float x, ref float z, float padM = 2.0f,
            int scatterSeed = 0, float scatterSpanM = 3.2f)
        {
            if (nearby == null || nearby.Count == 0) return false;
            var moved = false;
            for (var pass = 0; pass < 2; pass++)
            {
                var hitAny = false;
                for (var i = 0; i < nearby.Count; i++)
                {
                    var b = nearby[i];
                    var hw = MathF.Max(2.5f, b.Width * 0.5f) + padM;
                    var hd = MathF.Max(2.5f, b.Depth * 0.5f) + padM;
                    var dx = x - b.X; var dz = z - b.Z;
                    var c = MathF.Cos(b.YawRad); var s = MathF.Sin(b.YawRad);
                    var lx = dx * c - dz * s;
                    var lz = dx * s + dz * c;
                    if (MathF.Abs(lx) >= hw || MathF.Abs(lz) >= hd) continue;

                    var extra = 0.8f + Hash01(scatterSeed + i * 31 + pass * 17) * scatterSpanM;
                    var penX = hw - MathF.Abs(lx);
                    var penZ = hd - MathF.Abs(lz);
                    if (penX < penZ) lx = lx >= 0f ? (hw + extra) : -(hw + extra);
                    else lz = lz >= 0f ? (hd + extra) : -(hd + extra);

                    x = b.X + lx * c + lz * s;
                    z = b.Z - lx * s + lz * c;
                    moved = true; hitAny = true;
                }
                if (!hitAny) break;
            }
            return moved;
        }

        private void ResolveBoulevardAlongAxis(GodotWalkableSurfaceSampler surface, float focusX, float focusZ, out float alongX, out float alongZ)
        {
            if (TryResolveBoulevardFromBuildings(focusX, focusZ, out alongX, out alongZ)) return;
            alongX = -0.04f; alongZ = 0.999f;
            if (surface == null || !surface.TryFindNearestParkedVehicle(focusX, focusZ, 34f, preferVan: false, out var car)) return;
            var len = MathF.Sqrt(car.FwdX * car.FwdX + car.FwdZ * car.FwdZ);
            if (len < 1e-4f) return;
            var fx = car.FwdX / len; var fz = car.FwdZ / len;
            var sign = fz >= 0f ? 1f : -1f;
            if (fz * sign < 0.88f) return;
            alongX = fx * sign; alongZ = fz * sign;
        }

        private bool TryResolveBoulevardFromBuildings(float focusX, float focusZ, out float alongX, out float alongZ)
        {
            alongX = 0f; alongZ = 1f;
            if (_nearbyBuildings.Count == 0) return false;
            float sx = 0f, sz = 0f;
            var votes = 0;
            for (var i = 0; i < _nearbyBuildings.Count; i++)
            {
                var b = _nearbyBuildings[i];
                var dx = b.X - focusX; var dz = b.Z - focusZ;
                if (dx * dx + dz * dz > 55f * 55f) continue;
                var c = MathF.Cos(b.YawRad); var s = MathF.Sin(b.YawRad);
                var useZ = MathF.Abs(c) >= MathF.Abs(s);
                var ax = useZ ? s : c; var az = useZ ? c : -s;
                if (az < 0f) { ax = -ax; az = -az; }
                if (az < 0.85f) continue;
                sx += ax; sz += az; votes++;
            }
            var sumLen = MathF.Sqrt(sx * sx + sz * sz);
            if (votes < 3 || sumLen <= 0.5f) return false;
            alongX = sx / sumLen; alongZ = sz / sumLen;
            return true;
        }

        private void PrepareSeparatedHordeSlots(
            int count, float focusX, float focusZ, WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface, float timeSec)
        {
            ResolveBoulevardAlongAxis(surface, focusX, focusZ, out var alongX, out var alongZ);
            for (var k = 0; k < count; k++)
            {
                var id = 20000 + k;
                ComputeOrganicHordeSlot(k, count, focusX, focusZ, timeSec, _nearbyBuildings, out var wx, out var wz, out var yaw, alongX, alongZ);
                yaw += (Hash01(id * 23 + 7) - 0.5f) * 0.90f;
                surface?.TryNudgeOffElevatedPaint(terrain, _nearbyBuildings, null, 0, ref wx, ref wz, focusX, focusZ, 0f, 0.055f);
                if (surface != null && surface.ResolveParkedVehiclePushout(ref wx, ref wz))
                {
                    var slideAng = Hash01(id * 47 + 3) * MathF.Tau;
                    wx += MathF.Cos(slideAng) * 0.45f; wz += MathF.Sin(slideAng) * 0.45f;
                    surface.ResolveParkedVehiclePushout(ref wx, ref wz);
                }
                _hordeX[k] = wx; _hordeZ[k] = wz; _hordeYaw[k] = yaw;
            }

            // 8 zero-GC pairwise relaxation passes with 3-tier distance-aware separation: far zone (along > +20 m)
            // 2.45 -> 2.35 m (+ 2.32 m final), upper-mid (14..20 m) 2.15 -> 2.00 m, near/mid 1.58 -> 1.42 m (08 #14).
            ReadOnlySpan<float> nearSeps = stackalloc float[] { 1.58f, 1.54f, 1.52f, 1.50f, 1.48f, 1.46f, 1.44f, 1.42f };
            ReadOnlySpan<float> midSeps = stackalloc float[] { 2.15f, 2.13f, 2.11f, 2.09f, 2.07f, 2.05f, 2.02f, 2.00f };
            ReadOnlySpan<float> farSeps = stackalloc float[] { 2.45f, 2.44f, 2.42f, 2.41f, 2.39f, 2.38f, 2.36f, 2.35f };
            for (var pass = 0; pass < nearSeps.Length; pass++)
            {
                RelaxPairwiseZombieSeparation(count, focusX, focusZ, alongX, alongZ, nearSeps[pass], midSeps[pass], farSeps[pass]);
                EnforceHordeObstacles(count, surface);
            }
            RelaxPairwiseZombieSeparation(count, focusX, focusZ, alongX, alongZ, 1.38f, 1.98f, 2.32f);
            EnforceHordeObstacles(count, surface);

            var fgCount = 0;
            for (var k = 0; k < count; k++)
            {
                var wx = _hordeX[k]; var wz = _hordeZ[k];
                var along = (wx - focusX) * alongX + (wz - focusZ) * alongZ;
                var preferred = PickVariantIndex(20000 + k, wx, wz);
                var compactOnly = HasCloseNeighbor(k, count, along > 20f ? 2.55f : (along > 14f ? 2.25f : 1.85f));
                var variant = PickHordeCrowdVariant(preferred, wx, wz, fgCount, compactOnly);
                _hordeVar[k] = variant;
                if (fgCount < MaxForegroundTracked) { _fgPos[fgCount] = new Vector2(wx, wz); _fgVar[fgCount] = variant; fgCount++; }
            }
        }

        private void RelaxPairwiseZombieSeparation(
            int count, float focusX, float focusZ, float alongX, float alongZ, float nearSep, float midSep, float farSep)
        {
            var maxSep = MathF.Max(nearSep, MathF.Max(midSep, farSep));
            for (var i = 0; i < count; i++)
            {
                var xi = _hordeX[i]; var zi = _hordeZ[i];
                var alongI = (xi - focusX) * alongX + (zi - focusZ) * alongZ;
                for (var j = i + 1; j < count; j++)
                {
                    var dx = xi - _hordeX[j];
                    if (MathF.Abs(dx) >= maxSep) continue;
                    var dz = zi - _hordeZ[j];
                    if (MathF.Abs(dz) >= maxSep) continue;
                    var maxAlong = MathF.Max(alongI, (_hordeX[j] - focusX) * alongX + (_hordeZ[j] - focusZ) * alongZ);
                    var minSep = maxAlong > 20f ? farSep : (maxAlong > 14f ? midSep : nearSep);
                    var dSq = dx * dx + dz * dz;
                    if (dSq >= minSep * minSep) continue;

                    float nx, nz, dist;
                    if (dSq > 1e-4f) { dist = MathF.Sqrt(dSq); nx = dx / dist; nz = dz / dist; }
                    else { dist = 0f; var ang = Hash01(i * 53 + j * 19) * MathF.Tau; nx = MathF.Cos(ang); nz = MathF.Sin(ang); }
                    var halfPush = (minSep - dist) * 0.52f;
                    xi += nx * halfPush; zi += nz * halfPush;
                    _hordeX[j] -= nx * halfPush; _hordeZ[j] -= nz * halfPush;
                }
                _hordeX[i] = xi; _hordeZ[i] = zi;
            }
        }

        private void EnforceHordeObstacles(int count, GodotWalkableSurfaceSampler surface)
        {
            for (var k = 0; k < count; k++)
            {
                var wx = _hordeX[k]; var wz = _hordeZ[k];
                var moved = TryPushOutsideBuildings(_nearbyBuildings, ref wx, ref wz, 1.85f, 20000 + k, 1.2f);
                if (surface != null && surface.ResolveParkedVehiclePushout(ref wx, ref wz)) moved = true;
                if (moved) { _hordeX[k] = wx; _hordeZ[k] = wz; }
            }
        }

        private bool HasCloseNeighbor(int idx, int count, float radiusM)
        {
            var x = _hordeX[idx]; var z = _hordeZ[idx];
            var rSq = radiusM * radiusM;
            for (var j = 0; j < count; j++)
            {
                if (j == idx) continue;
                var dx = _hordeX[j] - x;
                if (MathF.Abs(dx) >= radiusM) continue;
                var dz = _hordeZ[j] - z;
                if (MathF.Abs(dz) >= radiusM) continue;
                if (dx * dx + dz * dz < rSq) return true;
            }
            return false;
        }

        private int PickHordeCrowdVariant(int preferred, float wx, float wz, int fgCount, bool compactOnly)
        {
            if (!compactOnly) return PickNonRepeatingNearbyVariant(preferred, wx, wz, fgCount);
            for (var v = 0; v < ZombieVariantCount; v++) _nearestVarDistSq[v] = 1e9f;
            for (var i = 0; i < fgCount; i++)
            {
                var dx = wx - _fgPos[i].X; var dz = wz - _fgPos[i].Y;
                var dSq = dx * dx + dz * dz;
                var v = _fgVar[i];
                if (dSq < _nearestVarDistSq[v]) _nearestVarDistSq[v] = dSq;
            }
            var best = CompactZombieVariants[preferred % CompactZombieVariants.Length];
            var bestDistSq = -1f;
            for (var p = 0; p < CompactZombieVariants.Length; p++)
            {
                var cand = CompactZombieVariants[(preferred + p) % CompactZombieVariants.Length];
                if (_variantCounts[cand] >= MaxZombiesPerVariant) continue;
                var dSq = _nearestVarDistSq[cand];
                if (dSq > bestDistSq) { bestDistSq = dSq; best = cand; }
            }
            return best;
        }

        private static int PickVariantIndex(int id, float wx, float wz)
        {
            var cx = (int)MathF.Floor(wx * 0.25f);
            var cz = (int)MathF.Floor(wz * 0.25f);
            return (int)(((uint)((cx & 1) + ((cz & 1) << 1)) + HashU(id)) % ZombieVariantCount);
        }

        private static uint HashU(int x) { unchecked { var u = (uint)x * 0x9E3779B1u; u ^= u >> 16; u *= 0x85EBCA6Bu; u ^= u >> 13; return u; } }
        private static float Hash01(int x) => (HashU(x) & 0x00FFFFFFu) / 16777215f;
    }
}
