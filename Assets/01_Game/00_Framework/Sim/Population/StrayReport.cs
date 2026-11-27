using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.World.Population
{
    /// <summary>
    ///     One house that stayed outside the stray-attach limit: no padded settlement rectangle covered it, and
    ///     even the nearest rectangle edge was farther away than the configured limit.
    /// </summary>
    public sealed class StrayHouse
    {
        public string Id { get; set; }
        public float X { get; set; }
        public float Z { get; set; }

        /// <summary>Id of the named site whose rectangle edge is nearest, or null when no site is named.</summary>
        public string NearestSiteId { get; set; }

        /// <summary>Distance from the house to that rectangle's edge, in metres.</summary>
        public float DistanceMeters { get; set; }
    }

    /// <summary>
    ///     What the assembler did with houses that no padded settlement rectangle covered. Every such house
    ///     either attaches to the nearest site (within the configured limit) or is listed here and still forms a
    ///     spatial cluster, so a seed with a fragment city cannot pass silently.
    /// </summary>
    public sealed class StrayReport
    {
        /// <summary>The attach radius this report was produced with; 0 means attachment was disabled.</summary>
        public float AttachMaxMeters { get; set; }

        public List<StrayHouse> Houses { get; } = new();

        public int Count => Houses.Count;

        public bool HasStrays => Houses.Count > 0;

        /// <summary>Largest rectangle-edge distance among the reported houses, or 0 when there are none.</summary>
        public float MaxDistanceMeters { get; private set; }

        public void Add(StrayHouse house)
        {
            if (house == null) return;
            Houses.Add(house);
            if (house.DistanceMeters > MaxDistanceMeters) MaxDistanceMeters = house.DistanceMeters;
        }

        /// <summary>One line for the host log and the live probe; names at most <paramref name="shown" /> ids.</summary>
        public string Describe(int shown = 8)
        {
            var limit = AttachMaxMeters.ToString("0.#", CultureInfo.InvariantCulture);
            if (Count == 0) return "0 stray houses beyond " + limit + " m from every site";

            var builder = new StringBuilder(64 + Count * 24);
            builder.Append(Count).Append(Count == 1 ? " stray house beyond " : " stray houses beyond ")
                .Append(limit).Append(" m (max ")
                .Append(MaxDistanceMeters.ToString("0.#", CultureInfo.InvariantCulture)).Append(" m): ");
            for (var i = 0; i < Count && i < shown; i++)
            {
                if (i > 0) builder.Append(", ");
                var house = Houses[i];
                builder.Append(house.Id).Append("->")
                    .Append(house.NearestSiteId ?? "no-site").Append('@')
                    .Append(house.DistanceMeters.ToString("0.#", CultureInfo.InvariantCulture)).Append('m');
            }

            if (Count > shown) builder.Append(", +").Append(Count - shown).Append(" more");
            return builder.ToString();
        }
    }
}
