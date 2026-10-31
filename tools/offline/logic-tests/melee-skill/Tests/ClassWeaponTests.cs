using NUnit.Framework;
using Zombera.Combat.Melee;

namespace Zombera.Logic.MeleeSkill
{
    /// <summary>
    /// PLAN §1 class matrix and §1/§4/§5.1 weapon rows. Values are the documented table, not the
    /// runtime output.
    /// </summary>
    [TestFixture]
    public sealed class ClassWeaponTests
    {
        // ---------- MeleeClassProfile ----------

        [Test]
        public void Profile_BladeRowMatchesPlanTable()
        {
            AssertRow(MeleeClassProfiles.For(MeleeClass.Blade), MeleeClass.Blade,
                reach: 1.70f, lightSwing: 0.367f, heavySwing: 0.733f, lightStamina: 6f, heavyStamina: 14f,
                hitOne: 0.55f, hitHundred: 0.88f, grazeOne: 0.25f, grazeHundred: 0.07f, grazeFraction: 0.50f,
                lightDamage: 18f, heavyDamage: 27f, lightKnockback: 0.06f, heavyKnockback: 0.12f,
                baseStagger: 0.05f, staggerMultiplier: 1.0f, wearHit: 1f, wearBlock: 2f);
        }

        [Test]
        public void Profile_BluntRowMatchesPlanTable()
        {
            AssertRow(MeleeClassProfiles.For(MeleeClass.Blunt), MeleeClass.Blunt,
                reach: 1.60f, lightSwing: 0.733f, heavySwing: 2.333f, lightStamina: 12f, heavyStamina: 22f,
                hitOne: 0.50f, hitHundred: 0.85f, grazeOne: 0.22f, grazeHundred: 0.08f, grazeFraction: 0.35f,
                lightDamage: 24f, heavyDamage: 36f, lightKnockback: 0.10f, heavyKnockback: 0.20f,
                baseStagger: 0.15f, staggerMultiplier: 1.4f, wearHit: 2f, wearBlock: 4f);
        }

        [Test]
        public void Profile_ImprovisedRowMatchesPlanTable()
        {
            AssertRow(MeleeClassProfiles.For(MeleeClass.Improvised), MeleeClass.Improvised,
                reach: 1.55f, lightSwing: 0.433f, heavySwing: 0.733f, lightStamina: 4f, heavyStamina: 9f,
                hitOne: 0.48f, hitHundred: 0.82f, grazeOne: 0.20f, grazeHundred: 0.08f, grazeFraction: 0.30f,
                lightDamage: 14f, heavyDamage: 21f, lightKnockback: 0.05f, heavyKnockback: 0.10f,
                baseStagger: 0.03f, staggerMultiplier: 0.8f, wearHit: 1f, wearBlock: 1f);
        }

        [Test]
        public void Profile_UnarmedRowMatchesPlanTable()
        {
            AssertRow(MeleeClassProfiles.For(MeleeClass.Unarmed), MeleeClass.Unarmed,
                reach: 1.35f, lightSwing: 0.467f, heavySwing: 2.267f, lightStamina: 3f, heavyStamina: 7f,
                hitOne: 0.60f, hitHundred: 0.90f, grazeOne: 0.25f, grazeHundred: 0.05f, grazeFraction: 0.25f,
                lightDamage: 8f, heavyDamage: 12f, lightKnockback: 0.03f, heavyKnockback: 0.06f,
                baseStagger: 0.02f, staggerMultiplier: 0.9f, wearHit: 0f, wearBlock: 0f);
        }

        [TestCase(MeleeClass.Blade, 0.33f, -0.18f)]
        [TestCase(MeleeClass.Blunt, 0.35f, -0.14f)]
        [TestCase(MeleeClass.Improvised, 0.34f, -0.12f)]
        [TestCase(MeleeClass.Unarmed, 0.30f, -0.20f)]
        public void Profile_ChanceDeltasMatchThePlanEndpoints(MeleeClass meleeClass, float hitDelta, float grazeDelta)
        {
            var profile = MeleeClassProfiles.For(meleeClass);
            Approx.Equal(hitDelta, profile.HitChancePerSkill);
            Approx.Equal(grazeDelta, profile.GrazeChancePerSkill);
        }

