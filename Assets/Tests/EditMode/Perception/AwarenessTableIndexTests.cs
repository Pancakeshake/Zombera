// Behaviour check for the AwarenessTable pair index (O6 perf): a seeded 300-observer layout with staggered
// turns, noise, observer removal and a target death must reach the same meters whether each observer's
// unseen pairs are walked through the observer chain or found by a full linear scan, and Find must agree
// with a linear scan throughout.
using NUnit.Framework;
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    [TestFixture]
    public sealed class AwarenessTableIndexTests
    {
        [Test]
        public void SeededLayoutMatchesLinearScan()
        {
            var linear = AwarenessIndexScenario.Run(decayViaChain: false);
            var chained = AwarenessIndexScenario.Run(decayViaChain: true);

            Assert.That(linear.Detections, Is.GreaterThan(0));
            Assert.That(linear.AuditFailures, Is.EqualTo(0));
            Assert.That(chained.AuditFailures, Is.EqualTo(0));
            Assert.That(chained.Detections, Is.EqualTo(linear.Detections));
            Assert.That(chained.Fingerprint, Is.EqualTo(linear.Fingerprint));
        }
    }

    internal static class AwarenessIndexScenario
    {
        private const int Observers = 300;
        private const int Targets = 6;
        private const int Ticks = 240;
        private const int ObserverCullTick = 120;
        private const int DeathTick = 180;
        private const float TickSeconds = 0.1f;
        private const float TurnSeconds = 0.3f;
        private const float SightRange = 18f;
        private const float NoiseRange = 25f;
        private const int TargetIdBase = 1000;

        public static (long Fingerprint, int Detections, int AuditFailures) Run(bool decayViaChain)
        {
            var table = new AwarenessTable(2048, PerceptionTestKit.Tuning());
            var layout = new Layout(12345u);
            var auditFailures = 0;
            for (var tick = 0; tick < Ticks; tick++)
            {
                ApplyTickEvents(table, layout, tick);
                for (var o = 0; o < Observers; o++)
                {
                    if (layout.Removed[o] || (tick + o) % 3 != 0) continue;
                    ObserveOne(table, layout, o, tick, decayViaChain);
                }

                if (tick % 30 == 29) auditFailures += Audit(table);
            }

            return (Fingerprint(table), CountAlerted(table), auditFailures);
        }

        private static void ApplyTickEvents(AwarenessTable table, Layout layout, int tick)
        {
            if (tick == ObserverCullTick) RemoveEverySeventhObserver(table, layout);
            if (tick == DeathTick) table.RemoveTarget(TargetIdBase);
            if (tick % 40 == 0) RaiseNoise(table, layout, tick);
        }

        private static void RemoveEverySeventhObserver(AwarenessTable table, Layout layout)
        {
            for (var o = 0; o < Observers; o += 7)
            {
                layout.Removed[o] = true;
                table.RemoveObserver(o + 1);
            }
        }

        private static void RaiseNoise(AwarenessTable table, Layout layout, int tick)
        {
            var source = layout.TargetAt(2, tick);
            for (var o = 0; o < Observers; o++)
            {
                var distance = PVec2.Distance(layout.Observer[o], source);
                if (layout.Removed[o] || distance >= NoiseRange) continue;
                table.ApplyNoise(o + 1, TargetIdBase + 2, 1f - distance / NoiseRange, 1f, source);
            }
        }

        private static void ObserveOne(AwarenessTable table, Layout layout, int o, int tick, bool decayViaChain)
        {
            var observerId = o + 1;
            var seenMask = 0;
            for (var t = 0; t < Targets; t++)
            {
                if (t == 0 && tick >= DeathTick) continue;
                var position = layout.TargetAt(t, tick);
                var distance = PVec2.Distance(layout.Observer[o], position);
                if (distance > SightRange) continue;
                var visibility = (1f - distance / SightRange) * layout.Light[o];
                table.ApplySight(observerId, TargetIdBase + t, visibility, position, TurnSeconds);
                seenMask |= 1 << t;
            }

            if (decayViaChain) DecayByChain(table, observerId, seenMask);
            else DecayByScan(table, observerId, seenMask);
        }

        private static void DecayByChain(AwarenessTable table, int observerId, int seenMask)
        {
            for (int i = table.FirstOfObserver(observerId), next; i >= 0; i = next)
            {
                next = table.NextOfObserver(i);
                ref var pair = ref table.At(i);
                if (IsSeen(pair.TargetId, seenMask)) continue;
                table.ApplySight(observerId, pair.TargetId, 0f, pair.LastKnown, TurnSeconds);
            }
        }

        private static void DecayByScan(AwarenessTable table, int observerId, int seenMask)
        {
            for (var i = table.Count - 1; i >= 0; i--)
            {
                ref var pair = ref table.At(i);
                if (pair.ObserverId != observerId || IsSeen(pair.TargetId, seenMask)) continue;
                table.ApplySight(observerId, pair.TargetId, 0f, pair.LastKnown, TurnSeconds);
            }
        }

        private static bool IsSeen(int targetId, int seenMask)
        {
            var slot = targetId - TargetIdBase;
            return slot >= 0 && slot < Targets && (seenMask & (1 << slot)) != 0;
        }

        private static int Audit(AwarenessTable table)
        {
            var failures = 0;
            for (var observerId = 1; observerId <= Observers; observerId++)
            {
                for (var t = 0; t < Targets; t++)
                {
                    var targetId = TargetIdBase + t;
                    if (table.Find(observerId, targetId) != LinearFind(table, observerId, targetId)) failures++;
                }

                if (ChainCount(table, observerId) != LinearCount(table, observerId)) failures++;
            }

            return failures;
        }

        private static int ChainCount(AwarenessTable table, int observerId)
        {
            var count = 0;
            for (var i = table.FirstOfObserver(observerId); i >= 0 && count <= table.Count; i = table.NextOfObserver(i))
            {
                if (table.At(i).ObserverId != observerId) return -1;
                count++;
            }

            return count;
        }

        private static int LinearCount(AwarenessTable table, int observerId)
        {
            var count = 0;
            for (var i = 0; i < table.Count; i++)
            {
                if (table.At(i).ObserverId == observerId) count++;
            }

            return count;
        }

        private static int LinearFind(AwarenessTable table, int observerId, int targetId)
        {
            for (var i = 0; i < table.Count; i++)
            {
                ref var pair = ref table.At(i);
                if (pair.ObserverId == observerId && pair.TargetId == targetId) return i;
            }

            return -1;
        }

        private static long Fingerprint(AwarenessTable table)
        {
            long hash = 17;
            for (var observerId = 1; observerId <= Observers; observerId++)
            {
                for (var t = 0; t < Targets; t++)
                {
                    hash = unchecked(hash * 31 + PairCode(table, observerId, TargetIdBase + t));
                }
            }

            return hash;
        }

        private static long PairCode(AwarenessTable table, int observerId, int targetId)
        {
            var index = LinearFind(table, observerId, targetId);
            if (index < 0) return -1;
            ref var pair = ref table.At(index);
            return (long)pair.State * 1000000L + (long)(pair.Value * 100000f);
        }

        private static int CountAlerted(AwarenessTable table)
        {
            var count = 0;
            for (var i = 0; i < table.Count; i++)
            {
                if (table.At(i).State == AwarenessState.Alerted) count++;
            }

            return count;
        }

        private sealed class Layout
        {
            public readonly PVec2[] Observer = new PVec2[Observers];
            public readonly float[] Light = new float[Observers];
            public readonly bool[] Removed = new bool[Observers];
            private readonly float[] _speed = new float[Targets];
            private readonly float[] _lane = new float[Targets];
            private uint _state;

            public Layout(uint seed)
            {
                _state = seed;
                for (var o = 0; o < Observers; o++)
                {
                    Observer[o] = new PVec2(Next() * 100f, Next() * 100f);
                    Light[o] = 0.3f + 0.7f * Next();
                }

                for (var t = 0; t < Targets; t++)
                {
                    _speed[t] = 1f + 3f * Next();
                    _lane[t] = Next() * 100f;
                }
            }

            public PVec2 TargetAt(int t, int tick)
            {
                return new PVec2(PerceptionTestKit.PingPong(tick * TickSeconds * _speed[t] + t * 17f, 100f), _lane[t]);
            }

            private float Next()
            {
                _state = unchecked(_state * 1664525u + 1013904223u);
                return (_state >> 8) / 16777216f;
            }
        }
    }
}
