using UnityEngine;
using Zombera.Visibility;

namespace Zombera.World.Traffic
{
    // The carjack hook: one bound car leaves the pure simulation and the binding, keeps its pooled
    // instance and is handed to the caller. It is never returned to the pool, so the caller owns it.
    public sealed partial class TrafficSystem
    {
        [Header("Carjack")]
        [Tooltip("A car may only be detached at or below this speed, so a moving car cannot be carjacked.")]
        [SerializeField, Min(0f)] private float _detachMaxSpeedMetersPerSecond = 0.5f;

        /// <summary>
        ///     Raised after a successful detach with the car id and the instance the caller now owns. The
        ///     car is already out of the simulation, the binding and the pool at this point.
        /// </summary>
        public event System.Action<int, GameObject> CarDetached;

        /// <summary>
        ///     Takes a stopped, bound, non-bike car out of traffic. False with a null
        ///     <paramref name="instance" /> when the id is not a bound active car (pending/unbound spawns
        ///     included), the car is a bike, or its cached speed (the same value
        ///     <see cref="TrafficCarSnapshot.SpeedMetersPerSecond" /> exposes) is above
        ///     <see cref="_detachMaxSpeedMetersPerSecond" />. On success the car is removed from the pure
        ///     simulation without a despawn report (so the instance is not recycled), the binding forgets
        ///     it, its visual gate is released, and <see cref="CarDetached" /> fires. A directed car also
        ///     reports <c>DirectedCarFailed</c> exactly once through the simulation's next step.
        /// </summary>
        public bool TryDetachCar(int carId, out GameObject instance)
        {
            instance = null;
            if (_simulation == null) return false;
            if (!_carsById.TryGetValue(carId, out var agent)) return false;
            if (agent.Instance == null) return false;
            // The same bike test TrafficCarSnapshot.IsBike and the rider binding use: a prefab that
            // carries a rider is a bike and cannot be carjacked.
            if (agent.RiderAttachment != null) return false;
            if (agent.SpeedMetersPerSecond > _detachMaxSpeedMetersPerSecond) return false;
            // A slow U-turn or its presentation blend can be at/under the speed gate; never hand out
            // an instance whose transform is still being smoothed away from the gameplay pose.
            if (agent.IsUTurning) return false;
            if (!_simulation.TryRemoveCar(carId)) return false;

            _carsById.Remove(carId);
            _cars.Remove(agent);
            ReleaseWheelDust(agent);
            instance = agent.Instance;

            // Show the car and drop both gate keys; the pool is deliberately not touched.
            var gate = AgentVisualGate.Current;
            ReleaseCarVisual(agent, gate);
            gate?.Forget(AgentVisualKind.Car, carId);
            gate?.Forget(AgentVisualKind.Rider, carId);

            CarDetached?.Invoke(carId, instance);
            return true;
        }
    }
}
