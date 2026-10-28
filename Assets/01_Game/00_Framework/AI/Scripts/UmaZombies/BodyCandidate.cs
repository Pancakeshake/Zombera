#region

using UnityEngine;

#endregion

namespace Zombera.AI
{
    /// <summary>
    ///     One selectable zombie body, flattened out of <see cref="UmaZombieBodyEntry" /> so body selection is
    ///     pure data and needs no asset database.
    /// </summary>
    /// <remarks>
    ///     PURE VALUE TYPE. It carries no Unity object reference, so an EditMode or offline test can build a
    ///     whole catalogue in memory. <see cref="Index" /> is the candidate's position in the catalogue and is
    ///     the final tie-breaker, so a selection is reproducible even when two bodies score identically.
    /// </remarks>
    public readonly struct BodyCandidate
    {
        /// <summary>Position of this candidate in the catalogue; the final tie-breaker.</summary>
        public readonly int Index;

        /// <summary>Stable identifier persisted in saves and matched by <see cref="UmaZombieBodyCatalog" />.</summary>
        public readonly string BodyId;

        /// <summary>Race name used by the race filter ("Male", "Female", ...).</summary>
        public readonly string Race;

        /// <summary>Skin tone used by the closest-match rule.</summary>
        public readonly Color Skin;

        /// <summary>Wardrobe item GUIDs, used to score how much two outfits overlap. May be null.</summary>
        public readonly string[] WardrobeGuids;

        /// <summary>Relative pick weight. Values at or below zero are never selected.</summary>
        public readonly float Weight;

        /// <summary>True when this body has a civilian counterpart, so a dead civilian can turn into it.</summary>
        public readonly bool IsTwin;

        public BodyCandidate(
            int index,
            string bodyId,
            string race,
            Color skin,
            string[] wardrobeGuids,
            float weight,
            bool isTwin)
        {
            Index = index;
            BodyId = bodyId;
            Race = race;
            Skin = skin;
            WardrobeGuids = wardrobeGuids;
            Weight = weight;
            IsTwin = isTwin;
        }
    }
}
