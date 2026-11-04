using UnityEngine;
using Zombera.Debugging;
using Zombera.Systems;
using Zombera.Visibility;
using Zombera.World.Roads;

namespace Zombera.World.Traffic
{
    // The Unity binding half of spawning: prefabs, pooled instances and the events the pure simulation
    // emits. All spawn/despawn decisions live in TrafficSimulation.
    public sealed partial class TrafficSystem
    {
        /// <summary>
        ///     Loads the ambient parked-car pool from <c>Resources/World/CityStreetscapeConfig</c> once, then
        ///     appends the directed-only police prefab from <c>Resources/World/TrafficVehicleCatalog</c> past
        ///     the ambient range. The five Generated cars are the only vehicle prefabs the project already
        ///     ships; a missing catalog keeps the tinted Sedan stand-in.
        /// </summary>
        private void LoadCarPrefabs()
        {
            using (PerfTrace.Measure("Traffic.Awake.LoadCarPrefabs", this, log: false))
            {
                var config = Resources.Load<CityStreetscapeConfig>("World/CityStreetscapeConfig")
                             ?? Resources.Load<CityStreetscapeConfig>("CityStreetscapeConfig");
                var prefabs = config != null ? config.parkedCarPrefabs : null;
                if (prefabs == null || prefabs.Length == 0)
                {
                    _prefabs = System.Array.Empty<GameObject>();
                    if (!_loggedMissingConfig)
                    {
                        _loggedMissingConfig = true;
                        Debug.LogWarning(
                            "[TrafficSystem] No parked-car prefabs in World/CityStreetscapeConfig - traffic stays idle.",
                            this);
                    }

                    return;
                }

                var usable = 0;
                var filtered = new GameObject[prefabs.Length];
                for (var i = 0; i < prefabs.Length; i++)
                {
                    if (prefabs[i] == null) continue;
                    filtered[usable++] = prefabs[i];
                }

                if (usable == 0)
                {
                    _prefabs = System.Array.Empty<GameObject>();
                    return;
                }

                _prefabs = new GameObject[usable];
                System.Array.Copy(filtered, _prefabs, usable);
                // The catalog prefab is appended AFTER the ambient range; ambient spawning cannot see it.
                LoadPolicePrefabFromCatalog();
            }
        }

        /// <summary>Takes a pooled instance for each spawn event and returns each car the simulation dropped.</summary>
        /// <remarks>
        ///     Binding is the only work here that can instantiate a prefab. It is admitted by the frame's
        ///     <see cref="AdoptionBudget" />: one whole instance is always allowed (an Instantiate cannot be
        ///     split), and any further new car waits for the next frame. Already-bound cars still get their
        ///     transforms written, so their motion never skips a tick.
        /// </remarks>
        private void ApplySimulation(float deltaTime)
        {
            var despawned = _simulation.DespawnedThisStep;
            for (var i = 0; i < despawned.Count; i++) ReturnCarById(despawned[i].CarId);

            // The simulation's spawn list is cleared by the next Step, so copy events before slicing. An
            // event that does not fit this frame's budget keeps its place, so the simulated car and its
            // bound instance can never diverge (which would leave an invisible car driving forever).
            var spawned = _simulation.SpawnedThisStep;
            for (var i = 0; i < spawned.Count; i++) _pendingSpawns.Add(spawned[i]);

            var bound = 0;
            while (bound < _pendingSpawns.Count && _adoption.HasTimeLeft())
            {
                var spawn = _pendingSpawns[bound];
                bound++;

                // The event may have outlived its car while it waited for budget: binding it would add an
                // instance that no step ever updates or returns.
                if (!IsSimulated(spawn.CarId)) continue;

                BindCar(spawn);
                _adoption.NoteStep();
            }

            if (bound > 0) _pendingSpawns.RemoveRange(0, bound);

            UpdateRiders();
            RaiseHonkEvents();
            ApplyCarTransforms(deltaTime);
            UpdateWheelDust();
        }

        /// <summary>True when the simulation still drives this car id.</summary>
        private bool IsSimulated(int carId)
        {
            var simulated = _simulation.Cars;
            for (var i = 0; i < simulated.Count; i++)
            {
                if (simulated[i].Id == carId) return true;
            }

            return false;
        }

