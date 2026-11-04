// One load-time home-key migration host. Kept in its own partial so WorldSaveProvider stays a readable save
// bridge: the loop waits for streaming to go quiet before deciding, then calls the pure HomeKeyMigrationRules.

using UnityEngine;
using Zombera.Core;
using Zombera.Interiors;
using Zombera.World.Population;

namespace Zombera.Systems
{
    public sealed partial class WorldSaveProvider
    {
        // A late tile is real, so the loop never decides at load: it waits until house registrations go quiet.
        private const float MigrationQuietSeconds = 5f;
        private const float MigrationMaxWaitSeconds = 60f;
        private readonly HouseHandle[] _migrationBuffer = new HouseHandle[128];
        private string _migrationKey;
        private Coroutine _migrationLoop;
        private float _lastHouseRegistrationAt;
        private HouseOwnershipSaveData _loadedHouseOwnership;
        private System.Collections.Generic.List<LootContainerSaveData> _loadedLootContainers;
        private string _migratedFrom = string.Empty;
        private string _migratedAt = string.Empty;

        /// <summary>One in-game notice for a migrated or missing home; a UI route can subscribe.</summary>
        public static event System.Action<string> HomeMigrationMessage;

        /// <summary>
        /// Starts the one-shot settle loop for an old-format home key. The old key is harmless until it is matched:
        /// it stays queued, so a house that registers late still resolves it exactly.
        /// </summary>
        private void StartHomeKeyMigration(string oldKey)
        {
            if (_migrationLoop != null || string.IsNullOrEmpty(oldKey)) return;
            _migrationKey = oldKey;
            _lastHouseRegistrationAt = Time.unscaledTime;
            HouseRegistry.HouseRegistered += OnMigrationHouseRegistered;
            _migrationLoop = StartCoroutine(HomeKeyMigrationLoop());
        }

        private void OnMigrationHouseRegistered(int houseId)
        {
            _lastHouseRegistrationAt = Time.unscaledTime;
        }

        private System.Collections.IEnumerator HomeKeyMigrationLoop()
        {
            var started = Time.unscaledTime;
            while (true)
            {
                yield return null;
                if (string.IsNullOrEmpty(_migrationKey)) break;
                if (HouseRegistry.IsLegacyKeyLive(_migrationKey)) break;

                var elapsed = Time.unscaledTime - started;
                var quiet = Time.unscaledTime - _lastHouseRegistrationAt;
                var settled = elapsed >= MigrationQuietSeconds && quiet >= MigrationQuietSeconds
                              && HouseRegistry.HouseCount > 0;
                if (settled || elapsed >= MigrationMaxWaitSeconds) break;
            }

            if (!string.IsNullOrEmpty(_migrationKey) && !HouseRegistry.IsLegacyKeyLive(_migrationKey))
                TryMigrateHomeKey(_migrationKey);

            HouseRegistry.HouseRegistered -= OnMigrationHouseRegistered;
            _migrationLoop = null;
            _migrationKey = null;
        }

