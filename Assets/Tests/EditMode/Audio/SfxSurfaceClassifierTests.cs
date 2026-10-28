using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    public sealed class SfxSurfaceClassifierTests
    {
        [TestCase(SfxSurfaceFlags.None, SfxSurface.Concrete)]
        [TestCase(SfxSurfaceFlags.Terrain, SfxSurface.Dirt)]
        [TestCase(SfxSurfaceFlags.HouseInterior, SfxSurface.Wood)]
        [TestCase(SfxSurfaceFlags.Terrain | SfxSurfaceFlags.HouseInterior, SfxSurface.Dirt)]
        public void Classify_MapsFlags(SfxSurfaceFlags flags, SfxSurface expected)
        {
            Assert.That(SfxSurfaceClassifier.Classify(flags), Is.EqualTo(expected));
        }

        [TestCase(SfxSurface.Concrete, SfxCueKind.FootstepConcrete)]
        [TestCase(SfxSurface.Dirt, SfxCueKind.FootstepDirt)]
        [TestCase(SfxSurface.Wood, SfxCueKind.FootstepWood)]
        public void KindFor_MapsSurface(SfxSurface surface, SfxCueKind expected)
        {
            Assert.That(SfxSurfaceClassifier.KindFor(surface), Is.EqualTo(expected));
        }

        [TestCase(SfxSurface.Concrete, "footstep.concrete")]
        [TestCase(SfxSurface.Dirt, "footstep.dirt")]
        [TestCase(SfxSurface.Wood, "footstep.wood")]
        public void TagFor_MapsSurface(SfxSurface surface, string expected)
        {
            Assert.That(SfxSurfaceClassifier.TagFor(surface), Is.EqualTo(expected));
        }
    }
}
