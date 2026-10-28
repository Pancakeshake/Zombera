using System;

namespace Zombera.Audio
{
    /// <summary>
    ///     Picks a clip variant without repeating the previous one when more than one exists.
    ///     Pure C#; the <see cref="Random" /> is injectable so tests are deterministic.
    /// </summary>
    public sealed class SfxVariantPicker
    {
        private readonly Random _random;
        private int _lastIndex = -1;

        public SfxVariantPicker(Random random = null)
        {
            _random = random ?? new Random();
        }

        public int LastIndex => _lastIndex;

        /// <summary>Returns the next variant index, or -1 when <paramref name="count" /> is zero.</summary>
        public int Next(int count)
        {
            var index = SelectNext(count, _lastIndex, _random);
            _lastIndex = index;
            return index;
        }

        /// <summary>
        ///     Allocation-free selection shared with <see cref="SfxService" />: exclude the previous
        ///     index by drawing from <c>count - 1</c> and shifting past it.
        /// </summary>
        public static int SelectNext(int count, int lastIndex, Random random)
        {
            if (count <= 0) return -1;
            if (count == 1) return 0;
            if (random == null) random = SharedRandom;
            var index = random.Next(count - 1);
            if (lastIndex >= 0 && index >= lastIndex) index++;
            return index;
        }

        private static readonly Random SharedRandom = new Random();
    }
}
