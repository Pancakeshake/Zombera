// `prefix:id` identity for every talkable NPC: p:<PersonId> | s:<UnitId> | a:<authoredId> | c:<crowdSeedHash>.
using System;
using System.Globalization;

namespace Zombera.Social
{
    public struct NpcKey : IEquatable<NpcKey>
    {
        public const char PersonPrefix = 'p';
        public const char SurvivorPrefix = 's';
        public const char AuthoredPrefix = 'a';
        public const char CrowdPrefix = 'c';

        public char Prefix;
        public string Value;

        public bool IsValid
        {
            get { return Prefix != '\0' && !string.IsNullOrEmpty(Value); }
        }

        public static NpcKey Invalid
        {
            get { return default(NpcKey); }
        }

        public static NpcKey Person(int personId)
        {
            return new NpcKey { Prefix = PersonPrefix, Value = personId.ToString(CultureInfo.InvariantCulture) };
        }

        public static NpcKey Survivor(string unitId)
        {
            return new NpcKey { Prefix = SurvivorPrefix, Value = unitId ?? string.Empty };
        }

        public static NpcKey Authored(string authoredId)
        {
            return new NpcKey { Prefix = AuthoredPrefix, Value = authoredId ?? string.Empty };
        }

        public static NpcKey Crowd(ulong seedHash)
        {
            return new NpcKey { Prefix = CrowdPrefix, Value = seedHash.ToString("x16", CultureInfo.InvariantCulture) };
        }

        /// <summary>
        ///     A c: key from the crowd's per-session civilian counter, written in decimal. A malformed id is
        ///     <see cref="Invalid" /> rather than a shared c:ffffffffffffffff; p: keeps using the int parser.
        /// </summary>
        public static bool TryCrowd(string decimalId, out NpcKey key)
        {
            key = Invalid;
            if (!ulong.TryParse(decimalId, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) return false;
            key = Crowd(id);
            return true;
        }

        public static bool TryParse(string text, out NpcKey key)
        {
            key = Invalid;
            if (string.IsNullOrEmpty(text) || text.Length < 3 || text[1] != ':')
            {
                return false;
            }

            char prefix = text[0];
            if (prefix != PersonPrefix && prefix != SurvivorPrefix && prefix != AuthoredPrefix && prefix != CrowdPrefix)
            {
                return false;
            }

            key = new NpcKey { Prefix = prefix, Value = text.Substring(2) };
            return key.Value.Length > 0;
        }

        public string Format()
        {
            if (!IsValid)
            {
                return string.Empty;
            }

            return string.Concat(Prefix.ToString(), ":", Value);
        }

        public override string ToString()
        {
            return Format();
        }

        public int NumericId(int fallback)
        {
            int parsed;
            if (Value != null && int.TryParse(Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
            {
                return parsed;
            }

            return fallback;
        }

        /// <summary>
        ///     FNV-1a over the key value mixed with the world seed. The one seed both the profile registry and a
        ///     registered profile source use, so a p:/c: profile keeps the same name, age and traits either way.
        /// </summary>
        public ulong SeedFor(int worldSeed)
        {
            var hash = 1469598103934665603UL ^ unchecked((ulong)(uint)worldSeed);
            if (Value != null)
            {
                for (var i = 0; i < Value.Length; i++)
                {
                    hash ^= Value[i];
                    hash *= 1099511628211UL;
                }
            }

            hash ^= Prefix;
            hash *= 1099511628211UL;
            return SocialHash.SplitMix64(hash);
        }

        public bool Equals(NpcKey other)
        {
            return Prefix == other.Prefix && string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is NpcKey && Equals((NpcKey)obj);
        }

        public override int GetHashCode()
        {
            int valueHash = Value == null ? 0 : Value.GetHashCode();
            return (Prefix * 397) ^ valueHash;
        }

        /// <summary>Allocation-free comparison of a `prefix:id` text against a key (used by authored line filters).</summary>
        public static bool MatchesText(string text, in NpcKey key)
        {
            if (string.IsNullOrEmpty(text) || !key.IsValid)
            {
                return false;
            }

            if (text.Length != key.Value.Length + 2 || text[1] != ':' || text[0] != key.Prefix)
            {
                return false;
            }

            for (int i = 0; i < key.Value.Length; i++)
            {
                if (text[i + 2] != key.Value[i])
                {
                    return false;
                }
            }

            return true;
        }
    }
}
