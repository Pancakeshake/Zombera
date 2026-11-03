// Scope: F1b-1 EditMode tests - FireAdapters stays inert outside play mode and fills only null ports.
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Fire;

namespace Zombera.Tests.Fire
{
    [TestFixture]
    public sealed class FireAdaptersInstallTests
    {
        private FireDirector _director;

        [SetUp]
        public void SetUp()
        {
            FireSaveCache.Clear();
            FirePorts.Visual = null;
            FirePorts.Audio = null;
            FirePorts.StructureLit = null;
        }

        [TearDown]
        public void TearDown()
        {
            if (_director != null) FireEditModeLifecycle.DestroyNow(_director.gameObject);
            _director = null;

            FirePorts.Visual = null;
            FirePorts.Audio = null;
            FirePorts.StructureLit = null;
            FireSaveCache.Clear();
            FireEditModeLifecycle.ReleaseAll();
        }

        [Test]
        public void DirectorAwakeInstallsOnlyThePortsThatAreStillNull()
        {
            var testStructurePort = new RecordingStructureLitPort();
            FirePorts.StructureLit = testStructurePort;

            _director = FireEditModeLifecycle.StartDirector();

            // EditMode is not a live world, so Awake must leave every port untouched.
            Assert.That(FirePorts.IsNullPort(FirePorts.Visual), Is.True);
            Assert.That(FirePorts.IsNullPort(FirePorts.Audio), Is.True);
            Assert.That(FirePorts.StructureLit, Is.SameAs(testStructurePort));

            FireAdapters.InstallDefaults();

            Assert.That(FirePorts.IsNullPort(FirePorts.Visual), Is.True);
            Assert.That(FirePorts.IsNullPort(FirePorts.Audio), Is.True);
            Assert.That(FirePorts.StructureLit, Is.SameAs(testStructurePort));

            // The test seam installs only the still-null ports and keeps a port someone set first.
            FireAdapters.InstallDefaultsForTests();

            Assert.That(FirePorts.Visual, Is.TypeOf<FireVfxAdapter>());
            Assert.That(FirePorts.Audio, Is.TypeOf<FireSfxAdapter>());
            Assert.That(FirePorts.StructureLit, Is.SameAs(testStructurePort));

            var visual = FirePorts.Visual;
            var audio = FirePorts.Audio;

            FireAdapters.InstallDefaultsForTests();

            Assert.That(FirePorts.Visual, Is.SameAs(visual));
            Assert.That(FirePorts.Audio, Is.SameAs(audio));
            Assert.That(FirePorts.StructureLit, Is.SameAs(testStructurePort));
        }

        [Test]
        public void InstallDefaultsForTestsFillsAllThreeNullPortsAndReusesThem()
        {
            FireAdapters.InstallDefaultsForTests();

            Assert.That(FirePorts.Visual, Is.TypeOf<FireVfxAdapter>());
            Assert.That(FirePorts.Audio, Is.TypeOf<FireSfxAdapter>());
            Assert.That(FirePorts.StructureLit, Is.TypeOf<FireStructureLitAdapter>());

            var visual = FirePorts.Visual;
            var audio = FirePorts.Audio;
            var structure = FirePorts.StructureLit;

            FireAdapters.InstallDefaultsForTests();

            Assert.That(FirePorts.Visual, Is.SameAs(visual));
            Assert.That(FirePorts.Audio, Is.SameAs(audio));
            Assert.That(FirePorts.StructureLit, Is.SameAs(structure));
        }

        private sealed class RecordingStructureLitPort : IFireStructureLitPort
        {
            public void SetLit(GameObject structureRoot, bool lit, float intensity01)
            {
            }
        }
    }
}