        [Test]
        public void Profile_EndpointsFeedTheAccuracyModelUnchanged()
        {
            foreach (MeleeClass meleeClass in new[]
                     { MeleeClass.Blade, MeleeClass.Blunt, MeleeClass.Improvised, MeleeClass.Unarmed })
            {
                var profile = MeleeClassProfiles.For(meleeClass);
                var one = MeleeAccuracyModel.Compute(profile, 1f, 1f, 1f);
                var hundred = MeleeAccuracyModel.Compute(profile, 100f, 1f, 1f);

                Approx.Equal(profile.HitChanceAtMeleeOne, one.Hit);
                Approx.Equal(profile.GrazeChanceAtMeleeOne, one.Graze);
                Approx.Equal(profile.HitChanceAtMeleeHundred, hundred.Hit);
                Approx.Equal(profile.GrazeChanceAtMeleeHundred, hundred.Graze);
                Approx.Equal(1f, one.Hit + one.Graze + one.Miss);
                Approx.Equal(1f, hundred.Hit + hundred.Graze + hundred.Miss);
            }
        }

        [Test]
        public void Profile_ForReturnsTheRequestedClassAndAllRowsAreInRange()
        {
            foreach (MeleeClass meleeClass in new[]
                     { MeleeClass.Blade, MeleeClass.Blunt, MeleeClass.Improvised, MeleeClass.Unarmed })
            {
                var profile = MeleeClassProfiles.For(meleeClass);
                var because = meleeClass.ToString();

                Assert.That(profile.Class, Is.EqualTo(meleeClass), because);
                Assert.That(profile.ReachMeters, Is.GreaterThan(0f), because);
                Assert.That(profile.LightSwingSeconds, Is.GreaterThan(0f), because);
                Assert.That(profile.HeavySwingSeconds, Is.GreaterThan(0f), because);
                Assert.That(profile.LightStaminaCost, Is.GreaterThan(0f), because);
                Assert.That(profile.HeavyStaminaCost, Is.GreaterThan(0f), because);
                Assert.That(profile.HitChanceAtMeleeOne, Is.InRange(0f, 1f), because);
                Assert.That(profile.HitChanceAtMeleeHundred, Is.InRange(0f, 1f), because);
                Assert.That(profile.GrazeChanceAtMeleeOne, Is.InRange(0f, 1f), because);
                Assert.That(profile.GrazeChanceAtMeleeHundred, Is.InRange(0f, 1f), because);
                Assert.That(profile.GrazeDamageFraction, Is.InRange(0f, 1f), because);
                Assert.That(profile.LightDamage, Is.GreaterThan(0f), because);
                Assert.That(profile.HeavyDamage, Is.GreaterThan(profile.LightDamage), because);
                Assert.That(profile.LightKnockbackMeters, Is.GreaterThan(0f), because);
                Assert.That(profile.HeavyKnockbackMeters, Is.GreaterThanOrEqualTo(profile.LightKnockbackMeters), because);
                Assert.That(profile.BaseStaggerChance, Is.InRange(0f, 1f), because);
                Assert.That(profile.StaggerDurationMultiplier, Is.GreaterThan(0f), because);
                Assert.That(profile.WearPerHit, Is.GreaterThanOrEqualTo(0f), because);
                Assert.That(profile.WearPerBlock, Is.GreaterThanOrEqualTo(0f), because);
            }
        }

        // ---------- MeleeWeaponDefaults ----------

        [Test]
        public void Weapons_AllHasTheFiveLiveRowsWithDistinctIds()
        {
            var rows = MeleeWeaponDefaults.All;

            Assert.That(rows.Length, Is.EqualTo(5));
            for (var i = 0; i < rows.Length; i++)
            {
                Assert.That(rows[i].ItemId, Is.Not.Null.And.Not.Empty);
                Assert.That(rows[i].ItemPath, Does.EndWith(".asset"));
                Assert.That(rows[i].WeaponDataPath, Does.EndWith("_WeaponData.asset"));
                for (var j = i + 1; j < rows.Length; j++)
                {
                    Assert.That(rows[j].ItemId, Is.Not.EqualTo(rows[i].ItemId));
                }
            }
        }

