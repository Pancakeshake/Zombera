// PersonSkillBlock.cs
// Scope: the storage-free, fixed-size result of PersonSkills.Roll. Four ulong words = 32 slots of 8 bits = 32 bytes,
// copied by value, no heap array and no allocation. Unity-free.

using System;

namespace Zombera.Core.Population
{
    /// <summary>
    ///     A person's rolled levels for every stat key, packed into four <see cref="ulong" /> words: 32 slots of
    ///     8 bits (32 bytes). Index it by the <c>UnitStatKey</c> int — <c>block[PersonStatKeys.Perception]</c> is
    ///     1..100, or 0 when that key was not rolled (a reserved slot such as the retired Toughness, or a negative
    ///     / out-of-range key). The indexer never throws, so a caller can probe any key without a bounds check.
    /// </summary>
    /// <remarks>
    ///     <see cref="PersonStatKeys.SlotCount" /> is 32 against a current <see cref="PersonStatKeys.MaxKey" /> of
    ///     23 (Driving): appending keys to <c>UnitStatKey</c> needs no storage change until key 32. One slot is one byte, so
    ///     a level above 100 would be clamped rather than wrapped.
    /// </remarks>
    public readonly struct PersonSkillBlock : IEquatable<PersonSkillBlock>
    {
        private readonly ulong _word0;
        private readonly ulong _word1;
        private readonly ulong _word2;
        private readonly ulong _word3;

        /// <summary>Builds a block from its four packed words (the inverse of <see cref="WithLevel" /> chains).</summary>
        public PersonSkillBlock(ulong word0, ulong word1, ulong word2, ulong word3)
        {
            _word0 = word0;
            _word1 = word1;
            _word2 = word2;
            _word3 = word3;
        }

        /// <summary>Level of one key: 1..100 when rolled, otherwise 0. Out-of-range keys read 0 instead of throwing.</summary>
        public int this[int key]
        {
            get
            {
                if (key < 0 || key >= PersonStatKeys.SlotCount) return 0;
                var shift = key % 8 * 8;
                return (int)((GetWord(key / 8) >> shift) & 0xFFUL);
            }
        }

        /// <summary>True when every slot is 0 — an anonymous (-1) person, or a block no roll has touched yet.</summary>
        public bool IsEmpty => (_word0 | _word1 | _word2 | _word3) == 0UL;

        /// <summary>
        ///     Copy of this block with one key set, clamped to 0..<see cref="PersonStatKeys.MaxLevel" />. An
        ///     out-of-range key returns the block unchanged. The raw container accepts any in-range slot, including
        ///     one the roll skips (Toughness); "is this key rollable" is <see cref="PersonStatKeys.IsRollable" />.
        /// </summary>
        public PersonSkillBlock WithLevel(int key, int level)
        {
            if (key < 0 || key >= PersonStatKeys.SlotCount) return this;
            var clamped = level < 0 ? 0 : level > PersonStatKeys.MaxLevel ? PersonStatKeys.MaxLevel : level;
            var shift = key % 8 * 8;
            var mask = 0xFFUL << shift;
            var wordIndex = key / 8;
            var word = (GetWord(wordIndex) & ~mask) | ((ulong)clamped << shift);
            return WithWord(wordIndex, word);
        }

        public bool Equals(PersonSkillBlock other)
        {
            return _word0 == other._word0 && _word1 == other._word1 &&
                   _word2 == other._word2 && _word3 == other._word3;
        }

        public override bool Equals(object obj)
        {
            return obj is PersonSkillBlock other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = 17;
                hash = hash * 31 + _word0.GetHashCode();
                hash = hash * 31 + _word1.GetHashCode();
                hash = hash * 31 + _word2.GetHashCode();
                hash = hash * 31 + _word3.GetHashCode();
                return hash;
            }
        }

        public static bool operator ==(PersonSkillBlock left, PersonSkillBlock right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(PersonSkillBlock left, PersonSkillBlock right)
        {
            return !left.Equals(right);
        }

        private ulong GetWord(int index)
        {
            switch (index)
            {
                case 0: return _word0;
                case 1: return _word1;
                case 2: return _word2;
                default: return _word3;
            }
        }

        private PersonSkillBlock WithWord(int index, ulong word)
        {
            switch (index)
            {
                case 0: return new PersonSkillBlock(word, _word1, _word2, _word3);
                case 1: return new PersonSkillBlock(_word0, word, _word2, _word3);
                case 2: return new PersonSkillBlock(_word0, _word1, word, _word3);
                default: return new PersonSkillBlock(_word0, _word1, _word2, word);
            }
        }
    }
}
