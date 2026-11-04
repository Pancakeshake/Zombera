// StealthActions — the Unity-facing verb layer over the pure takedown / thievery rules. Stealth owns the rules,
// the roll, witnesses, alarm, noise, XP and standing; Melee owns the physical execution and Inventory owns loot.
//
// PUBLIC API (agreed with Direct Control; do not rename):
//   TryGetTakedownTarget / TryGetPickpocketTarget   (the shared per-frame target pick, StealthActions.Targeting.cs)
//   EvaluateTakedown / TryTakedown / EvaluatePickpocket / EvaluatePickpocketCivilian / TryPickpocket / TryPickpocketCivilian
//   RegisterExecutor / RegisterDownedQuery / RegisterLootSource / RegisterCivilianAdapter
using System;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Inventory;
using Zombera.Perception;

namespace Zombera.AI.Perception.Actions
{
    /// <summary>Live-world entry points for the stealth verbs. Statics are reset on domain reload.</summary>
    public static partial class StealthActions
    {
        /// <summary>Window in which a death is treated as the takedown that was just resolved (no Murder record).</summary>
        public const float TakedownDeathDedupeSeconds = 1f;

        private const int PendingCapacity = 8;
        private const int FallbackSeed = 12345;
        private const float DefaultTakedownReachMeters = 1.5f;

        private static ITakedownExecutor _executor;
        private static ITakedownDownedQuery _downedQuery;
        private static IPickpocketLootSource _lootSource;
        private static ICivilianStealthAdapter _civilianAdapter;
        private static PerceptionTuning _fallbackTuning;
        private static IRandomSource _fallbackRandom;
        private static ItemDefinition[] _pocketTable;
        private static string[] _heavyZombieNames = { "juggernaut", "brute", "heavy", "bloater", "tank" };
        private static float _takedownReachMeters = DefaultTakedownReachMeters;
        private static bool _noExecutorLogged;
        private static bool _noCivilianAdapterLogged;
        private static Unit _lastTakedownVictim;
        private static float _lastTakedownAt;
        private static PendingAct[] _pending;
        private static int _pendingCount;

        /// <summary>Resolved takedowns whose Start was published and whose Resolved is due at the end of the window.</summary>
        private struct PendingAct
        {
            public Unit Actor;
            public Unit Target;
            public int CivilianId;
            public int PersonId;
            public StealthActionKind Kind;
            public bool Success;
            public Vector3 Position;
            public float ResolveAt;
            public bool ReportWitnessAtResolve;
            public WitnessKind WitnessKind;
            public long VictimKey;
            public float WitnessSince;
        }

        // ── Registration seams ──────────────────────────────────────────────────────────────────────────

        public static void RegisterExecutor(ITakedownExecutor executor)
        {
            _executor = executor;
        }

        public static void RegisterDownedQuery(ITakedownDownedQuery query)
        {
            _downedQuery = query;
        }

        /// <summary>Last registration wins; the built-in pocket table is the fallback while none is registered.</summary>
        public static void RegisterLootSource(IPickpocketLootSource source)
        {
            if (_lootSource != null && source != null && !ReferenceEquals(_lootSource, source))
                Debug.Log("[StealthActions] pickpocket loot source replaced (last registration wins).");
            _lootSource = source;
        }

        public static void RegisterCivilianAdapter(ICivilianStealthAdapter adapter)
        {
            _civilianAdapter = adapter;
        }

        /// <summary>Clears the adapter only when it is still the registered one (safe teardown order).</summary>
        public static void UnregisterCivilianAdapter(ICivilianStealthAdapter adapter)
        {
            if (ReferenceEquals(_civilianAdapter, adapter)) _civilianAdapter = null;
        }

        /// <summary>The live civilian seam, or null when no crowd host has registered one (a fresh session).</summary>
        internal static ICivilianStealthAdapter CivilianAdapter => _civilianAdapter;

        /// <summary>
        ///     Built-in fallback table for a session with no loot source. A static class cannot carry a Unity
        ///     serialized field, so the content bootstrap pushes the table once (set before the first act).
        /// </summary>
        public static void ConfigurePocketTable(ItemDefinition[] items)
        {
            _pocketTable = items;
        }

        /// <summary>Names (case-insensitive substrings of the zombie's name) treated as heavy zombies.</summary>
        public static void ConfigureHeavyZombieNames(string[] names)
        {
            _heavyZombieNames = names ?? Array.Empty<string>();
        }

