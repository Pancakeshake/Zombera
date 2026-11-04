using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Zombera.Combat;
using Zombera.Combat.Melee;

namespace Zombera.OfflineMelee.P1.Tests
{
    [TestFixture]
    public sealed class CatalogDataTests
    {
        private static readonly string[] AppendedStyles =
        {
            "SwordHeavyA", "SwordHeavyB", "BluntLight", "BluntHeavy", "ImprovisedLight", "ImprovisedHeavy"
        };

        private static List<CatalogRow> _rows;
        private static string _playerController;
        private static string _zombieController;
        private static Dictionary<string, int> _styles;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _rows = CatalogParser.Parse();
            _playerController = File.ReadAllText(LiveData.ControllerPath);
            _zombieController = File.ReadAllText(LiveData.ZombieControllerPath);
            _styles = LiveData.ParseStyles();
        }

        [Test]
        public void ParsesEveryCatalogRow()
        {
            Assert.That(_rows.Count, Is.EqualTo(19), "13 pre-P1 rows + 6 melee rows");
            Assert.That(_rows.Select(r => r.StyleName).Distinct().Count(), Is.EqualTo(19));
            Assert.That(_rows.Select(r => r.StyleValue).Distinct().Count(), Is.EqualTo(19));
        }

        [Test]
        public void EveryRowHasStrictlyIncreasingFractionsInUnitInterval()
        {
            foreach (var row in _rows)
            {
                Assert.That(row.HitFractions, Is.Not.Null.And.Not.Empty, row.StyleName + " has no hit fractions");
                var previous = 0f;
                foreach (var fraction in row.HitFractions)
                {
                    Assert.That(fraction, Is.GreaterThan(0f).And.LessThan(1f),
                        row.StyleName + " fraction " + fraction);
                    Assert.That(fraction, Is.GreaterThan(previous),
                        row.StyleName + " fractions must be strictly increasing");
                    previous = fraction;
                }
            }

            var combo = _rows.Single(r => r.StyleName == "Combo");
            Assert.That(combo.HitFractions.Length, Is.EqualTo(3), "Combo is the only 3-hit row");
            Assert.That(combo.HitFractions, Is.EqualTo(new[] { 0.1324f, 0.3824f, 0.6618f }));
        }

        [Test]
        public void EveryRowClipLengthMatchesItsAnimationClip()
        {
            foreach (var row in _rows)
            {
                Assert.That(File.Exists(LiveData.AnimPath(row.ClipPath)), Is.True,
                    row.StyleName + " clip missing: " + row.ClipPath);
                Assert.That(File.Exists(LiveData.AnimMetaPath(row.ClipPath)), Is.True,
                    row.StyleName + " clip .meta missing: " + row.ClipPath + ".meta");

                var length = LiveData.ClipLengthSeconds(row.ClipPath);
                Assert.That(length, Is.EqualTo((double)row.ClipSeconds).Within(0.001),
                    row.StyleName + " clip length " + length + " != row " + row.ClipSeconds);
            }
        }

        [Test]
        public void EveryStateThatShouldExistDoes()
        {
            var flagged = _rows.Where(r => r.RequiresNewState).ToList();
            TestContext.Progress.WriteLine("RequiresNewState rows: " +
                                           string.Join(", ", flagged.Select(r => r.StyleName + "->" + r.StateName)));

            foreach (var row in _rows)
            {
                // Zombie styles live on the zombie controller (known pre-P1 quirk: the player controller
                // still carries a stale "Attack" state whose motion is Armature_Punch_Jab).
                var controller = row.StyleName.StartsWith("Zombie", StringComparison.Ordinal)
                    ? _zombieController
                    : _playerController;
                var exists = LiveData.TryGetStateClipGuid(controller, row.StateName, out var motionGuid);
                if (row.RequiresNewState)
                {
                    TestContext.Progress.WriteLine("[flag] " + row.StyleName + " state " + row.StateName +
                                                   " exists=" + exists);
                    continue;
                }

                Assert.That(exists, Is.True,
                    row.StyleName + ": Animator state '" + row.StateName + "' does not exist");
                Assert.That(motionGuid, Is.EqualTo(LiveData.ClipGuid(row.ClipPath)),
                    row.StyleName + ": state motion GUID is not the row's clip");
            }
        }

        [Test]
        public void AppendedStyleIntsAreUniqueAndAfterEveryOldValue()
        {
            var values = _styles.Values.ToList();
            Assert.That(values.Distinct().Count(), Is.EqualTo(values.Count), "duplicate persisted style int");

            var oldMax = _styles.Where(pair => !AppendedStyles.Contains(pair.Key)).Max(pair => pair.Value);
            Assert.That(oldMax, Is.EqualTo(13), "LIVE's highest pre-P1 value is 13 (ZombieScratch)");

            for (var i = 0; i < AppendedStyles.Length; i++)
            {
                Assert.That(_styles.ContainsKey(AppendedStyles[i]), Is.True, AppendedStyles[i] + " not appended");
                Assert.That(_styles[AppendedStyles[i]], Is.EqualTo(14 + i), AppendedStyles[i] + " has the wrong int");
                Assert.That(_styles[AppendedStyles[i]], Is.GreaterThan(oldMax));
            }

            var shimValues = Enum.GetValues(typeof(CombatAttackStyle)).Cast<CombatAttackStyle>()
                .Select(value => (int)value).OrderBy(value => value);
            Assert.That(shimValues, Is.EqualTo(values.OrderBy(value => value)),
                "test shim drifted from the persisted CombatAttackStyle values");
        }

