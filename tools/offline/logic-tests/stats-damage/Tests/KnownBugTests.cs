using NUnit.Framework;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.Logic.StatsDamage
{
    /// <summary>
    ///     Tests that document real, unfixed bugs. They fail today and are excluded from the mutation
    ///     gate (Run-Mutations.ps1 filters KnownBug out). Do not "fix" the assertions: they describe
    ///     the intended behaviour, quoted in BUGS.md.
    /// </summary>
    public sealed class KnownBugTests
    {
        [Test]
        [Category("KnownBug")]
        public void KnownBug_UnitDamagedEventAmount_IsThePostToughnessAmount()
        {
            CoreEventBus.Clear();
            var stats = UnitFactory.NewStatsWithHealth(out var health);
            stats.SetAttribute(UnitAttributeType.Constitution, 100); // 50% Toughness reduction

            health.TakeDamage(40f);

            UnitDamagedEvent published = null;
            for (var i = 0; i < CoreEventBus.Published.Count; i++)
            {
                if (CoreEventBus.Published[i] is UnitDamagedEvent damaged) published = damaged;
            }

            Assert.That(published, Is.Not.Null);
            Assert.That(published.CurrentHealth, Is.EqualTo(80f).Within(0.001f),
                "the event's health is already reduced by the 20 that landed");
            Assert.That(published.Amount, Is.EqualTo(20f).Within(0.001f),
                "the event's Amount must match the damage actually applied");
        }
    }
}
