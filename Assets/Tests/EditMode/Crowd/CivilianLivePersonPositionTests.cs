#if UNITY_EDITOR
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Crowd;
using Zombera.World.Roads;

namespace Zombera.Tests.Crowd
{
    /// <summary>
    ///     The live-person lookup of the Unity binding: an identified civilian's bound body position and
    ///     every identity it must refuse (negative, unbound, anonymous, removed, destroyed). The removal
    ///     cases cover the paths that untrack from <c>_activeCivilians</c>: despawn (ReturnCivilian),
    ///     return-all, <c>Release(Detach)</c> and <c>TryRemoveCivilian</c>.
    ///     The whole file is UNITY_EDITOR-guarded because tools/offline/tests links every file in this
    ///     folder into a plain .NET project that never compiles the MonoBehaviour binding.
    /// </summary>
    [TestFixture]
    public sealed class CivilianLivePersonPositionTests
    {
        private const float Dt = 1f / 30f;
        private static readonly Vector2 Focus = new(50f, 0f);

        private static readonly FieldInfo SimulationField = PrivateField("_simulation");
        private static readonly FieldInfo CatalogField = PrivateField("_catalog");
        private static readonly MethodInfo ApplySimulationMethod = PrivateMethod("ApplySimulation");
        private static readonly MethodInfo ReturnAllMethod = PrivateMethod("ReturnAllCivilians");

        private GameObject _host;
        private GameObject _prefab;
        private CivilianCrowdCatalog _catalog;
        private CivilianCrowdSystem _system;
        private CrowdSimulation _simulation;

        [SetUp]
        public void SetUp()
        {
            _host = new GameObject("crowd-live-person-probe");
            _system = _host.AddComponent<CivilianCrowdSystem>();
            _system.Initialize();

            _prefab = new GameObject("Civilian_LivePersonProbe");
            _catalog = ScriptableObject.CreateInstance<CivilianCrowdCatalog>();
            _catalog.SetPrefabs(new[] { _prefab });
            CatalogField.SetValue(_system, _catalog);

            _simulation = new CrowdSimulation(BuildGraph(), Settings(), 23, _ => 0f)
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
        public void NegativeIdIsNeverALivePerson()
        {
            SpawnAndBind(311);

            Assert.That(_system.TryGetLivePersonPosition(-1, out var position), Is.False);
            Assert.That(position, Is.EqualTo(default(Vector3)));
            Assert.That(_system.TryGetLivePersonPosition(int.MinValue, out position), Is.False);
            Assert.That(position, Is.EqualTo(default(Vector3)));
        }

        [Test]
        public void UnknownIdIsNotALivePerson()
        {
            SpawnAndBind(311);

            Assert.That(_system.TryGetLivePersonPosition(312, out var position), Is.False);
            Assert.That(position, Is.EqualTo(default(Vector3)));
        }

        [Test]
        public void BoundIdentifiedCivilianReportsItsBodyPosition()
        {
            SpawnAndBind(311);
            Assert.That(_system.TryGetActiveCivilian(0, out var snapshot), Is.True,
                "the fixture must keep the bound body");

            Assert.That(_system.TryGetLivePersonPosition(311, out var position), Is.True);
            Assert.That(position, Is.EqualTo(snapshot.Transform.position));
            Assert.That(position, Is.EqualTo(_simulation.Civilians[0].Position),
                "the reported position is the body's live world position, not a cached one");
        }

        [Test]
        public void AnonymousCivilianIsNotFoundByTheNegativeOneId()
        {
            SpawnAndBind(-1);
            Assert.That(_system.TryGetActiveCivilian(0, out var snapshot), Is.True);
            Assert.That(snapshot.PersonId, Is.EqualTo(-1), "the fixture must bind an anonymous body");

            Assert.That(_system.TryGetLivePersonPosition(-1, out var position), Is.False);
            Assert.That(position, Is.EqualTo(default(Vector3)));
        }

        [Test]
        public void RemovedCivilianIsNoLongerALivePerson()
        {
            var civilianId = SpawnAndBind(311);

            Assert.That(_system.TryRemoveCivilian(civilianId, out _), Is.True);
            Assert.That(_system.TryGetLivePersonPosition(311, out var position), Is.False);
            Assert.That(position, Is.EqualTo(default(Vector3)));
        }

        [Test]
        public void DetachedCivilianIsNoLongerALivePerson()
        {
            var civilianId = SpawnAndBind(311);

            Assert.That(_system.TryHold(civilianId, Vector3.zero), Is.True);
            Assert.That(_system.Release(civilianId, CivilianReleaseMode.Detach), Is.True);
            Assert.That(_system.TryGetLivePersonPosition(311, out var position), Is.False);
            Assert.That(position, Is.EqualTo(default(Vector3)));
        }

        [Test]
        public void ReturnedAllCiviliansAreNoLongerLivePeople()
        {
            SpawnAndBind(311);

            ReturnAllMethod.Invoke(_system, null);
            Assert.That(_system.TryGetLivePersonPosition(311, out var position), Is.False);
            Assert.That(position, Is.EqualTo(default(Vector3)));
            Assert.That(_system.ActiveCivilianCount, Is.EqualTo(0));
        }

        [Test]
        public void DespawnedAndReturnedCivilianIsNoLongerALivePerson()
        {
            var civilianId = SpawnAndBind(311);
            _simulation.DesiredCount = 0;

            _simulation.Step(Dt, new Vector2(5000f, 0f), true, 0f);
            Assert.That(DespawnReported(civilianId), Is.True, "the fixture must despawn the civilian");

            ApplySimulationMethod.Invoke(_system, null);
            Assert.That(_system.ActiveCivilianCount, Is.EqualTo(0), "the body left the bound list");
            Assert.That(_system.TryGetLivePersonPosition(311, out var position), Is.False);
            Assert.That(position, Is.EqualTo(default(Vector3)));
        }

        [Test]
        public void DestroyedBodyIsNotALivePerson()
        {
            SpawnAndBind(311);
            Assert.That(_system.TryGetActiveCivilian(0, out var snapshot), Is.True);

            UnityEngine.Object.DestroyImmediate(snapshot.Transform.gameObject);

            Assert.That(_system.TryGetLivePersonPosition(311, out var position), Is.False);
            Assert.That(position, Is.EqualTo(default(Vector3)));
        }

        /// <summary>
        ///     Spawns one simulated civilian (personId -1 is anonymous) and runs the binding pass once, so
        ///     a pooled body is bound exactly as a frame would bind it.
        /// </summary>
        private int SpawnAndBind(int personId)
        {
            Assert.That(_simulation.EnqueueSpawn(personId, null, null), Is.True);
            for (var tick = 0; tick < 1200 && _simulation.ActiveCount == 0; tick++)
                _simulation.Step(Dt, Focus, true, 0f);
            Assert.That(_simulation.ActiveCount, Is.EqualTo(1), "the fixture must spawn a civilian");

            var civilianId = _simulation.Civilians[0].Id;
            ApplySimulationMethod.Invoke(_system, null);
            Assert.That(_system.ActiveCivilianCount, Is.EqualTo(1), "the fixture must bind the body");
            return civilianId;
        }

        private bool DespawnReported(int civilianId)
        {
            var despawned = _simulation.DespawnedThisStep;
            for (var i = 0; i < despawned.Count; i++)
                if (despawned[i].CivilianId == civilianId) return true;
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
