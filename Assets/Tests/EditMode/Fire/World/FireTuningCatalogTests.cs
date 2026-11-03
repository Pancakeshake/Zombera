// Scope: EditMode tests for the fire tuning catalog keys and override registration.
using NUnit.Framework;
using Zombera.Fire;

namespace Zombera.Tests.Fire
{
    [TestFixture]
    public sealed class FireTuningCatalogTests
    {
        [Test]
        public void BuiltInKeysResolveToTheirPresets()
        {
            Assert.IsTrue(FireTuningCatalog.TryGet(FireTuningCatalog.CampfireKey, out var campfire));
            Assert.IsTrue(FireTuningCatalog.TryGet(FireTuningCatalog.FireplaceKey, out var fireplace));
            Assert.IsTrue(FireTuningCatalog.TryGet(FireTuningCatalog.MolotovKey, out var molotov));
            Assert.IsTrue(FireTuningCatalog.TryGet(FireTuningCatalog.WreckBigKey, out var wreck));
            Assert.IsTrue(FireTuningCatalog.TryGet(FireTuningCatalog.BarrelMediumKey, out var barrel));

            Assert.That(campfire.Tier, Is.EqualTo(FireTier.Small));
            Assert.That(fireplace.Tier, Is.EqualTo(FireTier.Medium));
            Assert.That(molotov.Tier, Is.EqualTo(FireTier.Floor));
            Assert.That(wreck.Tier, Is.EqualTo(FireTier.Big));
            Assert.That(barrel.Tier, Is.EqualTo(FireTier.Medium));
        }

        [Test]
        public void UnknownKeyIsRefused()
        {
            Assert.IsFalse(FireTuningCatalog.TryGet("no_such_fire", out var tuning));
            Assert.IsNull(tuning);
        }

        [Test]
        public void RegisterOverridesAKey()
        {
            var overrideTuning = new FireTuning
            {
                Tier = FireTier.Big,
                Permanent = true,
                DamagePerSecond = 1f,
            };

            FireTuningCatalog.Register("tests_fire_override", overrideTuning);

            Assert.IsTrue(FireTuningCatalog.TryGet("tests_fire_override", out var resolved));
            Assert.AreSame(overrideTuning, resolved);
            Assert.That(resolved.DamagePerSecond, Is.EqualTo(1f).Within(0.0001f));
        }
    }
}
