using UnityEngine;

namespace Zombera.World.Traffic
{
    // The Unity binding half of directed (police/armed-response) cars: the request/release surface, the
    // live-graph routing query, the arrival/failure events, the catalog-or-Sedan prefab choice and the
    // Sedan-plus-tint stand-in.
    public sealed partial class TrafficSystem
    {
        /// <summary>
        ///     Raised when a directed car parks at its goal kerb. The point is world-space and grounded to
        ///     the road surface (the same height sampler the car binding uses); the door side is the unit
        ///     horizontal vector from the car toward the sidewalk.
        /// </summary>
        public event System.Action<int, Vector3, Vector3> CarArrived;

        /// <summary>Raised when a directed car's route broke and could not be rebuilt.</summary>
        public event System.Action<int> DirectedCarFailed;

        /// <summary>
        ///     Asks for a police/armed car to drive to <paramref name="destination" />. Returns the new car
        ///     id, or -1 when there is no live simulation, the directed cap is full, or no spawn lane has a
        ///     route. <paramref name="priority" /> is carried on the car for the service and future
        ///     pre-emption; it does not change the cap ordering today.
        /// </summary>
        public int RequestDirectedCar(VehicleKind kind, Vector3 destination, float priority)
        {
            return _simulation != null
                ? _simulation.RequestDirectedCar(kind, destination, priority)
                : -1;
        }

        /// <summary>Returns a parked directed car to ambient traffic; false when the id is not directed.</summary>
        public bool ReleaseDirectedCar(int carId)
        {
            return _simulation != null && _simulation.ReleaseDirectedCar(carId);
        }

        /// <summary>Number of cars currently owned by directed requests.</summary>
        public int DirectedCarCount => _simulation != null ? _simulation.DirectedCarCount : 0;

        /// <summary>A* route query against the live lane graph.</summary>
        public bool TryFindRoute(Vector3 from, Vector3 to, TrafficRoute route)
        {
            var graph = _graph;
            return graph != null && !graph.IsEmpty &&
                   TrafficRouting.TryFindRoute(graph, from, to, route);
        }

        /// <summary>Route length in metres against the live lane graph, or -1 when there is no route.</summary>
        public float RouteLengthMeters(Vector3 from, Vector3 to, TrafficRoute scratch)
        {
            var graph = _graph;
            if (graph == null || graph.IsEmpty) return -1f;
            return TrafficRouting.RouteLengthMeters(graph, from, to, scratch);
        }

        /// <summary>Fires the pure simulation's arrival/failure lists as C# events once per tick.</summary>
        private void RaiseDirectedEvents()
        {
            if (_simulation == null) return;

            var arrivals = _simulation.ArrivedThisStep;
            for (var i = 0; i < arrivals.Count; i++)
            {
                var arrival = arrivals[i];
                // The pure simulation is XZ-only; ground the kerb point exactly like the car binding
                // grounds every car, so a consumer's spawn/path query starts on the road, not at y = 0.
                var grounded = new Vector3(arrival.CurbPoint.x, SampleHeight(arrival.CurbPoint),
                    arrival.CurbPoint.z);
                CarArrived?.Invoke(arrival.CarId, grounded, arrival.DoorSide);
            }

            var failures = _simulation.FailedThisStep;
            for (var i = 0; i < failures.Count; i++) DirectedCarFailed?.Invoke(failures[i]);
        }

        /// <summary>
        ///     The catalog's police prefab for a directed Police request, otherwise the Sedan stand-in.
        ///     ArmedResponse keeps the Sedan so its look is unchanged. The stand-in is resolved within the
        ///     ambient range only, so a reordered asset list cannot accidentally hand out the police model
        ///     as a tinted civilian.
        /// </summary>
        private int ResolveDirectedPrefabIndex(VehicleKind kind)
        {
            if (_prefabs.Length == 0) return -1;
            return TrafficPrefabPolicy.ResolveDirectedPrefabIndex(kind, _policePrefabIndex,
                ResolveSedanStandInIndex());
        }

        /// <summary>
        ///     Paints a directed instance with a lazily created <see cref="MaterialPropertyBlock" />. The
        ///     block is never created in a field initializer, and the variant-keyed pool keeps it off
        ///     ambient Sedans.
        /// </summary>
        private void ApplyDirectedTint(GameObject instance, VehicleKind kind)
        {
            if (instance == null || kind == VehicleKind.Civilian) return;

            var color = kind == VehicleKind.Police ? policeBodyTint : armedResponseBodyTint;
            var block = new MaterialPropertyBlock();
            var renderers = instance.GetComponentsInChildren<Renderer>(true);
            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null) continue;
                renderer.GetPropertyBlock(block);
                block.SetColor("_BaseColor", color);
                block.SetColor("_Color", color);
                renderer.SetPropertyBlock(block);
            }
        }
    }
}
