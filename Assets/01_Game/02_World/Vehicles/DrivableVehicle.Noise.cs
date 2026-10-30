// Scope: engine, horn and crash NoiseEvent publication through the shared one-per-second-per-source gates.
using UnityEngine;
using Zombera.Audio;
using Zombera.Core;
using Zombera.Driving;

namespace Zombera.World.Vehicles
{
    public sealed partial class DrivableVehicle
    {
        private void TickNoise(bool horn)
        {
            if (_driver == null) return;

            if (_engineGate.TryFire(Time.time))
            {
                CoreEventBus.PublishGlobal(new NoiseEvent
                {
                    Position = transform.position,
                    Radius = DrivingNoise.EngineRadius(_state.Speed, _tuning, in _effects, _drivingTuning),
                    NoiseType = NoiseType.Engine,
                    Source = gameObject
                });
            }

            if (!horn) return;
            if (!_hornGate.TryFire(Time.time)) return;

            SfxVehicleOneShots.PlayHorn(transform.position);
            PublishHornNoise();
        }

        private void PublishHornNoise()
        {
            CoreEventBus.PublishGlobal(new NoiseEvent
            {
                Position = transform.position,
                Radius = _drivingTuning.HornRadius,
                NoiseType = NoiseType.Horn,
                Source = gameObject
            });
        }

        private void PublishCrashNoise()
        {
            CoreEventBus.PublishGlobal(new NoiseEvent
            {
                Position = transform.position,
                Radius = _drivingTuning.CrashRadius,
                NoiseType = NoiseType.Crash,
                Source = gameObject
            });
        }
    }
}
