// Flinch ring sampling and the animation-rig layer merge rule.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Combat.Firearms;

namespace Zombera.LogicTests.Firearm
{
    [TestFixture]
    public sealed class FlinchSamplerTests
    {
        private static double AngleFromForwardDegrees(ConeDirection direction)
        {
            var z = direction.Z < -1f ? -1f : (direction.Z > 1f ? 1f : direction.Z);
            return Math.Acos(z) * (180.0 / Math.PI);
        }

        [Test]
        public void SilhouetteRadius_MatchesTheDocumentedCapTangent()
        {
            Assert.That(
                FlinchSampler.SilhouetteRadiusDegrees(10f, 0.5f, 2f),
                Is.EqualTo(ExpectedSilhouette.Degrees(10f, 0.5f, 2f)).Within(1e-3f));
            Assert.That(
                FlinchSampler.SilhouetteRadiusDegrees(5f, 0.3f, 1.8f),
                Is.EqualTo(ExpectedSilhouette.Degrees(5f, 0.3f, 1.8f)).Within(1e-3f));
            Assert.That(
                FlinchSampler.SilhouetteRadiusDegrees(50f, 0.4f, 2f),
                Is.EqualTo(ExpectedSilhouette.Degrees(50f, 0.4f, 2f)).Within(1e-3f));
            Assert.That(
                FlinchSampler.SilhouetteRadiusDegrees(2f, 0.5f, 2f),
                Is.EqualTo(ExpectedSilhouette.Degrees(2f, 0.5f, 2f)).Within(1e-3f));
        }

        [Test]
        public void SilhouetteRadius_NeverDividesByAZeroDistance()
        {
            Assert.That(FlinchSampler.SilhouetteRadiusDegrees(0f, 0f, 0f), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(
                FlinchSampler.SilhouetteRadiusDegrees(0f, 0f, 0f),
                Is.EqualTo(FlinchSampler.SilhouetteRadiusDegrees(0.01f, 0f, 0f)),
                "a zero distance is the same silhouette as the 0.01 m clamp");
        }

        [Test]
        public void SilhouetteRadius_ClampsRadiusAndCapsAtEightyNine()
        {
            Assert.That(
                FlinchSampler.SilhouetteRadiusDegrees(10f, -1f, 2f),
                Is.EqualTo(FlinchSampler.SilhouetteRadiusDegrees(10f, 0f, 2f)),
                "a negative radius is a point target");

            Assert.That(FlinchSampler.SilhouetteRadiusDegrees(0.1f, 5f, 2f), Is.EqualTo(89f), "the shooter is inside it");
            Assert.That(FlinchSampler.SilhouetteRadiusDegrees(0f, 0.1f, 2f), Is.EqualTo(89f), "a close target caps at 89");
        }

        [Test]
        public void Sample_RejectsAMissingRandom()
        {
            Assert.Throws<ArgumentNullException>(() => FlinchSampler.Sample(null, 10f, 0.5f, 2f));
        }

        [Test]
        public void Sample_StartsTheRingOutsideTheSilhouettePlusTheMargin()
        {
            var silhouette = ExpectedSilhouette.Degrees(10f, 0.5f, 2f);
            var random = new ScriptedRandom(0f, 0f);

            var direction = FlinchSampler.Sample(random, 10f, 0.5f, 2f);

            Assert.That(random.Draws, Is.EqualTo(2), "one polar draw and one azimuth draw");
            Assert.That(
                AngleFromForwardDegrees(direction),
                Is.EqualTo(silhouette + FlinchSampler.MarginDegrees).Within(1e-3),
                "the first draw is the inner ring edge");
            Assert.That(direction.X, Is.EqualTo((float)Math.Sin((silhouette + 0.5) * Math.PI / 180.0)).Within(1e-3));
            Assert.That(direction.Y, Is.EqualTo(0f).Within(1e-5f));
        }

        [Test]
        public void Sample_ClearancePushesTheRingOutByTheShotSpread()
        {
            var silhouette = ExpectedSilhouette.Degrees(10f, 0.5f, 2f);
            var random = new ScriptedRandom(0f, 0f);

            var direction = FlinchSampler.Sample(random, 10f, 0.5f, 2f, 4f);

            Assert.That(
                AngleFromForwardDegrees(direction),
                Is.EqualTo(silhouette + 0.5 + 4.0).Within(1e-3),
                "a shotgun's pellet pattern must fit between the ring and the target");
        }

        [Test]
        public void Sample_AHugeClearanceClampsToTheMaximumRing()
        {
            var random = new ScriptedRandom(0.5f, 0f);

            var direction = FlinchSampler.Sample(random, 10f, 0.5f, 2f, 200f);

            Assert.That(AngleFromForwardDegrees(direction), Is.EqualTo(179.0).Within(1e-3));
        }

        // The clamp is "179 or beyond", not "180 or beyond": a ring whose outer edge is 179.22 degrees
        // must be pulled back to 179. The clearance below makes the silhouette ~5.7, so inner ~176.2
        // and outer ~179.2 -- inside the (179, 180) band where the two comparisons differ. The polar
        // draw is 0.999, so the sample lands at the outer edge: 178.997 clipped, 179.222 unclipped.
        [Test]
        public void Sample_AnOuterEdgeBetween179And180IsClampedTo179()
        {
            var random = new ScriptedRandom(0.999f, 0f);

            var direction = FlinchSampler.Sample(random, 10f, 0.5f, 2f, 170f);
            var angle = AngleFromForwardDegrees(direction);

            Assert.That(angle, Is.LessThanOrEqualTo(179.0 + 1e-3), "the ring never passes 179 degrees");
            Assert.That(angle, Is.GreaterThan(178.5), "the outer edge was actually inside the band");
        }

        [Test]
        public void Sample_ReturnsAUnitDirection()
        {
            var random = new ScriptedRandom(0.999f, 0.25f);

            var direction = FlinchSampler.Sample(random, 10f, 0.5f, 2f, 1f);
            var length = Math.Sqrt(
                (direction.X * direction.X) + (direction.Y * direction.Y) + (direction.Z * direction.Z));

            Assert.That(length, Is.EqualTo(1.0).Within(1e-4));
            Assert.That(
                AngleFromForwardDegrees(direction),
                Is.GreaterThan(ExpectedSilhouette.Degrees(10f, 0.5f, 2f)),
                "every sampled flinch is outside the silhouette");
        }
    }

