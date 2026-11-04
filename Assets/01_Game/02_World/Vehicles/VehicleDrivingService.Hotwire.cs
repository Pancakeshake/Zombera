// Scope: hotwire resolution, the hold session, the alarm noise window and the owned/parked entry decision.
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.Vehicles;
using Zombera.Core;
using Zombera.Driving;

namespace Zombera.World.Vehicles
{
    public sealed partial class VehicleDrivingService
    {
        private const float AlarmDurationSeconds = 8f;

        /// <summary>
        ///     Entry for one index candidate: an owned car seats at once, a parked car starts a hotwire hold. Returns
        ///     false when another session or a driver already owns the seat.
        /// </summary>
        public bool BeginEntry(Unit actor, int index)
        {
            if (actor == null || _driver != null || _hotwireSession.IsRunning || _actionSession.IsRunning) return false;
            if (actor.Health != null && actor.Health.IsDead) return false;

            if (TryGetIndexVehicle(index, out var owned) && owned != null)
            {
                if (owned.IsDisabled) return false;
                return Enter(actor, owned.transform, VehicleEntryKind.Owned);
            }

            if (!TryGetIndexTransform(index, out var car) || car == null) return false;

            var stats = actor.Stats;
            var level = stats != null ? stats.GetStatLevel(UnitStatKey.Electrician) : 1;
            var outcome = HotwireRules.Resolve(
                new HotwireContext { ElectricianLevel = level, IsLocked = true },
                _rng,
                _drivingTuning);

            _hotwireActor = actor;
            _hotwireCar = car;
            _hotwireOutcome = outcome;
            _hotwireDamaged = false;
            _hotwireSession.Begin(
                outcome.Seconds,
                actor.transform.position.x,
                actor.transform.position.z,
                HotwireCancelDistance);

            if (actor.Health != null) actor.Health.Damaged += OnHotwireActorDamaged;

            ShowHotwireProgress(true, actor.transform);
            if (outcome.AlarmTriggered) StartAlarm(car);
            return true;
        }

        private void TickHotwire(float dt)
        {
            if (!_hotwireSession.IsRunning) return;

            var actor = _hotwireActor;
            var car = _hotwireCar;
            if (actor == null || car == null)
            {
                CancelHotwire();
                return;
            }

            var position = actor.transform.position;
            var tick = _hotwireSession.Tick(dt, position.x, position.z, _hotwireDamaged);
            _hotwireDamaged = false;
            if (tick == HotwireTick.Running)
            {
                UpdateHotwireProgress();
                return;
            }

            if (tick == HotwireTick.Completed)
            {
                CompleteHotwire(actor, car);
                return;
            }

            EndHotwireSession();
        }

        private void CompleteHotwire(Unit actor, Transform car)
        {
            var outcome = _hotwireOutcome;
            var entered = Enter(actor, car, VehicleEntryKind.Hotwire);
            if (entered && outcome.Xp > 0f)
            {
                var stats = actor.Stats;
                if (stats != null) stats.RecordElectricianExperience(outcome.Xp);
            }

            EndHotwireSession();
        }

        private void TickAlarm(float dt)
        {
            if (_alarmRemaining <= 0f) return;

            _alarmRemaining -= dt;
            var car = _alarmCar;
            if (car == null || _alarmRemaining <= 0f)
            {
                _alarmRemaining = 0f;
                _alarmCar = null;
                return;
            }

            if (!_alarmGate.TryFire(Time.time)) return;
            PublishAlarmNoise(car);
        }

        private void StartAlarm(Transform car)
        {
            _alarmRemaining = AlarmDurationSeconds;
            _alarmCar = car;
            _alarmGate.Reset();

            CoreEventBus.PublishGlobal(new VehicleAlarmEvent
            {
                Vehicle = car.gameObject,
                VehicleKey = car.gameObject.GetInstanceID(),
                Position = car.position
            });

            if (!_alarmGate.TryFire(Time.time)) return;
            PublishAlarmNoise(car);
        }

        private void PublishAlarmNoise(Transform car)
        {
            CoreEventBus.PublishGlobal(new NoiseEvent
            {
                Position = car.position,
                Radius = _drivingTuning.AlarmRadius,
                NoiseType = NoiseType.Horn,
                Source = car.gameObject
            });
        }

        private void OnHotwireActorDamaged(float amount)
        {
            _hotwireDamaged = true;
        }

        private void CancelHotwire()
        {
            _hotwireSession.Cancel();
            EndHotwireSession();
        }

        private void EndHotwireSession()
        {
            var actor = _hotwireActor;
            if (actor != null && actor.Health != null) actor.Health.Damaged -= OnHotwireActorDamaged;

            _hotwireActor = null;
            _hotwireCar = null;
            _hotwireDamaged = false;
            ShowHotwireProgress(false, null);
        }

        private void ShowHotwireProgress(bool visible, Transform target)
        {
            if (_hotwireUi == null) return;

            if (!visible)
            {
                HideProgressUi();
                return;
            }

            _actionMessageRemaining = 0f;
            _hotwireUi.SetTarget(target);
            _hotwireUi.SetVerb(HotwireVerb);
            _hotwireUi.ClearMessage();
            _hotwireUi.SetVisible(true);
            _hotwireUi.SetProgress(_hotwireSession.RemainingSeconds, _hotwireSession.Progress01);
        }

        private void UpdateHotwireProgress()
        {
            if (_hotwireUi == null) return;

            _hotwireUi.SetProgress(_hotwireSession.RemainingSeconds, _hotwireSession.Progress01);
        }
    }
}
