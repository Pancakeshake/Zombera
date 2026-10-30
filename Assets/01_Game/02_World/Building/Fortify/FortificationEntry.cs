// Live state of one fortification: its persisted record, the spawned visual (B3 prefabs), and whether its door
// barricade bool is currently applied. Keyed by the stable <see cref="FortificationKey" />, never by house id.

using UnityEngine;
using Zombera.Building;

namespace Zombera.World.Building
{
    /// <summary>Host-side pairing of a <see cref="FortificationRecord" /> with its optional visual object.</summary>
    public sealed class FortificationEntry
    {
        public FortificationEntry(FortificationKey key, FortificationRecord record)
        {
            Key = key;
            Record = record;
        }

        public FortificationKey Key { get; }

        public FortificationRecord Record { get; }

        /// <summary>Visual instance, null until B3's resolver returns a prefab.</summary>
        public GameObject Piece { get; set; }

        /// <summary>True once the host has posed the visual at its opening at least once.</summary>
        public bool HasPose { get; set; }

        /// <summary>True while the door barricade bool is applied in House Registry.</summary>
        public bool BarricadeApplied { get; set; }
    }
}
