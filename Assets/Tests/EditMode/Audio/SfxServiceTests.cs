// Scope: the volume multiplier SfxService.Play applies on top of a cue's picked volume (graze = 0.5).

using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    public sealed class SfxServiceTests
    {
        [TestCase(-1f, 0f)]
        [TestCase(0f, 0f)]
        [TestCase(0.5f, 0.5f)]
        [TestCase(1f, 1f)]
        [TestCase(2f, 1f)]
        public void ClampVolumeScale_ClampsToUnitRange(float requested, float expected)
        {
            Assert.That(SfxService.ClampVolumeScale(requested), Is.EqualTo(expected));
        }

        [Test]
        public void TryAdmit_RefusedRequestDoesNotAcquireTheGate()
        {
            var voices = new[]
            {
                new SfxVoiceState { Active = true, Priority = 128, SqrDistance = 0f, StartTime = 1f },
                new SfxVoiceState { Active = true, Priority = 128, SqrDistance = 0f, StartTime = 2f }
            };
            var gate = new SfxVoiceGate(8);

            var admitted = SfxService.TryAdmit(gate, voices, 64, 123, 10f, 2, 0f, out var voice);

            Assert.That(admitted, Is.False);
            Assert.That(voice, Is.EqualTo(-1));
            Assert.That(gate.ActiveCount(123), Is.EqualTo(0), "refusal must not leave an acquired gate slot");
        }
    }
}
