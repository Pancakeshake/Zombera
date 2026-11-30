// GodotWorkshopModCatalog.cs — Deterministic local + Steam Workshop UGC mod catalog scanner.
// Scans user://mods/*/mod.json (and zombera-mod.json) and probes GodotSteam ISteamUGC
// subscribed items via cached StringName reflection with zero hard Steam binary dependency.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike.Networking
{
    public sealed class CoopModManifestDto
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Version { get; set; } = "0.1.0";
        public string Author { get; set; } = "";
        public string Description { get; set; } = "";
        public string Source { get; set; } = "local";
        public bool Enabled { get; set; } = true;
        public string Path { get; set; } = "";
        public ulong WorkshopItemId { get; set; }
    }

    public sealed class CoopModCatalogSnapshot
    {
        public bool Ok { get; init; } = true;
        public string LocalModsDir { get; init; } = "";
        public bool SteamWorkshopAvailable { get; init; }
        public int TotalCount { get; init; }
        public int LocalCount { get; init; }
        public int WorkshopCount { get; init; }
        public List<CoopModManifestDto> Mods { get; init; } = new();
    }

    public static class GodotWorkshopModCatalog
    {
        private const string LocalModsVirtual = "user://mods";
        private static readonly StringName SnSteam = new("Steam");
        private static readonly StringName SnGetSubscribedItems = new("getSubscribedItems");
        private static readonly StringName SnGetItemInstallInfo = new("getItemInstallInfo");

        public static CoopModCatalogSnapshot Scan(GodotSteamBridge steamBridge = null)
        {
            var localDir = ProjectSettings.GlobalizePath(LocalModsVirtual);
            var mods = new List<CoopModManifestDto>(16);
            var localCount = ScanLocalMods(localDir, mods);
            var steamAvailable = steamBridge != null && steamBridge.Probe().SteamInitialized;
            var workshopCount = steamAvailable ? ScanSteamWorkshopMods(mods) : 0;

            mods.Sort((a, b) => string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase));
            return new CoopModCatalogSnapshot
            {
                Ok = true,
                LocalModsDir = localDir,
                SteamWorkshopAvailable = steamAvailable,
                TotalCount = mods.Count,
                LocalCount = localCount,
                WorkshopCount = workshopCount,
                Mods = mods
            };
        }

        private static int ScanLocalMods(string rootDir, List<CoopModManifestDto> output)
        {
            if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir))
                return 0;

            var added = 0;
            string[] dirs;
            try { dirs = Directory.GetDirectories(rootDir); }
            catch { return 0; }

            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < dirs.Length; i++)
            {
                var manifestPath = FindManifestFile(dirs[i]);
                if (manifestPath == null) continue;
                var dto = ParseManifest(manifestPath, dirs[i], "local", 0UL);
                if (dto != null) { output.Add(dto); added++; }
            }
            return added;
        }

        private static int ScanSteamWorkshopMods(List<CoopModManifestDto> output)
        {
            if (!Engine.HasSingleton(SnSteam)) return 0;
            var steam = Engine.GetSingleton(SnSteam);
            if (steam == null || !steam.HasMethod(SnGetSubscribedItems)) return 0;

            var added = 0;
            try
            {
                var rawItems = steam.Call(SnGetSubscribedItems).AsGodotArray();
                if (rawItems == null) return 0;

                for (var i = 0; i < rawItems.Count; i++)
                {
                    var itemId = rawItems[i].AsUInt64();
                    if (itemId == 0UL) continue;
                    var folder = TryGetWorkshopFolder(steam, itemId);
                    var manifestPath = !string.IsNullOrEmpty(folder) ? FindManifestFile(folder) : null;
                    var dto = manifestPath != null
                        ? ParseManifest(manifestPath, folder, "steam_workshop", itemId)
                        : new CoopModManifestDto
                        {
                            Id = $"workshop_{itemId}",
                            Name = $"Steam Workshop Item {itemId}",
                            Version = "1.0.0",
                            Source = "steam_workshop",
                            Enabled = true,
                            Path = folder ?? "",
                            WorkshopItemId = itemId
                        };
                    if (dto != null) { output.Add(dto); added++; }
                }
            }
            catch { /* Steam UGC optional; never fail catalog scan */ }
            return added;
        }

        private static string TryGetWorkshopFolder(GodotObject steam, ulong itemId)
        {
            if (!steam.HasMethod(SnGetItemInstallInfo)) return "";
            try
            {
                var dict = steam.Call(SnGetItemInstallInfo, itemId).AsGodotDictionary();
                if (dict != null && dict.ContainsKey("folder"))
                    return dict["folder"].AsString() ?? "";
            }
            catch { /* ignore */ }
            return "";
        }

        private static string FindManifestFile(string modDir)
        {
            var primary = Path.Combine(modDir, "mod.json");
            if (File.Exists(primary)) return primary;
            var alt = Path.Combine(modDir, "zombera-mod.json");
            return File.Exists(alt) ? alt : null;
        }

        private static CoopModManifestDto ParseManifest(string manifestPath, string modDir, string source, ulong workshopId)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                var r = doc.RootElement;
                var folderName = Path.GetFileName(modDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                return new CoopModManifestDto
                {
                    Id = ReadStr(r, "id", folderName),
                    Name = ReadStr(r, "name", folderName),
                    Version = ReadStr(r, "version", "0.1.0"),
                    Author = ReadStr(r, "author", ""),
                    Description = ReadStr(r, "description", ""),
                    Source = source,
                    Enabled = ReadBool(r, "enabled", true),
                    Path = modDir,
                    WorkshopItemId = workshopId
                };
            }
            catch { return null; }
        }

        private static string ReadStr(JsonElement r, string key, string fallback) =>
            r.TryGetProperty(key, out var el) && el.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(el.GetString())
                ? el.GetString() : fallback;

        private static bool ReadBool(JsonElement r, string key, bool fallback) =>
            r.TryGetProperty(key, out var el) && (el.ValueKind == JsonValueKind.True || el.ValueKind == JsonValueKind.False)
                ? el.GetBoolean() : fallback;
    }
}
