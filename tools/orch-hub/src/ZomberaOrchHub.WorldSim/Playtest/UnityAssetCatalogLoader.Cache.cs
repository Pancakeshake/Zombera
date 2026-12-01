// UnityAssetCatalogLoader.Cache.cs — Atomic, self-invalidating JSON disk cache for
// parsed Unity YAML asset graphs (Weapons, Clothing, Items), avoiding ~480 ms of
// repetitive per-file YAML scanning on warm Godot boots while auto-invalidating on
// any .asset or .asset.meta file addition, removal, size, or timestamp change (EXP-026).

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ZomberaOrchHub.WorldSim.Playtest
{
    public static partial class UnityAssetCatalogLoader
    {
        private const string YamlCacheVersion = "UNITY-YAML-v1";

        private sealed class CachedYamlGraphs
        {
            public List<UnityItemAssetDto> Items { get; set; } = new();
            public List<UnityWeaponAssetDto> Weapons { get; set; } = new();
            public List<UnityArmorAssetDto> Armors { get; set; } = new();
        }

        private static (
            Dictionary<string, UnityItemAssetDto> ItemsById,
            Dictionary<string, UnityWeaponAssetDto> WeaponsById,
            Dictionary<string, UnityWeaponAssetDto> WeaponsByItemId,
            Dictionary<string, UnityArmorAssetDto> ArmorsById,
            Dictionary<string, UnityArmorAssetDto> ArmorsByItemId)
        LoadOrScanYamlGraphs(string root)
        {
            var cachePath = ResolveYamlCachePath(root);
            if (!string.IsNullOrEmpty(cachePath) && TryReadYamlCache(cachePath, out var cached))
                return cached;

            var guidToPath = BuildGuidIndex(root);
            var rawItems = new List<(UnityItemAssetDto Item, string WeaponGuid, string ArmorGuid)>();
            var weaponsByPath = new Dictionary<string, (UnityWeaponAssetDto Weapon, string MeleeGuid)>(StringComparer.OrdinalIgnoreCase);
            var meleeByPath = new Dictionary<string, UnityMeleeWeaponAssetDto>(StringComparer.OrdinalIgnoreCase);
            var armorsByPath = new Dictionary<string, UnityArmorAssetDto>(StringComparer.OrdinalIgnoreCase);

            ScanYamlAssets(root, rawItems, weaponsByPath, meleeByPath, armorsByPath);
            var result = LinkAssetGraphs(guidToPath, rawItems, weaponsByPath, meleeByPath, armorsByPath);
            if (!string.IsNullOrEmpty(cachePath))
                WriteYamlCacheAtomic(cachePath, result.Item1, result.Item2, result.Item4);
            return result;
        }

        private static string ResolveYamlCachePath(string root)
        {
            if (string.Equals(Environment.GetEnvironmentVariable("ZOMBERA_DISABLE_WORLDSIM_CACHE"), "1", StringComparison.Ordinal))
                return null;
            var entries = new List<string>(256);
            foreach (var rel in AssetScanRoots)
            {
                var dirPath = Path.Combine(root, rel);
                if (!Directory.Exists(dirPath)) continue;
                var dir = new DirectoryInfo(dirPath);
                foreach (var fi in dir.EnumerateFiles("*.asset*", SearchOption.AllDirectories))
                {
                    if (!fi.Name.EndsWith(".asset", StringComparison.OrdinalIgnoreCase)
                        && !fi.Name.EndsWith(".asset.meta", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var rp = Path.GetRelativePath(root, fi.FullName).ToLowerInvariant();
                    entries.Add($"{rp}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}");
                }
            }
            entries.Sort(StringComparer.Ordinal);
            var sb = new StringBuilder(entries.Count * 48 + 32);
            sb.Append(YamlCacheVersion).Append('|').Append(entries.Count);
            for (var i = 0; i < entries.Count; i++) sb.Append('\n').Append(entries[i]);
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant().Substring(0, 16);
            var cacheDir = Directory.Exists(@"A:\ZomberaTemp")
                ? Path.Combine(@"A:\ZomberaTemp", "worldsim-cache")
                : Path.Combine(Path.GetTempPath(), "zombera-worldsim-cache");
            return Path.Combine(cacheDir, $"unity-yaml-{hash}.json");
        }

        private static bool TryReadYamlCache(
            string cachePath,
            out (Dictionary<string, UnityItemAssetDto>, Dictionary<string, UnityWeaponAssetDto>, Dictionary<string, UnityWeaponAssetDto>,
                Dictionary<string, UnityArmorAssetDto>, Dictionary<string, UnityArmorAssetDto>) result)
        {
            result = default;
            if (!File.Exists(cachePath)) return false;
            try
            {
                var dto = JsonSerializer.Deserialize<CachedYamlGraphs>(File.ReadAllBytes(cachePath));
                if (dto == null || dto.Items == null || dto.Weapons == null || dto.Armors == null) return false;

                var itemsById = new Dictionary<string, UnityItemAssetDto>(dto.Items.Count, StringComparer.OrdinalIgnoreCase);
                var weaponsById = new Dictionary<string, UnityWeaponAssetDto>(dto.Weapons.Count, StringComparer.OrdinalIgnoreCase);
                var weaponsByItem = new Dictionary<string, UnityWeaponAssetDto>(dto.Weapons.Count, StringComparer.OrdinalIgnoreCase);
                var armorsById = new Dictionary<string, UnityArmorAssetDto>(dto.Armors.Count, StringComparer.OrdinalIgnoreCase);
                var armorsByItem = new Dictionary<string, UnityArmorAssetDto>(dto.Armors.Count, StringComparer.OrdinalIgnoreCase);

                for (var i = 0; i < dto.Items.Count; i++)
                {
                    var it = dto.Items[i];
                    if (!string.IsNullOrWhiteSpace(it.ItemId)) itemsById[it.ItemId] = it;
                }
                for (var i = 0; i < dto.Weapons.Count; i++)
                {
                    var w = dto.Weapons[i];
                    if (!string.IsNullOrEmpty(w.WeaponId)) weaponsById[w.WeaponId] = w;
                    if (!string.IsNullOrEmpty(w.ItemId)) weaponsByItem[w.ItemId] = w;
                }
                for (var i = 0; i < dto.Armors.Count; i++)
                {
                    var a = dto.Armors[i];
                    if (!string.IsNullOrEmpty(a.ArmorId)) armorsById[a.ArmorId] = a;
                    if (!string.IsNullOrEmpty(a.ItemId)) armorsByItem[a.ItemId] = a;
                }
                result = (itemsById, weaponsById, weaponsByItem, armorsById, armorsByItem);
                return true;
            }
            catch { return false; }
        }

        private static void WriteYamlCacheAtomic(
            string cachePath,
            Dictionary<string, UnityItemAssetDto> itemsById,
            Dictionary<string, UnityWeaponAssetDto> weaponsById,
            Dictionary<string, UnityArmorAssetDto> armorsById)
        {
            var dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmpPath = $"{cachePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
            try
            {
                var dto = new CachedYamlGraphs
                {
                    Items = new List<UnityItemAssetDto>(itemsById.Values),
                    Weapons = new List<UnityWeaponAssetDto>(weaponsById.Values),
                    Armors = new List<UnityArmorAssetDto>(armorsById.Values)
                };
                File.WriteAllBytes(tmpPath, JsonSerializer.SerializeToUtf8Bytes(dto));
                File.Move(tmpPath, cachePath, overwrite: true);
            }
            catch { try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { } }
        }
    }
}
