// GodotSoundLibraryRouter.Prewarm.cs — G47/L18 bounded core audio bank pre-warmer & alias resolver.
// Warms up to 16 everyday gameplay clips (including all 5 footstep surfaces) within a strict 120 ms
// startup budget when unmuted, and skips disk decode cleanly under --audio-driver Dummy (zero CPU waste).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotSoundLibraryRouter
    {
        private const int DefaultPrewarmMaxClips = 16;
        private const int DefaultPrewarmBudgetMs = 120;
        private const long MaxPrewarmClipBytes = 2_000_000L;

        private readonly record struct CoreBankSpec(
            string LogicalName, string[] Aliases, string PreferHint, string[] AvoidHints, bool IsLoop = false);

        private static readonly string[] AvoidLoopHints = { "_loop", "x8_loop" };

        private static readonly CoreBankSpec[] CorePrewarmSpecs =
        {
            new("Gunshot.Rifle", new[] { "Gunshot.Rifle", "Gunshot", "Gun.PistolFire", "Gun.Pistol" }, "firearm", new[] { "nailgun", "_loop" }),
            new("Gunshot.Pistol", new[] { "Gunshot.Pistol", "Gun.PistolFire", "Gun.Pistol" }, "handgun", new[] { "nailgun", "_loop" }),
            new("Melee.Slash", new[] { "Melee.Slash", "Melee.Swing" }, "swing", AvoidLoopHints),
            new("Melee.Hit", new[] { "Melee.HitFlesh", "Melee.Hit" }, "hit", new[] { "golf", "_loop" }),
            new("Zombie.Groan", new[] { "Zombie.Groan" }, "zombie", AvoidLoopHints),
            new("Zombie.Rise", new[] { "Zombie.Rise", "Zombie.Attack", "Zombie.Groan" }, "monster", AvoidLoopHints),
            new("Footstep.Asphalt", new[] { "Footstep.Asphalt", "Footstep.Concrete" }, "rr", AvoidLoopHints),
            new("Footstep.Grass", new[] { "Footstep.Grass", "Footstep.Dirt", "Footstep.Concrete" }, "rr", AvoidLoopHints),
            new("Footstep.Wood", new[] { "Footstep.Wood", "Footstep.Concrete" }, "rr", AvoidLoopHints),
            new("Footstep.Water", new[] { "Footstep.Water", "Footstep.Concrete" }, "rr", AvoidLoopHints),
            new("Footstep.Gravel", new[] { "Footstep.Gravel", "Footstep.Dirt", "Footstep.Concrete" }, "rr", AvoidLoopHints),
            new("Door.Open", new[] { "Door.Open" }, "door", new[] { "train", "_loop" }),
            new("Window.Smash", new[] { "Window.Smash", "Melee.BlockBreak", "Explosion" }, "glass", AvoidLoopHints),
            new("Fire.Loop", new[] { "Fire.Loop" }, "fire", new[] { "siren", "firetruck", "afterburner", "firework" }, IsLoop: true),
            new("Rain.Loop", new[] { "Ambience.RainLight", "Ambience.RainHeavy", "Ambience.Rain", "Ambience.Thunder" }, "rain", new[] { "train", "terrain", "magic", "spell" }, IsLoop: true),
            new("Ui.Click", new[] { "Ui.Click" }, "button", AvoidLoopHints),
        };

        private static readonly Dictionary<string, string[]> BankAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Gunshot.Rifle"] = new[] { "Gunshot.Rifle", "Gunshot", "Gun.PistolFire", "Gun.Pistol" },
            ["Gunshot.Pistol"] = new[] { "Gunshot.Pistol", "Gun.PistolFire", "Gun.Pistol" },
            ["Melee.Slash"] = new[] { "Melee.Slash", "Melee.Swing" },
            ["Melee.Hit"] = new[] { "Melee.Hit", "Melee.HitFlesh" },
            ["Zombie.Rise"] = new[] { "Zombie.Rise", "Zombie.Attack", "Zombie.Groan" },
            ["Footstep.Asphalt"] = new[] { "Footstep.Asphalt", "Footstep.Concrete" },
            ["Footstep.Concrete"] = new[] { "Footstep.Concrete", "Footstep.Asphalt" },
            ["Footstep.Grass"] = new[] { "Footstep.Grass", "Footstep.Dirt", "Footstep.Concrete" },
            ["Footstep.Dirt"] = new[] { "Footstep.Dirt", "Footstep.Grass", "Footstep.Concrete" },
            ["Footstep.Wood"] = new[] { "Footstep.Wood", "Footstep.Concrete" },
            ["Footstep.Water"] = new[] { "Footstep.Water", "Footstep.Concrete" },
            ["Footstep.Wet"] = new[] { "Footstep.Water", "Footstep.Concrete" },
            ["Footstep.Gravel"] = new[] { "Footstep.Gravel", "Footstep.Dirt", "Footstep.Concrete" },
            ["Window.Smash"] = new[] { "Window.Smash", "Melee.BlockBreak", "Explosion" },
            ["Rain.Loop"] = new[] { "Ambience.RainLight", "Ambience.RainHeavy", "Ambience.Rain", "Ambience.Thunder" },
            ["Ambience.Rain"] = new[] { "Ambience.Rain", "Ambience.RainHeavy", "Ambience.RainLight" },
            ["Ambience.RainRoof"] = new[] { "Ambience.RainLight", "Ambience.Rain", "Ambience.RainHeavy" },
            ["Ambience.Day"] = new[] { "Ambience.Day", "Ambience.City", "Ambience.Forest", "Ambience.Wind" },
            ["Ambience.Night"] = new[] { "Ambience.Night", "Ambience.Wind", "Ambience.City" },
        };

        public bool IsBankPrewarmed(string bankKey) =>
            !string.IsNullOrWhiteSpace(bankKey) &&
            _prewarmedFirstPath.TryGetValue(bankKey, out var path) &&
            _clips.ContainsKey(path);

        public int PrewarmCoreBanks(
            int maxClips = DefaultPrewarmMaxClips,
            int budgetMs = DefaultPrewarmBudgetMs,
            bool allowInDummyForSelfTest = false)
        {
            if (_catalog == null || maxClips <= 0 || budgetMs <= 0) return 0;
            if (_isDummyDriver && !allowInDummyForSelfTest) return 0;

            var cap = Math.Min(maxClips, DefaultPrewarmMaxClips);
            var sw = Stopwatch.StartNew();
            var loadedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var warmedClips = 0;
            var warmedBanks = 0;

            foreach (var spec in CorePrewarmSpecs)
            {
                if (warmedClips >= cap || sw.ElapsedMilliseconds >= budgetMs) break;
                if (TryPrewarmSpec(spec, loadedPaths, recordPrimary: true))
                {
                    warmedClips++;
                    warmedBanks++;
                }
            }

            sw.Stop();
            _prewarmedClips = warmedClips;
            _prewarmedBanks = warmedBanks;
            _prewarmElapsedMs = sw.ElapsedMilliseconds;
            return warmedClips;
        }

        private bool TryPrewarmSpec(CoreBankSpec spec, HashSet<string> loadedPaths, bool recordPrimary)
        {
            var list = ResolveBankList(spec.Aliases, out var resolvedKey);
            if (list == null || list.Count == 0) return false;
            var path = SelectPrewarmClip(list, spec, loadedPaths);
            if (string.IsNullOrEmpty(path)) return false;
            var stream = LoadClip(path, spec.IsLoop);
            if (stream == null) return false;
            loadedPaths.Add(path);
            if (recordPrimary)
            {
                _prewarmedFirstPath[spec.LogicalName] = path;
                _prewarmedFirstPath[resolvedKey] = path;
                if (string.Equals(spec.LogicalName, "Footstep.Asphalt", StringComparison.OrdinalIgnoreCase))
                    _prewarmedFirstPath["Footstep.Concrete"] = path;
            }
            return true;
        }

        private List<string> ResolveBankList(string[] aliases, out string resolvedKey)
        {
            foreach (var alias in aliases)
            {
                var list = _catalog?.Clips(alias);
                if (list != null && list.Count > 0) { resolvedKey = alias; return list; }
            }
            resolvedKey = "";
            return null;
        }

        private static string SelectPrewarmClip(List<string> list, CoreBankSpec spec, HashSet<string> skip)
        {
            var scanLimit = Math.Min(list.Count, 64);
            string best = null;
            var bestScore = int.MinValue;
            for (var i = 0; i < scanLimit; i++)
            {
                var path = list[i];
                if (skip.Contains(path) || !IsEligiblePrewarmFile(path)) continue;
                var score = ScorePrewarmCandidate(path, spec);
                if (score > bestScore) { bestScore = score; best = path; }
                if (score >= 45) break;
            }
            return best;
        }

        private static bool IsEligiblePrewarmFile(string path)
        {
            try
            {
                var info = new FileInfo(path);
                return info.Exists && info.Length > 44 && info.Length <= MaxPrewarmClipBytes;
            }
            catch { return false; }
        }

        private static int ScorePrewarmCandidate(string path, CoreBankSpec spec)
        {
            var lower = path.ToLowerInvariant();
            var score = lower.Contains(@"\02_shared\") ? 25 : 0;
            if (spec.IsLoop && lower.Contains("loop")) score += 20;
            if (!string.IsNullOrEmpty(spec.PreferHint) && lower.Contains(spec.PreferHint)) score += 20;
            foreach (var avoid in spec.AvoidHints)
                if (lower.Contains(avoid)) score -= 50;
            return score;
        }

        private List<string> ResolveBank(string bank, out string resolvedKey)
        {
            var direct = _catalog?.Clips(bank);
            if (direct != null && direct.Count > 0) { resolvedKey = bank; return direct; }
            if (!string.IsNullOrWhiteSpace(bank) && BankAliases.TryGetValue(bank, out var aliases))
                return ResolveBankList(aliases, out resolvedKey);
            resolvedKey = bank ?? "";
            return null;
        }

        private bool TryTakePrewarmed(string bank, string resolvedKey, List<string> list, out AudioStream stream)
        {
            stream = null;
            string warmPath = null;
            if (!string.IsNullOrEmpty(bank)) _prewarmedFirstPath.TryGetValue(bank, out warmPath);
            if (string.IsNullOrEmpty(warmPath)) _prewarmedFirstPath.TryGetValue(resolvedKey, out warmPath);
            if (string.IsNullOrEmpty(warmPath) || !_clips.TryGetValue(warmPath, out stream)) return false;
            var idx = list.FindIndex(p => string.Equals(p, warmPath, StringComparison.OrdinalIgnoreCase));
            RecordPickHistory(resolvedKey, idx >= 0 ? idx : 0);
            return true;
        }

        private bool VerifyPrewarmCacheHits()
        {
            var before = _clips.Count;
            if (before == 0) return false;
            var rifle = PickStream("Gunshot.Rifle", skipLoops: true, loop: false, allowInDummy: true);
            var slash = PickStream("Melee.Slash", skipLoops: true, loop: false, allowInDummy: true);
            var step = PickStream("Footstep.Concrete", skipLoops: true, loop: false, allowInDummy: true);
            return rifle != null && slash != null && step != null && _clips.Count == before;
        }
    }
}
