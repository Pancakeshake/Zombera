using System;

namespace Zombera.Characters
{
    /// <summary>
    ///     The table-backed half of <see cref="UnitStatCatalog" />: every stat from key 26 up. Named
    ///     stats keep their own switches and save fields, so this table can ship empty and the game
    ///     behaves exactly as before.
    /// </summary>
    /// <remarks>
    ///     The derived caches are lazy and static: <see cref="TrainableStatKeys" /> and
    ///     <see cref="AllSkillTypes" /> are built on first read, after the production table has been
    ///     validated, so no static field in another partial has to know about this one.
    /// </remarks>
    public static partial class UnitStatCatalog
    {
        public const int FirstExtendedKey = 26;

        private const int MaxKeyExclusive = 256;

        private static UnitStatDefinition[] _definitions;
        private static int[] _indexByKey;
        private static UnitStatKey[] _trainableStatKeys;
        private static UnitSkillType[] _allSkillTypes;
        private static bool _definitionsReady;
        private static bool _definitionsApplying;

        /// <summary>The production rows, in ascending key order. Empty until a stat's gameplay lands.</summary>
        public static UnitStatDefinition[] ExtendedDefinitions
        {
            get
            {
                EnsureDefinitions();
                return _definitions;
            }
        }

        /// <summary>True when <paramref name="key" /> has a row. O(1), no allocation.</summary>
        public static bool IsExtended(UnitStatKey key)
        {
            return TryGetExtendedIndex(key, out _);
        }

        public static bool TryGetExtendedIndex(UnitStatKey key, out int index)
        {
            EnsureDefinitions();

            var numericKey = (int)key;
            if (numericKey < 0 || numericKey >= _indexByKey.Length)
            {
                index = -1;
                return false;
            }

            index = _indexByKey[numericKey];
            return index >= 0;
        }

        public static bool TryGetDefinition(UnitStatKey key, out UnitStatDefinition definition)
        {
            if (TryGetExtendedIndex(key, out var index))
            {
                definition = _definitions[index];
                return true;
            }

            definition = default;
            return false;
        }

        public static bool HasBase(UnitStatKey key)
        {
            return TryGetDefinition(key, out var definition) && definition.HasBase;
        }

        public static bool TryGetBase(UnitStatKey key, out UnitStatKey baseKey)
        {
            if (TryGetDefinition(key, out var definition) && definition.HasBase)
            {
                baseKey = definition.BaseKey.Value;
                return true;
            }

            baseKey = default;
            return false;
        }

        /// <summary>
        ///     Swaps the table for tests. Pass <c>null</c> to restore the production table. Every derived
        ///     cache is rebuilt, and a bad row throws <see cref="ArgumentException" /> without leaving
        ///     the previous table half-replaced.
        /// </summary>
        public static void SetDefinitionsForTests(UnitStatDefinition[] rows)
        {
            EnsureDefinitions();
            ApplyDefinitions(rows ?? _productionDefinitions);
        }

        private static void EnsureDefinitions()
        {
            if (_definitionsReady || _definitionsApplying) return;

            ApplyDefinitions(_productionDefinitions);
            _definitionsReady = true;
        }

        private static void ApplyDefinitions(UnitStatDefinition[] rows)
        {
            var previousDefinitions = _definitions;
            var previousIndex = _indexByKey;
            var previousKeys = _trainableStatKeys;
            var previousSkills = _allSkillTypes;

            _definitionsApplying = true;
            _definitions = rows;

            try
            {
                RebuildIndex();
                ValidateRows(rows);
                RebuildCaches();
            }
            catch
            {
                _definitions = previousDefinitions;
                _indexByKey = previousIndex;
                _trainableStatKeys = previousKeys;
                _allSkillTypes = previousSkills;
                throw;
            }
            finally
            {
                _definitionsApplying = false;
            }
        }

        private static void RebuildIndex()
        {
            _indexByKey = new int[MaxKeyExclusive];
            for (var i = 0; i < _indexByKey.Length; i++) _indexByKey[i] = -1;
            for (var i = 0; i < _definitions.Length; i++)
            {
                var key = (int)_definitions[i].Key;
                if (key < 0 || key >= MaxKeyExclusive)
                    throw BadRow(i, _definitions[i].Key, $"key must be below {MaxKeyExclusive}");
                _indexByKey[key] = i;
            }
        }

        private static void RebuildCaches()
        {
            var namedKeys = NamedTrainableStatKeys;
            var namedSkills = NamedSkillTypes;
            _trainableStatKeys = new UnitStatKey[namedKeys.Length + _definitions.Length];
            _allSkillTypes = new UnitSkillType[namedSkills.Length + _definitions.Length];

            Array.Copy(namedKeys, _trainableStatKeys, namedKeys.Length);
            Array.Copy(namedSkills, _allSkillTypes, namedSkills.Length);

            for (var i = 0; i < _definitions.Length; i++)
            {
                _trainableStatKeys[namedKeys.Length + i] = _definitions[i].Key;
                _allSkillTypes[namedSkills.Length + i] = _definitions[i].Skill;
            }
        }

        private static void ValidateRows(UnitStatDefinition[] rows)
        {
            var previous = FirstExtendedKey - 1;
            for (var i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                var key = (int)row.Key;

                if (key < FirstExtendedKey)
                    throw BadRow(i, row.Key, $"key must be at least {FirstExtendedKey}");
                if (key <= previous)
                    throw BadRow(i, row.Key, "rows must be strictly ascending");
                if (key >= MaxKeyExclusive)
                    throw BadRow(i, row.Key, $"key must be below {MaxKeyExclusive}");
                if (row.HasBase && row.BaseKey.Value == row.Key)
                    throw BadRow(i, row.Key, "a row cannot be its own base");
                if (row.HasSeedSource && row.SeedSource.Value == row.Key)
                    throw BadRow(i, row.Key, "a row cannot seed from itself");

                previous = key;
            }

            for (var i = 0; i < rows.Length; i++) ValidateBase(rows[i], i);
        }

        private static void ValidateBase(UnitStatDefinition row, int index)
        {
            if (!row.HasBase) return;

            var baseKey = row.BaseKey.Value;
            if (!IsTrainable(baseKey))
                throw BadRow(index, row.Key, $"base {baseKey} is not trainable");
            if (TryGetDefinition(baseKey, out var baseDefinition) && baseDefinition.HasBase)
                throw BadRow(index, row.Key, $"base {baseKey} is itself a speciality");
        }

        private static ArgumentException BadRow(int index, UnitStatKey key, string reason)
        {
            return new ArgumentException($"Stat definition row {index} (key {(int)key} {key}) is invalid: {reason}.");
        }

        private static UnitStatDefinition RequireDefinition(UnitStatKey key)
        {
            if (TryGetDefinition(key, out var definition)) return definition;

            throw new ArgumentOutOfRangeException(nameof(key), key, "No stat definition row exists for this key.");
        }
    }
}