        /// <summary>Reach used when no executor provides one (metres).</summary>
        public static void ConfigureTakedownReach(float reachMeters)
        {
            _takedownReachMeters = reachMeters > 0f ? reachMeters : DefaultTakedownReachMeters;
        }

        // ── Takedown ────────────────────────────────────────────────────────────────────────────────────

        /// <summary>Pure query used by the HUD prompt and by Direct Control before it commits to an act.</summary>
        public static TakedownOpportunity EvaluateTakedown(Unit attacker, Unit target, TakedownMode mode)
        {
            if (attacker == null || target == null) return default;

            var tuning = CurrentTuning;
            var weapon = ResolveWeaponClass(attacker);
            var context = BuildTakedownContext(attacker, target, mode, weapon, tuning);
            return TakedownRules.Evaluate(in context, tuning);
        }

        /// <summary>
        ///     Resolves the rules, asks the registered executor to perform the act, then applies noise, alarm, XP,
        ///     witnesses and standing. Returns the rules' success — false when refused, unexecuted or failed.
        /// </summary>
        public static bool TryTakedown(Unit attacker, Unit target, TakedownMode mode)
        {
            if (attacker == null || target == null) return false;

            var tuning = CurrentTuning;
            var weapon = ResolveWeaponClass(attacker);
            var startedAt = GameNow;
            var targetPosition = target.transform.position;
            var victimKey = ResolveVictimKey(target);
            var context = BuildTakedownContext(attacker, target, mode, weapon, tuning);
            var outcome = TakedownRules.Resolve(in context, CurrentRandom, tuning);
            if (!outcome.Allowed) return false;

            if (_executor == null)
            {
                LogNoExecutorOnce();
                PublishResolved(attacker, target, -1, PopulationPersonIdOf(target), ResolveTakedownKind(mode),
                    outcome.Success, targetPosition);
                return false;
            }

            if (!_executor.Execute(attacker, target, in outcome, weapon)) return false;

            if (outcome.Success)
            {
                // Only a lethal takedown arms the death-dedupe (1.0 s): that window exists to stop the
                // assassination's own death reading as a second Murder. A knockout does not kill, so
                // arming it here would swallow a real murder committed within 1 s of the KO (rule 4).
                if (outcome.Mode == TakedownMode.Assassinate) NoteTakedownVictim(target);
                if (outcome.Mode == TakedownMode.Knockout) NoteKnockoutAttacker(target, attacker);
            }

            ApplyTakedownOutcome(attacker, target, in outcome, targetPosition, victimKey, startedAt);
            PublishTakedownAct(attacker, target, in outcome, targetPosition, victimKey, startedAt);
            return outcome.Success;
        }

        // ── Pickpocket ──────────────────────────────────────────────────────────────────────────────────

        /// <summary>Chance the act would succeed right now (the HUD prompt's percentage).</summary>
        public static float EvaluatePickpocket(Unit thief, Unit victim)
        {
            if (thief == null || victim == null) return 0f;

            var tuning = CurrentTuning;
            var context = BuildPickpocketContext(thief, victim, tuning);
            return ThieveryModel.SuccessChance(in context, tuning);
        }

        /// <summary>Chance a pickpocket against one crowd civilian would succeed (the HUD prompt's percentage).</summary>
        public static float EvaluatePickpocketCivilian(Unit thief, int civilianId)
        {
            if (thief == null) return 0f;

            var adapter = _civilianAdapter;
            if (adapter == null) return 0f;
            if (!adapter.TryGetCivilian(civilianId, out var civilian)) return 0f;

            var tuning = CurrentTuning;
            var context = BuildCivilianPickpocketContext(thief, in civilian, tuning);
            return ThieveryModel.SuccessChance(in context, tuning);
        }

        public static bool TryPickpocket(Unit thief, Unit victim)
        {
            if (thief == null || victim == null) return false;

            var tuning = CurrentTuning;
            var context = BuildPickpocketContext(thief, victim, tuning);
            var outcome = ThieveryModel.Resolve(in context, CurrentRandom, tuning);
            ApplyPickpocketOutcome(thief, victim, null, -1, PopulationPersonIdOf(victim), in outcome,
                victim.transform.position);
            return outcome.Success;
        }

