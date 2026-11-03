// Randomized invariant sweep: only the three allowed death routes.
using NUnit.Framework;
using Zombera.Health;

namespace Zombera.Tests.Health
{
    public class RandomizedDeathRouteTests
    {
        [Test]
        public void RandomHitsAndTicks_OnlyUseTheThreeDeathRoutes()
        {
            int criticalDeaths = 0;
            int damageWhileOutDeaths = 0;
            int bleedOutDeaths = 0;

            for (uint i = 0u; i < 10000u; i++)
            {
                uint rng = i * 747796405u + 2891336453u;
                float con = (i % 101u) / 100f;
                var s = new VitalsState(100f, con);
                int hits = 1 + (int)(i % 6u);

                for (int h = 0; h < hits && !s.IsDead; h++)
                {
                    WoundKind kind = (WoundKind)((i + (uint)h * 3u) % 12u);
                    int partValue = (int)((i / 7u + (uint)h * 5u) % 8u);
                    BodyPart part = partValue >= 6 ? BodyPart.None : (BodyPart)partValue;
                    CombatIntent intent = (CombatIntent)((i + (uint)h) % 3u);
                    float damage = 1f + ((i * 13u + (uint)h * 29u) % 120u) * 2f;
                    float skill = (i % 101u) / 100f;
                    float bleedMultiplier = (i + (uint)h) % 11u == 0u ? 8f : 1f;
                    bool forceCrit = i % 37u == 0u;

                    var hit = new HitInput
                    {
                        Damage = damage,
                        Kind = kind,
                        Part = part,
                        Style = (HitStyle)((i + (uint)h) % 8u),
                        AttackerSkill01 = skill,
                        Intent = intent,
                        BleedMultiplier = bleedMultiplier,
                        ForceCrit = forceCrit
                    };

                    bool wasOut = s.IsOut;
                    HitOutcome outcome = HealthRules.ResolveHit(s, hit, ref rng);
                    if (outcome.Died)
                    {
                        Assert.IsTrue(outcome.DeathCause == DeathCause.Critical
                            || outcome.DeathCause == DeathCause.DamageWhileOut
                            || outcome.DeathCause == DeathCause.BleedOut);
                        if (outcome.DeathCause == DeathCause.Critical)
                        {
                            Assert.IsTrue(outcome.CritRolled);
                            Assert.IsTrue(!wasOut);
                            Assert.IsTrue(intent != CombatIntent.Subdue);
                            Assert.IsTrue(kind != WoundKind.Electric);
                            criticalDeaths++;
                        }
                        else if (outcome.DeathCause == DeathCause.DamageWhileOut)
                        {
                            damageWhileOutDeaths++;
                        }
                        else
                        {
                            bleedOutDeaths++;
                        }
                    }

                    if (intent == CombatIntent.Subdue || kind == WoundKind.Electric)
                        Assert.IsTrue(outcome.DeathCause != DeathCause.Critical);
                }

                int ticks = 30 + (int)(i % 170u);
                for (int t = 0; t < ticks && !s.IsDead; t++)
                {
                    TickOutcome tick = HealthRules.Tick(s, 0.5f, 0.05f);
                    if (!tick.Died) continue;
                    Assert.IsTrue(tick.DeathCause == DeathCause.BleedOut);
                    bleedOutDeaths++;
                }

                if (!s.IsDead) continue;
                Assert.IsTrue(s.DeathCause == DeathCause.Critical
                    || s.DeathCause == DeathCause.DamageWhileOut
                    || s.DeathCause == DeathCause.BleedOut);
            }

            Assert.IsTrue(criticalDeaths > 0);
            Assert.IsTrue(damageWhileOutDeaths > 0);
            Assert.IsTrue(bleedOutDeaths > 0);
        }
    }
}
