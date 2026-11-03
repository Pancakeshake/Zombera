// Scope: EditMode test that the stealth noise enum keeps the agreed explicit value.
using NUnit.Framework;
using Zombera.Core;

namespace Zombera.Tests.Fire
{
    [TestFixture]
    public sealed class NoiseTypeTests
    {
        [Test]
        public void FireIsExplicitValueNine()
        {
            Assert.That((int)NoiseType.Fire, Is.EqualTo(9));
        }
    }
}
