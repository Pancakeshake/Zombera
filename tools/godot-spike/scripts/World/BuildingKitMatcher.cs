// BuildingKitMatcher.cs — C# port of scripts/orch/world-viewer/building-kit-matcher.js and the neighbour
// avoidance in building-lod.js (28 m houses / 64 m towers). Pure logic: same inputs give the viewer's picks.

using System;
using System.Collections.Generic;

namespace Zombera.GodotSpike
{
    public readonly record struct KitEntry(string Name, float Width, float Depth, float Height, string File);

    public static partial class BuildingKitMatcher
    {
        public const float NeighborAvoidM = 28f;
        public const float TowerAvoidM = 64f;
        public const float TowerMinH = 14.5f;
        private const int TowerTintBase = 7;
        private const int TintCount = 6;
        private const float MaxGabledAspectStretch = 1.35f;

        // Articulated flat-roof / parapet commercial & mixed-use kits for commercial-district lots.
        private static readonly string[] CommercialLongFlat =
        {
            "office", "apartment", "hotel", "diner", "bank", "gun-store", "clinic",
            "bus-depot-office", "pub", "clothing-shop", "mechanic", "post-office",
            "bank-2", "vet-clinic", "restaurant",
        };

        private static readonly string[] CommercialCompactFlat =
        {
            "bottle-shop", "pharmacy", "dental-surgery", "bakery", "cafe", "butcher",
            "newsagent", "corner-shop", "clothing-shop", "clinic", "bank", "bank-2",
            "bus-depot-office", "post-office", "restaurant", "neighbourhood-bar",
            "pub", "diner", "vet-clinic",
        };

        private static readonly string[] ResidentialLongBlock =
        {
            "apartment", "apartment-2", "townhouse-*", "semi-detached-pair",
        };

