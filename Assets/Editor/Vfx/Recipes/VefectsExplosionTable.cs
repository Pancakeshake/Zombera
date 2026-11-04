using System;
using System.Collections.Generic;
using System.IO;
using Zombera.Vfx;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    /// <summary>
    ///     One Vefects Explosions/Zap provider row. It records the exact pack prefab path and GUID (read from the
    ///     pack's .meta), the Mid "stripped" flag, the in-house Far fallback key and the budget hints. Pure data:
    ///     no Unity object is referenced here, so the table is testable without the editor.
    /// </summary>
    public sealed class VefectsExplosionEntry
    {
        public VefectsExplosionEntry(
            string keyId,
            string name,
            string nearPath,
            string nearGuid,
            bool midStripped,
            string inHouseFallbackKey,
            VfxCategory category,
            OverdrawClass overdraw,
            int prewarm,
            int max,
            bool largeNearCap,
            float lightSeconds,
            bool longLived = false)
        {
            KeyId = keyId;
            Name = name;
            NearPath = nearPath;
            NearGuid = nearGuid;
            MidStripped = midStripped;
            InHouseFallbackKey = inHouseFallbackKey;
            Category = category;
            Overdraw = overdraw;
            Prewarm = prewarm;
            Max = max;
            LargeNearCap = largeNearCap;
            LightSeconds = lightSeconds;
            LongLived = longLived;
        }

        public string KeyId { get; }

        public string Name { get; }

        public string NearPath { get; }

        public string NearGuid { get; }

        /// <summary>Mid uses the same prefab; the stripped variant is built by the pool, not by a second asset.</summary>
        public string MidPath => NearPath;

        /// <summary>Mid uses the same prefab through the pool's stripped instance set, not a separate asset.</summary>
        public bool MidStripped { get; }

        /// <summary>In-house key the resolver reaches when this pack prefab is absent; empty means no fallback.</summary>
        public string InHouseFallbackKey { get; }

        /// <summary>The Far form is the in-house provider's definition for this key (null means no Far form).</summary>
        public string FarFallbackKey => InHouseFallbackKey;

        public VfxCategory Category { get; }

        public OverdrawClass Overdraw { get; }

        public int Prewarm { get; }

        public int Max { get; }

        /// <summary>Large/Artillery/Hellfire/vehicle: one full instance in Near, extras play stripped.</summary>
        public bool LargeNearCap { get; }

        public float LightSeconds { get; }

        public bool LongLived { get; }

        public string DefinitionPath => VefectsExplosionTable.DefinitionRoot + "/" + Name + ".asset";

        public bool HasInHouseFallback => !string.IsNullOrEmpty(InHouseFallbackKey);
    }

    /// <summary>
    ///     Every §6.1 key mapped to the pack on disk plus the Zap electric/lightning keys. The paths are project
    ///     asset paths; <see cref="ValidateOnDisk" /> checks each path and .meta GUID against the live project and
    ///     lists every key whose prefab is missing.
    /// </summary>
    public static class VefectsExplosionTable
    {
        public const string ExplosionPackFolder = "Assets/Vefects/Explosions VFX URP";
        public const string ZapPackFolder = "Assets/Vefects/Zap VFX URP";
        public const string ProviderId = "VefectsExplosion";
        public const string GeneratedRoot = "Assets/01_Game/00_Framework/Vfx/Generated";
        public const string DefinitionRoot = GeneratedRoot + "/Definitions/Explosions";
        public const string ProviderFolder = GeneratedRoot + "/Providers";
        public const string ProviderPath = ProviderFolder + "/VefectsExplosionProvider.asset";

        private const string Family = ExplosionPackFolder + "/Explosions VFX";
        private const string Zap = ZapPackFolder + "/VFX/Zap/Particles";

        /// <summary>All §6.1 keys (the aerial row expanded) plus the Zap keys, in provider order.</summary>
        public static readonly string[] DesignKeys =
        {
            "explosion.small",
            "explosion.medium",
            "explosion.large",
            "explosion.vehicle",
            "explosion.grenade",
            "molotov.burst",
            "gas.cloud",
            "thermite",
            "thermite.looped",
            "explosion.water",
            "artillery",
            "explosion.hellfire",
            "explosion.small.aerial",
            "explosion.medium.aerial",
            "explosion.large.aerial",
            "explosion.vehicle.aerial",
            "molotov.burst.aerial",
            "gas.cloud.aerial",
            "explosion.hellfire.aerial",
            "electric.zap.red",
            "electric.zap.blue",
            "electric.zap.yellow",
            "electric.zap.green",
            "electric.zap.purple",
            "electric.zap.white",
            "electric.zap.black",
            "lightning.strike"
        };

        public static readonly VefectsExplosionEntry[] All =
        {
            Row("explosion.small", "ExplosionSmall", Family + "/Generic/Particles/VFX_Explosion_Generic_Small.prefab",
                "4a64e4f9c1516a74e81b07d1a763ae45", true, "explosion.small", OverdrawClass.Large, 2, 8, false, 0.4f),
            Row("explosion.medium", "ExplosionMedium", Family + "/Generic/Particles/VFX_Explosion_Generic.prefab",
                "6c1e2f03c65221b45b08f5a2c83edd12", true, "explosion.medium", OverdrawClass.Huge, 2, 6, false, 0.4f),
            Row("explosion.large", "ExplosionLarge", Family + "/Generic/Particles/VFX_Explosion_Generic_Large.prefab",
                "e386c4078306e8342a215b0828cee0e2", true, "explosion.large", OverdrawClass.Huge, 1, 4, true, 0.4f),
            Row("explosion.vehicle", "ExplosionVehicle", Family + "/Gasoline/Particles/VFX_Explosion_Gasoline_Large.prefab",
                "7aee3525cc2e4a94394005bf2bb5a184", true, "explosion.large", OverdrawClass.Huge, 1, 3, true, 0.4f),
            Row("explosion.grenade", "ExplosionGrenade", Family + "/Grenade/Particles/VFX_Explosion_Grenade.prefab",
                "d87894083ed96434781bc753e4034bad", true, "explosion.medium", OverdrawClass.Medium, 1, 6, false, 0.4f),
            Row("molotov.burst", "MolotovBurst", Family + "/Molotov/Particles/VFX_Explosion_Molotov.prefab",
                "27bfd1c5f0db3a646935e35691907afa", true, string.Empty, OverdrawClass.Medium, 1, 4, false, 0.4f),
            Row("gas.cloud", "GasCloud", Family + "/Gas Grenade/Particles/VFX_Explosion_Gas.prefab",
                "2057cf7092bf2f14db57caf903d8b0c8", true, string.Empty, OverdrawClass.Medium, 1, 4, false, 0.4f),
            Row("thermite", "Thermite", Family + "/Thermite/Particles/VFX_Thermite_Grenade_01_5s.prefab",
                "614a5d052ddb18b49982048a6efd8777", true, string.Empty, OverdrawClass.Medium, 1, 4, false, 0.4f),
            Row("thermite.looped", "ThermiteLooped", Family + "/Thermite/Particles/VFX_Thermite_Grenade_01_Looped.prefab",
                "5edad8c5b3deb1e48b6db16d6b09ef94", true, string.Empty, VfxCategory.Fire, OverdrawClass.Medium, 1, 4, false, 0f, true),
            Row("explosion.water", "ExplosionWater", Family + "/Water/Particles/VFX_Explosion_Water_Big.prefab",
                "a255d49fa9fc9dc4da72a8e85724b9e1", true, string.Empty, OverdrawClass.Medium, 1, 3, false, 0.4f),
            Row("artillery", "Artillery", Family + "/Artillery/Particles/VFX_Explosion_Artillery.prefab",
                "a07015aced5f46a4fae3b59e848d9a9e", true, "explosion.large", OverdrawClass.Huge, 1, 3, true, 0.4f),
            Row("explosion.hellfire", "ExplosionHellfire", Family + "/Toxic Hellfire/Particles/VFX_Explosion_Toxic_Hellfire_Large.prefab",
                "11c2b238cab87fc45bbe66cfd840654e", true, "explosion.large", OverdrawClass.Huge, 1, 3, true, 0.4f),
            Row("explosion.small.aerial", "ExplosionSmallAerial", Family + "/Generic/Particles/VFX_Explosion_Generic_Small_Aerial.prefab",
                "870a77d1397f62842b066574a45d3ecd", true, "explosion.small", OverdrawClass.Medium, 1, 4, false, 0.4f),
            Row("explosion.medium.aerial", "ExplosionMediumAerial", Family + "/Generic/Particles/VFX_Explosion_Generic_Aerial.prefab",
                "765e654afbdb32d4983bdfb200079153", true, "explosion.medium", OverdrawClass.Large, 1, 4, false, 0.4f),
            Row("explosion.large.aerial", "ExplosionLargeAerial", Family + "/Generic/Particles/VFX_Explosion_Generic_Large_Aerial.prefab",
                "708a0ff3711a516488845d3a088553f3", true, "explosion.large", OverdrawClass.Huge, 1, 3, true, 0.4f),
            Row("explosion.vehicle.aerial", "ExplosionVehicleAerial", Family + "/Gasoline/Particles/VFX_Explosion_Gasoline_Large_Aerial.prefab",
                "4e3f6ec5f1744eb40911ab20404578ad", true, "explosion.large", OverdrawClass.Huge, 1, 3, true, 0.4f),
            Row("molotov.burst.aerial", "MolotovBurstAerial", Family + "/Molotov/Particles/VFX_Explosion_Molotov_Aerial.prefab",
                "6cc47a331d779ee44bdc7dc0816f283b", true, string.Empty, OverdrawClass.Medium, 1, 4, false, 0.4f),
            Row("gas.cloud.aerial", "GasCloudAerial", Family + "/Gas Grenade/Particles/VFX_Explosion_Gas_Aerial.prefab",
                "274f65e55b72d0942aefa95726bde1c4", true, string.Empty, OverdrawClass.Medium, 1, 4, false, 0.4f),
            Row("explosion.hellfire.aerial", "ExplosionHellfireAerial", Family + "/Toxic Hellfire/Particles/VFX_Explosion_Toxic_Hellfire_Large_Aerial.prefab",
                "e03cb1dfb49ca544eb46f754fde6fa52", true, "explosion.large", OverdrawClass.Huge, 1, 3, true, 0.4f),
            Row("electric.zap.red", "ElectricZapRed", Zap + "/VFX_Zap_01_Red.prefab",
                "00dd6efc06d3d904f8c54712b85f5042", false, string.Empty, VfxCategory.Impact, OverdrawClass.Small, 2, 12, false, 0.2f),
            Row("electric.zap.blue", "ElectricZapBlue", Zap + "/VFX_Zap_02_Blue.prefab",
                "390cc74915d4a054bbd897e1885047a4", false, string.Empty, VfxCategory.Impact, OverdrawClass.Small, 2, 12, false, 0.2f),
            Row("electric.zap.yellow", "ElectricZapYellow", Zap + "/VFX_Zap_03_Yellow.prefab",
                "6839a8d6998e86d4282063ffdacb0c15", false, string.Empty, VfxCategory.Impact, OverdrawClass.Small, 2, 12, false, 0.2f),
            Row("electric.zap.green", "ElectricZapGreen", Zap + "/VFX_Zap_04_Green.prefab",
                "3080c759db530704a8f03001836d8c76", false, string.Empty, VfxCategory.Impact, OverdrawClass.Small, 2, 12, false, 0.2f),
            Row("electric.zap.purple", "ElectricZapPurple", Zap + "/VFX_Zap_05_Purple.prefab",
                "b9006bf1a0b6b994bbe0d867a1c2f33a", false, string.Empty, VfxCategory.Impact, OverdrawClass.Small, 2, 12, false, 0.2f),
            Row("electric.zap.white", "ElectricZapWhite", Zap + "/VFX_Zap_06_White.prefab",
                "543d521d2176ace4aba4667ddca92d97", false, string.Empty, VfxCategory.Impact, OverdrawClass.Small, 2, 12, false, 0.2f),
            Row("electric.zap.black", "ElectricZapBlack", Zap + "/VFX_Zap_07_Black.prefab",
                "6e19186c425546840baabfaf7ea829f8", false, string.Empty, VfxCategory.Impact, OverdrawClass.Small, 2, 12, false, 0.2f),
            // The Sci-Fi electric large is the storm strike: blue-white, scaled, and it keeps every table GUID
            // unique (the Zap white/blue prefabs already belong to electric.zap.white/blue).
            Row("lightning.strike", "LightningStrike", Family + "/Sci-Fi/Particles/VFX_Explosion_Electric_Sci-Fi_Large.prefab",
                "ee7e106afc4325242a973e4064ab6547", true, "explosion.medium", VfxCategory.Explosion, OverdrawClass.Large, 1, 3, false, 0.4f)
        };

        public static VefectsExplosionEntry Find(string keyId)
        {
            for (var i = 0; i < All.Length; i++)
            {
                if (string.Equals(All[i].KeyId, keyId, StringComparison.Ordinal)) return All[i];
            }

            return null;
        }

        /// <summary>Checks every table prefab and .meta GUID under a project root; false means something is wrong.</summary>
        public static bool ValidateOnDisk(string projectRoot, List<string> failures)
        {
            if (failures == null) return false;
            if (string.IsNullOrEmpty(projectRoot) || !Directory.Exists(projectRoot))
            {
                failures.Add("project root does not exist: " + projectRoot);
                return false;
            }

            var ok = true;
            var seen = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < All.Length; i++)
            {
                var entry = All[i];
                if (!entry.NearPath.StartsWith("Assets/", StringComparison.Ordinal))
                {
                    failures.Add(entry.KeyId + ": path is not a project asset path: " + entry.NearPath);
                    ok = false;
                }

                var prefab = ToAbsolute(projectRoot, entry.NearPath);
                if (!File.Exists(prefab))
                {
                    failures.Add(entry.KeyId + ": missing prefab " + entry.NearPath);
                    ok = false;
                    continue;
                }

                var meta = prefab + ".meta";
                if (!File.Exists(meta))
                {
                    failures.Add(entry.KeyId + ": missing meta " + entry.NearPath + ".meta");
                    ok = false;
                    continue;
                }

                var guid = ReadMetaGuid(meta);
                if (!string.Equals(guid, entry.NearGuid, StringComparison.OrdinalIgnoreCase))
                {
                    failures.Add(entry.KeyId + ": GUID mismatch, table " + entry.NearGuid + " but .meta " + guid);
                    ok = false;
                }

                if (seen.TryGetValue(entry.NearGuid, out var other))
                {
                    failures.Add(entry.KeyId + ": duplicate GUID with " + other + " (" + entry.NearGuid + ")");
                    ok = false;
                }
                else
                {
                    seen.Add(entry.NearGuid, entry.KeyId);
                }
            }

            return ok;
        }

        /// <summary>Keys whose prefab is not on disk; empty when the pack is complete. Never throws.</summary>
        public static string[] MissingPrefabKeys(string projectRoot)
        {
            var missing = new List<string>(4);
            if (string.IsNullOrEmpty(projectRoot) || !Directory.Exists(projectRoot)) return missing.ToArray();

            for (var i = 0; i < All.Length; i++)
            {
                if (!File.Exists(ToAbsolute(projectRoot, All[i].NearPath))) missing.Add(All[i].KeyId);
            }

            return missing.ToArray();
        }

        public static string ReadMetaGuid(string metaPath)
        {
            if (string.IsNullOrEmpty(metaPath) || !File.Exists(metaPath)) return string.Empty;
            var lines = File.ReadAllLines(metaPath);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (!line.StartsWith("guid:", StringComparison.Ordinal)) continue;
                return line.Substring(5).Trim();
            }

            return string.Empty;
        }

        public static string ToAbsolute(string projectRoot, string assetPath)
        {
            return Path.Combine(projectRoot, assetPath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static VefectsExplosionEntry Row(
            string keyId,
            string name,
            string nearPath,
            string nearGuid,
            bool midStripped,
            string fallback,
            OverdrawClass overdraw,
            int prewarm,
            int max,
            bool largeNearCap,
            float lightSeconds,
            bool longLived = false)
        {
            return new VefectsExplosionEntry(
                keyId, name, nearPath, nearGuid, midStripped, fallback, VfxCategory.Explosion,
                overdraw, prewarm, max, largeNearCap, lightSeconds, longLived);
        }

        private static VefectsExplosionEntry Row(
            string keyId,
            string name,
            string nearPath,
            string nearGuid,
            bool midStripped,
            string fallback,
            VfxCategory category,
            OverdrawClass overdraw,
            int prewarm,
            int max,
            bool largeNearCap,
            float lightSeconds,
            bool longLived = false)
        {
            return new VefectsExplosionEntry(
                keyId, name, nearPath, nearGuid, midStripped, fallback, category,
                overdraw, prewarm, max, largeNearCap, lightSeconds, longLived);
        }
    }
}
