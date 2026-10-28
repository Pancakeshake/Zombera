using System;
using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    public sealed class SfxVariantPickerTests
    {
        [Test]
        public void Next_NoImmediateRepeat_OverOneThousandDraws()
        {
            var picker = new SfxVariantPicker(new Random(1234));
            var previous = -1;
            for (var i = 0; i < 1000; i++)
            {
                var index = picker.Next(5);
                Assert.That(index, Is.InRange(0, 4));
                Assert.That(index, Is.Not.EqualTo(previous), "draw " + i);
                previous = index;
            }
        }

        [Test]
        public void Next_ReachesEveryVariant()
        {
            var picker = new SfxVariantPicker(new Random(99));
            var seen = new bool[6];
            for (var i = 0; i < 1000; i++) seen[picker.Next(seen.Length)] = true;
            for (var i = 0; i < seen.Length; i++) Assert.That(seen[i], Is.True, "variant " + i);
        }

        [Test]
        public void Next_SingleVariant_AlwaysZero()
        {
            var picker = new SfxVariantPicker(new Random(7));
            for (var i = 0; i < 20; i++) Assert.That(picker.Next(1), Is.EqualTo(0));
        }

        [Test]
        public void Next_Empty_ReturnsMinusOne()
        {
            var picker = new SfxVariantPicker(new Random(7));
            Assert.That(picker.Next(0), Is.EqualTo(-1));
            Assert.That(picker.Next(-3), Is.EqualTo(-1));
        }

        [Test]
        public void SelectNext_InjectedRandom_IsDeterministic()
        {
            var first = new SfxVariantPicker(new Random(555));
            var second = new SfxVariantPicker(new Random(555));
            for (var i = 0; i < 50; i++) Assert.That(first.Next(4), Is.EqualTo(second.Next(4)));
        }
    }
}
