// UmaBodyCatalogSourceTests.cs
// Pure checks for the catalogue precedence a ZombieSpawner applies: serialized > forwarded > Resources.

#region

using NUnit.Framework;
using Zombera.AI;

#endregion

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class UmaBodyCatalogSourceTests
    {
        [TestCase(true, true, true, UmaBodyCatalogSource.Serialized)]
        [TestCase(true, true, false, UmaBodyCatalogSource.Serialized)]
        [TestCase(true, false, false, UmaBodyCatalogSource.Serialized)]
        [TestCase(false, true, true, UmaBodyCatalogSource.Forwarded)]
        [TestCase(false, true, false, UmaBodyCatalogSource.Forwarded)]
        [TestCase(false, false, true, UmaBodyCatalogSource.Resources)]
        [TestCase(false, false, false, UmaBodyCatalogSource.None)]
        public void Resolve_UsesSerializedThenForwardedThenResources(
            bool hasSerialized, bool hasForwarded, bool resourcesFound, UmaBodyCatalogSource expected)
        {
            var resolved = UmaBodyCatalogSourceResolver.Resolve(hasSerialized, hasForwarded, resourcesFound);

            Assert.That(resolved, Is.EqualTo(expected));
        }

        [Test]
        public void Resolve_ForwardedBeatsResources()
        {
            var resolved = UmaBodyCatalogSourceResolver.Resolve(false, true, true);

            Assert.That(resolved, Is.EqualTo(UmaBodyCatalogSource.Forwarded));
        }
    }
}
