using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    // R96: the pick is one order for the first piece and for a neighbour. Every eligible kit piece
    // is offered; the one placed least often in this town so far goes first, and a stable hash of
    // the world seed, the site, the district and the placed count breaks ties. Context pieces need
    // water, a highway or the town edge beside them; the loader validates them but they are not
    // offered until the lab can test that context.
    public static partial class CityStreetFirstLayout
    {
        public static bool TownPieceEligible(TownTemplate template, out string reason)
        {
            reason = null;
            if (template == null)
            {
                reason = "missing piece";
                return false;
            }

            switch (template.Kind)
            {
                case "waterfront":
                    reason = "context: needs water beside it";
                    return false;
                case "strip":
                    reason = "context: needs a highway beside it";
                    return false;
                case "edge":
                    reason = "context: needs the town edge beside it";
                    return false;
                default:
                    return true;
            }
        }

        public static bool TownPieceIsShop(TownTemplate template)
        {
            for (var i = 0; i < template.Lots.Count; i++)
                if (string.Equals(template.Lots[i].Use, "shop", StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private static List<TownTemplate> TownPickOrder(IReadOnlyList<TownTemplate> templates,
            string band, float slope, Vector2 townCentre, int districtId, List<TownPlacement> placed)
        {
            var shopTaken = false;
            for (var i = 0; i < placed.Count; i++)
                if (placed[i].DistrictId == districtId && TownPieceIsShop(placed[i].Template))
                {
                    shopTaken = true;
                    break;
                }

            var options = TownPickCandidates(templates, band, slope, shopTaken);
            var worldSeed = RoadNetworkSeedResolver.Resolve(null);
            options.Sort((a, b) =>
            {
                var used = TownUsed(placed, a.Id).CompareTo(TownUsed(placed, b.Id));
                if (used != 0)
                    return used;
                var hash = TownPickHash(worldSeed, townCentre, districtId, placed.Count, a.Id)
                    .CompareTo(TownPickHash(worldSeed, townCentre, districtId, placed.Count, b.Id));
                return hash != 0 ? hash : string.CompareOrdinal(a.Id, b.Id);
            });
            return options;
        }

        /// <summary>Test entry: the same inputs return the same order, with no random source.</summary>
        public static List<TownTemplate> TownPickOrderForTest(IReadOnlyList<TownTemplate> templates,
            string band, float slope, Vector2 townCentre, int districtId, int placedCount, bool shopTaken)
        {
            var options = TownPickCandidates(templates, band, slope, shopTaken);
            var worldSeed = RoadNetworkSeedResolver.Resolve(null);
            options.Sort((a, b) =>
            {
                var hash = TownPickHash(worldSeed, townCentre, districtId, placedCount, a.Id)
                    .CompareTo(TownPickHash(worldSeed, townCentre, districtId, placedCount, b.Id));
                return hash != 0 ? hash : string.CompareOrdinal(a.Id, b.Id);
            });
            return options;
        }

        private static List<TownTemplate> TownPickCandidates(IReadOnlyList<TownTemplate> templates,
            string band, float slope, bool shopTaken)
        {
            var options = new List<TownTemplate>();
            for (var pass = 0; pass < 2; pass++)
                for (var i = 0; i < templates.Count; i++)
                {
                    var template = templates[i];
                    if (!TownPieceEligible(template, out _) || options.Contains(template))
                        continue;
                    if (shopTaken && TownPieceIsShop(template))
                        continue;
                    var bandMatch = pass == 0 &&
                                    string.Equals(template.SlopeBand, band, StringComparison.Ordinal);
                    var slopeMatch = pass == 1 && slope >= template.GradeMin - 2f &&
                                     slope <= template.GradeMax + 2f;
                    if (bandMatch || slopeMatch)
                        options.Add(template);
                }

            return options;
        }

        private static int TownUsed(List<TownPlacement> placed, string id)
        {
            var used = 0;
            for (var i = 0; i < placed.Count; i++)
                if (string.Equals(placed[i].Template.Id, id, StringComparison.Ordinal))
                    used++;
            return used;
        }

        private static uint TownPickHash(int worldSeed, Vector2 townCentre, int districtId, int placedCount,
            string id)
        {
            var hash = 2166136261u;
            hash = Mix(hash, worldSeed);
            // AddTownTemplates is not passed the town name; its centre is the site's stable identity.
            hash = Mix(hash, Mathf.RoundToInt(townCentre.x * 10f));
            hash = Mix(hash, Mathf.RoundToInt(townCentre.y * 10f));
            hash = Mix(hash, districtId);
            hash = Mix(hash, placedCount);
            for (var i = 0; i < id.Length; i++)
                hash = Mix(hash, id[i]);
            return hash;
        }

        private static uint Mix(uint hash, int value) =>
            unchecked((hash ^ (uint)value) * 16777619u);
    }
}