        [Test]
        public void EveryMeleeClassRowIsPresentAndMapsToItsClass()
        {
            var expected = new Dictionary<string, string>
            {
                { "SwordHeavyA", "Blade" }, { "SwordHeavyB", "Blade" },
                { "BluntLight", "Blunt" }, { "BluntHeavy", "Blunt" },
                { "ImprovisedLight", "Improvised" }, { "ImprovisedHeavy", "Improvised" }
            };

            foreach (var pair in expected)
            {
                var row = _rows.SingleOrDefault(r => r.StyleName == pair.Key);
                Assert.That(row, Is.Not.Null, pair.Key + " row missing");
                Assert.That(row.MeleeClassName, Is.EqualTo(pair.Value), pair.Key + " class");
                Assert.That(row.StaminaCost, Is.GreaterThan(0f), pair.Key + " stamina");
            }

            var bluntHeavy = _rows.Single(r => r.StyleName == "BluntHeavy");
            Assert.That(bluntHeavy.RequiresNewState, Is.True);
            Assert.That(bluntHeavy.StateName, Is.EqualTo("Attack_Sword_HeavyD"));
            Assert.That(bluntHeavy.ClipPath, Does.EndWith("Sword_Heavy_D.anim"));
        }

        [Test]
        public void EveryWeaponDefaultMapsToAnExistingLiveAssetAndStyle()
        {
            Assert.That(MeleeWeaponDefaults.All.Length, Is.EqualTo(5));

            var styleNamesByValue = _styles.ToDictionary(pair => pair.Value, pair => pair.Key);
            foreach (var weapon in MeleeWeaponDefaults.All)
            {
                var itemPath = Path.Combine(LiveData.LiveRoot, weapon.ItemPath);
                var weaponDataPath = Path.Combine(LiveData.LiveRoot, weapon.WeaponDataPath);
                Assert.That(File.Exists(itemPath), Is.True, weapon.ItemId + " item asset missing: " + itemPath);
                Assert.That(File.Exists(weaponDataPath), Is.True,
                    weapon.ItemId + " WeaponData asset missing: " + weaponDataPath);
                Assert.That(File.ReadAllText(itemPath), Does.Contain("itemId: " + weapon.ItemId));
                Assert.That(File.ReadAllText(weaponDataPath), Does.Contain("weaponId: " + weapon.ItemId + "_default"),
                    weapon.ItemId + " WeaponData weaponId mismatch");

                Assert.That(styleNamesByValue.ContainsKey(weapon.LightStyle), Is.True,
                    weapon.ItemId + " light style " + weapon.LightStyle + " has no catalog row");
                Assert.That(styleNamesByValue.ContainsKey(weapon.HeavyStyle), Is.True,
                    weapon.ItemId + " heavy style " + weapon.HeavyStyle + " has no catalog row");
                Assert.That(_rows.Any(r => r.StyleValue == weapon.LightStyle), Is.True);
                Assert.That(_rows.Any(r => r.StyleValue == weapon.HeavyStyle), Is.True);
                Assert.That(weapon.WeightInferred, Is.True, weapon.ItemId + " weight must be flagged inferred");
            }
        }

        [Test]
        public void WeaponDefaultClassesRequirementsAndHoldStylesMatchPlan()
        {
            var katana = MeleeWeaponDefaults.For("weapon_katana");
            Assert.That(katana.Class, Is.EqualTo(MeleeClass.Blade));
            Assert.That(katana.RequiredStrength, Is.EqualTo(10));
            Assert.That(katana.Takedown, Is.EqualTo(TakedownKind.Assassinate));
            Assert.That(katana.HoldStyle, Is.EqualTo(MeleeHoldStyle.Melee1H));
            Assert.That(katana.SheathSlot, Is.EqualTo(4), "LIVE Katana.asset sheathedSlot: 4 (Hip_L)");

            var axe = MeleeWeaponDefaults.For("weapon_fire_axe");
            Assert.That(axe.Class, Is.EqualTo(MeleeClass.Blade));
            Assert.That(axe.RequiredStrength, Is.EqualTo(15));
            Assert.That(axe.Takedown, Is.EqualTo(TakedownKind.Assassinate));

            var sledge = MeleeWeaponDefaults.For("weapon_sledgehammer");
            Assert.That(sledge.Class, Is.EqualTo(MeleeClass.Blunt));
            Assert.That(sledge.TwoHanded, Is.True);
            Assert.That(sledge.HoldStyle, Is.EqualTo(MeleeHoldStyle.Melee2H));
            Assert.That(sledge.RequiredStrength, Is.EqualTo(40));
            Assert.That(sledge.Takedown, Is.EqualTo(TakedownKind.Knockout));

            Assert.That(MeleeWeaponDefaults.For("weapon_pool_cue").RequiredStrength, Is.EqualTo(10));
            foreach (var id in new[] { "weapon_fryingpan", "weapon_pool_cue" })
            {
                var pan = MeleeWeaponDefaults.For(id);
                Assert.That(pan.Class, Is.EqualTo(MeleeClass.Improvised));
                Assert.That(pan.Takedown, Is.EqualTo(TakedownKind.None));
            }

            foreach (var weapon in MeleeWeaponDefaults.All)
            {
                var profile = MeleeClassProfiles.For(weapon.Class);
                Assert.That(weapon.ReachMeters, Is.EqualTo(profile.ReachMeters).Within(0.0001),
                    weapon.ItemId + " reach should match its class row");
            }
        }

        [Test]
        public void EveryRowCarriesClassStaminaAndPositiveLength()
        {
            foreach (var row in _rows)
            {
                Assert.That(row.ClipSeconds, Is.GreaterThan(0f), row.StyleName);
                Assert.That(row.MeleeClassName, Is.Not.Null.And.Not.Empty, row.StyleName + " class");
                Assert.That(row.StaminaCost, Is.GreaterThanOrEqualTo(0f));
            }
        }
    }
}
