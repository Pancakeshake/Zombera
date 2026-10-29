// MeleeTakedownMapping — the two closed enum tables between Stealth's takedown rules and Melee's live
// implementation. The two weapon enums number their values differently (MeleeClass.Unarmed = 3 but
// TakedownWeaponClass.Unarmed = 2, and each one's 2/3 is the other's Improvised), so every value is
// asserted explicitly instead of trusting a cast.
using NUnit.Framework;
using Zombera.AI.Perception.Actions;
using Zombera.Combat.Melee;
using Zombera.Perception;

namespace Zombera.Tests.StealthHost
{
    [TestFixture]
    public sealed class MeleeTakedownMappingTests
    {
        [Test]
        public void EveryMeleeClassMapsToItsStealthWeaponClass()
        {
            Assert.That(MeleeTakedownMapping.ToTakedownWeapon(MeleeClass.Blade),
                Is.EqualTo(TakedownWeaponClass.Blade));
            Assert.That(MeleeTakedownMapping.ToTakedownWeapon(MeleeClass.Blunt),
                Is.EqualTo(TakedownWeaponClass.Blunt));
            Assert.That(MeleeTakedownMapping.ToTakedownWeapon(MeleeClass.Improvised),
                Is.EqualTo(TakedownWeaponClass.Improvised));
            Assert.That(MeleeTakedownMapping.ToTakedownWeapon(MeleeClass.Unarmed),
                Is.EqualTo(TakedownWeaponClass.Unarmed));
        }

        [Test]
        public void EveryStealthWeaponClassMapsBackToMelee()
        {
            Assert.That(MeleeTakedownMapping.ToMeleeClass(TakedownWeaponClass.Blade), Is.EqualTo(MeleeClass.Blade));
            Assert.That(MeleeTakedownMapping.ToMeleeClass(TakedownWeaponClass.Blunt), Is.EqualTo(MeleeClass.Blunt));
            Assert.That(MeleeTakedownMapping.ToMeleeClass(TakedownWeaponClass.Improvised),
                Is.EqualTo(MeleeClass.Improvised));
            Assert.That(MeleeTakedownMapping.ToMeleeClass(TakedownWeaponClass.Unarmed), Is.EqualTo(MeleeClass.Unarmed));
        }

        [Test]
        public void TheTwoWeaponEnumsRoundTripForEveryValue()
        {
            foreach (MeleeClass meleeClass in System.Enum.GetValues(typeof(MeleeClass)))
            {
                Assert.That(MeleeTakedownMapping.ToMeleeClass(MeleeTakedownMapping.ToTakedownWeapon(meleeClass)),
                    Is.EqualTo(meleeClass), meleeClass.ToString());
            }
        }

        [Test]
        public void EveryModeMapsToAMeleeTakedownKind()
        {
            Assert.That(MeleeTakedownMapping.ToMeleeKind(TakedownMode.Assassinate),
                Is.EqualTo(TakedownKind.Assassinate));
            Assert.That(MeleeTakedownMapping.ToMeleeKind(TakedownMode.Knockout), Is.EqualTo(TakedownKind.Knockout));
        }

        [Test]
        public void TheEnumsDoNotShareNumericValuesSoACastWouldBeWrong()
        {
            Assert.That((int)MeleeClass.Unarmed, Is.EqualTo(3));
            Assert.That((int)TakedownWeaponClass.Unarmed, Is.EqualTo(2));
            Assert.That((int)MeleeClass.Improvised, Is.EqualTo(2));
            Assert.That((int)TakedownWeaponClass.Improvised, Is.EqualTo(3));
        }
    }
}
