using System;
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Combat.Melee;
using Zombera.Core;

namespace Zombera.Logic.MeleeSkill
{
    /// <summary>Deterministic one-draw source; counts calls so a test can prove the model rolls once.</summary>
    internal sealed class FixedRandom : IRandomSource
    {
        private readonly float[] _values;
        private int _index;

        public FixedRandom(params float[] values)
        {
            _values = values;
        }

        public int Calls { get; private set; }

        public float NextFloat01()
        {
            Calls++;
            if (_values == null || _values.Length == 0)
            {
                return 0f;
            }

            var index = _index < _values.Length ? _index : _values.Length - 1;
            _index++;
            return _values[index];
        }
    }

    internal static class TestProfiles
    {
        /// <summary>Blade-shaped profile with only the four accuracy endpoints varied.</summary>
        public static MeleeClassProfile Accuracy(
            float hitAtOne,
            float hitAtHundred,
            float grazeAtOne,
            float grazeAtHundred)
        {
            return new MeleeClassProfile(
                MeleeClass.Blade,
                1.70f,
                0.367f,
                0.733f,
                6f,
                14f,
                hitAtOne,
                hitAtHundred,
                grazeAtOne,
                grazeAtHundred,
                0.50f,
                18f,
                27f,
                0.06f,
                0.12f,
                0.05f,
                1f,
                1f,
                2f);
        }
    }

    internal static class Approx
    {
        public const float Tolerance = 0.0005f;

        public static void Equal(float expected, float actual, string because = null)
        {
            Assert.That(actual, Is.EqualTo(expected).Within(Tolerance), because);
        }

        public static void Chances(in MeleeChances chances, float hit, float graze, float miss)
        {
            Equal(hit, chances.Hit, "hit");
            Equal(graze, chances.Graze, "graze");
            Equal(miss, chances.Miss, "miss");
        }
    }
}
