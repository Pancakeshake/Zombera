// Scope: EditMode test for the FireSaveProvider payload round trip through GameSaveData.
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Zombera.Core;
using Zombera.Fire;
using Zombera.World.Fire;

namespace Zombera.Tests.Fire
{
    [TestFixture]
    public sealed class FireSaveProviderTests
    {
        private readonly List<GameObject> _objects = new();
        private FireDirector _director;
        private FireSaveProvider _provider;

        [SetUp]
        public void SetUp()
        {
            FireSaveCache.Clear();
            _director = FireEditModeLifecycle.StartDirector();

            var providerHost = new GameObject("[TestFireSaveProvider]");
            _objects.Add(providerHost);
            _provider = providerHost.AddComponent<FireSaveProvider>();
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
            _provider = null;
            FireSaveCache.Clear();
            FireEditModeLifecycle.ReleaseAll();
        }

        [Test]
        public void LitStructureRoundTripsThroughGameSaveData()
        {
            var first = CreateStructureFire("tests-save-structure");
            FireEditModeLifecycle.Activate(first.gameObject);
            first.Ignite(2f);

            var saveData = new GameSaveData();
            _provider.OnSave(saveData);

            Assert.IsFalse(string.IsNullOrEmpty(saveData.fireState));
            Assert.That(FireSaveCache.Count, Is.EqualTo(0));

            _provider.OnLoad(saveData);

            Assert.That(FireSaveCache.Count, Is.EqualTo(1));

            var restored = CreateStructureFire("tests-save-structure");
            FireEditModeLifecycle.Activate(restored.gameObject);

            Assert.IsTrue(restored.IsLit);
            Assert.That(FireSaveCache.Count, Is.EqualTo(0));
        }

        [Test]
        public void InvalidPayloadLeavesAnEmptyCache()
        {
            var saveData = new GameSaveData { fireState = "not-base64!!" };

            _provider.OnLoad(saveData);

            Assert.That(FireSaveCache.Count, Is.EqualTo(0));
        }

        [Test]
        public void LoadingAnEmptySaveClearsFiresFromThePreviousLoad()
        {
            var structure = new FireSaveRecord
            {
                Kind = FireSaveKind.Structure,
                StructureId = "tests-save-cleared",
                DefKey = "campfire",
                BurnEndGameHour = 12.0,
                Phase = FirePhase.Burning,
            };
            var freeStanding = new FireSaveRecord
            {
                Kind = FireSaveKind.FreeStanding,
                DefKey = "molotov",
                RemainingSeconds = 30f,
                Phase = FirePhase.Burning,
            };
            var records = new List<FireSaveRecord> { structure, freeStanding };

            _provider.OnLoad(new GameSaveData { fireState = FireSaveCodec.Encode(records) });

            Assert.That(FireSaveCache.Count, Is.EqualTo(2));

            _provider.OnLoad(new GameSaveData { fireState = string.Empty });

            Assert.That(FireSaveCache.Count, Is.EqualTo(0));
        }

        [Test]
        public void OnSaveIncludesCachedRecordForDisabledStructure()
        {
            var fire = CreateStructureFire("tests-save-cached");
            FireEditModeLifecycle.Activate(fire.gameObject);
            fire.Ignite(1f);
            FireEditModeLifecycle.Deactivate(fire.gameObject);

            Assert.That(FireSaveCache.Count, Is.EqualTo(1));

            var saveData = new GameSaveData();
            _provider.OnSave(saveData);

            var decoded = FireSaveCodec.Decode(saveData.fireState);

            Assert.That(decoded.Count, Is.EqualTo(1));
            Assert.That(decoded[0].StructureId, Is.EqualTo("tests-save-cached"));
            Assert.That(decoded[0].Phase, Is.EqualTo(FirePhase.Igniting));
        }

        [Test]
        public void LiveSourceOverridesCachedRecordWithSameId()
        {
            var fire = CreateStructureFire("tests-save-override");
            FireEditModeLifecycle.Activate(fire.gameObject);
            fire.Ignite(2f);

            var liveBurnEnd = fire.State.BurnEndGameHour;
            var cached = new FireSaveRecord
            {
                Kind = FireSaveKind.Structure,
                StructureId = "tests-save-override",
                DefKey = "campfire",
                BurnEndGameHour = liveBurnEnd + 100.0,
                Phase = FirePhase.Burning,
            };
            FireSaveCache.Put(in cached);

            var saveData = new GameSaveData();
            _provider.OnSave(saveData);

            var decoded = FireSaveCodec.Decode(saveData.fireState);

            Assert.That(decoded.Count, Is.EqualTo(1));
            Assert.That(decoded[0].BurnEndGameHour, Is.EqualTo(liveBurnEnd).Within(1e-9));
        }

        [Test]
        public void CacheRemoveDropsTheRecord()
        {
            var record = new FireSaveRecord
            {
                Kind = FireSaveKind.Structure,
                StructureId = "tests-save-remove",
                DefKey = "campfire",
                BurnEndGameHour = 10.0,
                Phase = FirePhase.Burning,
            };
            FireSaveCache.Put(in record);

            Assert.That(FireSaveCache.Count, Is.EqualTo(1));
            Assert.IsTrue(FireSaveCache.Remove("tests-save-remove"));
            Assert.That(FireSaveCache.Count, Is.EqualTo(0));
            Assert.IsFalse(FireSaveCache.TryTake("tests-save-remove", out _));
        }

        [Test]
        public void EmptyFireStateLoadsWithoutLogging()
        {
            _provider.OnLoad(new GameSaveData());

            LogAssert.NoUnexpectedReceived();
        }

        private FireSource CreateStructureFire(string persistKey)
        {
            var host = new GameObject("[TestFire]");
            FireEditModeLifecycle.Deactivate(host);
            _objects.Add(host);

            var fire = host.AddComponent<FireSource>();
            fire.ConfigureForTests("campfire", true, false);
            fire.PersistKey = persistKey;
            FireEditModeLifecycle.Awake(fire);
            return fire;
        }
    }
}
