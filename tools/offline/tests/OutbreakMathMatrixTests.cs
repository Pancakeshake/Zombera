// Outbreak maths matrix required by the brief: days -1..60 x startDay 1..5 x rampDays {0, 0.5, 1, 4, 10, NaN}.
// Pure static rules only: the property getters resolve a scene clock (Object.FindFirstObjectByType) and
// Time.unscaledTime, both native-backed and unavailable outside the Unity editor.

using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Systems;

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class OutbreakMathMatrixTests
    {
        private static readonly int[] StartDays = { 1, 2, 3, 4, 5 };
        private static readonly float[] RampDays = { 0f, 0.5f, 1f, 4f, 10f, float.NaN };
        private const float DefaultRamp = 4f;

        private static float EffectiveRamp(float rampDays)
        {
            if (float.IsNaN(rampDays)) return DefaultRamp;
            return Math.Max(1f, rampDays);
        }

        [Test]
        public void Matrix_AllCombinations_RespectRules()
        {
            var failures = new List<string>();
            var checks = 0;

            foreach (var startDay in StartDays)
            {
                OutbreakGate.OutbreakStartDay = startDay;
                foreach (var ramp in RampDays)
                {
                    var effective = EffectiveRamp(ramp);
                    var previous = -1f;
                    for (var day = -1; day <= 60; day++)
                    {
                        var multiplier = OutbreakGate.ResolveSpawnRateMultiplier(day, startDay, ramp);
                        var phase = OutbreakGate.ResolvePhase(day, startDay, ramp);
                        checks++;

                        if (float.IsNaN(multiplier))
                            failures.Add($"NaN multiplier day={day} start={startDay} ramp={ramp}");
                        if (multiplier < 0f || multiplier > 1f)
                            failures.Add($"out of [0,1] day={day} start={startDay} ramp={ramp} m={multiplier}");
                        if (day < startDay && Math.Abs(multiplier) > 1e-6f)
                            failures.Add($"non-zero before start day={day} start={startDay} ramp={ramp} m={multiplier}");
                        if (day >= startDay + effective && Math.Abs(multiplier - 1f) > 1e-6f)
                            failures.Add($"not 1 after start+ramp day={day} start={startDay} ramp={ramp} m={multiplier}");
                        if (multiplier + 1e-6f < previous)
                            failures.Add($"non-monotonic day={day} start={startDay} ramp={ramp} m={multiplier} prev={previous}");

                        var expectedPhase = multiplier <= 0f
                            ? OutbreakPhase.Dormant
                            : multiplier < 0.5f
                                ? OutbreakPhase.Incipient
                                : multiplier < 1f
                                    ? OutbreakPhase.Escalating
                                    : OutbreakPhase.Saturated;
                        if (phase != expectedPhase)
                            failures.Add($"phase mismatch day={day} start={startDay} ramp={ramp} m={multiplier} phase={phase} expected={expectedPhase}");

                        if (OutbreakGate.AllowsSpawningOnDay(day) != (day >= Math.Max(1, startDay)))
                            failures.Add($"allows-spawning mismatch day={day} start={startDay}");

                        previous = multiplier;
                    }
                }
            }

            OutbreakGate.OutbreakStartDay = OutbreakGate.DefaultOutbreakStartDay;
            TestContext.Progress.WriteLine($"LEDGER outbreak-matrix checks={checks} failures={failures.Count}");
            if (failures.Count == 0) return;

            var shown = Math.Min(failures.Count, 20);
            Assert.Fail("Outbreak matrix failures (" + failures.Count + "):\n  " +
                        string.Join("\n  ", failures.GetRange(0, shown)));
        }

        [Test]
        public void RampDays_NaN_FallsBackToDefault()
        {
            Assert.AreEqual(0.5f, OutbreakGate.ResolveSpawnRateMultiplier(3, 2, float.NaN), 1e-6);
            Assert.AreEqual(OutbreakPhase.Saturated, OutbreakGate.ResolvePhase(10, 2, float.NaN));
        }

        [Test]
        public void StartDayBelowOne_IsClampedBySetter()
        {
            var saved = OutbreakGate.OutbreakStartDay;
            try
            {
                OutbreakGate.OutbreakStartDay = 0;
                Assert.AreEqual(1, OutbreakGate.OutbreakStartDay);
                Assert.IsTrue(OutbreakGate.AllowsSpawningOnDay(1));
            }
            finally
            {
                OutbreakGate.OutbreakStartDay = saved;
            }
        }
    }
}
