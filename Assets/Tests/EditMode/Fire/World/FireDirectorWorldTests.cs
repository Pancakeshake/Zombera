// Scope: EditMode tests for SpawnAt's timed fire expiry and its GameObject destruction.
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.AI.Perception;
using Zombera.Fire;
using Zombera.World.Fire;

namespace Zombera.Tests.Fire
{
    [TestFixture]
    public sealed class FireDirectorWorldTests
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
        public void SpawnAtMolotovExpiresAndDestroysItsGameObject()
        {
            var startHour = FireDirector.NowGameHour();
            var fire = FireDirector.SpawnAt("molotov", new Vector3(1f, 0f, 2f), null);

            Assert.IsTrue(fire != null);
            Assert.IsTrue(fire.IsLit);
            Assert.That(fire.PresetKey, Is.EqualTo("molotov"));
            _objects.Add(fire.gameObject);

            // SpawnAt cannot deliver OnEnable in EditMode, so register the spawned source explicitly.
            FireEditModeLifecycle.Awake(fire);
            FireEditModeLifecycle.Enable(fire);

            _director.TickNow(20f, startHour, 0f);
            _director.TickNow(4f, startHour, 0f);

            Assert.IsTrue(fire == null);
        }

        [Test]
        public void SpawnAtUnknownKeyReturnsNull()
        {
            Assert.IsNull(FireDirector.SpawnAt("no_such_fire", Vector3.zero, null));
        }

        [Test]
        public void DisablingLitFireDropsRegisteredStealthLight()
        {
            EnsurePerceptionService();

            var startHour = FireDirector.NowGameHour();
            var fire = FireDirector.SpawnAt("campfire", Vector3.zero, null);

            Assert.IsTrue(fire != null);
            _objects.Add(fire.gameObject);

            FireEditModeLifecycle.Awake(fire);
            FireEditModeLifecycle.Enable(fire);

            _director.TickNow(0.1f, startHour, 0f);

            var id = fire.gameObject.GetInstanceID();
            Assert.IsTrue(_director.IsStealthRegistered(id));

            FireEditModeLifecycle.Deactivate(fire.gameObject);

            Assert.IsFalse(_director.IsStealthRegistered(id));
        }

        [Test]
        public void DestroyingShutdownDirectorClearsSaveCache()
        {
            var record = new FireSaveRecord
            {
                Kind = FireSaveKind.FreeStanding,
                DefKey = "campfire",
                RemainingSeconds = 60f,
            };
            FireSaveCache.Put(in record);

            Assert.That(FireSaveCache.Count, Is.EqualTo(1));

            FireDirector.MarkShuttingDownForTests();
            FireEditModeLifecycle.DestroyNow(_director.gameObject);
            _director = null;

            Assert.That(FireSaveCache.Count, Is.EqualTo(0));
        }

        private PerceptionService EnsurePerceptionService()
        {
            // A real service in the open scene is not ours to destroy; only the test-created one is woken (tracked).
            var existing = PerceptionService.Instance;
            if (existing != null) return existing;

            var host = new GameObject("[TestPerception]");
            _objects.Add(host);
            var service = host.AddComponent<PerceptionService>();
            FireEditModeLifecycle.Awake(service);
            return service;
        }
    }
}
