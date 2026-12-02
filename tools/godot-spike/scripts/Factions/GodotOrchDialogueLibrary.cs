// GodotOrchDialogueLibrary.cs — Read-only loader & contextual runtime bank over Zombera's
// validated dialogue dataset (Assets/Resources/Zombera/Dialogue/lines.json) blended with
// situation-aware Zombera categories (Daytime Street, Outbreak Panic, Faction Barks, Wanted
// Patrol Callouts, Night Curfew Whispers) with placeholder formatting & anti-repetition ring.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public enum OrchDialogueCategory : byte
    {
        DaytimeStreet = 0,
        OutbreakPanic = 1,
        FactionGovernment = 2,
        FactionIronhaven = 3,
        FactionTraders = 4,
        FactionBandits = 5,
        WantedCallout = 6,
        NightCurfew = 7
    }

    public sealed class GodotOrchDialogueLibrary
    {
        private const int CategoryCount = 8;
        private const int HistoryRingSize = 8;
        private static readonly object SyncLock = new();
        private static GodotOrchDialogueLibrary _shared;

        private readonly List<string>[] _pools = new List<string>[CategoryCount];
        private readonly int[][] _recentIndices = new int[CategoryCount][];
        private readonly int[] _recentCursor = new int[CategoryCount];
        private readonly int[] _pickCounter = new int[CategoryCount];

        public int LoadedFromJsonCount { get; private set; }
        public int TotalLineCount { get; private set; }
        public string LoadedSourcePath { get; private set; } = "";

        private GodotOrchDialogueLibrary()
        {
            for (var i = 0; i < CategoryCount; i++)
            {
                _pools[i] = new List<string>(64);
                _recentIndices[i] = new int[HistoryRingSize];
                Array.Fill(_recentIndices[i], -1);
            }
            SeedContextualBaseline();
        }

        public static GodotOrchDialogueLibrary EnsureLoaded(string repoRoot = null)
        {
            lock (SyncLock)
            {
                if (_shared == null)
                {
                    _shared = new GodotOrchDialogueLibrary();
                    _shared.TryLoadFromDisk(repoRoot);
                }
                else if (_shared.LoadedFromJsonCount == 0 && !string.IsNullOrWhiteSpace(repoRoot))
                {
                    _shared.TryLoadFromDisk(repoRoot);
                }
                return _shared;
            }
        }

        public string PickLine(
            OrchDialogueCategory category,
            uint salt,
            string place = "Downtown",
            string speaker = "neighbor",
            string amount = "$40",
            string item = "canned rations")
        {
            var catIdx = (int)category;
            if (catIdx < 0 || catIdx >= CategoryCount) catIdx = 0;
            var pool = _pools[catIdx];
            if (pool.Count == 0) return "Keep your eyes on the boulevard.";

            var chosenIdx = SelectNonRepeatingIndex(catIdx, pool.Count, salt);
            return FormatTokens(pool[chosenIdx], place, speaker, amount, item);
        }

        public string PickForFaction(string factionId, bool isGreeting, uint salt, string place = "Downtown")
        {
            var cat = MapFactionCategory(factionId, isGreeting);
            return PickLine(cat, salt, place);
        }

        public string PickForWorldContext(
            float simHours,
            float outbreak01,
            int wantedLevel,
            string factionId,
            bool fleeing,
            uint salt,
            string place = "Downtown",
            string speaker = "citizen")
        {
            var cat = ResolveWorldCategory(simHours, outbreak01, wantedLevel, factionId, fleeing);
            return PickLine(cat, salt, place, speaker);
        }

        public static OrchDialogueCategory ResolveWorldCategory(
            float simHours,
            float outbreak01,
            int wantedLevel,
            string factionId,
            bool fleeing)
        {
            if (fleeing || outbreak01 >= 0.45f) return OrchDialogueCategory.OutbreakPanic;
            var canonical = FactionRoster.CanonicalId(factionId ?? "");
            if (wantedLevel > 0 && string.Equals(canonical, FactionRoster.Government, StringComparison.OrdinalIgnoreCase))
                return OrchDialogueCategory.WantedCallout;
            if (!string.IsNullOrWhiteSpace(factionId))
                return MapFactionCategory(canonical, isGreeting: false);
            if (simHours < 6.0f || simHours >= 21.0f) return OrchDialogueCategory.NightCurfew;
            if (wantedLevel >= 2) return OrchDialogueCategory.WantedCallout;
            return OrchDialogueCategory.DaytimeStreet;
        }

        private static OrchDialogueCategory MapFactionCategory(string factionId, bool isGreeting)
        {
            var canonical = FactionRoster.CanonicalId(factionId ?? "");
            if (string.Equals(canonical, FactionRoster.Government, StringComparison.OrdinalIgnoreCase))
                return OrchDialogueCategory.FactionGovernment;
            if (string.Equals(canonical, FactionRoster.Ironhaven, StringComparison.OrdinalIgnoreCase))
                return OrchDialogueCategory.FactionIronhaven;
            if (string.Equals(canonical, FactionRoster.Traders, StringComparison.OrdinalIgnoreCase))
                return OrchDialogueCategory.FactionTraders;
            if (string.Equals(canonical, FactionRoster.Bandits, StringComparison.OrdinalIgnoreCase))
                return OrchDialogueCategory.FactionBandits;
            return isGreeting ? OrchDialogueCategory.DaytimeStreet : OrchDialogueCategory.FactionTraders;
        }

        private int SelectNonRepeatingIndex(int catIdx, int count, uint salt)
        {
            if (count <= 1) return 0;
            var recent = _recentIndices[catIdx];
            var step = unchecked((uint)++_pickCounter[catIdx]);
            var start = (int)((salt * 2654435761u + step * 40503u) % (uint)count);
            for (var probe = 0; probe < Math.Min(count, HistoryRingSize + 4); probe++)
            {
                var idx = (start + probe) % count;
                if (!IsInRecentRing(recent, idx))
                {
                    RecordRecent(catIdx, idx);
                    return idx;
                }
            }
            RecordRecent(catIdx, start);
            return start;
        }

        private static bool IsInRecentRing(int[] recent, int idx)
        {
            for (var i = 0; i < recent.Length; i++)
                if (recent[i] == idx) return true;
            return false;
        }

        private void RecordRecent(int catIdx, int idx)
        {
            var cur = _recentCursor[catIdx] % HistoryRingSize;
            _recentIndices[catIdx][cur] = idx;
            _recentCursor[catIdx] = (cur + 1) % HistoryRingSize;
        }

        private static string FormatTokens(string raw, string place, string speaker, string amount, string item)
        {
            if (string.IsNullOrEmpty(raw) || raw.IndexOf('{') < 0) return raw;
            var safePlace = string.IsNullOrWhiteSpace(place) ? "Downtown" : place;
            var safeSpeaker = string.IsNullOrWhiteSpace(speaker) ? "neighbor" : speaker;
            var safeAmount = string.IsNullOrWhiteSpace(amount) ? "$40" : amount;
            var safeItem = string.IsNullOrWhiteSpace(item) ? "canned rations" : item;
            return raw
                .Replace("{place}", safePlace, StringComparison.Ordinal)
                .Replace("{settlement}", safePlace, StringComparison.Ordinal)
                .Replace("{amount}", safeAmount, StringComparison.Ordinal)
                .Replace("{name}", safeSpeaker, StringComparison.Ordinal)
                .Replace("{npc}", safeSpeaker, StringComparison.Ordinal)
                .Replace("{item}", safeItem, StringComparison.Ordinal);
        }

        private void TryLoadFromDisk(string repoRoot)
        {
            var path = ResolveLinesJsonPath(repoRoot);
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                using var stream = File.OpenRead(path);
                using var doc = JsonDocument.Parse(stream);
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return;

                var loaded = 0;
                foreach (var elem in doc.RootElement.EnumerateArray())
                {
                    if (!elem.TryGetProperty("text", out var textProp)) continue;
                    var text = (textProp.GetString() ?? "").Trim();
                    if (text.Length < 4 || text.Length > 140) continue;

                    var option = elem.TryGetProperty("option", out var oProp) ? (oProp.GetString() ?? "") : "";
                    var outcome = elem.TryGetProperty("outcome", out var outProp) ? (outProp.GetString() ?? "") : "";
                    var voice = elem.TryGetProperty("voice", out var vProp) ? (vProp.GetString() ?? "") : "";
                    RouteJsonLine(option, outcome, voice, text);
                    loaded++;
                }

                LoadedFromJsonCount = loaded;
                LoadedSourcePath = path;
                RecountTotalLines();
            }
            catch
            {
                // Standalone / missing disk asset gracefully uses seeded baseline bank.
            }
        }

        private void RouteJsonLine(string option, string outcome, string voice, string text)
        {
            switch (option)
            {
                case "police_surrender":
                case "police_flee":
                    _pools[(int)OrchDialogueCategory.WantedCallout].Add(text);
                    break;
                case "police_talk_down":
                case "police_bribe":
                    _pools[(int)OrchDialogueCategory.FactionGovernment].Add(text);
                    break;
                case "police_intimidate":
                    _pools[(int)OrchDialogueCategory.FactionBandits].Add(text);
                    break;
                case "trade":
                    _pools[(int)OrchDialogueCategory.FactionTraders].Add(text);
                    break;
                case "recruit":
                case "follow":
                    _pools[(int)OrchDialogueCategory.FactionIronhaven].Add(text);
                    break;
                case "bye":
                    _pools[(int)OrchDialogueCategory.NightCurfew].Add(text);
                    break;
                default:
                    var cat = string.Equals(outcome, "angry", StringComparison.OrdinalIgnoreCase) && voice == "street"
                        ? OrchDialogueCategory.FactionBandits
                        : OrchDialogueCategory.DaytimeStreet;
                    _pools[(int)cat].Add(text);
                    break;
            }
        }

        private static string ResolveLinesJsonPath(string repoRoot)
        {
            const string rel = @"Assets\Resources\Zombera\Dialogue\lines.json";
            var probeDirs = new[]
            {
                SafeGlobalizeRes(),
                AppContext.BaseDirectory,
                Directory.GetCurrentDirectory()
            };
            for (var i = 0; i < probeDirs.Length; i++)
            {
                var found = WalkUpForFile(probeDirs[i], rel, maxLevels: 5);
                if (!string.IsNullOrEmpty(found)) return found;
            }

            if (!string.IsNullOrWhiteSpace(repoRoot))
            {
                var p = Path.Combine(repoRoot, rel);
                if (File.Exists(p)) return p;
            }

            const string fallback = @"A:\Zombera\Assets\Resources\Zombera\Dialogue\lines.json";
            return File.Exists(fallback) ? fallback : "";
        }

        private static string SafeGlobalizeRes()
        {
            try { return ProjectSettings.GlobalizePath("res://"); }
            catch { return ""; }
        }

        private static string WalkUpForFile(string startDir, string relPath, int maxLevels)
        {
            if (string.IsNullOrWhiteSpace(startDir)) return "";
            var cur = startDir;
            for (var i = 0; i <= maxLevels && !string.IsNullOrEmpty(cur); i++)
            {
                var candidate = Path.Combine(cur, relPath);
                if (File.Exists(candidate)) return candidate;
                cur = Directory.GetParent(cur)?.FullName;
            }
            return "";
        }

        private void SeedContextualBaseline()
        {
            AddRange(OrchDialogueCategory.DaytimeStreet, new[]
            {
                "Corner deli still has fresh loaves if you get there before noon.",
                "Traffic on the boulevard finally cleared up after the morning delivery.",
                "Heard the hardware shop got a pallet of batteries in yesterday.",
                "Quiet afternoon on {place} — hope it stays like this all week.",
                "Keep to the crosswalks; delivery vans take that corner wide.",
                "Coffee's hot at the diner if you've got spare bills."
            });
            AddRange(OrchDialogueCategory.OutbreakPanic, new[]
            {
                "Lock the shutters! Infected just broke past the east barricade!",
                "Stay off the side alleys — they're swarming out of the old depot!",
                "Somebody get a truck across the intersection before the pack reaches {place}!",
                "Don't stop to loot — Stage III sirens just went up across downtown!",
                "Check your windows and keep your flashlight low, they follow noise!",
                "Multiple biters spotted by the boulevard bus stop — move!"
            });
            AddRange(OrchDialogueCategory.FactionGovernment, new[]
            {
                "Municipal Watch perimeter is active — keep holsters clipped on {place}.",
                "Civic checkpoint logs every rig coming off the outer highway.",
                "Report any looted municipal crates to the precinct desk immediately.",
                "Stay clear of restricted barricades and keep your papers handy."
            });
            AddRange(OrchDialogueCategory.FactionIronhaven, new[]
            {
                "Ironhaven holds the north line — bring scrap or pull a shift.",
                "Check your welds and keep the generator fueled before nightfall.",
                "Discipline keeps the wall standing when the sirens start.",
                "Quartermaster needs spare belts and filter cartridges by sundown."
            });
            AddRange(OrchDialogueCategory.FactionTraders, new[]
            {
                "Fresh convoy stock at the Crossroads stalls — cash or clean barter.",
                "Fuel drums and medical tape are moving fast along {place} today.",
                "Good standing gets you fair margins before the next roadblock closes.",
                "Tell your crew the caravan broker buys clean copper and tools."
            });
            AddRange(OrchDialogueCategory.FactionBandits, new[]
            {
                "This stretch of road belongs to us — pay the toll or turn around.",
                "Eyes up, boys — fresh drifter walking past the outer barricade.",
                "Drop the pack nice and slow and nobody has to waste ammo.",
                "Stay off the highway after dark unless you're paying our cut."
            });
            AddRange(OrchDialogueCategory.WantedCallout, new[]
            {
                "All Watch units — suspect matching APB spotted near {place}!",
                "Hold it right there! Hands visible, step away from the curb!",
                "Dispatch, confirm visual on flagged offender — moving to intercept!",
                "Checkpoint alert! Seal the boulevard lanes until the suspect yields!"
            });
            AddRange(OrchDialogueCategory.NightCurfew, new[]
            {
                "Curfew bell already rang — keep your boots quiet along {place}.",
                "Streetlights flicker on this block after midnight; stay close to cover.",
                "Keep voices down — anything moving in the dark hears footsteps.",
                "Headlights on the boulevard mean patrol cruisers or desperate runners.",
                "Bar the door before two a.m.; the quiet blocks turn fast at night."
            });
            RecountTotalLines();
        }

        private void AddRange(OrchDialogueCategory cat, string[] lines)
        {
            var pool = _pools[(int)cat];
            for (var i = 0; i < lines.Length; i++) pool.Add(lines[i]);
        }

        private void RecountTotalLines()
        {
            var total = 0;
            for (var i = 0; i < CategoryCount; i++) total += _pools[i].Count;
            TotalLineCount = total;
        }
    }
}
