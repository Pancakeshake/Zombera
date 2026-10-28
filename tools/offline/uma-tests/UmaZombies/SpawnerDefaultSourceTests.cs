// SpawnerDefaultSourceTests.cs
// Pure checks for F2: UMA is the default body source, and an empty catalogue falls back to retopo.

#region

using NUnit.Framework;
using Zombera.AI;

#endregion

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class SpawnerDefaultSourceTests
    {
        private static readonly string[] NoArgs = { "-batchmode", "-nographics" };

        [TearDown]
        public void TearDown()
        {
            ZombieBodySourceOverride.SessionOverride = null;
        }

        [Test]
        public void Default_IsUmaBaked()
        {
            Assert.That(ZombieBodySourceOverride.Default, Is.EqualTo(ZombieBodySource.UmaBaked));
        }

        [Test]
        public void ResolveEffective_DefaultWithBodies_UsesUmaBaked()
        {
            var resolved = ZombieBodySourceOverride.ResolveEffective(
                ZombieBodySourceOverride.Default, NoArgs, 3);

            Assert.That(resolved, Is.EqualTo(ZombieBodySource.UmaBaked));
        }

        [Test]
        public void ResolveEffective_DefaultWithEmptyCatalog_FallsBackToRetopo()
        {
            var resolved = ZombieBodySourceOverride.ResolveEffective(
                ZombieBodySourceOverride.Default, NoArgs, 0);

            Assert.That(resolved, Is.EqualTo(ZombieBodySource.Retopo));
        }

        [Test]
        public void ResolveEffective_CommandLineUmaWithEmptyCatalog_StillFallsBack()
        {
            // An explicitly requested UMA source must never mean "spawn nothing" when the bake is missing.
            var resolved = ZombieBodySourceOverride.ResolveEffective(
                ZombieBodySource.Retopo, new[] { "-zombieBodies", "uma" }, 0);

            Assert.That(resolved, Is.EqualTo(ZombieBodySource.Retopo));
        }

        [Test]
        public void ResolveEffective_CommandLineRetopo_BeatsTheUmaDefault()
        {
            var resolved = ZombieBodySourceOverride.ResolveEffective(
                ZombieBodySourceOverride.Default, new[] { "-zombieBodies", "retopo" }, 5);

            Assert.That(resolved, Is.EqualTo(ZombieBodySource.Retopo));
        }

        [Test]
        public void ResolveEffective_SessionRetopo_BeatsCommandLineUma()
        {
            ZombieBodySourceOverride.SessionOverride = ZombieBodySource.Retopo;

            var resolved = ZombieBodySourceOverride.ResolveEffective(
                ZombieBodySourceOverride.Default, new[] { "-zombieBodies", "uma" }, 5);

            Assert.That(resolved, Is.EqualTo(ZombieBodySource.Retopo));
        }

        [Test]
        public void ResolveEffective_SerializedRetopo_StaysRetopo()
        {
            // The authored field is still an escape hatch; only its DEFAULT changed to UMA.
            var resolved = ZombieBodySourceOverride.ResolveEffective(
                ZombieBodySource.Retopo, NoArgs, 5);

            Assert.That(resolved, Is.EqualTo(ZombieBodySource.Retopo));
        }

        [Test]
        public void ResolveEffective_NegativeBodyCount_FallsBackToRetopo()
        {
            var resolved = ZombieBodySourceOverride.ResolveEffective(
                ZombieBodySource.UmaBaked, NoArgs, -1);

            Assert.That(resolved, Is.EqualTo(ZombieBodySource.Retopo));
        }
    }
}
