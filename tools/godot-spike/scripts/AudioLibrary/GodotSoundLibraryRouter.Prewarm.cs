// GodotSoundLibraryRouter.Prewarm.cs — G47 bounded core audio bank pre-warmer & alias resolver.
// Warms up to 16 everyday gameplay clips within a strict 120 ms startup budget so the first
// gunshot, slash, groan, footstep, door, or UI click plays from RAM with zero disk-decode hitch.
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
            string LogicalName, string[] Aliases, string PreferHint, string[] AvoidHints);

        private static readonly CoreBankSpec[] CorePrewarmSpecs =
        {
            new("Gunshot.Rifle", new[] { "Gunshot.Rifle", "Gunshot", "Gun.PistolFire", "Gun.Pistol" }, "firearm", new[] { "nailgun" }),
            new("Gunshot.Pistol", new[] { "Gunshot.Pistol", "Gun.PistolFire", "Gun.Pistol" }, "handgun", new[] { "nailgun" }),
            new("Melee.Slash", new[] { "Melee.Slash", "Melee.Swing" }, "swing", Array.Empty<string>()),
            new("Melee.Hit", new[] { "Melee.HitFlesh", "Melee.Hit" }, "hit", new[] { "golf" }),
            new("Zombie.Groan", new[] { "Zombie.Groan" }, "zombie", Array.Empty<string>()),
            new("Zombie.Rise", new[] { "Zombie.Rise", "Zombie.Attack", "Zombie.Groan" }, "monster", Array.Empty<string>()),
            new("Footstep.Concrete", new[] { "Footstep.Concrete" }, "footstep_concrete", Array.Empty<string>()),
            new("Footstep.Grass", new[] { "Footstep.Grass", "Footstep.Dirt", "Footstep.Concrete" }, "footstep", Array.Empty<string>()),
            new("Door.Open", new[] { "Door.Open" }, "door", new[] { "train" }),
            new("Window.Smash", new[] { "Window.Smash", "Melee.BlockBreak", "Explosion" }, "glass", Array.Empty<string>()),
            new("Fire.Loop", new[] { "Fire.Loop" }, "fire", new[] { "siren", "firetruck", "afterburner", "firework" }),
            new("Rain.Loop", new[] { "Rain.Loop", "Ambience.Rain", "Ambience.Thunder" }, "rain", new[] { "train", "terrain", "magic", "spell" }),
            new("Ui.Click", new[] { "Ui.Click" }, "button", Array.Empty<string>()),
        };

        private static readonly Dictionary<string, string[]> BankAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Gunshot.Rifle"] = new[] { "Gunshot.Rifle", "Gunshot", "Gun.PistolFire", "Gun.Pistol" },
            ["Gunshot.Pistol"] = new[] { "Gunshot.Pistol", "Gun.PistolFire", "Gun.Pistol" },
            ["Melee.Slash"] = new[] { "Melee.Slash", "Melee.Swing" },
            ["Melee.Hit"] = new[] { "Melee.Hit", "Melee.HitFlesh" },
            ["Zombie.Rise"] = new[] { "Zombie.Rise", "Zombie.Attack", "Zombie.Groan" },
            ["Footstep.Grass"] = new[] { "Footstep.Grass", "Footstep.Dirt", "Footstep.Concrete" },
            ["Window.Smash"] = new[] { "Window.Smash", "Melee.BlockBreak", "Explosion" },
            ["Rain.Loop"] = new[] { "Rain.Loop", "Ambience.Rain", "Ambience.Thunder" },
        };

        public bool IsBankPrewarmed(string bankKey) =>
            !string.IsNullOrWhiteSpace(bankKey) &&
            _prewarmedFirstPath.TryGetValue(bankKey, out var path) &&
            _clips.ContainsKey(path);

        public int PrewarmCoreBanks(int maxClips = DefaultPrewarmMaxClips, int budgetMs = DefaultPrewarmBudgetMs)
        {
            if (_catalog == null || maxClips <= 0 || budgetMs <= 0) return 0;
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

            // Fill remaining slots (up to cap=16) with second round-robin variants for hot combat/footstep banks.
            for (var i = 0; i < 3 && warmedClips < cap && sw.ElapsedMilliseconds < budgetMs; i++)
            {
                var idx = i == 2 ? 6 : i; // Gunshot.Rifle, Gunshot.Pistol, Footstep.Concrete
                if (TryPrewarmSpec(CorePrewarmSpecs[idx], loadedPaths, recordPrimary: false))
                    warmedClips++;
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
            var stream = LoadClip(path);
            if (stream == null) return false;
            loadedPaths.Add(path);
            if (recordPrimary)
            {
                _prewarmedFirstPath[spec.LogicalName] = path;
                _prewarmedFirstPath[resolvedKey] = path;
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
                if (score >= 40) break;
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
            _lastPick[resolvedKey] = idx >= 0 ? idx : 0;
            return true;
        }

        private bool VerifyPrewarmCacheHits()
        {
            var before = _clips.Count;
            if (before == 0) return false;
            var rifle = PickStream("Gunshot.Rifle");
            var slash = PickStream("Melee.Slash");
            var step = PickStream("Footstep.Concrete");
            return rifle != null && slash != null && step != null && _clips.Count == before;
        }
    }
}