        private void BindCar(TrafficSpawnEvent spawn)
        {
            if (_prefabs.Length == 0) return;

            var prefabIndex = spawn.Kind != VehicleKind.Civilian
                ? ResolveDirectedPrefabIndex(spawn.Kind)
                : TrafficPrefabPolicy.ResolveAmbientPrefabIndex(spawn.PrefabIndex, _ambientPrefabCount);
            if (prefabIndex < 0 || prefabIndex >= _prefabs.Length) return;

            var prefab = _prefabs[prefabIndex];
            // The vehicle kind is the pool variant: a tinted directed instance is never handed back out
            // as an ambient Sedan.
            var instance = _pool.Take(prefab, TrafficPrefabPolicy.PoolVariant(spawn.Kind));
            if (instance == null) return;

            if (TrafficPrefabPolicy.ShouldTintDirectedBody(spawn.Kind, _policePrefabIndex))
                ApplyDirectedTint(instance, spawn.Kind);

            var visual = instance.GetComponent<TrafficCarVisual>();
            if (visual == null) visual = instance.AddComponent<TrafficCarVisual>();
            visual.Bind();

            var height = SampleHeight(spawn.Position);
            instance.transform.SetPositionAndRotation(
                new Vector3(spawn.Position.x, height, spawn.Position.z), RotationFor(spawn.Tangent));

            var wantsRider = riderPolicy != null && riderPolicy.CarriesRider(prefab.name);
            var riderAttachment = wantsRider
                ? TrafficRiderAttachment.Ensure(instance, riderPolicy, TrafficBikeBounds.Default)
                : null;
            if (riderAttachment != null && riderAttachment.HasRider) riderAttachment.SetRiderVisible(true);

            // The rider subtree is owned by the attachment: excluding it keeps a bike flip from showing a
            // rider the gate still wants hidden (and vice versa).
            var view = new AgentVisualView(instance,
                riderAttachment != null ? riderAttachment.Rider?.transform : null);

            var agent = new TrafficCarAgent
            {
                Id = spawn.CarId,
                Instance = instance,
                Visual = visual,
                View = view,
                Position = spawn.Position,
                Tangent = spawn.Tangent,
                Contacts = visual.Contacts,
                WheelbaseMeters = visual.WheelbaseMeters,
                TrackMeters = visual.TrackMeters,
                HeightSampleCooldown = heightSampleIntervalSeconds,
                RiderAttachment = riderAttachment,
                RiderPending = riderAttachment != null && !riderAttachment.HasRider
            };

            agent.GroundTarget = SampleContactTarget(agent);
            TrafficCarGrounding.Snap(ref agent.Grounding, agent.GroundTarget);
            ApplyCarPose(agent);
            _cars.Add(agent);
            _carsById[agent.Id] = agent;

            // A reused pooled agent must be current on its first frame, not one write loop later.
            ApplyCarVisualGate(agent, AgentVisualGate.Current);
        }
        /// <summary>Drops the binding for a car the simulation returned and recycles its instance.</summary>
        private void ReturnCarById(int carId)
        {
            if (!_carsById.TryGetValue(carId, out var agent)) return;

            _carsById.Remove(carId);
            _cars.Remove(agent);
            ReleaseWheelDust(agent);
            ReleaseCarVisual(agent, AgentVisualGate.Current);
            _pool?.Return(agent.Instance);
        }

        /// <summary>Returns every bound car to the pool; used when the lane graph is rebuilt or torn down.</summary>
        private void ReturnAllCars()
        {
            using (PerfTrace.Measure("Traffic: return all cars", this, log: false))
            {
                var gate = AgentVisualGate.Current;
                for (var i = _cars.Count - 1; i >= 0; i--)
                {
                    var car = _cars[i];
                    ReleaseWheelDust(car);
                    ReleaseCarVisual(car, gate);
                    _pool?.Return(car.Instance);
                }

                _cars.Clear();
                _carsById.Clear();
                _pendingSpawns.Clear();
            }
        }
    }
}
