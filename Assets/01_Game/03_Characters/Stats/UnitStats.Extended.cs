// Scope: table-backed level and XP storage for UnitStatKey 26 and up. Named stats up to 25 keep their
// serialized fields; these arrays are [NonSerialized] so every existing prefab and scene is unchanged.
using System;
using System.Collections.Generic;
using Zombera.Core;

namespace Zombera.Characters
{
    public sealed partial class UnitStats
    {
        [NonSerialized] private int[] _extendedLevels;
        [NonSerialized] private float[] _extendedExperience;

        /// <summary>False until the first write. Awake, clamps and reads must never allocate it.</summary>
        public bool HasExtendedStore => _extendedLevels != null;

        /// <summary>Level for any key. Extended reads never allocate; named keys keep their ref path.</summary>
        private int ReadLevel(UnitStatKey key)
        {
            if (UnitStatCatalog.TryGetExtendedIndex(key, out var index))
                return _extendedLevels == null ? MinSkillLevel : _extendedLevels[index];

            return GetLevelRef(key);
        }

        /// <summary>XP for any key. Extended reads never allocate; named keys keep their ref path.</summary>
        private float ReadExperience(UnitStatKey key)
        {
            if (UnitStatCatalog.TryGetExtendedIndex(key, out var index))
                return _extendedExperience == null ? 0f : _extendedExperience[index];

            return GetExperienceRef(key);
        }

        private void EnsureExtendedStore()
        {
            if (_extendedLevels != null) return;

            var count = UnitStatCatalog.ExtendedDefinitions.Length;
            _extendedLevels = new int[count];
            _extendedExperience = new float[count];
            for (var i = 0; i < count; i++) _extendedLevels[i] = MinSkillLevel;
        }

        /// <summary>
        ///     The level a gameplay reader should use. A speciality adds a quarter-level per speciality
        ///     level above 1 to its base; every other trainable key is its own bonus-aware level.
        /// </summary>
        public int GetEffectiveLevel(UnitStatKey key)
        {
            if (UnitStatCatalog.TryGetBase(key, out var baseKey))
                return SpecialityRules.EffectiveLevel(GetStatValue(baseKey), GetStatValue(key));

            return GetStatValue(key);
        }

        /// <summary>Pays a use to the key and, for a speciality, to its base as well.</summary>
        public void RecordSkillUse(UnitStatKey key, float amount)
        {
            AddExperienceInternal(key, amount);
            if (UnitStatCatalog.TryGetBase(key, out var baseKey)) AddExperienceInternal(baseKey, amount);
        }

        /// <summary>Drops both arrays. The next read is level 1 with 0 XP.</summary>
        public void ResetExtendedStats()
        {
            _extendedLevels = null;
            _extendedExperience = null;
        }

        /// <summary>Appends every table row, in table order, whether or not the store has been written.</summary>
        public void WriteExtendedStats(List<ExtendedStatSaveEntry> into)
        {
            if (into == null) return;

            into.Clear();
            var definitions = UnitStatCatalog.ExtendedDefinitions;
            for (var i = 0; i < definitions.Length; i++)
            {
                into.Add(new ExtendedStatSaveEntry
                {
                    key = (int)definitions[i].Key,
                    level = _extendedLevels == null ? MinSkillLevel : _extendedLevels[i],
                    xp = _extendedExperience == null ? 0f : _extendedExperience[i]
                });
            }
        }

        /// <summary>
        ///     Resets first, then applies saved rows. A key present at level 1 is not reseeded; a missing
        ///     row with a seed source takes the seed's current raw level at 0 XP.
        /// </summary>
        public void ApplyExtendedStats(List<ExtendedStatSaveEntry> saved)
        {
            ResetExtendedStats();
            var definitions = UnitStatCatalog.ExtendedDefinitions;
            if (definitions.Length == 0) return;

            var presentRows = new bool[definitions.Length];
            ApplySavedRows(saved, presentRows);
            SeedMissingRows(definitions, presentRows);
        }

        private void ApplySavedRows(List<ExtendedStatSaveEntry> saved, bool[] presentRows)
        {
            if (saved == null) return;

            for (var i = 0; i < saved.Count; i++)
            {
                var entry = saved[i];
                if (entry == null) continue;

                var key = (UnitStatKey)entry.key;
                if (!UnitStatCatalog.TryGetExtendedIndex(key, out var index)) continue;

                SetStatProgress(key, entry.level, entry.xp);
                presentRows[index] = true;
            }
        }

        private void SeedMissingRows(UnitStatDefinition[] definitions, bool[] presentRows)
        {
            for (var i = 0; i < definitions.Length; i++)
            {
                var row = definitions[i];
                if (presentRows[i] || !row.HasSeedSource) continue;

                var seedLevel = GetStatLevel(row.SeedSource.Value);
                SetStatProgress(row.Key, seedLevel, 0f);
            }
        }
    }
}
