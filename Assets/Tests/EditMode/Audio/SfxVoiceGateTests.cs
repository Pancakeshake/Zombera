using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    public sealed class SfxVoiceGateTests
    {
        [Test]
        public void TryAcquire_EnforcesMaxInstances()
        {
            var gate = new SfxVoiceGate(8);
            Assert.That(gate.TryAcquire(1, 0f, 2, 0f), Is.True);
            Assert.That(gate.TryAcquire(1, 0f, 2, 0f), Is.True);
            Assert.That(gate.TryAcquire(1, 0f, 2, 0f), Is.False);
            Assert.That(gate.ActiveCount(1), Is.EqualTo(2));
        }

        [Test]
        public void TryAcquire_EnforcesMinInterval()
        {
            var gate = new SfxVoiceGate(8);
            Assert.That(gate.TryAcquire(2, 10f, 4, 0.5f), Is.True);
            Assert.That(gate.TryAcquire(2, 10.2f, 4, 0.5f), Is.False);
            Assert.That(gate.TryAcquire(2, 10.6f, 4, 0.5f), Is.True);
        }

        [Test]
        public void Release_FreesCapacity()
        {
            var gate = new SfxVoiceGate(8);
            gate.TryAcquire(3, 0f, 1, 0f);
            Assert.That(gate.TryAcquire(3, 0f, 1, 0f), Is.False);
            gate.Release(3);
            Assert.That(gate.ActiveCount(3), Is.EqualTo(0));
            Assert.That(gate.TryAcquire(3, 0f, 1, 0f), Is.True);
        }

        [Test]
        public void Cues_AreIndependent()
        {
            var gate = new SfxVoiceGate(8);
            Assert.That(gate.TryAcquire(10, 0f, 1, 0f), Is.True);
            Assert.That(gate.TryAcquire(11, 0f, 1, 0f), Is.True);
            Assert.That(gate.ActiveCount(10), Is.EqualTo(1));
            Assert.That(gate.ActiveCount(11), Is.EqualTo(1));
        }

        [Test]
        public void Release_UnknownCue_IsHarmless()
        {
            var gate = new SfxVoiceGate(8);
            gate.Release(999);
            Assert.That(gate.ActiveCount(999), Is.EqualTo(0));
        }
    }
}
