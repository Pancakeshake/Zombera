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
            List<WorldSimBuildingMeta> nearbyBuildings, out float wx, out float wz, out float yaw)
        {
            // Re-hash up to 5 times if a candidate lands inside a building footprint so zombies
            // scatter naturally into the open street center instead of lining up along a wall edge!
            wx = focusX; wz = focusZ;
            var hasBldgs = nearbyBuildings != null && nearbyBuildings.Count > 0;
            for (var attempt = 0; attempt < 5; attempt++)
            {
                var seed = k * 37 + attempt * 1013 + 11;
                var pocketIdx = (int)(HashU(seed + 3) % (uint)HordePocketOffsets.Length);
                var pocket = HordePocketOffsets[pocketIdx];
                var u1 = Hash01(seed * 31 + 7);
                var u2 = Hash01(seed * 53 + 19);

                var shrink = 1f - attempt * 0.14f;
                var spreadX = (pocketIdx == 0 ? 7.5f : 8.8f) * shrink;
                var spreadZ = (pocketIdx == 0 ? 11.5f : 13.8f) * shrink;
                var r = MathF.Sqrt(0.05f + u1 * 0.95f);
                var ang = u2 * MathF.PI * 2f + (k / MathF.Max(1f, total)) * 0.85f;
                var drift = MathF.Sin(timeSec * (0.32f + (k % 5) * 0.06f) + k * 0.57f) * 0.38f;

                wx = focusX + pocket.X * shrink + MathF.Cos(ang) * (r * spreadX + drift);
                wz = focusZ + pocket.Y * shrink + MathF.Sin(ang) * (r * spreadZ + drift);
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

        public static void ComputeShowcaseExtraSlot(
            int k, int total, float focusX, float focusZ, float timeSec,
            List<WorldSimBuildingMeta> nearbyBuildings, out int id, out float wx, out float wz, out float yaw, out float speed)
        {
            id = 10000 + k;
            ComputeOrganicHordeSlot(k, Math.Max(1, total), focusX, focusZ, timeSec, nearbyBuildings, out wx, out wz, out _);
            var ex = wx - focusX; var ez = wz - focusZ;
            if (ex * ex + ez * ez < 6.4f * 6.4f)
            {
                var ang = (ex * ex + ez * ez > 1e-3f) ? MathF.Atan2(ez, ex) : Hash01(id) * MathF.PI * 2f;
                var r = 6.7f + Hash01(id + 37) * 2.4f;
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
