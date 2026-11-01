// Pure lookup from a job column's lowercase skill key to a trainable stat key. Kept in its own file so
// the offline jobs tests can link it without pulling in SquadWorkerFacts' Unity half.
using System;
using System.Collections.Generic;
using Zombera.Characters;

namespace Zombera.Characters.Work
{
    /// <summary>
    ///     Lowercase skill key -> stat key, built once from the enum's names and reused. A key that is not
    ///     a trainable stat returns false, so callers read level 0 and award no XP instead of throwing.
    /// </summary>
    public static class SkillStatKeyMap
    {
        private static readonly Dictionary<string, UnitStatKey> Keys = BuildKeys();

        public static bool TryGetKey(string skillKey, out UnitStatKey key)
        {
            if (string.IsNullOrEmpty(skillKey))
            {
                key = default;
                return false;
            }

            return Keys.TryGetValue(skillKey, out key);
        }

        private static Dictionary<string, UnitStatKey> BuildKeys()
        {
            var values = Enum.GetValues(typeof(UnitStatKey));
            var keys = new Dictionary<string, UnitStatKey>(values.Length, StringComparer.Ordinal);
            for (var i = 0; i < values.Length; i++)
            {
                var key = (UnitStatKey)values.GetValue(i);
                if (!UnitStatCatalog.IsTrainable(key))
                {
                    continue;
                }

                keys[key.ToString().ToLowerInvariant()] = key;
            }

            return keys;
        }
    }
}
