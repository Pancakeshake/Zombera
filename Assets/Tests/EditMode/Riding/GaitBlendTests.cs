using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class GaitBlendTests
    {
        // Horse_LP's gait speeds: walk 0.85, trot 2.0, canter 4.5; gallop anchor is its gallop clip, 8.2262.
        private const float Walk = 0.85f, Trot = 2f, Canter = 4.5f, Gallop = 8.2262f;
        private readonly float[] _weights = new float[GaitBlend.ClipCount];

        [TestCase(0.85f, 1)]
        [TestCase(2f, 2)]
        [TestCase(4.5f, 3)]
        [TestCase(8.93f, 4)]
        public void SteadyGaitSpeed_PlaysOneClip(float speed, int clip)
        {
            GaitBlend.Weights(speed, Walk, Trot, Canter, Gallop, _weights);

            for (var i = 0; i < GaitBlend.ClipCount; i++)
                Assert.That(_weights[i], Is.EqualTo(i == clip ? 1f : 0f).Within(1e-5f), "clip " + i);
        }

        [Test]
        public void ClipSpeedAnchors_ReproduceTheR3SlidingBlend()
        {
            // Control: the clips' ground speeds as anchors give the mixer measured live in R3 at walk 0.85 m/s.
            GaitBlend.Weights(0.85f, 0.6291f, 0.9907f, 3.4457f, 8.2262f, _weights);

            Assert.That(_weights[1], Is.EqualTo(0.39f).Within(0.005f));
            Assert.That(_weights[2], Is.EqualTo(0.61f).Within(0.005f));
        }

        [Test]
        public void Halt_IsIdleOnly()
        {
            GaitBlend.Weights(0f, Walk, Trot, Canter, Gallop, _weights);

            Assert.That(_weights[0], Is.EqualTo(1f));
            Assert.That(_weights[1], Is.EqualTo(0f));
        }

        [Test]
        public void BetweenTrotAndCanter_BlendsOnlyThoseTwo_AndSumsToOne()
        {
            GaitBlend.Weights(3.25f, Walk, Trot, Canter, Gallop, _weights);

            Assert.That(_weights[2], Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(_weights[3], Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(_weights[0] + _weights[1] + _weights[4], Is.EqualTo(0f));
        }

        [Test]
        public void UnorderedAnchors_StillBlendMonotonically()
        {
            GaitBlend.Weights(5f, Walk, Trot, Canter, 3f, _weights);

            Assert.That(_weights[4], Is.EqualTo(1f), "gallop anchor below canter is raised to canter");
        }

        [Test]
        public void PlaceholderDefaults_MatchTheOldClipSpeedBlend()
        {
            // Old behaviour blended walk->trot between the clip speeds 1.8 and 4; the defaults are equal anchors.
            GaitBlend.Weights(2.9f, 1.8f, 4f, 7.5f, 13f, _weights);

            Assert.That(_weights[1], Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(_weights[2], Is.EqualTo(0.5f).Within(1e-5f));
        }
    }
}
