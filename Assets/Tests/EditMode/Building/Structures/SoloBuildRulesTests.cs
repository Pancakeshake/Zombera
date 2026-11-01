// B3b solo-build rules: in range / out of range, no materials, already complete, and the
// released-then-resumed case the host relies on (progress and the consumed flag survive).
using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public sealed class SoloBuildRulesTests
    {
        private static readonly Vec3 Centre = new(10f, 0f, 20f);

        private sealed class RecordingPort : IConstructionMaterialPort
        {
            public int Calls;
            public bool Accept = true;

            public bool TryConsume(ItemCost[] cost)
            {
                Calls++;
                return Accept;
            }
        }

        [Test]
        public void InReach_OnTheRing_IsTrue_AndBeyondItIsFalse()
        {
            var wall = BuildCatalog.Get("wall");
            var radius = SoloBuildRules.ReachRadius(wall);
            Assert.That(radius, Is.EqualTo(2.85f).Within(1e-4f), "max(3, 0.25)/2 + 0.6 + 0.75");

            Assert.That(
                SoloBuildRules.InReach(wall, Centre, new Vec3(Centre.X + radius - 0.01f, 0f, Centre.Z)),
                Is.True);
            Assert.That(
                SoloBuildRules.InReach(wall, Centre, new Vec3(Centre.X + radius + 0.01f, 0f, Centre.Z)),
                Is.False);
        }

        [Test]
        public void Barricade_Reach_IsTwoPointEightFiveMetres()
        {
            var barricade = BuildCatalog.Get("barricade_planks");
            Assert.That(barricade.FootprintMeters.X, Is.EqualTo(3f).Within(1e-4f));
            Assert.That(barricade.FootprintMeters.Z, Is.EqualTo(0.6f).Within(1e-4f));
            Assert.That(SoloBuildRules.ReachRadius(barricade), Is.EqualTo(2.85f).Within(1e-4f));
        }

        [Test]
        public void TheSlotSite_AtSevenPointTwoMetres_IsOutOfReach()
        {
            // The run 20261101-055801-b3b placed the barricade here while the player stood at the other
            // point: 4 m in X and 6 m in Z, 7.211 m. The host's reach is 2.85 m, so TryFindNearestSite
            // skipped it and no solo tick could ever start. Guard the arithmetic, not the scene.
            var barricade = BuildCatalog.Get("barricade_planks");
            var player = new Vec3(9750.004f, 30.66f, 8028.914f);
            var site = new Vec3(9754.004f, 30.58f, 8034.914f);

            var distance = MathF.Sqrt(
                ((site.X - player.X) * (site.X - player.X)) + ((site.Z - player.Z) * (site.Z - player.Z)));
            Assert.That(distance, Is.EqualTo(7.2111f).Within(0.001f));
            Assert.That(SoloBuildRules.InReach(barricade, site, player), Is.False);
        }

        [Test]
        public void APointInsideTheReach_IsAccepted()
        {
            var barricade = BuildCatalog.Get("barricade_planks");
            var player = new Vec3(9750.004f, 30.66f, 8028.914f);
            Assert.That(
                SoloBuildRules.InReach(barricade, new Vec3(player.X + 2.2f, player.Y, player.Z), player),
                Is.True);
        }

        [Test]
        public void Decide_OutOfRange_StopsBeforeAnyMaterialCheck()
        {
            var reason = SoloBuildRules.Decide(
                true, false, StructureState.Site, false, true, true);

            Assert.That(reason, Is.EqualTo(SoloBuildReason.OutOfRange));
        }

        [Test]
        public void Decide_SiteWithNoMaterials_IsNoMaterials()
        {
            var reason = SoloBuildRules.Decide(
                true, true, StructureState.Site, false, false, true);

            Assert.That(reason, Is.EqualTo(SoloBuildReason.NoMaterials));
        }

        [Test]
        public void Decide_ConsumedSiteWithNoBag_IsAllowed()
        {
            var reason = SoloBuildRules.Decide(
                true, true, StructureState.Building, true, false, true);

            Assert.That(reason, Is.EqualTo(SoloBuildReason.None), "a consumed site is never charged again");
        }

        [Test]
        public void Decide_CompleteOrBroken_IsAlreadyComplete()
        {
            Assert.That(
                SoloBuildRules.Decide(true, true, StructureState.Complete, true, true, true),
                Is.EqualTo(SoloBuildReason.AlreadyComplete));
            Assert.That(
                SoloBuildRules.Decide(true, true, StructureState.Broken, true, true, true),
                Is.EqualTo(SoloBuildReason.AlreadyComplete));
        }

        [Test]
        public void Decide_Released_IsNotHeld()
        {
            Assert.That(
                SoloBuildRules.Decide(false, true, StructureState.Site, false, true, true),
                Is.EqualTo(SoloBuildReason.NotHeld));
        }

        [Test]
        public void ReleasedAndResumed_KeepsProgress_AndNeverChargesTwice()
        {
            var port = new RecordingPort();
            var first = new ConstructionSite(new StructureId(7L), BuildCatalog.Get("wall"), 1, port);
            first.TryBeginSite();
            Assert.That(first.AddWork(9f, 30f), Is.EqualTo(WorkTickResult.Progressed));
            Assert.That(port.Calls, Is.EqualTo(1));

            first.Interrupt();
            var savedProgress = first.Progress;
            var savedConsumed = first.Consumed;
            Assert.That(savedProgress, Is.EqualTo(0.3f).Within(1e-4f));

            // A new hold builds a fresh site object from the saved record, exactly like the handler's
            // Resolve does after a release/reload.
            var resumedPort = new RecordingPort();
            var resumed = new ConstructionSite(new StructureId(7L), BuildCatalog.Get("wall"), 1, resumedPort);
            Assert.That(resumed.TryRestoreProgress(savedProgress, savedConsumed), Is.True);
            Assert.That(resumed.AddWork(21f, 30f), Is.EqualTo(WorkTickResult.Completed));
            Assert.That(resumedPort.Calls, Is.EqualTo(0), "the consumed flag means no second take");
            Assert.That(resumed.Progress, Is.EqualTo(1f).Within(1e-4f));
        }
    }
}
