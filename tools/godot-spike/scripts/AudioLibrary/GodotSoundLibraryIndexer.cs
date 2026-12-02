// GodotSoundLibraryIndexer.cs — G47/L18 semantic scanner + disk-cached catalog of every real
// .wav/.ogg/.mp3 across the 10,275+ Zombera audio library (5 distinct footstep surface banks,
// curated day/night/rain/wind ambience loops, weapons, melee, zombies). In a thin checkout where
// binaries are gitignored, it falls back to the committed Unity .meta sidecars (1:1 clip manifest).
using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class SoundCatalog
    {
        public readonly Dictionary<string, List<string>> Banks =
            new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        public int TotalClips;
        public int CuratedBanks;   // banks sourced from 02_Shared/Audio/SFX
        public int UniversalClips; // clips from 03_ThirdParty/Universal Sound FX
        public bool FromCache;

        public List<string> Clips(string bank) =>
            Banks.TryGetValue(bank, out var l) ? l : null;
    }

    public static class GodotSoundLibraryIndexer
    {
        private const string CacheDir = @"A:\ZomberaTemp\worldsim-cache";
        private const string CacheFile = CacheDir + @"\audio-catalog-index.json";
        private const int SchemaVersion = 3;
        private static readonly string[] AudioExt = { ".wav", ".ogg", ".mp3" };

        // Relative to the Unity Assets/ parent (the worktree or main repo root).
        private static readonly string[] RelRoots =
        {
            @"Assets\02_Shared\Audio\SFX",
            @"Assets\02_Shared\Audio\Ambience",
            @"Assets\03_ThirdParty\Universal Sound FX",
            @"Assets\03_ThirdParty\Enviro 3 - Sky and Weather\SFX",
            @"Assets\Vefects\Explosions VFX URP\Audio\WAV",
            @"Assets\Vefects\Free Fire VFX URP\Audio",
            @"Assets\03_ThirdParty\Free Wood Door Pack\Audio",
        };

        // First substring hit wins; order matters (e.g. shotgun before gun, reload before gun).
        private static readonly (string needle, string bank)[] Rules =
        {
            ("suppress", "Gun.Suppressed"), ("silenc", "Gun.Suppressed"),
            ("shotgun", "Gun.Shotgun"), ("reload", "Gun.Reload"),
            ("casing", "Gun.Casing"), ("shell", "Gun.Casing"),
            ("pistol", "Gun.Pistol"), ("handgun", "Gun.Pistol"), ("rifle", "Gun.Pistol"), ("gun", "Gun.Pistol"),
            ("explo", "Explosion"), ("blast", "Explosion"), ("grenade", "Explosion"),
            ("fire", "Fire.Loop"), ("flame", "Fire.Loop"), ("burn", "Fire.Loop"),
            ("door_open", "Door.Open"), ("dooropen", "Door.Open"),
            ("door_close", "Door.Close"), ("doorclose", "Door.Close"), ("door", "Door.Open"),
            ("glass", "Window.Smash"),
            ("horn", "Vehicle.Horn"), ("crash", "Vehicle.Crash"),
            ("engine", "Vehicle.Engine"), ("motor", "Vehicle.Engine"), ("car", "Vehicle.Engine"),
            ("knife", "Takedown.Stab"), ("stab", "Takedown.Stab"), ("choke", "Takedown.Choke"),
            ("takedown", "Takedown.Blunt"),
            ("swing", "Melee.Swing"), ("parry", "Melee.Parry"), ("sword", "Melee.Hit"),
            ("punch", "Melee.Hit"), ("hit", "Melee.Hit"), ("melee", "Melee.Swing"),
            ("groan", "Zombie.Groan"), ("growl", "Zombie.Groan"), ("death", "Zombie.Death"),
            ("attack", "Zombie.Attack"), ("zombie", "Zombie.Groan"),
            ("ambient_day", "Ambience.Day"), ("calm_day", "Ambience.Day"),
            ("ambient_night", "Ambience.Night"), ("crickets", "Ambience.Night"),
            ("rain_suburban_heavy", "Ambience.RainHeavy"), ("rain_suburban_medium", "Ambience.RainLight"),
            ("rain", "Ambience.Rain"), ("thunder", "Ambience.Thunder"), ("storm", "Ambience.StormWind"),
            ("wind", "Ambience.Wind"), ("forest", "Ambience.Forest"), ("city", "Ambience.City"),
            ("ambien", "Ambience.City"),
            ("water", "Footstep.Water"), ("splash", "Footstep.Water"),
            ("wolf", "Animal.Wolf"), ("bear", "Animal.Bear"), ("horse", "Animal.Horse"), ("bird", "Animal.Bird"),
            ("click", "Ui.Click"), ("alert", "Ui.Alert"), ("ui_", "Ui.Click"),
            ("loot", "Loot.Pickup"), ("pickup", "Loot.Pickup"), ("coin", "Loot.Pickup"),
            ("build", "Build.Place"), ("place", "Build.Place"),
        };

        public static SoundCatalog BuildOrLoad(bool forceRebuild)
        {
            if (!forceRebuild)
            {
                var cached = TryLoad();
                if (cached != null) return cached;
            }
            var cat = Build();
            Save(cat);
            return cat;
        }

        public static int CuratedFolderCount()
        {
            var root = AssetsRoot();
            if (root == null) return 0;
            var sfx = Path.Combine(root, @"Assets\02_Shared\Audio\SFX");
            return Directory.Exists(sfx) ? Directory.GetDirectories(sfx).Length : 0;
        }

        private static string AssetsRoot()
        {
            if (Directory.Exists(@"A:\Zombera\Assets\03_ThirdParty\Universal Sound FX"))
                return @"A:\Zombera";
            var dir = ProjectSettings.GlobalizePath("res://").Replace('/', '\\').TrimEnd('\\');
            for (var i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                if (Directory.Exists(Path.Combine(dir, "Assets"))) return dir;
                dir = Path.GetDirectoryName(dir);
            }
            return null;
        }

        private static SoundCatalog Build()
        {
            var cat = new SoundCatalog();
            var root = AssetsRoot();
            if (root == null) return cat;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var curated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rel in RelRoots)
            {
                var abs = Path.Combine(root, rel);
                if (!Directory.Exists(abs)) continue;
                var isCuratedSfx = rel.Contains("02_Shared") && rel.EndsWith("SFX", StringComparison.OrdinalIgnoreCase);
                var isCuratedAmb = rel.Contains("02_Shared") && rel.EndsWith("Ambience", StringComparison.OrdinalIgnoreCase);
                var isUniversal = rel.Contains("Universal Sound FX");
                foreach (var file in Directory.EnumerateFiles(abs, "*", SearchOption.AllDirectories))
                {
                    var logical = LogicalAudioPath(file);
                    if (logical == null || !seen.Add(logical.ToLowerInvariant())) continue;
                    var bank = Categorize(logical, isCuratedSfx, isCuratedAmb);
                    if (bank == null) continue;
                    if (!cat.Banks.TryGetValue(bank, out var list)) { list = new List<string>(); cat.Banks[bank] = list; }
                    list.Add(logical);
                    cat.TotalClips++;
                    if (isCuratedSfx) curated.Add(bank);
                    if (isUniversal) cat.UniversalClips++;
                }
            }
            cat.CuratedBanks = curated.Count;
            return cat;
        }

        // Real audio path as-is; else a Unity "<clip>.<ext>.meta" sidecar mapped to its clip path.
        private static string LogicalAudioPath(string file)
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (Array.IndexOf(AudioExt, ext) >= 0) return file;
            if (ext == ".meta")
            {
                var inner = file.Substring(0, file.Length - 5);
                if (Array.IndexOf(AudioExt, Path.GetExtension(inner).ToLowerInvariant()) >= 0) return inner;
            }
            return null;
        }

        private static string Categorize(string path, bool isCuratedSfx, bool isCuratedAmb)
        {
            if (isCuratedSfx)
            {
                var folder = SegmentAfter(path, @"\SFX\");
                if (folder != null) return folder;
            }
            if (isCuratedAmb)
            {
                var ambFolder = SegmentAfter(path, @"\Ambience\");
                var mapped = MapCuratedAmbienceFolder(ambFolder);
                if (mapped != null) return mapped;
            }

            var low = path.ToLowerInvariant();
            if (low.Contains("footstep") || low.Contains(@"\footsteps\") || low.Contains("foot_"))
                return CategorizeFootstepSurface(low);

            foreach (var r in Rules)
                if (low.Contains(r.needle)) return r.bank;
            return "Misc";
        }

        private static string MapCuratedAmbienceFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return null;
            return folder.ToLowerInvariant() switch
            {
                "amb.day" => "Ambience.Day",
                "amb.night" => "Ambience.Night",
                "amb.city" => "Ambience.City",
                "amb.wind" => "Ambience.Wind",
                "amb.stormwind" => "Ambience.StormWind",
                "amb.rainlight" => "Ambience.RainLight",
                "amb.rainheavy" => "Ambience.RainHeavy",
                "thunder.distant" or "thunder.strike" => "Ambience.Thunder",
                _ => null
            };
        }

        private static string CategorizeFootstepSurface(string lowPath)
        {
            if (lowPath.Contains("gravel") || lowPath.Contains("stones_") || lowPath.Contains("rock_"))
                return "Footstep.Gravel";
            if (lowPath.Contains("water") || lowPath.Contains("mud") || lowPath.Contains("puddle") || lowPath.Contains("wet"))
                return "Footstep.Water";
            if (lowPath.Contains("wood"))
                return "Footstep.Wood";
            if (lowPath.Contains("grass"))
                return "Footstep.Grass";
            if (lowPath.Contains("dirt"))
                return "Footstep.Dirt";
            if (lowPath.Contains("asphalt"))
                return "Footstep.Asphalt";
            return "Footstep.Concrete";
        }

        private static string SegmentAfter(string path, string marker)
        {
            var i = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            var start = i + marker.Length;
            var end = path.IndexOf('\\', start);
            return end < 0 ? path.Substring(start) : path.Substring(start, end - start);
        }

        private static void Save(SoundCatalog cat)
        {
            var root = new Godot.Collections.Dictionary
            {
                ["v"] = SchemaVersion,
                ["total"] = cat.TotalClips,
                ["curated"] = cat.CuratedBanks,
                ["universal"] = cat.UniversalClips,
            };
            var banks = new Godot.Collections.Dictionary();
            foreach (var kv in cat.Banks)
            {
                var arr = new Godot.Collections.Array();
                foreach (var p in kv.Value) arr.Add(p);
                banks[kv.Key] = arr;
            }
            root["banks"] = banks;
            try
            {
                Directory.CreateDirectory(CacheDir);
                File.WriteAllText(CacheFile, Json.Stringify(root));
            }
            catch { /* cache is best-effort */ }
        }

        private static SoundCatalog TryLoad()
        {
            try
            {
                if (!File.Exists(CacheFile)) return null;
                var parsed = Json.ParseString(File.ReadAllText(CacheFile));
                if (parsed.VariantType != Variant.Type.Dictionary) return null;
                var root = parsed.AsGodotDictionary();
                if (root["v"].AsInt32() != SchemaVersion) return null;
                var cat = new SoundCatalog
                {
                    FromCache = true,
                    TotalClips = root["total"].AsInt32(),
                    CuratedBanks = root["curated"].AsInt32(),
                    UniversalClips = root["universal"].AsInt32(),
                };
                var banks = root["banks"].AsGodotDictionary();
                foreach (var key in banks.Keys)
                {
                    var list = new List<string>();
                    foreach (var v in banks[key].AsGodotArray()) list.Add(v.AsString());
                    cat.Banks[key.AsString()] = list;
                }
                return cat;
            }
            catch { return null; }
        }
    }
}