        [Test]
        public void Weapons_DocumentedRequirementsHandednessAndReachMatchPlan()
        {
            var katana = MeleeWeaponDefaults.For("weapon_katana");
            Assert.That(katana.RequiredStrength, Is.EqualTo(10));
            Assert.That(katana.TwoHanded, Is.False);
            Assert.That(katana.HoldStyle, Is.EqualTo(MeleeHoldStyle.Melee1H));
            Approx.Equal(1.70f, katana.ReachMeters);

            var fireAxe = MeleeWeaponDefaults.For("weapon_fire_axe");
            Assert.That(fireAxe.RequiredStrength, Is.EqualTo(15));
            Assert.That(fireAxe.TwoHanded, Is.False);

            var sledge = MeleeWeaponDefaults.For("weapon_sledgehammer");
            Assert.That(sledge.RequiredStrength, Is.EqualTo(40));
            Assert.That(sledge.TwoHanded, Is.True);
            Assert.That(sledge.HoldStyle, Is.EqualTo(MeleeHoldStyle.Melee2H));
            Approx.Equal(1.60f, sledge.ReachMeters);

            var poolCue = MeleeWeaponDefaults.For("weapon_pool_cue");
            Assert.That(poolCue.RequiredStrength, Is.EqualTo(10));
            Assert.That(poolCue.TwoHanded, Is.False);
        }

        [Test]
        public void Weapons_ClassAndTakedownMappingMatchPlan()
        {
            Assert.That(MeleeWeaponDefaults.For("weapon_katana").Class, Is.EqualTo(MeleeClass.Blade));
            Assert.That(MeleeWeaponDefaults.For("weapon_fire_axe").Class, Is.EqualTo(MeleeClass.Blade));
            Assert.That(MeleeWeaponDefaults.For("weapon_sledgehammer").Class, Is.EqualTo(MeleeClass.Blunt));
            Assert.That(MeleeWeaponDefaults.For("weapon_fryingpan").Class, Is.EqualTo(MeleeClass.Improvised));
            Assert.That(MeleeWeaponDefaults.For("weapon_pool_cue").Class, Is.EqualTo(MeleeClass.Improvised));

            // §5.1: every row's takedown must agree with its class mapping.
            foreach (var weapon in MeleeWeaponDefaults.All)
            {
                Assert.That(weapon.Takedown, Is.EqualTo(MeleeTakedownModel.For(weapon.Class)), weapon.ItemId);
            }

            Assert.That(MeleeWeaponDefaults.For("weapon_katana").Takedown, Is.EqualTo(TakedownKind.Assassinate));
            Assert.That(MeleeWeaponDefaults.For("weapon_fire_axe").Takedown, Is.EqualTo(TakedownKind.Assassinate));
            Assert.That(MeleeWeaponDefaults.For("weapon_sledgehammer").Takedown, Is.EqualTo(TakedownKind.Knockout));
            Assert.That(MeleeWeaponDefaults.For("weapon_fryingpan").Takedown, Is.EqualTo(TakedownKind.None));
            Assert.That(MeleeWeaponDefaults.For("weapon_pool_cue").Takedown, Is.EqualTo(TakedownKind.None));
        }

        [Test]
        public void Weapons_SheathSlotsAndAppendOnlyStylesMatchPlan()
        {
            Assert.That(MeleeWeaponDefaults.For("weapon_katana").SheathSlot, Is.EqualTo(4));
            Assert.That(MeleeWeaponDefaults.For("weapon_fire_axe").SheathSlot, Is.EqualTo(2));
            Assert.That(MeleeWeaponDefaults.For("weapon_sledgehammer").SheathSlot, Is.EqualTo(2));
            Assert.That(MeleeWeaponDefaults.For("weapon_fryingpan").SheathSlot, Is.EqualTo(3));
            Assert.That(MeleeWeaponDefaults.For("weapon_pool_cue").SheathSlot, Is.EqualTo(3));

            Assert.That(MeleeWeaponDefaults.SwordSlashStyle, Is.EqualTo(8));
            Assert.That(MeleeWeaponDefaults.SwordHeavyAStyle, Is.EqualTo(14));
            Assert.That(MeleeWeaponDefaults.BluntLightStyle, Is.EqualTo(16));
            Assert.That(MeleeWeaponDefaults.BluntHeavyStyle, Is.EqualTo(17));
            Assert.That(MeleeWeaponDefaults.ImprovisedLightStyle, Is.EqualTo(18));
            Assert.That(MeleeWeaponDefaults.ImprovisedHeavyStyle, Is.EqualTo(19));

            Assert.That(MeleeWeaponDefaults.For("weapon_katana").LightStyle, Is.EqualTo(8));
            Assert.That(MeleeWeaponDefaults.For("weapon_katana").HeavyStyle, Is.EqualTo(14));
            Assert.That(MeleeWeaponDefaults.For("weapon_sledgehammer").LightStyle, Is.EqualTo(16));
            Assert.That(MeleeWeaponDefaults.For("weapon_sledgehammer").HeavyStyle, Is.EqualTo(17));
            Assert.That(MeleeWeaponDefaults.For("weapon_fryingpan").LightStyle, Is.EqualTo(18));
            Assert.That(MeleeWeaponDefaults.For("weapon_fryingpan").HeavyStyle, Is.EqualTo(19));
        }

