#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Crowd;
using Zombera.World.Roads;

namespace Zombera.Tests.Crowd
{
    /// <summary>
    ///     The Unity binding half of the run-over hook: the body hand-over, the detach bookkeeping shared
    ///     with <c>Release(Detach)</c>, and the fact that a handed-over body still goes through
    ///     <c>ReturnDetached</c>'s pool path later. The pure removal/death contract is covered by
    ///     CivilianRunOverTests, which the offline harness runs without a scene.
    ///     The whole file is UNITY_EDITOR-guarded because tools/offline/tests links every file in this
    ///     folder into a plain .NET project that never compiles the MonoBehaviour binding.
    /// </summary>
    [TestFixture]
    public sealed class CivilianCrowdRunOverTests
    {
        private const float Dt = 1f / 30f;
        private static readonly Vector2 Focus = new(50f, 0f);

        private static readonly FieldInfo SimulationField = PrivateField("_simulation");
        private static readonly FieldInfo CatalogField = PrivateField("_catalog");
        private static readonly FieldInfo PoolsField = PrivateField("_pools");
        private static readonly MethodInfo ApplySimulationMethod = PrivateMethod("ApplySimulation");
        private static readonly PropertyInfo HeldCountProperty =
            typeof(CivilianCrowdSystem).GetProperty("HeldCivilianCount",
                BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new System.InvalidOperationException(
                "CivilianCrowdSystem.HeldCivilianCount moved; the binding test needs it");

        private GameObject _host;
        private GameObject _prefab;
        private CivilianCrowdCatalog _catalog;
        private CivilianCrowdSystem _system;
        private CrowdSimulation _simulation;

        [SetUp]
        public void SetUp()
        {
            _host = new GameObject("crowd-runover-probe");
            _system = _host.AddComponent<CivilianCrowdSystem>();
            _system.Initialize();

            _prefab = new GameObject("Civilian_RunOverProbe");
            _catalog = ScriptableObject.CreateInstance<CivilianCrowdCatalog>();
            _catalog.SetPrefabs(new[] { _prefab });
            CatalogField.SetValue(_system, _catalog);

            _simulation = new CrowdSimulation(BuildGraph(), Settings(), 19, _ => 0f)
            {
                DesiredCount = 1
            };
            SimulationField.SetValue(_system, _simulation);
        }

        [TearDown]
        public void TearDown()
        {
            if (_host != null) UnityEngine.Object.DestroyImmediate(_host);
            if (_prefab != null) UnityEngine.Object.DestroyImmediate(_prefab);
            if (_catalog != null) UnityEngine.Object.DestroyImmediate(_catalog);
            _host = null;
            _prefab = null;
            _catalog = null;
        }

        [Test]
        public void TryRemoveCivilian_HandsOverTheBodyAndReturnDetachedPoolsIt()
        {
            var civilianId = SpawnAndBind(311);

            var detachedCount = 0;
            var detachedId = 0;
            var detachedPersonId = -1;
            GameObject detachedBody = null;
            _system.CivilianDetached += (id, personId, body) =>
            {
                detachedCount++;
                detachedId = id;
                detachedPersonId = personId;
                detachedBody = body;
            };

            Assert.That(_system.TryRemoveCivilian(civilianId, out var body), Is.True);
            Assert.That(body, Is.Not.Null);
            Assert.That(body.activeSelf, Is.True, "the handed-over body must not be hidden or pooled");
            Assert.That(detachedCount, Is.EqualTo(1));
            Assert.That(detachedId, Is.EqualTo(civilianId));
            Assert.That(detachedPersonId, Is.EqualTo(311), "the handed-over person id is reported");
            Assert.That(detachedBody, Is.SameAs(body));
            Assert.That(_system.ActiveCivilianCount, Is.EqualTo(0), "the binding forgot the civilian");
            Assert.That(_system.TryGetCivilianId(body, out var detachedLookup), Is.True,
                "the body is registered as detached");
            Assert.That(detachedLookup, Is.EqualTo(civilianId));
            Assert.That(_system.TryRemoveCivilian(civilianId, out var again), Is.False);
            Assert.That(again, Is.Null);

            _system.ReturnDetached(body);

            Assert.That(_system.TryGetCivilianId(body, out _), Is.False, "the body left the detached set");
            Assert.That(body.activeSelf, Is.False, "ReturnDetached deactivates the body");
            Assert.That(PoolContains(_prefab, body), Is.True, "ReturnDetached enqueued the body in its pool");
        }

        [Test]
        public void TryRemoveCivilian_RefusesAnUnknownIdAndAMissingSimulation()
        {
            Assert.That(_system.TryRemoveCivilian(424242, out var body), Is.False);
            Assert.That(body, Is.Null);

            SimulationField.SetValue(_system, null);
            Assert.That(_system.TryRemoveCivilian(1, out var missing), Is.False);
            Assert.That(missing, Is.Null);
        }

        [Test]
        public void TryRemoveCivilian_WithoutABoundBodyReturnsNullAndStillRaisesDetached()
        {
            var civilianId = SpawnAndBind(0, bind: false);
            var detachedCount = 0;
            GameObject detachedBody = null;
            _system.CivilianDetached += (id, personId, body) =>
            {
                detachedCount++;
                detachedBody = body;
            };

            Assert.That(_system.TryRemoveCivilian(civilianId, out var body), Is.True);
            Assert.That(body, Is.Null, "no body had bound yet");
            Assert.That(detachedBody, Is.Null);
            Assert.That(detachedCount, Is.EqualTo(1));
            Assert.That(_simulation.TryGetCivilian(civilianId, out _), Is.False);
        }

        [Test]
        public void RemovingAHeldCivilianClearsTheHoldCountGate()
        {
            var civilianId = SpawnAndBind(-1);
            Assert.That(_system.TryHold(civilianId, Vector3.zero), Is.True);
            Assert.That(HeldCountProperty.GetValue(_system), Is.EqualTo(1));

            Assert.That(_system.TryRemoveCivilian(civilianId, out var body), Is.True);
            Assert.That(body, Is.Not.Null);
            Assert.That(HeldCountProperty.GetValue(_system), Is.EqualTo(0),
                "a later graph rebuild is no longer blocked");
        }

        /// <summary>
        ///     Spawns one simulated civilian (personId -1 is anonymous) and optionally runs the binding pass
        ///     once, so a pooled body is bound exactly as a frame would bind it.
        /// </summary>
        private int SpawnAndBind(int personId, bool bind = true)
        {
            Assert.That(_simulation.EnqueueSpawn(personId, null, null), Is.True);
            for (var tick = 0; tick < 1200 && _simulation.ActiveCount == 0; tick++)
                _simulation.Step(Dt, Focus, true, 0f);
            Assert.That(_simulation.ActiveCount, Is.EqualTo(1), "the fixture must spawn a civilian");

            var civilianId = _simulation.Civilians[0].Id;
            if (!bind) return civilianId;

            ApplySimulationMethod.Invoke(_system, null);
            Assert.That(_system.ActiveCivilianCount, Is.EqualTo(1), "the fixture must bind the body");
            return civilianId;
        }

        private bool PoolContains(GameObject prefab, GameObject body)
        {
            var pools = (IDictionary)PoolsField.GetValue(_system);
            if (!pools.Contains(prefab)) return false;

            foreach (var pooled in (IEnumerable)pools[prefab])
                if (ReferenceEquals(pooled, body)) return true;
            return false;
        }

        private static FieldInfo PrivateField(string name)
        {
            return typeof(CivilianCrowdSystem).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
                   ?? throw new System.InvalidOperationException(
                       $"CivilianCrowdSystem.{name} moved; the binding test needs it");
        }

        private static MethodInfo PrivateMethod(string name)
        {
            return typeof(CivilianCrowdSystem).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)
                   ?? throw new System.InvalidOperationException(
                       $"CivilianCrowdSystem.{name} moved; the binding test needs it");
        }

        private static SidewalkGraph BuildGraph()
        {
            var points = new List<Vector2>();
            for (var x = 0f; x <= 100f; x += 10f) points.Add(new Vector2(x, 0f));
            var road = CrowdTestData.Road(1, 10f, points.ToArray());
            return SidewalkGraphBuilder.Build(new[] { road }, CrowdTestData.SidewalkWidthMeters,
                CrowdTestData.CornerLinkRadiusMeters);
        }

        private static CrowdSimulationSettings Settings()
        {
            return new CrowdSimulationSettings
            {
                MaxCivilians = 2,
                SpawnMinDistanceMeters = 5f,
                SpawnMaxDistanceMeters = 20f,
                DespawnDistanceMeters = 120f,
                AboveTargetLeaveDistanceMeters = 70f,
                SpawnIntervalSeconds = 0.05f,
                PrefabCount = 1,
                MaxHeld = 4,
                HoldSafetyTimeoutSeconds = 120f,
                Walk = CrowdTestData.WalkSettings()
            };
        }
    }
}
#endif
