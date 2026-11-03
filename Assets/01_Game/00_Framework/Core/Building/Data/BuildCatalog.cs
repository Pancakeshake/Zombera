// Catalogue index: every PLAN §4.1/§4.2/§4.3 piece, id lookup, grouping and upgrade rules.
using System;
using System.Collections.Generic;

namespace Zombera.Building
{
    /// <summary>
    /// Immutable id -> <see cref="BuildPieceDef"/> catalogue built once on first use.
    /// Lookup is static (<see cref="TryGet"/>, <see cref="Get(string)"/>); the indexers live on the
    /// <see cref="Instance"/> singleton because C# has no static indexers.
    /// </summary>
    public sealed partial class BuildCatalog
    {
        /// <summary>The catalogue singleton; use its indexers for <c>catalog[id]</c>.</summary>
        public static readonly BuildCatalog Instance = new BuildCatalog();

        /// <summary>Alias for <see cref="Instance"/>.</summary>
        public static BuildCatalog Default => Instance;

        private static readonly BuildPieceDef[] Definitions;
        private static readonly string[] Ids;
        private static readonly Dictionary<string, BuildPieceDef> ById;
        private static readonly Dictionary<BuildCategory, BuildPieceDef[]> ByCategoryMap;
        private static readonly Dictionary<string, BuildPieceDef> ByStationType;
        private static readonly Dictionary<string, BuildPieceDef> ByContainerType;

        private BuildCatalog()
        {
        }

        static BuildCatalog()
        {
            var defs = new List<BuildPieceDef>(32);
            AddStructural(defs);
            AddStationsAndStorage(defs);
            AddFarming(defs);
            Definitions = defs.ToArray();
            Ids = BuildIds(Definitions);
            ById = new Dictionary<string, BuildPieceDef>(Definitions.Length, StringComparer.Ordinal);
            for (var i = 0; i < Definitions.Length; i++)
            {
                var def = Definitions[i];
                ValidateDefinition(def);
                if (ById.ContainsKey(def.Id))
                {
                    throw new InvalidOperationException("Duplicate build piece id '" + def.Id + "'.");
                }

                ById.Add(def.Id, def);
            }

            ByCategoryMap = BuildCategoryMap(Definitions);
            ByStationType = BuildTypeIndex(Definitions, true);
            ByContainerType = BuildTypeIndex(Definitions, false);
        }

        public static int Count => Definitions.Length;

        public static IReadOnlyList<BuildPieceDef> All => Definitions;

        public static IReadOnlyList<string> AllIds => Ids;

        /// <summary>Catalogue row by ordinal position.</summary>
        public BuildPieceDef this[int index] => Definitions[index];

        /// <summary>Catalogue row by id; throws <see cref="KeyNotFoundException"/> when unknown.</summary>
        public BuildPieceDef this[string id]
        {
            get
            {
                if (id != null && ById.TryGetValue(id, out var def))
                {
                    return def;
                }

                throw new KeyNotFoundException("Unknown build piece id '" + id + "'.");
            }
        }

        /// <summary>Row by ordinal position (static convenience for the singleton indexer).</summary>
        public static BuildPieceDef Get(int index) => Instance[index];

        /// <summary>Row by id; throws <see cref="KeyNotFoundException"/> when unknown.</summary>
        public static BuildPieceDef Get(string id) => Instance[id];


        public static bool TryGet(string id, out BuildPieceDef def)
        {
            if (id == null)
            {
                def = null;
                return false;
            }

            return ById.TryGetValue(id, out def);
        }

        public static IReadOnlyList<BuildPieceDef> GetByCategory(BuildCategory category) =>
            ByCategoryMap.TryGetValue(category, out var defs) ? defs : Array.Empty<BuildPieceDef>();

        /// <summary>
        /// Returns the primary (first catalogue) piece for a station type. Later rows may share the
        /// type (the fireplace cooks like the campfire), but the first one stays the index entry.
        /// </summary>
        public static bool TryGetByStationType(string stationTypeId, out BuildPieceDef def)
        {
            if (stationTypeId == null)
            {
                def = null;
                return false;
            }

            return ByStationType.TryGetValue(stationTypeId, out def);
        }

