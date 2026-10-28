#region

using System;
using UnityEngine;

#endregion

namespace Zombera.AI
{
    /// <summary>
    ///     One row of <see cref="UmaZombieBodyCatalog" />: the baked body prefabs plus the appearance facts the
    ///     selector ranks them by.
    /// </summary>
    /// <remarks>
    ///     DATA ONLY. The catalogue flattens this into <see cref="BodyCandidate" />, which carries no Unity object
    ///     reference so the selection rules stay pure. <see cref="civilianPrefab" /> is null for a zombie-only
    ///     body, which is also what marks the candidate as not a twin.
    /// </remarks>
    [Serializable]
    public sealed class UmaZombieBodyEntry
    {
        /// <summary>Baked zombie prefab spawned for this body.</summary>
        public GameObject zombiePrefab;

        /// <summary>Civilian this zombie is the twin of, or null for a zombie-only body.</summary>
        public GameObject civilianPrefab;

        /// <summary>Stable identifier persisted in saves.</summary>
        public string bodyId;

        /// <summary>Race name the race filter matches.</summary>
        public string race;

        /// <summary>Skin tone used by the closest-match rule.</summary>
        public Color skinColor = Color.white;

        /// <summary>Wardrobe item GUIDs, used to score outfit overlap. May be empty.</summary>
        public string[] wardrobeGuids;

        /// <summary>Relative ambient pick weight. Values at or below zero are never picked.</summary>
        public float weight = 1f;
    }
}
