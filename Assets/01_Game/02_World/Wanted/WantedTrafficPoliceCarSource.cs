// w3b-traffic adapter — Traffic's directed-car surface. Ships only in w3b-traffic.diff because the main
// stack has no TrafficSystem. The service requests a police/armed car, waits for CarArrived and spawns the
// officers on the curb/door side it reports.
using System;
using UnityEngine;
using Zombera.World.Traffic;

namespace Zombera.Wanted.Host
{
    public sealed class WantedTrafficPoliceCarSource : IPoliceCarSource
    {
        private TrafficSystem _bound;

        public bool IsAvailable
        {
            get
            {
                EnsureBound();
                return _bound != null;
            }
        }

        public event Action<int, Vector3, Vector3> CarArrived;
        public event Action<int> CarFailed;

        public bool TryRequestCar(Vector3 destination, int stars, out int carId)
        {
            carId = -1;
            EnsureBound();
            if (_bound == null) return false;
            VehicleKind kind = stars >= 4 ? VehicleKind.ArmedResponse : VehicleKind.Police;
            carId = _bound.RequestDirectedCar(kind, destination, stars);
            return carId >= 0;
        }

        public bool ReleaseCar(int carId)
        {
            EnsureBound();
            return _bound != null && _bound.ReleaseDirectedCar(carId);
        }

        private void EnsureBound()
        {
            TrafficSystem system = TrafficSystem.Active;
            if (ReferenceEquals(_bound, system)) return;
            Unbind();
            _bound = system;
            if (_bound == null) return;
            _bound.CarArrived += HandleArrived;
            _bound.DirectedCarFailed += HandleFailed;
        }

        private void Unbind()
        {
            if (_bound == null) return;
            _bound.CarArrived -= HandleArrived;
            _bound.DirectedCarFailed -= HandleFailed;
            _bound = null;
        }

        private void HandleArrived(int carId, Vector3 curbPoint, Vector3 doorSide)
        {
            CarArrived?.Invoke(carId, curbPoint, doorSide);
        }

        private void HandleFailed(int carId)
        {
            CarFailed?.Invoke(carId);
        }
    }
}
