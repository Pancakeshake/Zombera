using NUnit.Framework;
using Zombera.Combat.Firearms;

namespace Zombera.Audio.Tests
{
    public sealed class SfxCasingCueSelectorTests
    {
        [TestCase(CasingCaliber.P9, SfxCueKind.CasingPistol)]
        [TestCase(CasingCaliber.R556, SfxCueKind.CasingRifle)]
        [TestCase(CasingCaliber.R762, SfxCueKind.CasingRifle)]
        [TestCase(CasingCaliber.Sg, SfxCueKind.CasingShotgun)]
        [TestCase(CasingCaliber.B50, SfxCueKind.CasingHeavy)]
        public void Select_MapsEveryKnownCaliber(CasingCaliber caliber, SfxCueKind expected)
        {
            Assert.That(SfxCasingCueSelector.Select(caliber), Is.EqualTo(expected));
        }

        [Test]
        public void Select_NoneAndUnknown_AreSilent()
        {
            Assert.That(SfxCasingCueSelector.Select(CasingCaliber.None), Is.Null);
            Assert.That(SfxCasingCueSelector.Select((CasingCaliber)200), Is.Null);
        }

        [Test]
        public void ExistingCueEnumValues_DoNotMove()
        {
            Assert.That((int)SfxCueKind.GunExplosion, Is.EqualTo(52));
            Assert.That((int)SfxCueKind.CasingPistol, Is.EqualTo(53));
        }
    }
}
