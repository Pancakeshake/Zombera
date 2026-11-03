using NUnit.Framework;
using Zombera.Characters.Animation.HandPose;

namespace Zombera.HandPoseTests
{
    public sealed class HandPoseRebindPolicyTests
    {
        [Test]
        public void MissingAnimator_AlwaysResolves()
        {
            Assert.IsTrue(HandPoseRebindPolicy.ShouldResolve(
                animatorAlive: false, controllerChanged: false, layersResolved: true,
                layerCount: 4, resolvedLayerCount: 4));
        }

        [Test]
        public void ControllerChanged_ResolvesEvenWhenLayersWereResolved()
        {
            Assert.IsTrue(HandPoseRebindPolicy.ShouldResolve(
                animatorAlive: true, controllerChanged: true, layersResolved: true,
                layerCount: 4, resolvedLayerCount: 4));
        }

        [Test]
        public void UnresolvedLayers_RetryWhenTheLayerCountChanges()
        {
            Assert.IsTrue(HandPoseRebindPolicy.ShouldResolve(
                animatorAlive: true, controllerChanged: false, layersResolved: false,
                layerCount: 4, resolvedLayerCount: 0));
        }

        [Test]
        public void UnresolvedLayers_DoNotSpinWhenTheLayerCountIsStable()
        {
            Assert.IsFalse(HandPoseRebindPolicy.ShouldResolve(
                animatorAlive: true, controllerChanged: false, layersResolved: false,
                layerCount: 0, resolvedLayerCount: 0));
        }

        [Test]
        public void ResolvedLayers_DoNothingWithoutAControllerChange()
        {
            Assert.IsFalse(HandPoseRebindPolicy.ShouldResolve(
                animatorAlive: true, controllerChanged: false, layersResolved: true,
                layerCount: 0, resolvedLayerCount: 0));
        }

        [Test]
        public void OneMissingLayer_CountsAsUnresolved()
        {
            Assert.IsTrue(HandPoseRebindPolicy.ShouldResolve(
                animatorAlive: true, controllerChanged: true, layersResolved: false,
                layerCount: 4, resolvedLayerCount: -1));
        }
    }
}
