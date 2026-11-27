#if UNITY_EDITOR
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    public sealed class ThermalErosionMountainFlowTests
    {
        [Test]
        public void Erosion_DispersesMountainFlow_WhilePreservingPassAndPlainTransfer()
        {
            var field = new LandformField(81, 51, 10f, Vector2.zero);
            field.SetHeight(27, 25, 750f);
            field.SetHeight(57, 25, 750f);
            field.SetHeight(27, 5, 750f);
            var range = new InteriorLandformRelief.MountainRange(new InteriorLandformRelief.MountainRangeArgs(
                new InteriorLandformRelief.MountainRangeSpine(
                    new Vector2(100f, 255f), new Vector2(400f, 255f), new Vector2(700f, 255f)),
                new InteriorLandformRelief.MountainRangeMetrics(200f, 1000f, 0.9f, 0.8f, 0.1f, 250f)));
            var orogen = new OrogenPlan(new[] { range }, new[] { range.EvaluatePassCenter() });
            var profile = ScriptableObject.CreateInstance<LandformProfile>();
            try
            {
                typeof(LandformProfile).GetField("thermalErosionIterations", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(profile, 1);
                ThermalErosionSolver.Apply(field, profile, null, orogen);

                var diagonal = field.WorldHeights[field.Index(28, 26)];
                Assert.That(diagonal, Is.GreaterThan(0f));
                Assert.That(field.WorldHeights[field.Index(26, 24)], Is.EqualTo(diagonal));
                Assert.That(field.WorldHeights[field.Index(28, 25)], Is.GreaterThan(diagonal));
                Assert.That(field.WorldHeights[field.Index(28, 24)], Is.EqualTo(diagonal));
                Assert.That(field.WorldHeights[field.Index(58, 26)], Is.Zero);
                Assert.That(field.WorldHeights[field.Index(28, 6)], Is.Zero);
                Assert.That(field.WorldHeights.Sum(), Is.EqualTo(2250f).Within(0.001f));
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }
    }
}
#endif
