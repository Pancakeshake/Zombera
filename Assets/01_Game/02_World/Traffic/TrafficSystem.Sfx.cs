using System;
using UnityEngine;

namespace Zombera.World.Traffic
{
    // The read-only SFX façade of the traffic binding: the static active instance, allocation-free
    // snapshots of the bound cars and the honk event forwarded from the pure simulation. Nothing here
    // changes what traffic does.
    public sealed partial class TrafficSystem
    {
        /// <summary>The most recently enabled system, or null. Set in OnEnable, cleared in OnDisable.</summary>
        public static TrafficSystem Active { get; private set; }

        /// <summary>Raised once per simulation honk with the car id and its world position.</summary>
        public event Action<int, Vector3> CarHonked;

        /// <summary>
        ///     Copies the bound car at <paramref name="index" />; the index is stable within a frame and pending
        ///     spawns are skipped. False out of range or when the instance is gone.
        /// </summary>
        public bool TryGetActiveCar(int index, out TrafficCarSnapshot car)
        {
            if ((uint)index >= (uint)_cars.Count)
            {
                car = default;
                return false;
            }

            return TryBuildSnapshot(_cars[index], out car);
        }

        /// <summary>
        ///     Copies the bound car with <paramref name="carId" />, looked up through the id map (no scan).
        ///     Same snapshot and failure rules as <see cref="TryGetActiveCar" />: false when the id is
        ///     unknown, unbound or the instance is gone.
        /// </summary>
        public bool TryGetCarById(int carId, out TrafficCarSnapshot car)
        {
            if (!_carsById.TryGetValue(carId, out var agent))
            {
                car = default;
                return false;
            }

            return TryBuildSnapshot(agent, out car);
        }

        private static bool TryBuildSnapshot(TrafficCarAgent agent, out TrafficCarSnapshot car)
        {
            if (agent.Instance == null)
            {
                car = default;
                return false;
            }

            var attachment = agent.RiderAttachment;
            car = new TrafficCarSnapshot(agent.Id, agent.Instance.transform, attachment != null,
                attachment != null && attachment.HasRider, agent.SpeedMetersPerSecond,
                agent.IsBlockedByPlayer, agent.IsUTurning, agent.IsBlockedByPerson);
            return true;
        }

        private void OnEnable()
        {
            Active = this;
        }

        private void OnDisable()
        {
            ReleaseAllWheelDust();
            if (Active == this) Active = null;
        }

        /// <summary>Copies the pure car's per-step state onto its bound agent; runs once per car per frame.</summary>
        private void CacheCarSnapshotState(TrafficSimCar car, TrafficCarAgent agent)
        {
            agent.SpeedMetersPerSecond = car.Kinematics.Speed;
            agent.IsBlockedByPlayer = car.PlayerBlockedLastTick;
            agent.IsBlockedByPerson = car.PersonBlockedLastTick;
            agent.IsUTurning = car.IsTurningAround || _simulation.IsPostTurnPresentationBlending(car);
        }

        /// <summary>Forwards this step's honks; the pure list is cleared by the next Step, so read it same-frame.</summary>
        private void RaiseHonkEvents()
        {
            var honked = _simulation.HonkedThisStep;
            for (var i = 0; i < honked.Count; i++)
            {
                var honk = honked[i];
                CarHonked?.Invoke(honk.CarId, honk.Position);
            }
        }
    }
}
