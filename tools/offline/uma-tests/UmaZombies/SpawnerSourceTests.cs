// SpawnerSourceTests.cs
// Pure checks for the ZombieSpawner body-source precedence: the command line overrides the serialized value.

#region

using NUnit.Framework;
using Zombera.AI;

#endregion

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class SpawnerSourceTests
    {
        [TearDown]
        public void TearDown()
        {
            ZombieBodySourceOverride.SessionOverride = null;
        }

        [Test]
        public void Resolve_SessionOverride_BeatsCommandLine_WhichBeatsSerialized()
        {
            ZombieBodySourceOverride.SessionOverride = ZombieBodySource.Retopo;
            var args = new[] { "-zombieBodies", "uma" };

            var withSession = ZombieBodySourceOverride.Resolve(ZombieBodySource.UmaBaked, args);
            ZombieBodySourceOverride.SessionOverride = null;
            var withoutSession = ZombieBodySourceOverride.Resolve(ZombieBodySource.Retopo, args);
            var withNeither = ZombieBodySourceOverride.Resolve(ZombieBodySource.UmaBaked, new[] { "-batchmode" });

            Assert.That(withSession, Is.EqualTo(ZombieBodySource.Retopo));
            Assert.That(withoutSession, Is.EqualTo(ZombieBodySource.UmaBaked));
            Assert.That(withNeither, Is.EqualTo(ZombieBodySource.UmaBaked));
        }

        [Test]
        public void Resolve_ClearedSessionOverride_FallsBackToCommandLineThenSerialized()
        {
            ZombieBodySourceOverride.SessionOverride = ZombieBodySource.UmaBaked;
            ZombieBodySourceOverride.SessionOverride = null;

            var fromCommandLine = ZombieBodySourceOverride.Resolve(
                ZombieBodySource.Retopo, new[] { "-zombieBodies", "uma" });
            var fromSerialized = ZombieBodySourceOverride.Resolve(
                ZombieBodySource.Retopo, new[] { "-batchmode" });

            Assert.That(fromCommandLine, Is.EqualTo(ZombieBodySource.UmaBaked));
            Assert.That(fromSerialized, Is.EqualTo(ZombieBodySource.Retopo));
        }

        [Test]
        public void Resolve_SerializedRetopo_CommandLineUma_UsesUmaBaked()
        {
            var args = new[] { "-zombieBodies", "uma" };

            var resolved = ZombieBodySourceOverride.Resolve(ZombieBodySource.Retopo, args);

            Assert.That(resolved, Is.EqualTo(ZombieBodySource.UmaBaked));
        }

        [Test]
        public void Resolve_SerializedUmaBaked_CommandLineRetopo_UsesRetopo()
        {
            var args = new[] { "-zombieBodies", "retopo" };

            var resolved = ZombieBodySourceOverride.Resolve(ZombieBodySource.UmaBaked, args);

            Assert.That(resolved, Is.EqualTo(ZombieBodySource.Retopo));
        }
    }
}