        public static bool TryGetByContainerType(string containerTypeId, out BuildPieceDef def)
        {
            if (containerTypeId == null)
            {
                def = null;
                return false;
            }

            return ByContainerType.TryGetValue(containerTypeId, out def);
        }

        /// <summary>Upgrade work for a catalogue id (delta minutes, PLAN §4.3).</summary>
        public static float UpgradeMinutes(string id, int fromTier, int toTier) =>
            BuildTierTable.UpgradeMinutes(Get(id), fromTier, toTier);

        /// <summary>Upgrade work for a def (delta minutes, PLAN §4.3).</summary>
        public static float UpgradeMinutes(BuildPieceDef def, int fromTier, int toTier) =>
            BuildTierTable.UpgradeMinutes(def, fromTier, toTier);

        /// <summary>Upgrade cost is the full target-tier cost (PLAN §4.3).</summary>
        public static ItemCost[] UpgradeCost(string id, int toTier) =>
            BuildTierTable.UpgradeCost(Get(id), toTier);

        private static string[] BuildIds(BuildPieceDef[] defs)
        {
            var ids = new string[defs.Length];
            for (var i = 0; i < defs.Length; i++)
            {
                ids[i] = defs[i].Id;
            }

            return ids;
        }

        private static Dictionary<BuildCategory, BuildPieceDef[]> BuildCategoryMap(BuildPieceDef[] defs)
        {
            // One slot per BuildCategory member. Farm was appended in B3, so the count is 8; the loop below
            // indexes by (int)category and would throw on any later member without a slot here.
            var lists = new List<BuildPieceDef>[8];
            for (var i = 0; i < lists.Length; i++)
            {
                lists[i] = new List<BuildPieceDef>();
            }

            for (var i = 0; i < defs.Length; i++)
            {
                lists[(int)defs[i].Category].Add(defs[i]);
            }

            var map = new Dictionary<BuildCategory, BuildPieceDef[]>();
            for (var i = 0; i < lists.Length; i++)
            {
                map.Add((BuildCategory)i, lists[i].ToArray());
            }

            return map;
        }

        private static Dictionary<string, BuildPieceDef> BuildTypeIndex(BuildPieceDef[] defs, bool station)
        {
            var map = new Dictionary<string, BuildPieceDef>(StringComparer.Ordinal);
            for (var i = 0; i < defs.Length; i++)
            {
                var key = station ? defs[i].StationTypeId : defs[i].ContainerTypeId;
                if (string.IsNullOrEmpty(key))
                {
                    continue;
                }

                if (map.ContainsKey(key))
                {
                    // Station types may be shared: the first row is the type's primary piece and the
                    // later rows (fireplace -> campfire) only use it for station behaviour. Containers
                    // stay one-to-one, so a duplicate there is still a catalogue error.
                    if (station)
                    {
                        continue;
                    }

                    throw new InvalidOperationException("Duplicate container type id '" + key + "'.");
                }

                map.Add(key, defs[i]);
            }

            return map;
        }

        private static void ValidateDefinition(BuildPieceDef def)
        {
            ValidateCosts(def);
            if (def.StationTypeId != null && !BuildItemIds.IsCraftingStation(def.StationTypeId))
            {
                throw new InvalidOperationException("Piece '" + def.Id + "' uses unknown station type '" + def.StationTypeId + "'.");
            }

            if (def.ContainerTypeId != null && !BuildItemIds.IsContainerType(def.ContainerTypeId))
            {
                throw new InvalidOperationException("Piece '" + def.Id + "' uses unknown container type '" + def.ContainerTypeId + "'.");
            }
        }

        private static void ValidateCosts(BuildPieceDef def)
        {
            for (var tier = def.MinTier; tier <= def.MaxTier; tier++)
            {
                var row = def.CostByTier[tier];
                for (var i = 0; i < row.Length; i++)
                {
                    if (!BuildItemIds.IsAllowedMaterial(row[i].ItemId))
                    {
                        throw new InvalidOperationException(
                            "Piece '" + def.Id + "' tier " + tier + " uses disallowed item '" + row[i].ItemId + "'.");
                    }
                }
            }
        }
    }
}
