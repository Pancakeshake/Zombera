// Scope: EditMode tests for FireSource lit edges, phase ticks and the structure-lit port push.
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Core.Environment;
using Zombera.Fire;
using Zombera.World.Fire;

namespace Zombera.Tests.Fire
{
    [TestFixture]
    public sealed class FireSourceWorldTests
    {
        private readonly List<GameObject> _objects = new();
        private FireDirector _director;

        [SetUp]
        public void SetUp()
        {
            FireSaveCache.Clear();
            _director = FireEditModeLifecycle.StartDirector();
        }

        [TearDown]
        public void TearDown()
        {
            FirePorts.StructureLit = null;

            for (var i = 0; i < _objects.Count; i++)
            {
                if (_objects[i] != null) FireEditModeLifecycle.DestroyNow(_objects[i]);
            }

            _objects.Clear();

            if (_director != null) FireEditModeLifecycle.DestroyNow(_director.gameObject);
            _director = null;
            FireSaveCache.Clear();
            FireEditModeLifecycle.ReleaseAll();
        }

        [Test]
        public void IgniteRaisesLitChangedAndTicksOutToFalse()
        {
            var fire = CreateFire("campfire", true);
            fire.PersistKey = "tests-lit-edge";
            bool? reportedLit = null;
            fire.LitChanged += (source, lit) => reportedLit = lit;
            FireEditModeLifecycle.Activate(fire.gameObject);

            Assert.IsFalse(fire.IsLit);

            var startHour = FireDirector.NowGameHour();
            fire.Ignite(1f);

            Assert.IsTrue(fire.IsLit);
            Assert.IsTrue(reportedLit.HasValue && reportedLit.Value);

            _director.TickNow(0.1f, startHour, 0f);
            _director.TickNow(0.1f, startHour + 3.0, 0f);

            Assert.IsFalse(fire.IsLit);
            Assert.IsTrue(reportedLit.HasValue && !reportedLit.Value);

            _director.TickNow(4f, startHour + 3.0, 0f);

            Assert.That(fire.Phase, Is.EqualTo(FirePhase.Out));
        }

        [Test]
        public void StructureFirePushesTheLitPort()
        {
            var port = new RecordingStructureLitPort();
            FirePorts.StructureLit = port;

            var fire = CreateFire("campfire", true);
            fire.PersistKey = "tests-structure-port";
            FireEditModeLifecycle.Activate(fire.gameObject);

            Assert.That(port.Calls, Is.GreaterThan(0));
            Assert.IsFalse(port.Lit);

            fire.Ignite(1f);

            Assert.IsTrue(port.Lit);
            Assert.That(port.Root, Is.SameAs(fire.gameObject));
        }

        [Test]
        public void StructureDisableStashesAndReenableRestoresBurnClock()
        {
            var fire = CreateFire("campfire", true);
            fire.PersistKey = "tests-stash-structure";
            FireEditModeLifecycle.Activate(fire.gameObject);
            fire.Ignite(1f);

            var burnEnd = fire.State.BurnEndGameHour;
            Assert.IsTrue(fire.IsLit);

            FireEditModeLifecycle.Deactivate(fire.gameObject);

            Assert.That(FireSaveCache.Count, Is.EqualTo(1));

            FireEditModeLifecycle.Activate(fire.gameObject);

            Assert.IsTrue(fire.IsLit);
            Assert.That(fire.State.BurnEndGameHour, Is.EqualTo(burnEnd).Within(1e-9));
            Assert.That(FireSaveCache.Count, Is.EqualTo(0));
        }

        [Test]
        public void StashedStructureExpiresWhileDisabledComesBackOut()
        {
            var previousHour = GameEnvironment.Hour;
            var previousDay = GameEnvironment.DayNumber;

            var fire = CreateFire("campfire", true);
            fire.PersistKey = "tests-stash-expired";
            FireEditModeLifecycle.Activate(fire.gameObject);
            fire.Ignite(1f);
            FireEditModeLifecycle.Deactivate(fire.gameObject);

            GameEnvironment.PublishClock(previousHour + 3f, previousDay, 0f);

            try
            {
                FireEditModeLifecycle.Activate(fire.gameObject);

                Assert.IsFalse(fire.IsLit);
                Assert.That(fire.Phase, Is.EqualTo(FirePhase.Out));
            }
            finally
            {
                GameEnvironment.PublishClock(previousHour, previousDay, 0f);
            }
        }

        private FireSource CreateFire(string key, bool isStructure)
        {
            var host = new GameObject("[TestFire]");
            FireEditModeLifecycle.Deactivate(host);
            _objects.Add(host);

            var fire = host.AddComponent<FireSource>();
            fire.ConfigureForTests(key, isStructure, false);
            FireEditModeLifecycle.Awake(fire);
            return fire;
        }

        private sealed class RecordingStructureLitPort : IFireStructureLitPort
        {
            public int Calls;

            public GameObject Root;

            public bool Lit;

            public void SetLit(GameObject structureRoot, bool lit, float intensity01)
            {
                Calls++;
                Root = structureRoot;
                Lit = lit;
            }
        }
    }
}
