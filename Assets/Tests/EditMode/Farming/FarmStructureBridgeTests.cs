// Session-boundary tests for FarmStructureBridge: only farm defs are remembered, and a reset before the
// next world's replay leaves no plot ids behind (structure ids are per save and collide across saves).
//
// The whole file is UNITY_EDITOR-guarded because tools/offline-farming/tests links every file in this
// folder into a plain .NET test project that does not compile Zombera.World.
#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.Building;
using Zombera.Farming;
using Zombera.World.Farming;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class FarmStructureBridgeTests
    {
        [SetUp]
        public void SetUp()
        {
            InstallProcessLifetimeSubscription();
            FarmStructureBridge.Reset();
        }

        [TearDown]
        public void TearDown()
        {
            FarmStructureBridge.Reset();
        }

        [Test]
        public void NonFarmPlacedEventIsNotRemembered()
        {
            StructureLifecycle.RaisePlaced(new StructureId(41L), "wall");

            Vector3 ignored;
            Assert.That(FarmStructureBridge.TryGetPosition(41L, out ignored), Is.False);

            var world = NewWorld();
            FarmStructureBridge.ReplayInto(world, 0d);
            Assert.That(world.Field.Count, Is.Zero);
            Assert.That(world.Orders.Count, Is.Zero);
        }

        [Test]
        public void ResetBeforeReplayAddsNoPlotsToTheNextWorld()
        {
            FarmStructureBridge.Placed(73L, FarmStructureDefs.FarmPlot, new Vector3(4f, 0f, 9f));
            Vector3 remembered;
            Assert.That(FarmStructureBridge.TryGetPosition(73L, out remembered), Is.True);

            // A menu return resets the bridge; a new save's first world must not inherit plot 73.
            FarmStructureBridge.Reset();
            var nextSession = NewWorld();
            FarmStructureBridge.ReplayInto(nextSession, 0d);

            Assert.That(nextSession.Field.Count, Is.Zero);
            Assert.That(nextSession.Orders.Count, Is.Zero);
            Assert.That(nextSession.Orders.PlotIds.Count, Is.Zero);
        }

        private static void InstallProcessLifetimeSubscription()
        {
            var method = typeof(FarmStructureBridge).GetMethod(
                "ResetForProcessLifetime",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(method, Is.Not.Null, "FarmStructureBridge lost its process-lifetime install method");
            method.Invoke(null, null);
        }

        private static FarmWorld NewWorld()
        {
            var errors = new List<string>();
            var catalog = CropCatalog.Parse(File.ReadAllText(TestPaths.CropsJsonPath), errors);
            Assert.That(errors, Is.Empty);
            return new FarmWorld(catalog, 1234);
        }
    }
}
#endif