        private void TryMigrateHomeKey(string oldKey)
        {
            if (!HomeKeyMigrationRules.TryParseLegacyKey(oldKey, out var x, out var y, out var z, out var archetype))
                return;

            var count = HouseRegistry.FindHousesNear(new Vector3(x, y, z), HomeKeyMigrationRules.MaxDistanceMeters,
                _migrationBuffer);
            var candidates = new System.Collections.Generic.List<HomeKeyCandidate>(count);
            var doorCounts = new System.Collections.Generic.Dictionary<string, int>(count);
            for (var i = 0; i < count; i++)
            {
                var house = _migrationBuffer[i];
                if (!house.IsValid) continue;
                var durableKey = HouseOwnershipStore.BuildStableKey(house.Instance);
                if (HomeKeyMigrationRules.IsLegacyFormat(durableKey) || string.IsNullOrEmpty(durableKey)) continue;

                candidates.Add(new HomeKeyCandidate(
                    durableKey, house.Instance.ArchetypeKey,
                    house.Instance.Position.x, house.Instance.Position.y, house.Instance.Position.z));
                doorCounts[durableKey] = HouseRegistry.TryGetDoorCount(house.Id, out var doors) ? doors : 0;
            }

            var match = HomeKeyMigrationRules.Match(oldKey, candidates);
            if (!match.Found)
            {
                Debug.LogWarning(
                    "[HomeKeyMigration] no house within " + HomeKeyMigrationRules.MaxDistanceMeters +
                    " m for saved home key '" + oldKey + "' (archetype=" + archetype + "); candidates=" +
                    DescribeCandidates(candidates) + ". Home stays unclaimed and the old key is kept.", this);
                HomeMigrationMessage?.Invoke("Your saved home could not be found nearby; it stays unclaimed.");
                return;
            }

            var doorCount = doorCounts.TryGetValue(match.NewKey, out var found) ? found : 0;
            if (doorCount <= 0) doorCount = 1; // the store's no-plan fallback is one door
            var dropped = RewriteDoorList(_loadedHouseOwnership?.doors, oldKey, match.NewKey, doorCount);
            dropped += RewriteDoorList(_loadedHouseOwnership?.barricades, oldKey, match.NewKey, doorCount);
            RewriteContainerList(oldKey, match.NewKey);

            if (!HouseRegistry.MigratePlayerHome(oldKey, match.NewKey)) return;
            _migratedFrom = oldKey;
            _migratedAt = System.DateTime.UtcNow.ToString("o");
            Debug.Log(
                "[HomeKeyMigration] home '" + oldKey + "' -> '" + match.NewKey + "' tier=" + match.Tier +
                " distance=" + match.DistanceMeters.ToString("0.0") + "m dropped=" + dropped, this);
            HomeMigrationMessage?.Invoke("Your saved home was re-found and re-bound.");
        }

        private int RewriteDoorList(
            System.Collections.Generic.List<HouseDoorSaveEntry> entries, string oldKey, string newKey, int doorCount)
        {
            if (entries == null) return 0;

            var dropped = 0;
            for (var i = entries.Count - 1; i >= 0; i--)
            {
                var entry = entries[i];
                if (entry == null || !string.Equals(entry.houseKey, oldKey, System.StringComparison.Ordinal))
                    continue;

                if (HomeKeyMigrationRules.DoorIndexInRange(entry.doorIndex, doorCount))
                {
                    entry.houseKey = newKey;
                    continue;
                }

                HouseRegistry.DropDoorRecord(oldKey, entry.doorIndex);
                entries.RemoveAt(i);
                dropped++;
            }

            if (dropped > 0)
                Debug.LogWarning("[HomeKeyMigration] dropped " + dropped +
                                 " out-of-range door/barricade record(s) for '" + oldKey + "'.", this);
            return dropped;
        }

        private void RewriteContainerList(string oldKey, string newKey)
        {
            var list = _loadedLootContainers;
            if (list == null) return;

            var dropped = 0;
            for (var i = list.Count - 1; i >= 0; i--)
            {
                var entry = list[i];
                if (entry == null) continue;
                // Prop count is not carried by the save; -1 keeps every index and rewrites the key only.
                var result = HomeKeyMigrationRules.RewriteContainerId(
                    entry.containerId, oldKey, newKey, -1, out var rewritten);
                if (result == HomeKeyRewrite.Rewritten) entry.containerId = rewritten;
                else if (result == HomeKeyRewrite.Dropped)
                {
                    list.RemoveAt(i);
                    dropped++;
                }
            }

            if (dropped > 0)
                Debug.LogWarning("[HomeKeyMigration] dropped " + dropped +
                                 " container record(s) for '" + oldKey + "'.", this);
        }

        private static string DescribeCandidates(System.Collections.Generic.List<HomeKeyCandidate> candidates)
        {
            if (candidates.Count == 0) return "none";
            var text = string.Empty;
            for (var i = 0; i < candidates.Count; i++)
            {
                if (i > 0) text += ", ";
                text += candidates[i].Key + " (" + candidates[i].Archetype + ")";
            }

            return text;
        }
    }
}
