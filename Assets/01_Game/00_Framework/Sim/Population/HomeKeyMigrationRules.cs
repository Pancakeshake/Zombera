// Pure rules for the one-time home-key migration. A saved x:y:z|archetype key that never registers after streaming
// settles is matched to the nearest house within 20 m: same archetype first, then the same HouseArchetypes family,
// then nearest, with a key/geometry tie-break so a live registration id can never decide the outcome. Also rewrites
// the house-indexed container and door records, and only when the prop/door index is still in range.
// No Unity calls: the offline host exercises every branch.

using System;
using System.Collections.Generic;
using Zombera.Interiors;
using Zombera.Inventory;

namespace Zombera.World.Population
{
    /// <summary>How close a candidate was to the saved identity; lower is better.</summary>
    public enum HomeKeyMatchTier
    {
        SameArchetype = 0,
        SameFamily = 1,
        Nearest = 2,
    }

    /// <summary>One live house offered to the matcher. Deliberately has no live registration id.</summary>
    public readonly struct HomeKeyCandidate
    {
        public readonly string Key;
        public readonly string Archetype;
        public readonly float X;
        public readonly float Y;
        public readonly float Z;

        public HomeKeyCandidate(string key, string archetype, float x, float y, float z)
        {
            Key = key ?? string.Empty;
            Archetype = archetype ?? string.Empty;
            X = x;
            Y = y;
            Z = z;
        }
    }

    public readonly struct HomeKeyMatch
    {
        public readonly bool Found;
        public readonly string NewKey;
        public readonly HomeKeyMatchTier Tier;
        public readonly float DistanceMeters;
        public readonly string Archetype;

        public HomeKeyMatch(bool found, string newKey, HomeKeyMatchTier tier, float distanceMeters, string archetype)
        {
            Found = found;
            NewKey = newKey ?? string.Empty;
            Tier = tier;
            DistanceMeters = distanceMeters;
            Archetype = archetype ?? string.Empty;
        }

        public static HomeKeyMatch None => new(false, string.Empty, HomeKeyMatchTier.Nearest, 0f, string.Empty);
    }

    public enum HomeKeyRewrite
    {
        Unchanged = 0,
        Rewritten = 1,
        Dropped = 2,
    }

    public static class HomeKeyMigrationRules
    {
        /// <summary>The named bound: a saved home is only remapped to a house within this XZ radius.</summary>
        public const float MaxDistanceMeters = 20f;

        private const string LotPrefix = "lot:";
        private const string GridPrefix = "grid:";
        private const string ContainerPrefix = "house:";
        private const float DistanceEpsilon = 0.0001f;

        /// <summary>True for the pre-lot key shape <c>x:y:z|archetype</c>; false for lot/grid keys and empty strings.</summary>
        public static bool IsLegacyFormat(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (key.StartsWith(LotPrefix, StringComparison.Ordinal)) return false;
            if (key.StartsWith(GridPrefix, StringComparison.Ordinal)) return false;
            return key.IndexOf('|') > 0;
        }

        /// <summary>Parses the decimetre position and archetype out of an old key. False for any other shape.</summary>
        public static bool TryParseLegacyKey(string key, out float x, out float y, out float z, out string archetype)
        {
            x = 0f;
            y = 0f;
            z = 0f;
            archetype = string.Empty;
            if (!IsLegacyFormat(key)) return false;

            var bar = key.IndexOf('|');
            var head = key.Substring(0, bar);
            archetype = key.Substring(bar + 1);
            var parts = head.Split(':');
            if (parts.Length != 3) return false;
            if (!int.TryParse(parts[0], out var ix) ||
                !int.TryParse(parts[1], out var iy) ||
                !int.TryParse(parts[2], out var iz))
                return false;

            x = ix / 10f;
            y = iy / 10f;
            z = iz / 10f;
            return true;
        }

        public static string BuildLotKey(string lotId, int slot) => LotPrefix + (lotId ?? string.Empty) + ":" + slot;

        public static string BuildGridKey(string districtId, int ordinal) =>
            GridPrefix + (districtId ?? string.Empty) + ":" + ordinal;

        /// <summary>The shared old-key format, so this rule and the store cannot drift apart.</summary>
        public static string BuildLegacyKey(float x, float y, float z, string archetype) =>
            HouseOwnershipStore.BuildLegacyKey(x, y, z, archetype);

