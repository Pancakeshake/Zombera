// Squad-wide body needs host: one BodyState per player or squad unit, advanced by the game clock.
// The pure rules live in Zombera.Needs; this file only wires them to units, health and items.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters.Work;
using Zombera.Needs;
using Zombera.Systems;

namespace Zombera.Characters
{
    /// <summary>
    ///     Holds a <see cref="BodyState" /> per player or squad <see cref="Unit" /> and advances it on
    ///     the game clock. It owns no timer: the world host calls <see cref="AdvanceHours" /> once per
    ///     game hour, so a clock jump catches up in whole hours.
    /// </summary>
    public sealed partial class SquadBodyService : MonoBehaviour
    {
        private const string RootName = "[SquadBodyService]";

        private static SquadBodyService _instance;
        private static bool _loggedInstall;

        private readonly Dictionary<Unit, BodyState> _bodies = new();
        private readonly List<Unit> _unitBuffer = new(32);
        private readonly List<Unit> _staleBuffer = new(8);

        private BodyTuning _tuning;
        private FoodTable _foods;

        /// <summary>The live service, or null before the world host or the save loader installed it.</summary>
        public static SquadBodyService Instance => _instance;

        /// <summary>Squad-wide ration setting. Persisted in <c>GameSaveData.rationPolicy</c>.</summary>
        public RationPolicy Ration { get; set; } = RationPolicy.Normal;

        /// <summary>
        ///     Finds the host or installs one. Idempotent and logged once, because both the save
        ///     loader and the world host reach for it and either may be first.
        /// </summary>
        public static SquadBodyService EnsureInstalled()
        {
            if (_instance != null)
            {
                return _instance;
            }

            var existing = FindFirstObjectByType<SquadBodyService>(FindObjectsInactive.Include);
            if (existing != null)
            {
                _instance = existing;
                return _instance;
            }

            var root = new GameObject(RootName);
            _instance = root.AddComponent<SquadBodyService>();
            if (!_loggedInstall)
            {
                _loggedInstall = true;
                Debug.Log("[SquadBodyService] Installed by the first caller; the world host drives AdvanceHours.");
            }

            return _instance;
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(this);
                return;
            }

            _instance = this;
            EnsureData();
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
            }
        }

        /// <summary>
        ///     Advances every tracked body by <paramref name="hours" />, in one-hour steps. Skips dead
        ///     units and anyone who is not the player or a squad member; civilians and zombies get no
        ///     state at all.
        /// </summary>
        public void AdvanceHours(double hours)
        {
            if (!NeedsSwitch.ShouldAdvance(hours))
            {
                return;
            }

            EnsureData();
            CollectTrackedUnits();
            for (var i = 0; i < _unitBuffer.Count; i++)
            {
                var unit = _unitBuffer[i];
                if (unit == null)
                {
                    continue;
                }

                if (!IsSquadUnit(unit))
                {
                    _bodies.Remove(unit);
                    continue;
                }

                if (unit.Health == null || unit.Health.IsDead)
                {
                    continue;
                }

                AdvanceUnit(unit, GetOrCreateBody(unit), hours);
            }

            RemoveDestroyedBodies();
        }

        private void AdvanceUnit(Unit unit, BodyState body, double hours)
        {
            // One step per hour, so the activity band, the drain and a meal are evaluated on the
            // same cadence the game clock delivers.
            var remaining = hours;
            while (remaining > 0.0)
            {
                var step = remaining > 1.0 ? 1.0 : remaining;
                AdvanceUnitHour(unit, body, step);
                remaining -= step;
            }
        }

        private void AdvanceUnitHour(Unit unit, BodyState body, double hours)
        {
            if (unit.Health == null || unit.Health.IsDead)
            {
                return;
            }

            var activity = BodyActivityRules.Choose(HasJob(unit), IsMoving(unit));
            var drain = BodyModel.AdvanceMany(body, hours, activity, Ration, _tuning);

            // Needs drain bypasses Toughness, damage XP and the AI damage reaction; Kill still owns death.
            if (drain > 0f)
            {
                unit.Health.ApplyNeedsDrain(drain);
            }

            ApplyEffects(unit, body);
            AutoEatAndDrink(unit, body);
        }

        private static bool IsSquadUnit(Unit unit)
        {
            if (unit == null)
            {
                return false;
            }

            // The player and every recruited member carry SquadMember; civilians, bandits and
            // zombies do not get a body state.
            return unit.Role == UnitRole.Player || unit.TryGetComponent(out SquadMember _);
        }

        private static bool HasJob(Unit unit)
        {
            // The cheap read: WorkManager's status already resolves the worker's board claim, and
            // Working is false while blocked, asleep, on orders or under direct control.
            var work = WorkManager.Instance;
            if (work == null || !unit.TryGetComponent(out SquadMember member))
            {
                return false;
            }

            return work.TryGetWorkerId(member, out var workerId) && work.GetStatus(workerId).Working;
        }

        private static bool IsMoving(Unit unit)
        {
            var controller = unit.Controller;
            return controller != null && (controller.IsMoving || controller.HasMoveTarget);
        }

        private void CollectTrackedUnits()
        {
            _unitBuffer.Clear();
            var manager = UnitManager.Instance;
            if (manager != null)
            {
                manager.GetAllActiveUnits(_unitBuffer);
            }
        }

        private void RemoveDestroyedBodies()
        {
            _staleBuffer.Clear();
            foreach (var pair in _bodies)
            {
                if (pair.Key == null)
                {
                    _staleBuffer.Add(pair.Key);
                }
            }

            for (var i = 0; i < _staleBuffer.Count; i++)
            {
                _bodies.Remove(_staleBuffer[i]);
            }
        }

        private BodyState GetOrCreateBody(Unit unit)
        {
            if (_bodies.TryGetValue(unit, out var body))
            {
                return body;
            }

            body = CreateBody(unit);
            _bodies.Add(unit, body);
            ApplyEffects(unit, body);
            return body;
        }

        private static void ApplyEffects(Unit unit, BodyState body)
        {
            // Off means no reader changes at all: every body reader keeps its all-ones default.
            if (!NeedsSwitch.Enabled)
            {
                return;
            }

            var stats = unit.Stats;
            if (stats != null)
            {
                stats.SetBodyEffects(BodyEffects.For(body));
            }
        }
    }
}
