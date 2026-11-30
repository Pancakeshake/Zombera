// GodotTier1CrowdPool.Meshes.cs — Clothed static MultiMesh variant builders (3 distinct posed
// clothed zombie variants + clothed civilians & SWAT squad from uma_garments_male.glb),
// organic 5-pocket street horde layout (zero ring/donut), and OBB storefront/building clearance.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTier1CrowdPool
    {
        private static readonly string[] CivilianOutfit =
            { "G_Chest_Button_Up_Shirt", "G_Legs_Police_Pants", "G_Feet_Black_Canvas_Shoes" };
        private static readonly string[] SquadOutfit =
            { "G_Chest_Swat_Armour", "G_Legs_Swat_Pants", "G_Feet_Swat_Boots", "G_Helmet_Swat_Helmet", "G_Cape_Backpack" };
        private static readonly string[][] ZombieOutfits =
        {
            new[] { "G_Chest_Plaid_Jacket", "G_Legs_Police_Pants", "G_Feet_Black_Canvas_Shoes" },
            new[] { "G_Chest_Long_shirt", "G_Legs_Camo_Pants", "G_Feet_Swat_Boots" },
            new[] { "G_Chest_Denim_Jacket", "G_Legs_Suit_Pants", "G_Feet_Black_Dress_Shoes" }
        };

        private static readonly Vector2[] HordePocketOffsets =
        {
            new(0.0f, 0.5f),
            new(-7.5f, -5.8f),
            new(8.2f, -4.4f),
            new(-5.8f, 9.2f),
            new(7.4f, 8.6f)
        };

        private void BuildClothedCrowdMeshes(
            Node3D maleSourceScene, ZomberaAssetPaths paths, GodotGarmentLibrary garments,
            out ArrayMesh humanMesh, out ArrayMesh squadMesh, out ArrayMesh[] zombieMeshes)
        {
            var body = maleSourceScene ?? GodotGlbMeshExtractor.LoadScene(
                !string.IsNullOrEmpty(paths?.PlayerGlbPath) ? paths.PlayerGlbPath : paths?.FemaleGlbPath);
            var ownedBody = maleSourceScene == null && body != null;
            zombieMeshes = new ArrayMesh[ZombieVariantCount];

            try
            {
                humanMesh = GodotGlbMeshExtractor.ExtractClothedHumanoidMesh(
                    body, garments, CivilianOutfit, 1,
                    new Color(0.76f, 0.60f, 0.50f), new Color(0.58f, 0.62f, 0.68f),
                    new Color(0.24f, 0.27f, 0.32f), new Color(0.14f, 0.13f, 0.12f), out _humanBottomY);

                squadMesh = GodotGlbMeshExtractor.ExtractClothedHumanoidMesh(
                    body, garments, SquadOutfit, 1,
                    new Color(0.74f, 0.58f, 0.48f), new Color(0.24f, 0.30f, 0.26f),
                    new Color(0.18f, 0.22f, 0.20f), new Color(0.12f, 0.12f, 0.12f), out _);

                var zSkins = new[] { new Color(0.60f, 0.67f, 0.56f), new Color(0.56f, 0.62f, 0.58f), new Color(0.64f, 0.60f, 0.53f) };
                var zShirts = new[] { new Color(0.46f, 0.52f, 0.42f), new Color(0.42f, 0.48f, 0.54f), new Color(0.52f, 0.46f, 0.38f) };
                var zPants = new[] { new Color(0.24f, 0.25f, 0.28f), new Color(0.26f, 0.28f, 0.22f), new Color(0.22f, 0.21f, 0.20f) };
                var zBoots = new Color(0.13f, 0.12f, 0.11f);

                for (var v = 0; v < ZombieVariantCount; v++)
                {
                    zombieMeshes[v] = GodotGlbMeshExtractor.ExtractClothedHumanoidMesh(
                        body, garments, ZombieOutfits[v], 2 + v,
                        zSkins[v], zShirts[v], zPants[v], zBoots, out _zombieBottomY[v]);
                }
            }
            finally { if (ownedBody) body.Free(); }

            if (humanMesh == null) humanMesh = BuildFallbackBoxHumanoid(out _humanBottomY);
            if (squadMesh == null) squadMesh = humanMesh;
            for (var v = 0; v < ZombieVariantCount; v++)
                if (zombieMeshes[v] == null) { zombieMeshes[v] = humanMesh; _zombieBottomY[v] = _humanBottomY; }
        }

        private static StandardMaterial3D CreateClothedCrowdMaterial(bool moonlitZombie) => new()
        {
            VertexColorUseAsAlbedo = true,
            Roughness = moonlitZombie ? 0.74f : 0.72f,
            Metallic = 0.03f,
            RimEnabled = moonlitZombie,
            Rim = moonlitZombie ? 0.34f : 0f,
            RimTint = 0.30f,
            EmissionEnabled = moonlitZombie,
            Emission = moonlitZombie ? new Color(0.08f, 0.11f, 0.13f) : Colors.Black,
            EmissionEnergyMultiplier = moonlitZombie ? 0.26f : 0f
        };

        private static void ComputeOrganicHordeSlot(
            int k, int total, float focusX, float focusZ, float timeSec,
            List<WorldSimBuildingMeta> nearbyBuildings, out float wx, out float wz, out float yaw)
        {
            // 5 organic street pockets (including center vanguard) with hash jitter: zero circular ring/donut!
            var pocketIdx = (int)(HashU(k * 17 + 3) % (uint)HordePocketOffsets.Length);
            var pocket = HordePocketOffsets[pocketIdx];
            var u1 = Hash01(k * 31 + 7);
            var u2 = Hash01(k * 53 + 19);
            var u3 = Hash01(k * 89 + 41);

            var spread = pocketIdx == 0 ? 10.5f : 12.8f;
            var r = MathF.Sqrt(0.08f + u1 * 0.92f) * spread;
            var ang = u2 * MathF.PI * 2f + (k / MathF.Max(1f, total)) * 0.9f;
            var drift = MathF.Sin(timeSec * (0.32f + (k % 5) * 0.06f) + k * 0.57f) * 0.38f;

            var dx = pocket.X + MathF.Cos(ang) * (r + drift);
            var dz = pocket.Y + MathF.Sin(ang) * (r + drift) * 0.92f;
            wx = focusX + dx;
            wz = focusZ + dz;

            // Keep every zombie cleanly outside storefronts, porches, and building slabs.
            if (nearbyBuildings != null && nearbyBuildings.Count > 0)
                TryPushOutsideBuildings(nearbyBuildings, ref wx, ref wz, 2.2f);

            // Varied natural headings: blend inward pressure, down-street drift, and individual stagger.
            var inward = MathF.Atan2(focusX - wx, focusZ - wz);
            var scatter = (u3 - 0.5f) * 1.65f;
            yaw = (k % 3 == 0) ? (inward + scatter * 0.45f) : (inward + scatter);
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

        public static bool TryPushOutsideBuildings(
            List<WorldSimBuildingMeta> nearby, ref float x, ref float z, float padM = 2.0f)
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

                    var penX = hw - MathF.Abs(lx);
                    var penZ = hd - MathF.Abs(lz);
                    if (penX < penZ) lx = (lx >= 0f ? hw : -hw) + (lx >= 0f ? 0.35f : -0.35f);
                    else lz = (lz >= 0f ? hd : -hd) + (lz >= 0f ? 0.35f : -0.35f);

                    x = b.X + lx * c + lz * s;
                    z = b.Z - lx * s + lz * c;
                    moved = true; hitAny = true;
                }
                if (!hitAny) break;
            }
            return moved;
        }

        private static int PickVariantIndex(int id) => (int)(HashU(id) % ZombieVariantCount);
        private static uint HashU(int x) { unchecked { var u = (uint)x * 0x9E3779B1u; u ^= u >> 16; u *= 0x85EBCA6Bu; u ^= u >> 13; return u; } }
        private static float Hash01(int x) => (HashU(x) & 0x00FFFFFFu) / 16777215f;
    }
}
