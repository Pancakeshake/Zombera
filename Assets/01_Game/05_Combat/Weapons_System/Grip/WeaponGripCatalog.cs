using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Gameplay
{
    /// <summary>
    ///     Per-weapon, per-race hand/muzzle grip poses solved offline (tools\offline-weapons\grip) and
    ///     shipped as a Resources asset so the runtime can look them up without scene references.
    /// </summary>
    [CreateAssetMenu(menuName = "Zombera/Data/Weapon Grip Catalog", fileName = "WeaponGripCatalog")]
    public sealed class WeaponGripCatalog : ScriptableObject
    {
        public enum GripHoldStyle
        {
            Pistol = 0,
            Rifle = 1,
            Shotgun = 2,
            Bow = 3
        }

        [Serializable]
        public struct Entry
        {
            public string weaponName;
            public string race;
            public GripHoldStyle holdStyle;
            public Vector3 handLocalPosition;
            public Quaternion handLocalRotation;
            public Vector3 muzzleLocalPosition;
            public Vector3 muzzleLocalDirection;
            public bool hasSupport;
            public Vector3 supportLocalPosition;
        }

        private const string ResourcePath = "WeaponGripCatalog";
        private const string FallbackRace = "HumanMale";

        [SerializeField] private List<Entry> entries = new();

        [Header("Finger grasp poses (owned, UMA-free)")]
        [SerializeField] private HandGraspPoseAsset ownedMaleRightGrasp;
        [SerializeField] private HandGraspPoseAsset ownedMaleLeftGrasp;
        [SerializeField] private HandGraspPoseAsset ownedFemaleRightGrasp;
        [SerializeField] private HandGraspPoseAsset ownedFemaleLeftGrasp;

        private Dictionary<GripKey, Entry> _index;
        private static WeaponGripCatalog _cached;

        public IReadOnlyList<Entry> Entries => entries;

        /// <summary>Owned UMA-free right/left grasp pose pair for a race, falling back to HumanMale.</summary>
        public bool TryGetGraspPoses(string race, out HandGraspPoseAsset right, out HandGraspPoseAsset left)
        {
            if (race == "HumanFemale" && ownedFemaleRightGrasp != null)
            {
                right = ownedFemaleRightGrasp;
                left = ownedFemaleLeftGrasp;
                return true;
            }

            right = ownedMaleRightGrasp;
            left = ownedMaleLeftGrasp;
            return right != null || left != null;
        }

        /// <summary>Loads (and caches) the catalog from Resources. Null when the asset is absent.</summary>
        public static WeaponGripCatalog Load()
        {
            if (_cached != null)
            {
                return _cached;
            }

            _cached = Resources.Load<WeaponGripCatalog>(ResourcePath);
            return _cached;
        }

        /// <summary>
        ///     Looks up an exact (weapon, race) entry, falling back to HumanMale for that weapon.
        ///     No allocation per call: the key is a struct and the index is built once, lazily.
        /// </summary>
        public bool TryGet(string weaponName, string race, out Entry entry)
        {
            if (_index == null)
            {
                _index = BuildIndex();
            }

            if (weaponName == null)
            {
                entry = default;
                return false;
            }

            if (_index.TryGetValue(new GripKey(weaponName, race), out entry))
            {
                return true;
            }

            return _index.TryGetValue(new GripKey(weaponName, FallbackRace), out entry);
        }

        private Dictionary<GripKey, Entry> BuildIndex()
        {
            var index = new Dictionary<GripKey, Entry>(entries.Count);
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (string.IsNullOrEmpty(entry.weaponName) || string.IsNullOrEmpty(entry.race))
                {
                    continue;
                }

                index[new GripKey(entry.weaponName, entry.race)] = entry;
            }

            return index;
        }

        private readonly struct GripKey : IEquatable<GripKey>
        {
            private readonly string _weaponName;
            private readonly string _race;

            public GripKey(string weaponName, string race)
            {
                _weaponName = weaponName;
                _race = race;
            }

            public bool Equals(GripKey other)
            {
                return string.Equals(_weaponName, other._weaponName, StringComparison.Ordinal)
                       && string.Equals(_race, other._race, StringComparison.Ordinal);
            }

            public override bool Equals(object obj)
            {
                return obj is GripKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    var hash = _weaponName == null ? 0 : _weaponName.GetHashCode();
                    return (hash * 397) ^ (_race == null ? 0 : _race.GetHashCode());
                }
            }
        }
    }
}