        public static bool IsGabledKitName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.StartsWith("house-", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("townhouse-", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("semi-detached", StringComparison.OrdinalIgnoreCase)
                || name.Contains("shed", StringComparison.OrdinalIgnoreCase)
                || name.Contains("barn", StringComparison.OrdinalIgnoreCase)
                || name.Equals("church", StringComparison.OrdinalIgnoreCase);
        }

        public static int UseIdOf(string use)
        {
            var i = Array.IndexOf(UseNames, (use ?? "").Trim().ToLowerInvariant());
            return i >= 0 ? i : Array.IndexOf(UseNames, "other");
        }

        // JS: Math.imul hash over Math.round(x*2); unchecked int maths reproduces imul and >>> 0.
        public static uint SpatialHash(double x, double z)
        {
            unchecked
            {
                var h = (uint)((int)JsRound(x * 2) * 374761393 ^ (int)JsRound(z * 2) * 668265263);
                h = (uint)((int)(h ^ (h >> 13)) * 1274126177);
                return h ^ (h >> 16);
            }
        }

        private static long JsRound(double v) => (long)Math.Floor(v + 0.5);

        public static List<string> CandidatePoolFor(string useName, float w, float d, float h,
            IReadOnlyList<KitEntry> kits, Dictionary<string, List<string>> cache) =>
            CandidatePoolForBuilding(useName, 0, w, d, h, kits, cache);

        public static List<string> CandidatePoolForBuilding(string useName, int district, float w, float d, float h,
            IReadOnlyList<KitEntry> kits, Dictionary<string, List<string>> cache)
        {
            var (key, patterns) = PatternsForBuilding(useName, district, w, d, h);
            if (cache.TryGetValue(key, out var cached)) return cached;
            var list = ExpandNames(patterns, kits);
            if (list.Count == 0 && district != 0) list = ExpandNames(CommercialCompactFlat, kits);
            if (list.Count == 0 && useName == "house") list = ExpandNames(KitByUse["house"], kits);
            if (list.Count == 0 && useName == "office") list = ExpandNames(KitByUse["office"], kits);
            if (list.Count == 0) list = ExpandNames(KitByUse["other"], kits);
            for (var i = 0; list.Count == 0 && i < kits.Count && i < 8; i++) list.Add(kits[i].Name);
            cache[key] = list;
            return list;
        }

        private static (string, string[]) PatternsForBuilding(string useName, int district, float w, float d, float h)
        {
            var longSide = MathF.Max(w, d);
            var shortSide = MathF.Max(1f, MathF.Min(w, d));
            var ratio = longSide / shortSide;

            // Commercial / mixed-use districts never stretch tiny gabled cottages over large/long footprints.
            if (district != 0 && (useName == "house" || useName == "other"))
            {
                if (h >= 40f) return ("house_tall", TallRes);
                if (h >= TowerMinH) return ("house_mid", MidRes);
                return longSide >= 22f || ratio >= 1.45f
                    ? ("comm_long_flat", CommercialLongFlat)
                    : ("comm_compact_flat", CommercialCompactFlat);
            }
            if (district != 0 && (useName == "store" || useName == "office") && h < TowerMinH && longSide >= 24f && ratio >= 1.55f)
                return ("comm_long_flat", CommercialLongFlat);
            if (district == 0 && useName == "house" && h < TowerMinH && longSide >= 24f && ratio >= 1.75f)
                return ("res_long_block", ResidentialLongBlock);

            return PatternsFor(useName, w, d, h);
        }

        private static (string, string[]) PatternsFor(string useName, float w, float d, float h)
        {
            if (useName == "house")
            {
                if (h >= 40f) return ("house_tall", TallRes);
                if (h >= TowerMinH) return ("house_mid", MidRes);
                if (w * d < 42f && h < 5.5f) return ("house_tiny", TinyRes);
            }
            else if (useName == "office")
            {
                if (h >= 50f) return ("office_tall", TallOff);
                if (h >= 20f) return ("office_mid", MidOff);
            }
            return KitByUse.TryGetValue(useName, out var p) ? (useName, p) : ("other", KitByUse["other"]);
        }

        private static List<string> ExpandNames(string[] patterns, IReadOnlyList<KitEntry> kits)
        {
            var outList = new List<string>();
            foreach (var pat in patterns)
            {
                var wildcard = pat.EndsWith('*');
                var pre = wildcard ? pat[..^1] : pat;
                foreach (var k in kits)
                {
                    if (wildcard ? k.Name.StartsWith(pre, StringComparison.Ordinal) : k.Name == pat) outList.Add(k.Name);
                }
            }
            return outList;
        }

        public static string PickLayoutForBuilding(List<string> list, Dictionary<string, KitEntry> byName,
            float cx, float cz, float w, float d, float h, Dictionary<string, float> avoid)
        {
            if (list.Count == 0) return "";
            if (list.Count == 1) return list[0];
            var scored = ScoreCandidates(list, byName, w, d, h, out var best);
            if (scored.Count == 0) return "";
            var band = Band(scored, best + 0.38, 4);
            if (avoid != null && avoid.Count > 0 && band.TrueForAll(n => avoid.ContainsKey(n)))
                band = Band(scored, best + 0.72, 6);
            return SelectFromBand(band, (int)(SpatialHash(cx, cz) % (uint)band.Count), avoid);
        }

        private static List<(string Name, double S)> ScoreCandidates(List<string> list,
            Dictionary<string, KitEntry> byName, float w, float d, float h, out double best)
        {
            var aspect = w / Math.Max(d, 0.2);
            var elongated = Math.Max(w, d) / Math.Max(1.0, Math.Min(w, d)) > 1.30;
            var area = Math.Max(4.0, w * d);
            best = double.PositiveInfinity;
            var scored = new List<(string, double)>(list.Count);
            foreach (var name in list)
            {
                if (!byName.TryGetValue(name, out var e)) continue;
                var eAspect = e.Width / Math.Max(e.Depth, 0.2);
                var eArea = Math.Max(4.0, e.Width * e.Depth);
                var directErr = Math.Abs(Math.Log(aspect / eAspect));
                var rotErr = Math.Abs(Math.Log(aspect * eAspect));
                var aspectErr = elongated ? Math.Min(directErr, rotErr + 0.03) : directErr;
                var stretch = Math.Exp(aspectErr);
                var gablePenalty = IsGabledKitName(name) && stretch > MaxGabledAspectStretch
                    ? 2.2 * (stretch - MaxGabledAspectStretch)
                    : 0.0;
                var s = aspectErr
                        + gablePenalty
                        + 0.55 * Math.Abs(Math.Log(Math.Max(2.5, h) / Math.Max(2.5, e.Height)))
                        + 0.22 * Math.Abs(Math.Log(area / eArea));
                scored.Add((name, s));
                if (s < best) best = s;
            }
            // JS Array.sort is stable: tie-break on insertion order.
            var order = new int[scored.Count];
            for (var i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, (a, b) => scored[a].Item2 != scored[b].Item2 ? scored[a].Item2.CompareTo(scored[b].Item2) : a.CompareTo(b));
            var sorted = new List<(string, double)>(order.Length);
            foreach (var i in order) sorted.Add(scored[i]);
            return sorted;
        }

        private static List<string> Band(List<(string Name, double S)> scored, double limit, int max)
        {
            var band = new List<string>(max);
            foreach (var it in scored)
            {
                if (it.S > limit) continue;
                band.Add(it.Name);
                if (band.Count == max) break;
            }
            return band;
        }

        private static string SelectFromBand(List<string> band, int startIdx, Dictionary<string, float> avoid)
        {
            if (avoid == null || avoid.Count == 0 || band.Count <= 1) return band[startIdx];
            for (var step = 0; step < band.Count; step++)
            {
                var cand = band[(startIdx + step) % band.Count];
                if (!avoid.ContainsKey(cand)) return cand;
            }
            var bestName = band[startIdx];
            var bestDistSq = avoid.TryGetValue(bestName, out var b0) ? b0 : -1f;
            for (var step = 1; step < band.Count; step++)
            {
                var cand = band[(startIdx + step) % band.Count];
                var dSq = avoid.TryGetValue(cand, out var v) ? v : -1f;
                if (dSq <= bestDistSq) continue;
                bestDistSq = dSq;
                bestName = cand;
            }
            return bestName;
        }

        public static int PickResidentialTintIndex(float cx, float cz, int useId, float h, HashSet<int> avoidTints)
        {
            var isTower = h >= TowerMinH;
            if (!isTower && useId != 0) return 0;
            var baseIdx = isTower ? TowerTintBase : 1;
            var start = (int)(SpatialHash(cx + 17.3, cz - 29.1) % TintCount);
            if (avoidTints == null || avoidTints.Count == 0) return baseIdx + start;
            for (var step = 0; step < TintCount; step++)
            {
                var cand = baseIdx + (start + step) % TintCount;
                if (!avoidTints.Contains(cand)) return cand;
            }
            return baseIdx + start;
        }
    }
}