        [Test]
        public void Weapons_ForReturnsTheRowOrTheDefaultValue()
        {
            Assert.That(MeleeWeaponDefaults.For("weapon_katana").ItemId, Is.EqualTo("weapon_katana"));
            Assert.That(MeleeWeaponDefaults.For("weapon_sledgehammer").ItemId, Is.EqualTo("weapon_sledgehammer"));
            Assert.That(MeleeWeaponDefaults.For("no_such_weapon").ItemId, Is.Null);
            Assert.That(MeleeWeaponDefaults.For(null).ItemId, Is.Null);
        }

        [Test]
        public void Weapons_WeightIsInferredAndPositiveForEveryRow()
        {
            foreach (var weapon in MeleeWeaponDefaults.All)
            {
                Assert.That(weapon.WeightInferred, Is.True, weapon.ItemId);
                Assert.That(weapon.WeightKg, Is.GreaterThan(0f), weapon.ItemId);
                Assert.That(weapon.ReachMeters, Is.GreaterThan(0f), weapon.ItemId);
            }
        }

        private static void AssertRow(
            MeleeClassProfile profile,
            MeleeClass expectedClass,
            float reach,
            float lightSwing,
            float heavySwing,
            float lightStamina,
            float heavyStamina,
            float hitOne,
            float hitHundred,
            float grazeOne,
            float grazeHundred,
            float grazeFraction,
            float lightDamage,
            float heavyDamage,
            float lightKnockback,
            float heavyKnockback,
            float baseStagger,
            float staggerMultiplier,
            float wearHit,
            float wearBlock)
        {
            var because = expectedClass.ToString();
            Assert.That(profile.Class, Is.EqualTo(expectedClass), because);
            Approx.Equal(reach, profile.ReachMeters, because);
            Approx.Equal(lightSwing, profile.LightSwingSeconds, because);
            Approx.Equal(heavySwing, profile.HeavySwingSeconds, because);
            Approx.Equal(lightStamina, profile.LightStaminaCost, because);
            Approx.Equal(heavyStamina, profile.HeavyStaminaCost, because);
            Approx.Equal(hitOne, profile.HitChanceAtMeleeOne, because);
            Approx.Equal(hitHundred, profile.HitChanceAtMeleeHundred, because);
            Approx.Equal(grazeOne, profile.GrazeChanceAtMeleeOne, because);
            Approx.Equal(grazeHundred, profile.GrazeChanceAtMeleeHundred, because);
            Approx.Equal(grazeFraction, profile.GrazeDamageFraction, because);
            Approx.Equal(lightDamage, profile.LightDamage, because);
            Approx.Equal(heavyDamage, profile.HeavyDamage, because);
            Approx.Equal(lightKnockback, profile.LightKnockbackMeters, because);
            Approx.Equal(heavyKnockback, profile.HeavyKnockbackMeters, because);
            Approx.Equal(baseStagger, profile.BaseStaggerChance, because);
            Approx.Equal(staggerMultiplier, profile.StaggerDurationMultiplier, because);
            Approx.Equal(wearHit, profile.WearPerHit, because);
            Approx.Equal(wearBlock, profile.WearPerBlock, because);
        }
    }
}