        public static bool TryPickpocketCivilian(Unit thief, int civilianId)
        {
            if (thief == null) return false;

            var adapter = _civilianAdapter;
            if (adapter == null)
            {
                LogNoCivilianAdapterOnce();
                return false;
            }

            if (!adapter.TryGetCivilian(civilianId, out var civilian)) return false;

            var tuning = CurrentTuning;
            var context = BuildCivilianPickpocketContext(thief, in civilian, tuning);
            var outcome = ThieveryModel.Resolve(in context, CurrentRandom, tuning);
            ApplyPickpocketOutcome(thief, null, civilian, civilianId, civilian.PersonId, in outcome,
                civilian.Position);
            return outcome.Success;
        }

        // ── Session state / scheduling ──────────────────────────────────────────────────────────────────

        /// <summary>Publishes the Resolved event of any choke whose window has closed. Called by the host tick.</summary>
        public static void Tick(float gameNow)
        {
            if (_pendingCount == 0) return;

            for (var i = _pendingCount - 1; i >= 0; i--)
            {
                ref var pending = ref _pending[i];
                if (!StealthActionSchedule.IsDue(pending.ResolveAt, gameNow)) continue;

                if (pending.ReportWitnessAtResolve)
                    ReportLateWitnesses(in pending);
                PublishResolved(pending.Actor, pending.Target, pending.CivilianId, pending.PersonId,
                    pending.Kind, pending.Success, pending.Position);
                RemovePendingAt(i);
            }
        }

        /// <summary>
        ///     The tail of a choke window: whoever started watching during the ~2.5 s act is a witness too. The
        ///     dedupe window is the act's start, so observers already recorded are not written twice.
        /// </summary>
        private static void ReportLateWitnesses(in PendingAct pending)
        {
            if (pending.Actor == null) return;

            var perception = PerceptionService.Instance;
            if (perception == null) return;
            perception.ReportWitnessableAct(
                pending.Actor, pending.WitnessKind, pending.Position, pending.VictimKey, pending.WitnessSince);
        }

        /// <summary>True when a death on <paramref name="victim" /> is the takedown already recorded (no Murder).</summary>
        public static bool IsRecentTakedownVictim(Unit victim)
        {
            if (victim == null) return false;
            return WitnessClassification.IsRecentTakedown(
                ReferenceEquals(_lastTakedownVictim, victim), _lastTakedownAt, GameNow,
                TakedownDeathDedupeSeconds);
        }

