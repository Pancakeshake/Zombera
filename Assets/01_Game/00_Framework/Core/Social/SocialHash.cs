// Deterministic FNV-1a 64 / splitmix64 hashing: seeds for the generator and allocation-free line picks.
namespace Zombera.Social
{
    public static class SocialHash
    {
        public const ulong FnvOffsetBasis = 14695981039346656037UL;
        public const ulong FnvPrime = 1099511628211UL;

        public static ulong Start()
        {
            return FnvOffsetBasis;
        }

        public static ulong Fnv1a(ulong hash, string text)
        {
            if (text == null)
            {
                return Mix(hash);
            }

            for (int i = 0; i < text.Length; i++)
            {
                hash = Fnv1a(hash, text[i]);
            }

            return hash;
        }

        public static ulong Fnv1a(ulong hash, char value)
        {
            hash ^= (byte)(value & 0xFF);
            hash *= FnvPrime;
            hash ^= (byte)((value >> 8) & 0xFF);
            return hash * FnvPrime;
        }

        public static ulong Fnv1a(ulong hash, int value)
        {
            hash ^= (byte)(value & 0xFF);
            hash *= FnvPrime;
            hash ^= (byte)((value >> 8) & 0xFF);
            hash *= FnvPrime;
            hash ^= (byte)((value >> 16) & 0xFF);
            hash *= FnvPrime;
            hash ^= (byte)((value >> 24) & 0xFF);
            return hash * FnvPrime;
        }

        public static ulong Fnv1a(ulong hash, ulong value)
        {
            for (int shift = 0; shift < 64; shift += 8)
            {
                hash ^= (byte)((value >> shift) & 0xFF);
                hash *= FnvPrime;
            }

            return hash;
        }

        /// <summary>splitmix64 finaliser: spreads a counter-like value across all bits.</summary>
        public static ulong Mix(ulong value)
        {
            ulong x = value;
            x ^= x >> 30;
            x *= 0xBF58476D1CE4E5B9UL;
            x ^= x >> 27;
            x *= 0x94D049BB133111EBUL;
            x ^= x >> 31;
            return x;
        }

        public static ulong SplitMix64(ulong value)
        {
            return Mix(value + 0x9E3779B97F4A7C15UL);
        }

        public static ulong Seed(ulong seed, int value)
        {
            return Mix(Fnv1a(seed, value));
        }

        public static ulong Seed(ulong seed, string text)
        {
            return Mix(Fnv1a(seed, text));
        }

        /// <summary>Line-pick hash: identity prefix + id + option + outcome + how often the NPC has been talked to.</summary>
        public static ulong OfKey(in NpcKey key, SocialOptionId option, LineOutcome outcome, int timesTalked)
        {
            ulong hash = Fnv1a(FnvOffsetBasis, key.Prefix);
            hash = Fnv1a(hash, key.Value);
            hash = Fnv1a(hash, (int)option);
            hash = Fnv1a(hash, (int)outcome);
            hash = Fnv1a(hash, timesTalked);
            return Mix(hash);
        }

        /// <summary>Ring slot for an NPC key: hash of prefix + id only.</summary>
        public static ulong OfKey(in NpcKey key)
        {
            ulong hash = Fnv1a(FnvOffsetBasis, key.Prefix);
            hash = Fnv1a(hash, key.Value);
            return Mix(hash);
        }
    }
}
