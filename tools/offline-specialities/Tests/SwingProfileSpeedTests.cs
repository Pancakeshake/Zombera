// WithSpeed: the clock and the clip scale by the same number, so contact frames stay put.
using NUnit.Framework;
using Zombera.Combat;

namespace Zombera.Specialities.Tests
{
    public sealed class SwingProfileSpeedTests
    {
        private const float Multiplier = 1.1f;
        private const float Tolerance = 1e-6f;

        private sealed class SwingRow
        {
            public readonly string Name;
            public readonly float Seconds;
            public readonly CombatAttackStyle Style;
            public readonly float[] Fractions;

            public SwingRow(string name, float seconds, CombatAttackStyle style, params float[] fractions)
            {
                Name = name;
                Seconds = seconds;
                Style = style;
                Fractions = fractions;
            }

            public CombatSwingProfile Build()
            {
                return Fractions.Length == 1
                    ? new CombatSwingProfile(Seconds, Fractions[0], Style)
                    : new CombatSwingProfile(Seconds, Style, Fractions);
            }
        }

        private static readonly SwingRow[] Rows =
        {
            new("Jab", 0.867f, CombatAttackStyle.Jab, 0.2692f),
            new("Cross", 1.000f, CombatAttackStyle.Cross, 0.4000f),
            new("Hook", 0.467f, CombatAttackStyle.Hook, 0.5714f),
            new("Uppercut", 1.067f, CombatAttackStyle.Uppercut, 0.2813f),
            new("Knee", 0.867f, CombatAttackStyle.Knee, 0.3462f),
            new("LowKick", 1.100f, CombatAttackStyle.LowKick, 0.2727f),
            new("Combo", 2.267f, CombatAttackStyle.Combo, 0.1324f, 0.3824f, 0.6618f),
            new("SwordSlash", 0.367f, CombatAttackStyle.SwordSlash, 0.7273f),
            new("SwordLightB", 0.433f, CombatAttackStyle.SwordLightB, 0.6154f),
            new("SwordLightC", 0.867f, CombatAttackStyle.SwordLightC, 0.5385f),
            new("SwordLightD", 1.667f, CombatAttackStyle.SwordLightD, 0.4500f),
            new("ZombieBite", 1.500f, CombatAttackStyle.ZombieBite, 0.4500f),
            new("ZombieScratch", 1.800f, CombatAttackStyle.ZombieScratch, 0.4500f),
            new("SwordHeavyA", 0.73333335f, CombatAttackStyle.SwordHeavyA, 0.4500f),
            new("SwordHeavyB", 0.5f, CombatAttackStyle.SwordHeavyB, 0.4500f),
            new("BluntLight", 0.73333335f, CombatAttackStyle.BluntLight, 0.4500f),
            new("BluntHeavy", 2.3333335f, CombatAttackStyle.BluntHeavy, 0.4500f),
            new("ImprovisedLight", 0.367f, CombatAttackStyle.ImprovisedLight, 0.7273f),
            new("ImprovisedHeavy", 0.433f, CombatAttackStyle.ImprovisedHeavy, 0.6154f)
        };

        [Test]
        public void WithSpeed_OneOrZeroOrNegative_LeavesEveryFieldExactlyEqual()
        {
            foreach (var row in Rows)
            {
                var profile = row.Build();
                AssertSameProfile(profile, profile.WithSpeed(1f), row.Name + " x1");
                AssertSameProfile(profile, profile.WithSpeed(0f), row.Name + " x0");
                AssertSameProfile(profile, profile.WithSpeed(-2f), row.Name + " x-2");
            }
        }

        [Test]
        public void WithSpeed_OnePointOne_ScalesClockAndKeepsTheContactFraction()
        {
            foreach (var row in Rows)
            {
                var profile = row.Build();
                var scaled = profile.WithSpeed(Multiplier);

                Assert.That(scaled.SwingSeconds, Is.EqualTo(profile.SwingSeconds / Multiplier).Within(Tolerance),
                    row.Name + " SwingSeconds");
                Assert.That(scaled.Speed, Is.EqualTo(Multiplier), row.Name + " Speed");
                Assert.That(scaled.Style, Is.EqualTo(profile.Style), row.Name + " Style");
                Assert.That(scaled.HitCount, Is.EqualTo(profile.HitCount), row.Name + " HitCount");

                for (var i = 0; i < profile.HitCount; i++)
                {
                    Assert.That(scaled.HitAtSecondsFor(i),
                        Is.EqualTo(profile.HitAtSecondsFor(i) / Multiplier).Within(Tolerance),
                        row.Name + " hit " + i + " seconds");
                    Assert.That(scaled.HitFractionAt(i), Is.EqualTo(profile.HitFractionAt(i)),
                        row.Name + " hit " + i + " fraction");

                    // The contact frame property: hit time over swing time must not move.
                    Assert.That(scaled.HitAtSecondsFor(i) / scaled.SwingSeconds,
                        Is.EqualTo(profile.HitAtSecondsFor(i) / profile.SwingSeconds).Within(Tolerance),
                        row.Name + " hit " + i + " fraction after scaling");
                }
            }
        }

        [Test]
        public void UnsetProfile_ReadsSpeedOne()
        {
            Assert.That(new CombatSwingProfile(1f, 0.45f, CombatAttackStyle.Jab).Speed, Is.EqualTo(1f),
                "single-hit constructor");
            Assert.That(new CombatSwingProfile(1f, CombatAttackStyle.Combo, new[] { 0.1f, 0.5f }).Speed,
                Is.EqualTo(1f), "ordered-hit constructor");
            Assert.That(default(CombatSwingProfile).Speed, Is.EqualTo(1f), "default struct");
        }

        private static void AssertSameProfile(CombatSwingProfile expected, CombatSwingProfile actual, string where)
        {
            Assert.That(actual.SwingSeconds, Is.EqualTo(expected.SwingSeconds), where + " SwingSeconds");
            Assert.That(actual.HitFraction, Is.EqualTo(expected.HitFraction), where + " HitFraction");
            Assert.That(actual.Style, Is.EqualTo(expected.Style), where + " Style");
            Assert.That(actual.HitCount, Is.EqualTo(expected.HitCount), where + " HitCount");
            Assert.That(actual.Speed, Is.EqualTo(expected.Speed), where + " Speed");

            for (var i = 0; i < CombatSwingProfile.MaxHitCount; i++)
                Assert.That(actual.HitFractionAt(i), Is.EqualTo(expected.HitFractionAt(i)),
                    where + " fraction " + i);
        }
    }
}