        /// <summary>Drops scheduled Resolved events on world exit, so a choke cannot resolve into the next session.</summary>
        public static void ClearPending()
        {
            if (_pending != null)
            {
                for (var i = 0; i < _pendingCount; i++) _pending[i] = default;
            }

            _pendingCount = 0;
            _lastTakedownVictim = null;
            _lastTakedownAt = 0f;
            _knockoutAttackers?.Clear();
            ResetTargetingStatics();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsForDomainReload()
        {
            _executor = null;
            _downedQuery = null;
            _lootSource = null;
            _civilianAdapter = null;
            _pocketTable = null;
            _pendingCount = 0;
            _pending = null;
            _lastTakedownVictim = null;
            _lastTakedownAt = 0f;
            _knockoutAttackers = null;
            _noExecutorLogged = false;
            _noCivilianAdapterLogged = false;
            _takedownReachMeters = DefaultTakedownReachMeters;
            ResetTargetingStatics();
        }

        private static void NoteTakedownVictim(Unit target)
        {
            _lastTakedownVictim = target;
            _lastTakedownAt = GameNow;
        }

        private static void PublishTakedownAct(
            Unit attacker,
            Unit target,
            in TakedownOutcome outcome,
            Vector3 position,
            long victimKey,
            float startedAt)
        {
            var kind = ResolveTakedownKind(outcome.Mode);
            var personId = PopulationPersonIdOf(target);
            if (outcome.ActWindowSeconds <= 0f)
            {
                PublishResolved(attacker, target, -1, personId, kind, outcome.Success, position);
                return;
            }

            Publish(new StealthActionEvent
            {
                Actor = attacker,
                Target = target,
                CivilianId = -1,
                PersonId = personId,
                Kind = kind,
                Phase = StealthActionPhase.Start,
                Success = outcome.Success,
                Position = position
            });
            ScheduleResolved(new PendingAct
            {
                Actor = attacker,
                Target = target,
                CivilianId = -1,
                PersonId = personId,
                Kind = kind,
                Success = outcome.Success,
                Position = position,
                ResolveAt = StealthActionSchedule.ResolveTime(startedAt, outcome.ActWindowSeconds),
                ReportWitnessAtResolve = true,
                WitnessKind = outcome.Mode == TakedownMode.Assassinate
                    ? WitnessKind.Assassination
                    : WitnessKind.Knockout,
                VictimKey = victimKey,
                WitnessSince = startedAt
            });
        }

        private static void ScheduleResolved(in PendingAct act)
        {
            if (_pending == null) _pending = new PendingAct[PendingCapacity];

            if (_pendingCount >= _pending.Length)
            {
                // Never lose the outcome: with no slot free the act resolves immediately instead of silently.
                if (act.ReportWitnessAtResolve) ReportLateWitnesses(in act);
                PublishResolved(act.Actor, act.Target, act.CivilianId, act.PersonId, act.Kind, act.Success, act.Position);
                return;
            }

            _pending[_pendingCount] = act;
            _pendingCount++;
        }

        private static void RemovePendingAt(int index)
        {
            var last = _pendingCount - 1;
            _pending[index] = _pending[last];
            _pending[last] = default;
            _pendingCount = last;
        }

        private static void PublishResolved(
            Unit actor,
            Unit target,
            int civilianId,
            int personId,
            StealthActionKind kind,
            bool success,
            Vector3 position)
        {
            Publish(new StealthActionEvent
            {
                Actor = actor,
                Target = target,
                CivilianId = civilianId,
                PersonId = personId,
                Kind = kind,
                Phase = StealthActionPhase.Resolved,
                Success = success,
                Position = position
            });
        }

        private static void Publish(in StealthActionEvent stealthEvent)
        {
            CoreEventBus.PublishGlobal(stealthEvent);
        }

        private static StealthActionKind ResolveTakedownKind(TakedownMode mode)
        {
            return mode == TakedownMode.Assassinate
                ? StealthActionKind.TakedownAssassinate
                : StealthActionKind.TakedownKnockout;
        }

        private static TakedownWeaponClass ResolveWeaponClass(Unit attacker)
        {
            var executor = _executor;
            return executor != null ? executor.WeaponClassFor(attacker) : TakedownWeaponClass.Unarmed;
        }

        private static float ResolveReach(Unit attacker)
        {
            var executor = _executor;
            var reach = executor != null ? executor.ReachFor(attacker) : 0f;
            return reach > 0f ? reach : _takedownReachMeters;
        }

        private static long ResolveVictimKey(Unit victim)
        {
            var personId = PopulationPersonIdOf(victim);
            return WitnessKeyMath.VictimKey(personId, victim.gameObject.GetInstanceID());
        }

        private static int PopulationPersonIdOf(Unit unit)
        {
            return PopulationPersonId.Of(unit);
        }

        private static void LogNoExecutorOnce()
        {
            if (_noExecutorLogged) return;
            _noExecutorLogged = true;
            Debug.Log("[StealthActions] no takedown executor registered; the act resolves and publishes but nothing is executed.");
        }

        private static void LogNoCivilianAdapterOnce()
        {
            if (_noCivilianAdapterLogged) return;
            _noCivilianAdapterLogged = true;
            Debug.Log("[StealthActions] no civilian adapter registered; TryPickpocketCivilian needs the World crowd adapter.");
        }

        private static PerceptionTuning CurrentTuning
        {
            get
            {
                var service = PerceptionService.Instance;
                if (service != null && service.Tuning != null) return service.Tuning;
                return _fallbackTuning ??= PerceptionTuning.CreateDefault();
            }
        }

        private static IRandomSource CurrentRandom
        {
            get
            {
                var service = PerceptionService.Instance;
                if (service != null && service.Random != null) return service.Random;
                return _fallbackRandom ??= new XorShiftPerceptionRandom(FallbackSeed);
            }
        }

        private static int CurrentWorldSeed
        {
            get
            {
                var service = PerceptionService.Instance;
                return service != null ? service.WorldSeed : FallbackSeed;
            }
        }

        /// <summary>
        ///     The perception host's scaled clock, so a choke cannot resolve behind the pause menu. Without the host,
        ///     Time.time is the same kind of clock: scaled, and frozen at Time.timeScale 0.
        /// </summary>
        private static float GameNow
        {
            get
            {
                var service = PerceptionService.Instance;
                return service != null ? service.GameTime : Time.time;
            }
        }
    }
}
