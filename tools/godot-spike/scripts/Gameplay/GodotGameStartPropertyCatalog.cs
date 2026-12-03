// GodotGameStartPropertyCatalog.cs — Deterministic towns & wealth-appraised residential
// property catalog built from LoadedWorldSimScene (or preview seed-*.json) for Step 02
// physical home selection and wealth-gate enforcement (zero UnityEngine / zero Godot deps).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Zombera.World.Population;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GameStartPropertyEntry
    {
        public int BuildingIndex { get; init; }
        public string TownName { get; init; } = ""; public string TownId { get; init; } = "";
        public string Address { get; init; } = ""; public string DisplayName { get; init; } = "";
        public string ArchetypeLabel { get; init; } = ""; public string DistrictLabel { get; init; } = "Suburban";
        public int LivingLocationIndex { get; init; }
        public int RequiredWealthTier { get; init; } = 1; // 1=Working, 2=Middle, 3=Affluent
        public int AppraisedValueUsd { get; init; } = 165000;
        public int Floors { get; init; } = 1; public float FootprintAreaM2 { get; init; }
        public float WorldX { get; init; } public float WorldZ { get; init; }
        public float NormX { get; init; } public float NormZ { get; init; }

        public bool IsEligibleForWealth(int wealthTierIndex) => wealthTierIndex >= 1 && RequiredWealthTier <= wealthTierIndex;
        public bool IsExactWealthMatch(int wealthTierIndex) => wealthTierIndex >= 1 && RequiredWealthTier == wealthTierIndex;
        public string GetWealthGateBadge(int wealthTierIndex) => wealthTierIndex <= 0 ? "LOCKED · Destitute"
            : (!IsEligibleForWealth(wealthTierIndex)
                ? (RequiredWealthTier == 2 ? "LOCKED · Requires Middle Class" : "LOCKED · Requires Affluent Estate")
                : (IsExactWealthMatch(wealthTierIndex) ? "MATCHES WEALTH" : "UNLOCKED"));
    }

    public sealed class GameStartTownEntry
    {
        public string TownId { get; init; } = ""; public string Name { get; init; } = "";
        public string SettlementKind { get; init; } = "Town"; public int Population { get; init; }
        public float CenterX { get; init; } public float CenterZ { get; init; }
        public float NormX { get; init; } public float NormZ { get; init; }
        public List<GameStartPropertyEntry> Properties { get; } = new();

        public int CountEligible(int wealthTierIndex)
        {
            if (wealthTierIndex <= 0) return 0;
            var count = 0;
            for (var i = 0; i < Properties.Count; i++) if (Properties[i].IsEligibleForWealth(wealthTierIndex)) count++;
            return count;
        }
    }

    public sealed class GameStartPropertyCatalog
    {
        public string SeedId { get; init; } = "seed-1";
        public float WorldWidthM { get; init; } = 12015f;
        public float WorldHeightM { get; init; } = 12015f;
        public List<GameStartTownEntry> Towns { get; } = new();

        public int TotalProperties
        {
            get { var n = 0; for (var i = 0; i < Towns.Count; i++) n += Towns[i].Properties.Count; return n; }
        }

        public GameStartTownEntry FindTown(string townName)
        {
            if (string.IsNullOrWhiteSpace(townName)) return null;
            var key = townName.Trim();
            for (var i = 0; i < Towns.Count; i++) if (Towns[i].Name.Equals(key, StringComparison.OrdinalIgnoreCase)) return Towns[i];
            return null;
        }

        public GameStartTownEntry FindNearestTown(float normX, float normZ)
        {
            GameStartTownEntry best = null;
            var bestSq = float.MaxValue;
            for (var i = 0; i < Towns.Count; i++)
            {
                var dx = Towns[i].NormX - normX; var dz = Towns[i].NormZ - normZ;
                var dSq = dx * dx + dz * dz;
                if (dSq < bestSq) { bestSq = dSq; best = Towns[i]; }
            }
            return best;
        }

        public GameStartPropertyEntry FindPropertyByBuildingIndex(int buildingIdx)
        {
            if (buildingIdx < 0) return null;
            for (var t = 0; t < Towns.Count; t++)
                for (var p = 0; p < Towns[t].Properties.Count; p++)
                    if (Towns[t].Properties[p].BuildingIndex == buildingIdx) return Towns[t].Properties[p];
            return null;
        }
    }

    public static class GodotGameStartPropertyCatalog
    {
        private const int MaxTowns = 20;
        private const int TargetPerTier = 5;

        private static readonly string[] RegionalTownPool =
        {
            "Quietvale", "Westbridge", "Oakridge", "Riverview", "Pinehollow", "Millbrook", "Ashford", "Crestview",
            "Cedar Falls", "Redwood", "Briarwood", "Hollowbrook", "Silverpine", "Stonebridge", "Maplewood",
            "Fairhaven", "Clearview", "Meadowbrook", "Alderford", "Highridge", "Stillwater", "Oakhaven", "Rosewood", "Glenwood"
        };

        private static readonly string[] StreetNames =
        {
            "Maple St", "Oak Ave", "Cedar Ln", "Pine Rd", "Birch Dr", "Elm Ct", "Ridgeway", "Harbor View",
            "Mill Creek Rd", "Hillcrest Blvd", "Willow Way", "Sycamore Pl", "Meadowbrook Ln", "Highland Ter",
            "Stonebridge Rd", "Lakeview Dr", "Chestnut Ave", "Hawthorne Way", "Spruce St", "Aspen Cir"
        };

        private readonly record struct RawCandidate(int BuildingIdx, float X, float Z, float Area, int Floors, int Density, float Prestige, int RawTier);
        private readonly record struct TownBucket(string RawId, string RawName, float CenterX, float CenterZ, int Pop, int Priority, List<int> Indices);
        private readonly record struct JsonSite(string RawName, string Kind, float X, float Z);

        public static string FormatUsd(int usd) => "$" + usd.ToString("N0", CultureInfo.InvariantCulture);

        public static string GetLockedHint(int currentWealthIdx, int requiredWealthTier) => currentWealthIdx <= 0
            ? "Destitute cannot own a home — raise Wealth on Step 01"
            : (requiredWealthTier == 2 ? "Requires Middle Class wealth on Step 01"
                : (requiredWealthTier == 3 ? "Requires Affluent Estate wealth on Step 01" : "Requires Working Class wealth on Step 01"));

        public static GameStartPropertyEntry PickBestPropertyForTown(GameStartTownEntry town, int wealthTierIndex)
        {
            if (town == null || wealthTierIndex <= 0 || town.Properties.Count == 0) return null;
            GameStartPropertyEntry fallback = null;
            for (var i = 0; i < town.Properties.Count; i++)
            {
                var p = town.Properties[i];
                if (p.IsExactWealthMatch(wealthTierIndex)) return p;
                if (p.IsEligibleForWealth(wealthTierIndex) && (fallback == null || p.RequiredWealthTier > fallback.RequiredWealthTier))
                    fallback = p;
            }
            return fallback;
        }

        public static GameStartPropertyCatalog BuildFromScene(LoadedWorldSimScene scene, string seedId, GameStartDistrictIndex districtIndex = null)
        {
            var canonical = NormalizeSeed(seedId);
            var catalog = new GameStartPropertyCatalog { SeedId = canonical, WorldWidthM = 12015f, WorldHeightM = 12015f };
            if (scene?.Buildings == null || scene.Buildings.Count == 0) return catalog;

            var seaLevel = districtIndex?.SeaLevelY ?? ComputeSeaLevel(scene.Buildings);
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var buckets = CollectSceneTownBuckets(scene);
            for (var i = 0; i < buckets.Count && catalog.Towns.Count < MaxTowns; i++)
            {
                var b = buckets[i];
                var candidates = ExtractSceneCandidates(scene, b.Indices, districtIndex, seaLevel);
                if (candidates.Count == 0) continue;
                AddTownToCatalog(catalog, usedNames, i, b.RawId, b.RawName, ClassifyKind(b.RawName, b.Pop), b.CenterX, b.CenterZ, b.Pop, candidates);
            }
            return catalog;
        }

        public static GameStartPropertyCatalog BuildFromSeedJson(string jsonPath, string seedId)
        {
            var canonical = NormalizeSeed(seedId);
            if (string.IsNullOrWhiteSpace(jsonPath) || !File.Exists(jsonPath)) return new GameStartPropertyCatalog { SeedId = canonical };

            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            var root = doc.RootElement;
            float worldW = MathF.Max(1f, ReadF(root, "worldW", 12000f)), worldH = MathF.Max(1f, ReadF(root, "worldH", 12000f));
            var catalog = new GameStartPropertyCatalog { SeedId = canonical, WorldWidthM = worldW, WorldHeightM = worldH };
            if (!root.TryGetProperty("sites", out var sitesEl) || !root.TryGetProperty("buildings", out var bldgsEl)) return catalog;

            var sites = ParseJsonSites(sitesEl);
            if (sites.Count == 0) return catalog;
            var perSite = AssignJsonBuildingsToSites(bldgsEl, sites);
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < sites.Count && catalog.Towns.Count < MaxTowns; i++)
            {
                if (perSite[i].Count == 0) continue;
                var s = sites[i];
                AddTownToCatalog(catalog, usedNames, i, $"site_{i}", s.RawName, string.IsNullOrWhiteSpace(s.Kind) ? "Town" : s.Kind, s.X, s.Z, perSite[i].Count * 4, perSite[i]);
            }
            return catalog;
        }

        private static void AddTownToCatalog(
            GameStartPropertyCatalog catalog, HashSet<string> usedNames, int ordinal, string rawId, string rawName,
            string kind, float cx, float cz, int pop, List<RawCandidate> candidates)
        {
            var town = new GameStartTownEntry
            {
                TownId = string.IsNullOrWhiteSpace(rawId) ? $"town_{ordinal}" : rawId,
                Name = ResolveCleanUniqueTownName(catalog.SeedId, rawName, ordinal, usedNames),
                SettlementKind = kind, CenterX = cx, CenterZ = cz, Population = pop,
                NormX = Math.Clamp(cx / catalog.WorldWidthM, 0.02f, 0.98f),
                NormZ = Math.Clamp(cz / catalog.WorldHeightM, 0.02f, 0.98f)
            };
            PopulateBalancedProperties(town, candidates, catalog.SeedId, catalog.WorldWidthM, catalog.WorldHeightM);
            if (town.Properties.Count > 0) catalog.Towns.Add(town);
        }

        private static List<TownBucket> CollectSceneTownBuckets(LoadedWorldSimScene scene)
        {
            var named = new List<TownBucket>(32);
            var fallback = new List<TownBucket>(32);
            if (scene.Cities != null)
            {
                for (var i = 0; i < scene.Cities.Count; i++)
                {
                    var c = scene.Cities[i];
                    if (c.BuildingIndices == null || c.BuildingIndices.Length == 0) continue;
                    var rawName = (c.Settlement.Name ?? "").Replace('_', ' ').Trim();
                    var isSpatial = string.IsNullOrWhiteSpace(rawName) || rawName.StartsWith("spatial-", StringComparison.OrdinalIgnoreCase);
                    var b = new TownBucket(c.Settlement.Id ?? rawName, rawName, c.Settlement.CenterX, c.Settlement.CenterZ,
                        c.ResidentCount, SettlementPriority(rawName, c.ResidentCount), new List<int>(c.BuildingIndices));
                    (isSpatial ? fallback : named).Add(b);
                }
            }
            var chosen = named.Count > 0 ? named : fallback;
            if (chosen.Count == 0) return BuildFallbackBucketsFromBuildings(scene.Buildings);
            chosen.Sort((a, b) => b.Priority.CompareTo(a.Priority));
            return DeduplicateCloseTowns(chosen);
        }

        private static List<TownBucket> BuildFallbackBucketsFromBuildings(List<WorldSimBuildingMeta> bldgs)
        {
            var grouped = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < bldgs.Count; i++)
            {
                var key = string.IsNullOrWhiteSpace(bldgs[i].SettlementName) ? "town_0" : bldgs[i].SettlementName;
                if (!grouped.TryGetValue(key, out var list)) { list = new List<int>(64); grouped[key] = list; }
                list.Add(i);
            }
            var result = new List<TownBucket>(grouped.Count);
            foreach (var kv in grouped)
            {
                float sx = 0f, sz = 0f;
                for (var k = 0; k < kv.Value.Count; k++) { sx += bldgs[kv.Value[k]].X; sz += bldgs[kv.Value[k]].Z; }
                var n = Math.Max(1, kv.Value.Count);
                result.Add(new TownBucket(kv.Key, kv.Key, sx / n, sz / n, n * 3, n * 10, kv.Value));
            }
            result.Sort((a, b) => b.Priority.CompareTo(a.Priority));
            return result;
        }

        private static List<TownBucket> DeduplicateCloseTowns(List<TownBucket> ordered)
        {
            var result = new List<TownBucket>(Math.Min(ordered.Count, MaxTowns));
            for (var i = 0; i < ordered.Count && result.Count < MaxTowns; i++)
            {
                var cur = ordered[i];
                var tooClose = false;
                for (var j = 0; j < result.Count; j++)
                {
                    float dx = result[j].CenterX - cur.CenterX, dz = result[j].CenterZ - cur.CenterZ;
                    if (dx * dx + dz * dz < 420f * 420f) { tooClose = true; break; }
                }
                if (!tooClose) result.Add(cur);
            }
            return result;
        }

        private static List<RawCandidate> ExtractSceneCandidates(
            LoadedWorldSimScene scene, List<int> indices, GameStartDistrictIndex distIdx, float seaLevel)
        {
            var bldgs = scene.Buildings;
            var strict = new List<RawCandidate>(Math.Min(indices.Count, 256));
            var relaxed = new List<RawCandidate>(64);
            for (var k = 0; k < indices.Count; k++)
            {
                var i = indices[k];
                if (i < 0 || i >= bldgs.Count) continue;
                var b = bldgs[i];
                var area = b.Width * b.Depth;
                if (b.Width < 4f || b.Depth < 4f || b.Height > 16.5f || area < 24f || area > 900f) continue;
                var ty = scene.Terrain != null ? scene.Terrain.Sample(b.X, b.Z) : b.Y;
                if (ty <= seaLevel + 0.35f || (distIdx != null && distIdx.SampleSlopeDeg(b.X, b.Z) > 26f)) continue;

                var floors = Math.Clamp((int)MathF.Round(MathF.Max(2.8f, b.Height) / 3.4f), 1, 3);
                var density = distIdx != null && i < distIdx.Density80m.Length ? distIdx.Density80m[i] : 8;
                var cand = BuildRawCandidate(b.BuildingIdx, b.X, b.Z, area, floors, density);
                if (IsResidentialMeta(b)) strict.Add(cand);
                else if (b.Kind == HouseKind.Apartment || relaxed.Count < 32) relaxed.Add(cand);
            }
            return strict.Count >= 3 ? strict : (strict.Count > 0 ? strict : relaxed);
        }

        private static bool IsResidentialMeta(WorldSimBuildingMeta b)
        {
            if (b.Kind == HouseKind.Residential) return true;
            var u = (b.Use ?? "").ToLowerInvariant();
            return u.Length == 0 || u.Contains("house") || u.Contains("res") || u.Contains("home");
        }

        private static RawCandidate BuildRawCandidate(int buildingIdx, float x, float z, float area, int floors, int density)
        {
            var prestige = area * (1f + (floors - 1) * 0.45f) + (1f - Math.Clamp(density / 24f, 0f, 1f)) * 48f;
            var tier = (floors >= 2 && area >= 200f) || floors >= 3 || area >= 230f || prestige >= 295f ? 3
                : (floors >= 2 || area >= 150f || prestige >= 190f ? 2 : 1);
            return new RawCandidate(buildingIdx, x, z, area, floors, density, prestige, tier);
        }

        private static void PopulateBalancedProperties(GameStartTownEntry town, List<RawCandidate> all, string seedId, float worldW, float worldH)
        {
            all.Sort((a, b) => a.Prestige.CompareTo(b.Prestige));
            var t1 = new List<RawCandidate>(); var t2 = new List<RawCandidate>(); var t3 = new List<RawCandidate>();
            for (var i = 0; i < all.Count; i++) (all[i].RawTier == 1 ? t1 : (all[i].RawTier == 2 ? t2 : t3)).Add(all[i]);
            EnsureTierVariety(all, t1, t2, t3);

            var perTier = all.Count >= 3 ? Math.Min(TargetPerTier, Math.Max(1, all.Count / 3)) : TargetPerTier;
            var chosen = new List<(RawCandidate Cand, int Tier)>(perTier * 3);
            var usedIdx = new HashSet<int>();
            PickSpacedFromBucket(t1, 1, perTier, usedIdx, chosen);
            PickSpacedFromBucket(t2, 2, perTier, usedIdx, chosen);
            PickSpacedFromBucket(t3, 3, perTier, usedIdx, chosen);

            for (var i = 0; i < chosen.Count; i++) town.Properties.Add(CreatePropertyEntry(town, chosen[i].Cand, chosen[i].Tier, seedId, worldW, worldH));
            town.Properties.Sort((a, b) => a.RequiredWealthTier != b.RequiredWealthTier
                ? a.RequiredWealthTier.CompareTo(b.RequiredWealthTier) : a.AppraisedValueUsd.CompareTo(b.AppraisedValueUsd));
        }

        private static void EnsureTierVariety(List<RawCandidate> sortedAll, List<RawCandidate> t1, List<RawCandidate> t2, List<RawCandidate> t3)
        {
            var n = sortedAll.Count;
            if (n < 3) return;
            var third = Math.Max(1, n / 3);
            if (t1.Count < 3) for (var i = 0; i < third; i++) t1.Add(sortedAll[i]);
            if (t2.Count < 3) for (var i = third; i < Math.Min(n, third * 2); i++) t2.Add(sortedAll[i]);
            if (t3.Count < 3) for (var i = Math.Max(0, n - third); i < n; i++) t3.Add(sortedAll[i]);
        }

        private static void PickSpacedFromBucket(List<RawCandidate> bucket, int tier, int limit, HashSet<int> usedIdx, List<(RawCandidate, int)> dst)
        {
            if (bucket.Count == 0) return;
            var added = 0;
            float[] radii = { 42f, 16f, 0f };
            for (var pass = 0; pass < radii.Length && added < limit; pass++)
            {
                var minSq = radii[pass] * radii[pass];
                var step = pass == 0 ? Math.Max(1, bucket.Count / Math.Max(1, limit * 2)) : 1;
                for (var i = 0; i < bucket.Count && added < limit; i += step)
                {
                    var c = bucket[i];
                    if (usedIdx.Contains(c.BuildingIdx) || !IsFarEnough(c, dst, minSq)) continue;
                    usedIdx.Add(c.BuildingIdx); dst.Add((c, tier)); added++;
                }
            }
        }

        private static bool IsFarEnough(RawCandidate c, List<(RawCandidate Cand, int Tier)> existing, float minSq)
        {
            if (minSq <= 0f) return true;
            for (var i = 0; i < existing.Count; i++)
            {
                float dx = existing[i].Cand.X - c.X, dz = existing[i].Cand.Z - c.Z;
                if (dx * dx + dz * dz < minSq) return false;
            }
            return true;
        }

        private static GameStartPropertyEntry CreatePropertyEntry(GameStartTownEntry town, RawCandidate c, int tier, string seedId, float worldW, float worldH)
        {
            var hash = Fnv1a($"{seedId}|{town.Name}|{c.BuildingIdx}");
            var address = $"{12 + (hash % 880)} {StreetNames[(int)((hash / 17u) % (uint)StreetNames.Length)]}";
            var floors = tier >= 2 ? Math.Max(2, c.Floors) : c.Floors;
            var archetype = tier == 1 ? $"{floors}-Storey Starter" : (tier == 2 ? $"{floors}-Storey Family" : "Estate");
            var (locIdx, districtLabel) = ClassifyDistrict(c.Density, c.X - town.CenterX, c.Z - town.CenterZ);
            return new GameStartPropertyEntry
            {
                BuildingIndex = c.BuildingIdx, TownName = town.Name, TownId = town.TownId, Address = address,
                DisplayName = $"{address} · {archetype}", ArchetypeLabel = archetype, DistrictLabel = districtLabel,
                LivingLocationIndex = locIdx, RequiredWealthTier = tier, AppraisedValueUsd = ComputeAppraisedUsd(c, tier, hash),
                Floors = floors, FootprintAreaM2 = MathF.Round(c.Area, 0), WorldX = c.X, WorldZ = c.Z,
                NormX = Math.Clamp(c.X / worldW, 0.01f, 0.99f), NormZ = Math.Clamp(c.Z / worldH, 0.01f, 0.99f)
            };
        }

        private static int ComputeAppraisedUsd(RawCandidate c, int tier, uint hash)
        {
            var jitter = (int)(hash % 5) * 5000 - 10000;
            var lotBonus = (int)((1f - Math.Clamp(c.Density / 24f, 0f, 1f)) * 45000f);
            if (tier == 1) return Math.Clamp(RoundTo(115000 + (int)(Math.Clamp(c.Area, 35f, 175f) * 520f) + lotBonus / 2 + jitter, 5000), 115000, 220000);
            if (tier == 2) return Math.Clamp(RoundTo(230000 + (int)(Math.Clamp(c.Area, 80f, 240f) * 820f) + c.Floors * 22000 + lotBonus + jitter, 5000), 235000, 480000);
            return Math.Clamp(RoundTo(510000 + (int)(Math.Clamp(c.Area, 110f, 450f) * 1850f) + c.Floors * 55000 + lotBonus * 2 + jitter * 2, 10000), 510000, 1420000);
        }

        private static (int LocIdx, string Label) ClassifyDistrict(int density, float dx, float dz)
        {
            var dist = MathF.Sqrt(dx * dx + dz * dz);
            if (density >= 18 || dist < 130f) return (1, "Downtown");
            return density <= 4 || dist > 480f ? (2, "Rural") : (0, "Suburban");
        }

        private static string ResolveCleanUniqueTownName(string canonicalSeed, string rawName, int ordinal, HashSet<string> used)
        {
            var candidate = GodotTownNameResolver.ResolveDisplayName(canonicalSeed, rawName ?? "", ordinal);
            if (IsCleanHumanTownName(candidate) && used.Add(candidate)) return candidate;
            var start = (int)(Fnv1a($"{canonicalSeed}|town|{ordinal}|{rawName}") % (uint)RegionalTownPool.Length);
            for (var k = 0; k < RegionalTownPool.Length; k++)
            {
                var pick = RegionalTownPool[(start + k) % RegionalTownPool.Length];
                if (used.Add(pick)) return pick;
            }
            var fallback = $"{RegionalTownPool[start]} Heights";
            used.Add(fallback);
            return fallback;
        }

        public static bool IsCleanHumanTownName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            var t = name.Trim();
            if (t.StartsWith("spatial", StringComparison.OrdinalIgnoreCase)) return false;
            for (var i = 0; i < t.Length; i++) if (char.IsDigit(t[i])) return false;
            return true;
        }

        private static List<JsonSite> ParseJsonSites(JsonElement sitesEl)
        {
            var list = new List<JsonSite>(24);
            foreach (var s in sitesEl.EnumerateArray()) list.Add(new JsonSite(ReadStr(s, "n", ""), ReadStr(s, "t", "Town"), ReadF(s, "x", 0f), ReadF(s, "z", 0f)));
            return list;
        }

        private static List<RawCandidate>[] AssignJsonBuildingsToSites(JsonElement bldgsEl, List<JsonSite> sites)
        {
            var buckets = new List<RawCandidate>[sites.Count];
            for (var i = 0; i < sites.Count; i++) buckets[i] = new List<RawCandidate>(64);
            var bIdx = 0;
            foreach (var item in bldgsEl.EnumerateArray())
            {
                var idx = bIdx++;
                if (item.ValueKind != JsonValueKind.Array || item.GetArrayLength() < 4 || (item.GetArrayLength() >= 5 && item[4].GetInt32() != 0)) continue;
                float x = item[0].GetSingle(), z = item[1].GetSingle(), w = item[2].GetSingle(), d = item[3].GetSingle(), area = w * d;
                if (w < 4f || d < 4f || area < 24f) continue;
                var nearest = FindNearestSiteIndex(sites, x, z, out var distSq);
                if (nearest < 0 || distSq > 1400f * 1400f) continue;
                buckets[nearest].Add(BuildRawCandidate(idx, x, z, area, area < 140f ? 1 : (area < 235f ? 2 : 3), distSq < 180f * 180f ? 14 : (distSq < 420f * 420f ? 8 : 3)));
            }
            return buckets;
        }

        private static int FindNearestSiteIndex(List<JsonSite> sites, float x, float z, out float bestSq)
        {
            var best = -1; bestSq = float.MaxValue;
            for (var i = 0; i < sites.Count; i++)
            {
                float dx = sites[i].X - x, dz = sites[i].Z - z, sq = dx * dx + dz * dz;
                if (sq < bestSq) { bestSq = sq; best = i; }
            }
            return best;
        }

        private static int SettlementPriority(string name, int pop) =>
            ((name ?? "").Contains("Metropolis", StringComparison.OrdinalIgnoreCase) ? 400000
                : (name ?? "").Contains("City", StringComparison.OrdinalIgnoreCase) ? 250000
                : (name ?? "").Contains("SmallTown", StringComparison.OrdinalIgnoreCase) ? 60000
                : (name ?? "").Contains("Town", StringComparison.OrdinalIgnoreCase) ? 140000
                : (name ?? "").Contains("Village", StringComparison.OrdinalIgnoreCase) ? 20000 : 80000) + pop;

        private static string ClassifyKind(string name, int pop) =>
            (name ?? "").Contains("Metropolis", StringComparison.OrdinalIgnoreCase) ? "Metropolis"
                : ((name ?? "").Contains("City", StringComparison.OrdinalIgnoreCase) || pop >= 3500 ? "City"
                    : ((name ?? "").Contains("Town", StringComparison.OrdinalIgnoreCase) || pop >= 900 ? "Town" : "Village"));

        private static float ComputeSeaLevel(List<WorldSimBuildingMeta> bldgs)
        {
            var maxY = float.MinValue;
            for (var i = 0; i < bldgs.Count; i++) if (bldgs[i].Y > maxY) maxY = bldgs[i].Y;
            return maxY > 2.0f ? 0.0f : -2.0f;
        }

        private static string NormalizeSeed(string rawSeedId)
        {
            var s = (rawSeedId ?? "").Trim();
            if (s.StartsWith("wb-par-", StringComparison.OrdinalIgnoreCase)) s = s.Substring(7);
            if (s.StartsWith("wb_", StringComparison.OrdinalIgnoreCase)) s = s.Substring(3);
            return string.IsNullOrWhiteSpace(s) ? "seed-1" : s.ToLowerInvariant();
        }

        private static int RoundTo(int value, int step) => ((value + step / 2) / step) * step;
        private static string ReadStr(JsonElement e, string k, string d) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? d : d;
        private static float ReadF(JsonElement e, string k, float d) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out var r) ? r : d;
        private static uint Fnv1a(string s) { uint h = 2166136261u; for (var i = 0; i < s.Length; i++) { h ^= s[i]; h *= 16777619u; } return h; }
    }
}
