// UnityAudioCatalog.cs — Read-only scanner for Zombera's real Unity SFX, Ambience, and UI
// audio banks under Assets/02_Shared/Audio/ so Game Sim plays authentic Unity sound effects.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ZomberaOrchHub.WorldSim.Playtest
{
    public sealed class UnityAudioManifest
    {
        public int TotalClips { get; set; }
        public int BankCount { get; set; }
        public Dictionary<string, List<string>> Banks { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public static class UnityAudioCatalog
    {
        private const string AudioRootRel = "Assets/02_Shared/Audio";

        private static readonly (string Key, string SubFolder)[] BankMap =
        {
            ("gun.pistol", "SFX/Gun.PistolFire"),
            ("gun.rifle", "SFX/Gunshot"),
            ("gun.shotgun", "SFX/Gun.ShotgunFire"),
            ("gun.suppressed", "SFX/Gun.SuppressedFire"),
            ("gun.reload", "SFX/Gun.Reload"),
            ("gun.reload_done", "SFX/Gun.ReloadDone"),
            ("gun.dryfire", "SFX/Gun.DryFire"),
            ("gun.explosion", "SFX/Gun.Explosion"),
            ("casing.pistol", "SFX/Casing.Pistol"),
            ("casing.rifle", "SFX/Casing.Rifle"),
            ("casing.shotgun", "SFX/Casing.Shotgun"),
            ("melee.swing", "SFX/Melee.Swing"),
            ("melee.hit", "SFX/Melee.HitFlesh"),
            ("melee.block", "SFX/Melee.Block"),
            ("bullet.flesh", "SFX/Bullet.ImpactFlesh"),
            ("bullet.world", "SFX/Bullet.ImpactWorld"),
            ("zombie.groan", "SFX/Zombie.Groan"),
            ("zombie.attack", "SFX/Zombie.Attack"),
            ("zombie.death", "SFX/Zombie.Death"),
            ("footstep.concrete", "SFX/Footstep.Concrete"),
            ("footstep.dirt", "SFX/Footstep.Dirt"),
            ("footstep.wood", "SFX/Footstep.Wood"),
            ("build.place", "SFX/Build.Place"),
            ("door.open", "SFX/Door.Open"),
            ("door.close", "SFX/Door.Close"),
            ("loot.pickup", "SFX/Loot.Pickup"),
            ("car.engine", "SFX/Car.EngineLoop"),
            ("car.horn", "SFX/Car.Horn"),
            ("amb.day", "Ambience/Amb.Day"),
            ("amb.night", "Ambience/Amb.Night"),
            ("amb.rain_light", "Ambience/Amb.RainLight"),
            ("amb.rain_heavy", "Ambience/Amb.RainHeavy"),
            ("amb.storm_wind", "Ambience/Amb.StormWind"),
            ("amb.city", "Ambience/Amb.City"),
            ("thunder.strike", "Ambience/Thunder.Strike"),
            ("thunder.distant", "Ambience/Thunder.Distant"),
            ("ui.click", "UI/UI.Click"),
            ("ui.confirm", "UI/UI.Confirm")
        };

        public static UnityAudioManifest Load(string repoRoot)
        {
            var manifest = new UnityAudioManifest();
            if (string.IsNullOrWhiteSpace(repoRoot)) return manifest;

            var audioRoot = Path.Combine(repoRoot, "Assets", "02_Shared", "Audio");
            if (!Directory.Exists(audioRoot)) return manifest;

            var total = 0;
            foreach (var (key, subFolder) in BankMap)
            {
                var dir = Path.Combine(audioRoot, subFolder.Replace('/', Path.DirectorySeparatorChar));
                if (!Directory.Exists(dir)) continue;

                var clips = Directory.EnumerateFiles(dir, "*.*", SearchOption.TopDirectoryOnly)
                    .Where(IsSupportedAudioFile)
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                    .Take(6)
                    .Select(p => $"{AudioRootRel}/{subFolder}/{Path.GetFileName(p)}")
                    .ToList();

                if (clips.Count == 0) continue;
                manifest.Banks[key] = clips;
                total += clips.Count;
            }

            manifest.BankCount = manifest.Banks.Count;
            manifest.TotalClips = total;
            return manifest;
        }

        public static bool TryResolveSafeAudioPath(string repoRoot, string relPath, out string fullPath, out string mime)
        {
            fullPath = "";
            mime = "";
            if (string.IsNullOrWhiteSpace(repoRoot) || string.IsNullOrWhiteSpace(relPath)) return false;

            var norm = relPath.Replace('\\', '/').TrimStart('/');
            if (norm.Contains("..", StringComparison.Ordinal)) return false;
            if (!norm.StartsWith(AudioRootRel + "/", StringComparison.OrdinalIgnoreCase)) return false;

            var ext = Path.GetExtension(norm).ToLowerInvariant();
            mime = ext switch
            {
                ".wav" => "audio/wav",
                ".ogg" => "audio/ogg",
                ".mp3" => "audio/mpeg",
                _ => ""
            };
            if (string.IsNullOrEmpty(mime)) return false;

            var rootFull = Path.GetFullPath(Path.Combine(repoRoot, "Assets", "02_Shared", "Audio"));
            var candidate = Path.GetFullPath(Path.Combine(repoRoot, norm.Replace('/', Path.DirectorySeparatorChar)));
            if (!candidate.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) return false;
            if (!File.Exists(candidate)) return false;

            fullPath = candidate;
            return true;
        }

        private static bool IsSupportedAudioFile(string path)
        {
            var ext = Path.GetExtension(path);
            return ext.Equals(".wav", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".ogg", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase);
        }
    }
}

