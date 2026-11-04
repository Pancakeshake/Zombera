// Takedown tests: PLAN.md §5 class mapping, zombie degrade, KO duration/noise, failure and no success roll.
using System;
using System.Reflection;
using NUnit.Framework;
using Zombera.Combat.Melee;
using Zombera.Core;

namespace Zombera.OfflineMelee.Tests
{
    public sealed class TakedownTests
    {
        [TestCase(MeleeClass.Blade, TakedownKind.Assassinate)]
        [TestCase(MeleeClass.Blunt, TakedownKind.Knockout)]
        [TestCase(MeleeClass.Improvised, TakedownKind.None)]
        [TestCase(MeleeClass.Unarmed, TakedownKind.Knockout)]
        public void ClassToKind_MatchesPlan(MeleeClass meleeClass, TakedownKind expected)
        {
            Assert.That(MeleeTakedownModel.For(meleeClass), Is.EqualTo(expected));
        }

        [Test]
        public void ZombieKnockout_DegradesToHeavyStagger_AndNeverKnocksOut()
        {
            var result = MeleeTakedownModel.Resolve(true, MeleeClass.Blunt, TakedownTargetType.Zombie, 50f);

            Assert.That(result.Kind, Is.EqualTo(TakedownKind.Knockout));
            Assert.That(result.KnockedOut, Is.False);
            Assert.That(result.DegradedToStagger, Is.True);
            Assert.That(result.HeavyStagger, Is.True);
            Assert.That(result.KnockoutSeconds, Is.EqualTo(0f));
        }

        [Test]
        public void ChokeOnZombie_AlsoDegradesToHeavyStagger()
        {
            var result = MeleeTakedownModel.Resolve(true, MeleeClass.Unarmed, TakedownTargetType.Zombie, 1f);

            Assert.That(result.KnockedOut, Is.False);
            Assert.That(result.DegradedToStagger, Is.True);
            Assert.That(result.HeavyStagger, Is.True);
        }

        [Test]
        public void HostileAssassination_IsLethal()
        {
            var result = MeleeTakedownModel.Resolve(true, MeleeClass.Blade, TakedownTargetType.Human, 1f);

            Assert.That(result.Kind, Is.EqualTo(TakedownKind.Assassinate));
            Assert.That(result.Lethal, Is.True);
            Assert.That(result.KnockedOut, Is.False);
        }

        [Test]
        public void KnockoutDuration_IsSixtyAboutOneThirtyNineThenOneEightySeconds()
        {
            Assert.That(MeleeTakedownModel.KnockoutDurationSeconds(1f), Is.EqualTo(60f).Within(0.01f));
            Assert.That(MeleeTakedownModel.KnockoutDurationSeconds(50f), Is.EqualTo(139f).Within(0.5f));
            Assert.That(MeleeTakedownModel.KnockoutDurationSeconds(100f), Is.EqualTo(180f).Within(0.01f));
        }

        [Test]
        public void HumanKnockout_AppliesTheStrengthScaledDuration()
        {
            var result = MeleeTakedownModel.Resolve(true, MeleeClass.Unarmed, TakedownTargetType.Human, 50f);

            Assert.That(result.KnockedOut, Is.True);
            Assert.That(result.KnockoutSeconds, Is.EqualTo(MeleeTakedownModel.KnockoutDurationSeconds(50f)).Within(1e-4f));
        }

        [TestCase(MeleeClass.Blade, 2f, 1.0f)]
        [TestCase(MeleeClass.Blunt, 4f, 1.0f)]
        [TestCase(MeleeClass.Unarmed, 1f, 2.5f)]
        [TestCase(MeleeClass.Improvised, 0f, 1.0f)]
        public void NoiseRadiusAndPerformTime_MatchPlan(MeleeClass meleeClass, float noise, float perform)
        {
            Assert.That(MeleeTakedownModel.NoiseRadiusMeters(meleeClass), Is.EqualTo(noise).Within(1e-5f));
            Assert.That(MeleeTakedownModel.PerformSeconds(meleeClass), Is.EqualTo(perform).Within(1e-5f));
        }

        [TestCase(MeleeClass.Blade)]
        [TestCase(MeleeClass.Blunt)]
        [TestCase(MeleeClass.Unarmed)]
        public void FailedTakedown_DealsDoubleNormalHit_AndGuaranteesHeavyStagger(MeleeClass meleeClass)
        {
            var result = MeleeTakedownModel.Resolve(false, meleeClass, TakedownTargetType.Human, 50f);

            Assert.That(result.DamageMultiplier, Is.EqualTo(2f).Within(1e-5f));
            Assert.That(result.HeavyStagger, Is.True);
            Assert.That(result.KnockedOut, Is.False);
            Assert.That(result.Lethal, Is.False);
        }

        [Test]
        public void ImprovisedTakedown_IsNoneAndDoesNothing()
        {
            var result = MeleeTakedownModel.Resolve(true, MeleeClass.Improvised, TakedownTargetType.Human, 50f);

            Assert.That(result.Kind, Is.EqualTo(TakedownKind.None));
            Assert.That(result.KnockedOut, Is.False);
            Assert.That(result.DamageMultiplier, Is.EqualTo(0f));
        }

        [Test]
        public void NoPublicMeleeTakedownMethod_TakesAnIRandomSource()
        {
            var methods = typeof(MeleeTakedownModel).GetMethods(
                BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);

            foreach (var method in methods)
            {
                foreach (var parameter in method.GetParameters())
                {
                    Assert.That(
                        typeof(IRandomSource).IsAssignableFrom(parameter.ParameterType),
                        Is.False,
                        method.Name + " must not roll takedown success (parameter " + parameter.Name + ")");
                }
            }
        }

        [Test]
        public void KnockoutInteractionFlags_AreLootOnly()
        {
            Assert.That(MeleeTakedownModel.CanLoot, Is.True);
            Assert.That(MeleeTakedownModel.CanTie, Is.False);
            Assert.That(MeleeTakedownModel.CanKill, Is.False);
        }
    }
}