        /// <summary>
        /// Picks the remap target. Only candidates inside <see cref="MaxDistanceMeters"/> (XZ) are eligible; exact
        /// archetype beats family, family beats a stranger, and within a tier the nearest wins. Equal distance is
        /// broken by key ordinal, then position, then archetype - never by a live registration id.
        /// </summary>
        public static HomeKeyMatch Match(string oldKey, IReadOnlyList<HomeKeyCandidate> candidates)
        {
            if (!TryParseLegacyKey(oldKey, out var x, out _, out var z, out var archetype))
                return HomeKeyMatch.None;
            if (candidates == null) return HomeKeyMatch.None;

            var best = HomeKeyMatch.None;
            var bestTier = int.MaxValue;
            var bestDistance = float.MaxValue;
            var family = HouseArchetypes.Classify(archetype);

            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                if (string.IsNullOrEmpty(candidate.Key)) continue;

                var dx = candidate.X - x;
                var dz = candidate.Z - z;
                var distance = (float)Math.Sqrt(dx * dx + dz * dz);
                if (distance > MaxDistanceMeters) continue;

                var tier = TierOf(archetype, family, candidate.Archetype);
                if (!IsBetter(tier, distance, candidate, best, bestTier, bestDistance)) continue;

                bestTier = (int)tier;
                bestDistance = distance;
                best = new HomeKeyMatch(true, candidate.Key, tier, distance, candidate.Archetype);
            }

            return best;
        }

        private static HomeKeyMatchTier TierOf(string oldArchetype, HouseKind oldFamily, string candidateArchetype)
        {
            if (string.Equals(oldArchetype, candidateArchetype, StringComparison.Ordinal))
                return HomeKeyMatchTier.SameArchetype;
            return HouseArchetypes.Classify(candidateArchetype) == oldFamily
                ? HomeKeyMatchTier.SameFamily
                : HomeKeyMatchTier.Nearest;
        }

        private static bool IsBetter(
            HomeKeyMatchTier tier, float distance, in HomeKeyCandidate candidate,
            in HomeKeyMatch best, int bestTier, float bestDistance)
        {
            if ((int)tier != bestTier) return (int)tier < bestTier;
            if (!best.Found) return true;
            if (Math.Abs(distance - bestDistance) > DistanceEpsilon) return distance < bestDistance;
            return CompareTieBreak(candidate, best) < 0;
        }

        private static int CompareTieBreak(in HomeKeyCandidate candidate, in HomeKeyMatch best)
        {
            var byKey = string.CompareOrdinal(candidate.Key, best.NewKey);
            if (byKey != 0) return byKey;
            var byArchetype = string.CompareOrdinal(candidate.Archetype, best.Archetype);
            return byArchetype;
        }

        /// <summary>Rewrites a <c>house:&lt;oldKey&gt;:&lt;propIndex&gt;</c> id, or drops it when the prop is gone.</summary>
        public static HomeKeyRewrite RewriteContainerId(
            string containerId, string oldKey, string newKey, int propCount, out string rewritten)
        {
            rewritten = containerId;
            if (string.IsNullOrEmpty(containerId) || string.IsNullOrEmpty(oldKey) || string.IsNullOrEmpty(newKey))
                return HomeKeyRewrite.Unchanged;
            if (!containerId.StartsWith(ContainerPrefix, StringComparison.Ordinal))
                return HomeKeyRewrite.Unchanged;

            var tail = containerId.Substring(ContainerPrefix.Length);
            var separator = tail.LastIndexOf(':');
            if (separator <= 0) return HomeKeyRewrite.Unchanged;

            var key = tail.Substring(0, separator);
            if (!string.Equals(key, oldKey, StringComparison.Ordinal)) return HomeKeyRewrite.Unchanged;
            if (!int.TryParse(tail.Substring(separator + 1), out var propIndex) || propIndex < 0)
            {
                rewritten = string.Empty;
                return HomeKeyRewrite.Dropped;
            }

            if (propCount >= 0 && propIndex >= propCount)
            {
                rewritten = string.Empty;
                return HomeKeyRewrite.Dropped;
            }

            rewritten = ContainerIds.House(newKey, propIndex);
            return HomeKeyRewrite.Rewritten;
        }

        /// <summary>A door record is rewritable only while its plan index still exists on the matched house.</summary>
        public static bool DoorIndexInRange(int doorIndex, int doorCount) => doorIndex >= 0 && doorIndex < doorCount;

        /// <summary>True when every saved key in a set is already the exact durable lot/grid shape.</summary>
        public static bool AllKeysDurable(IReadOnlyList<string> keys)
        {
            if (keys == null) return true;
            for (var i = 0; i < keys.Count; i++)
            {
                if (IsLegacyFormat(keys[i])) return false;
            }

            return true;
        }
    }
}
