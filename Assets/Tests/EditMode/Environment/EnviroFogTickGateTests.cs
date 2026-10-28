// EnviroFogTickGateTests.cs
// The fog tick must require BOTH elapsed real time and a minimum number of rendered frames, so a
// frame slower than the interval cannot turn the throttle into one tick per frame.

using NUnit.Framework;
using Zombera.World.Enviro;

namespace Zombera.Tests.EditMode.Environment
{
    public sealed class EnviroFogTickGateTests
    {
        private const float Interval = 0.25f;
        private const int MinimumFrames = 8;

        [Test]
        public void FirstCall_Ticks()
        {
            var gate = new TickGate(Interval, MinimumFrames);
            Assert.IsTrue(gate.ShouldTick(0f, 0));
        }

        [Test]
        public void NeverTwoTicks_WithinMinimumFrames()
        {
            var gate = new TickGate(Interval, MinimumFrames);
            gate.MarkTicked(10f, 100);

            // Time has passed many times over; the frame count alone must hold the gate shut.
            for (var frame = 101; frame < 100 + MinimumFrames; frame++)
                Assert.IsFalse(gate.ShouldTick(1000f, frame), $"frame {frame}");

            Assert.IsTrue(gate.ShouldTick(1000f, 100 + MinimumFrames));
        }

        [Test]
        public void NeverTwoTicks_WithinInterval()
        {
            var gate = new TickGate(Interval, MinimumFrames);
            gate.MarkTicked(0.5f, 100);

            // Frames have passed many times over; the interval alone must hold the gate shut.
            Assert.IsFalse(gate.ShouldTick(0.5f + Interval * 0.5f, 10_000));
            Assert.IsFalse(gate.ShouldTick(0.5f + Interval - 1e-4f, 20_000));
            Assert.IsTrue(gate.ShouldTick(0.5f + Interval, 30_000));
        }

        [Test]
        public void Fires_AfterBothConditionsAreSatisfied()
        {
            var gate = new TickGate(Interval, MinimumFrames);
            gate.MarkTicked(1f, 50);

            Assert.IsFalse(gate.ShouldTick(1.5f, 57), "time passed but only 7 frames");
            Assert.IsFalse(gate.ShouldTick(1.2f, 500), "frames passed but only 0.2 s");
            Assert.IsTrue(gate.ShouldTick(1.5f, 58), "both passed");
        }

        [Test]
        public void Reset_AllowsTheNextCall()
        {
            var gate = new TickGate(Interval, MinimumFrames);
            gate.MarkTicked(1f, 10);
            Assert.IsFalse(gate.ShouldTick(1f, 11));

            gate.Reset();

            Assert.IsTrue(gate.ShouldTick(1f, 11));
        }

        [Test]
        public void DefaultGate_UsesTheDocumentedDefaults()
        {
            var gate = default(TickGate);
            Assert.AreEqual(Interval, gate.IntervalSeconds, 0f);
            Assert.AreEqual(MinimumFrames, gate.MinimumFrames);
            Assert.IsTrue(gate.ShouldTick(0f, 0));
        }

        [Test]
        public void SlowFrames_AtFourFps_TickAtMostOncePerMinimumFrames()
        {
            var gate = new TickGate(Interval, MinimumFrames);
            var ticks = 0;
            var lastTickFrame = -1;

            for (var frame = 0; frame < 10_000; frame++)
            {
                var now = frame * 0.25f; // 4 fps: every frame is a full interval
                if (!gate.ShouldTick(now, frame))
                    continue;

                if (lastTickFrame >= 0)
                    Assert.GreaterOrEqual(frame - lastTickFrame, MinimumFrames);

                gate.MarkTicked(now, frame);
                lastTickFrame = frame;
                ticks++;
            }

            Assert.AreEqual(10_000 / MinimumFrames, ticks);
        }

        [Test]
        public void NormalFrames_AtSixtyFps_RespectBothBounds()
        {
            var gate = new TickGate(Interval, MinimumFrames);
            var ticks = 0;
            var lastTickFrame = -1;
            var lastTickTime = 0f;

            for (var frame = 0; frame < 10_000; frame++)
            {
                var now = frame / 60f;
                if (!gate.ShouldTick(now, frame))
                    continue;

                if (lastTickFrame >= 0)
                {
                    Assert.GreaterOrEqual(frame - lastTickFrame, MinimumFrames);
                    Assert.GreaterOrEqual(now - lastTickTime, Interval);
                }

                gate.MarkTicked(now, frame);
                lastTickFrame = frame;
                lastTickTime = now;
                ticks++;
            }

            Assert.LessOrEqual(ticks, 10_000 / MinimumFrames);
            Assert.LessOrEqual(ticks, (int)(10_000 / 60f * 4f) + 1); // +1: the first call fires
        }
    }
}