    [TestFixture]
    public sealed class LayerMergeRuleTests
    {
        private sealed class Layer
        {
            public Layer(string key)
            {
                Key = key;
            }

            public string Key { get; }
        }

        [Test]
        public void AppendIfMissing_AppendsANewLayerOnce()
        {
            var layers = new List<Layer>();
            var support = new Layer("support");

            Assert.That(LayerMergeRule.AppendIfMissing(layers, support, layer => layer.Key), Is.True);
            Assert.That(layers.Count, Is.EqualTo(1));
            Assert.That(layers[0], Is.SameAs(support));

            Assert.That(LayerMergeRule.AppendIfMissing(layers, new Layer("support"), layer => layer.Key), Is.False);
            Assert.That(layers.Count, Is.EqualTo(1), "a duplicate key must not be appended");
        }

        [Test]
        public void AppendIfMissing_KeepsBothBuildOrders()
        {
            var katanaFirst = new List<Layer>();
            LayerMergeRule.AppendIfMissing(katanaFirst, new Layer("katana"), layer => layer.Key);
            LayerMergeRule.AppendIfMissing(katanaFirst, new Layer("support"), layer => layer.Key);

            var supportFirst = new List<Layer>();
            LayerMergeRule.AppendIfMissing(supportFirst, new Layer("support"), layer => layer.Key);
            LayerMergeRule.AppendIfMissing(supportFirst, new Layer("katana"), layer => layer.Key);

            Assert.That(katanaFirst.Count, Is.EqualTo(2));
            Assert.That(supportFirst.Count, Is.EqualTo(2));
            Assert.That(katanaFirst.Exists(layer => layer.Key == "support"), Is.True);
            Assert.That(katanaFirst.Exists(layer => layer.Key == "katana"), Is.True);
            Assert.That(supportFirst.Exists(layer => layer.Key == "support"), Is.True);
            Assert.That(supportFirst.Exists(layer => layer.Key == "katana"), Is.True);
        }

        [Test]
        public void AppendIfMissing_AppendsAtTheEnd()
        {
            var layers = new List<Layer> { new Layer("a") };

            Assert.That(LayerMergeRule.AppendIfMissing(layers, new Layer("b"), layer => layer.Key), Is.True);
            Assert.That(layers[0].Key, Is.EqualTo("a"));
            Assert.That(layers[1].Key, Is.EqualTo("b"));
        }

        [Test]
        public void AppendIfMissing_NullInputsAreRefused()
        {
            var layers = new List<Layer>();
            var candidate = new Layer("a");

            Assert.That(LayerMergeRule.AppendIfMissing<Layer, string>(null, candidate, layer => layer.Key), Is.False);
            Assert.That(LayerMergeRule.AppendIfMissing(layers, null, layer => layer.Key), Is.False);
            Assert.That(LayerMergeRule.AppendIfMissing<Layer, string>(layers, candidate, null), Is.False);
            Assert.That(layers.Count, Is.EqualTo(0));
        }

        [Test]
        public void AppendIfMissing_SkipsNullEntriesAlreadyInTheList()
        {
            var layers = new List<Layer> { null };

            Assert.That(LayerMergeRule.AppendIfMissing(layers, new Layer("a"), layer => layer.Key), Is.True);
            Assert.That(layers.Count, Is.EqualTo(2));

            var withDuplicate = new List<Layer> { null, new Layer("a") };
            Assert.That(LayerMergeRule.AppendIfMissing(withDuplicate, new Layer("a"), layer => layer.Key), Is.False);
            Assert.That(withDuplicate.Count, Is.EqualTo(2));
        }

        [Test]
        public void AppendIfMissing_WorksWithAValueTypeKey()
        {
            var layers = new List<int>();

            Assert.That(LayerMergeRule.AppendIfMissing(layers, 5, value => value), Is.True);
            Assert.That(LayerMergeRule.AppendIfMissing(layers, 5, value => value), Is.False);
            Assert.That(LayerMergeRule.AppendIfMissing(layers, 6, value => value), Is.True);
            Assert.That(layers, Is.EqualTo(new[] { 5, 6 }));
        }
    }
}
