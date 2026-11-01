using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    public sealed class SfxStealPolicyTests
    {
        [Test]
        public void Select_ReturnsFreeSlotFirst()
        {
            var voices = new[]
            {
                Active(10, 0f, 1f, false),
                new SfxVoiceState(),
                Active(1, 100f, 2f, false)
            };
            Assert.That(SfxStealPolicy.Select(voices), Is.EqualTo(1));
        }

        [Test]
        public void Select_StealsLowestPriority()
        {
            var voices = new[]
            {
                Active(10, 0f, 1f, false),
                Active(5, 0f, 1f, false),
                Active(8, 0f, 1f, false)
            };
            Assert.That(SfxStealPolicy.Select(voices), Is.EqualTo(1));
        }

        [Test]
        public void Select_ThenStealsFarthest()
        {
            var voices = new[]
            {
                Active(5, 100f, 1f, false),
                Active(5, 400f, 1f, false),
                Active(5, 25f, 1f, false)
            };
            Assert.That(SfxStealPolicy.Select(voices), Is.EqualTo(1));
        }

        [Test]
        public void Select_ThenStealsOldest()
        {
            var voices = new[]
            {
                Active(5, 100f, 9f, false),
                Active(5, 100f, 2f, false),
                Active(5, 100f, 4f, false)
            };
            Assert.That(SfxStealPolicy.Select(voices), Is.EqualTo(1));
        }

        [Test]
        public void Select_NeverStealsLoop_WhenOneShotExists()
        {
            var voices = new[]
            {
                Active(1, 0f, 1f, true),
                Active(100, 0f, 2f, false)
            };
            Assert.That(SfxStealPolicy.Select(voices), Is.EqualTo(1));
        }

        [Test]
        public void Select_ReturnsMinusOne_WhenOnlyLoopsAreActive()
        {
            var voices = new[]
            {
                Active(1, 0f, 1f, true),
                Active(2, 0f, 2f, true)
            };
            Assert.That(SfxStealPolicy.Select(voices), Is.EqualTo(-1));
        }

        [Test]
        public void Select_EmptyOrNull_ReturnsMinusOne()
        {
            Assert.That(SfxStealPolicy.Select(new SfxVoiceState[0]), Is.EqualTo(-1));
            Assert.That(SfxStealPolicy.Select(null), Is.EqualTo(-1));
        }

        [Test]
        public void Select_Request64CannotEvict128_WhenPoolIsFull()
        {
            var voices = new[]
            {
                Active(128, 0f, 1f, false),
                Active(128, 400f, 2f, false)
            };
            Assert.That(SfxStealPolicy.Select(voices, 64), Is.EqualTo(-1));
        }

        [Test]
        public void Select_Request64Evicts64()
        {
            var voices = new[]
            {
                Active(64, 0f, 1f, false),
                Active(64, 400f, 2f, false)
            };
            Assert.That(SfxStealPolicy.Select(voices, 64), Is.EqualTo(1));
        }

        [Test]
        public void Select_Request128Evicts64First()
        {
            var voices = new[]
            {
                Active(128, 0f, 1f, false),
                Active(64, 0f, 2f, false)
            };
            Assert.That(SfxStealPolicy.Select(voices, 128), Is.EqualTo(1));
        }

        [Test]
        public void Select_Request128Equal_KeepsLegacyOrdering()
        {
            var voices = new[]
            {
                Active(128, 100f, 9f, false),
                Active(128, 100f, 2f, false),
                Active(128, 100f, 4f, false)
            };
            Assert.That(SfxStealPolicy.Select(voices, 128), Is.EqualTo(1));
        }

        [Test]
        public void Select_Request64UsesAFreeSlot()
        {
            var voices = new[]
            {
                Active(128, 0f, 1f, false),
                new SfxVoiceState()
            };
            Assert.That(SfxStealPolicy.Select(voices, 64), Is.EqualTo(1));
        }

        [Test]
        public void Select_Request64NeverStealsALoop()
        {
            var voices = new[]
            {
                Active(64, 0f, 1f, true),
                Active(64, 0f, 2f, false)
            };
            Assert.That(SfxStealPolicy.Select(voices, 64), Is.EqualTo(1));
        }

        private static SfxVoiceState Active(int priority, float sqrDistance, float startTime, bool loop)
        {
            return new SfxVoiceState
            {
                Active = true,
                Priority = priority,
                SqrDistance = sqrDistance,
                StartTime = startTime,
                Loop = loop
            };
        }
    }
}
