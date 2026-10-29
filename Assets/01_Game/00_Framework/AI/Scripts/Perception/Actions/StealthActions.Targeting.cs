// StealthActions.Targeting — the ONE stealth target pick that the HUD prompt and Direct Control's F/G keys
// share. A candidate must be within the verb's reach AND inside the attacker's +-50 deg front cone (the
// attacker has to face the target); the score is angle-weighted distance (StealthTargetScoring). The
// victim-rear gate stays where it belongs, in TakedownRules / PickpocketRules.
//
// The pick is memoised per (attacker, Time.frameCount, kind) so the HUD and the key press in one frame read the
// same answer. Buffers and caches are created lazily, never in a field initializer.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Perception;
using Zombera.Systems;

namespace Zombera.AI.Perception.Actions
{
    public static partial class StealthActions
    {
        /// <summary>
        ///     Pickpocket reach in metres. The perception core carries NO thievery reach constant — TheftContext
        ///     has no distance field at all (range is a host concern) — so this host-side value matches the
        ///     takedown default: arm's length, 1.5 m (= melee's LegacyMeleeReachMeters).
        /// </summary>
        public const float PickpocketReachMeters = DefaultTakedownReachMeters;

        private const int PickKindTakedown = 0;
        private const int PickKindPickpocket = 1;

        private static StealthTargetPickCache<Unit> _takedownPicks;
        private static StealthTargetPickCache<PickpocketTarget> _pickpocketPicks;
        private static List<Unit> _targetPickBuffer;
        private static List<CivilianProbe> _civilianPickBuffer;

        /// <summary>A pickpocket pick is either a Unit victim or one crowd civilian id (never both).</summary>
        private readonly struct PickpocketTarget
        {
            public PickpocketTarget(Unit victim, int civilianId)
            {
                Victim = victim;
                CivilianId = civilianId;
            }

            public Unit Victim { get; }

            public int CivilianId { get; }

            public bool HasTarget => Victim != null || CivilianId >= 0;

            public static PickpocketTarget None => new PickpocketTarget(null, -1);
        }

        // ── Public picks ─────────────────────────────────────────────────────────────────────────────────

        /// <summary>
        ///     Best Unit to take down right now: within the takedown reach and inside the attacker's front cone.
        ///     True even when the opportunity is not Allowed (the HUD explains why / shows 0 %); false only when
        ///     no candidate exists.
        /// </summary>
        public static bool TryGetTakedownTarget(Unit attacker, out Unit target)
        {
            target = null;
            if (attacker == null) return false;

            var cache = _takedownPicks ??= new StealthTargetPickCache<Unit>();
            var attackerId = attacker.GetInstanceID();
            var frame = Time.frameCount;
            if (cache.TryGet(attackerId, frame, PickKindTakedown, out var cached))
            {
                target = cached;
                return target != null;
            }

            PickTakedownTarget(attacker, out target);
            cache.Store(attackerId, frame, PickKindTakedown, target);
            return target != null;
        }

        /// <summary>
        ///     Best pickpocket mark right now: a non-zombie Unit, or a crowd civilian through the registered
        ///     <see cref="ICivilianStealthAdapter" />; the better angle-weighted score of the two wins. A Unit
        ///     victim leaves <paramref name="civilianId" /> at -1; a civilian leaves <paramref name="victim" /> null.
        /// </summary>
        public static bool TryGetPickpocketTarget(Unit thief, out Unit victim, out int civilianId)
        {
            victim = null;
            civilianId = -1;
            if (thief == null) return false;

            var cache = _pickpocketPicks ??= new StealthTargetPickCache<PickpocketTarget>();
            var thiefId = thief.GetInstanceID();
            var frame = Time.frameCount;
            if (!cache.TryGet(thiefId, frame, PickKindPickpocket, out var cached))
            {
                cached = PickPickpocketTarget(thief);
                cache.Store(thiefId, frame, PickKindPickpocket, cached);
            }

            victim = cached.Victim;
            civilianId = cached.CivilianId;
            return cached.HasTarget;
        }

        // ── Candidate search ─────────────────────────────────────────────────────────────────────────────

        private static void PickTakedownTarget(Unit attacker, out Unit target)
        {
            target = null;
            var manager = UnitManager.Instance;
            if (manager == null) return;

            var buffer = EnsureTargetBuffer();
            var reach = ResolveReach(attacker);
            var attackerPosition = attacker.transform.position;
            manager.FindNearbyUnits(attackerPosition, reach, buffer);

            var attackerPoint = ToPVec2(attackerPosition);
            var yaw = YawDegrees(attacker.transform.forward);
            var bestScore = float.MaxValue;

            for (var i = 0; i < buffer.Count; i++)
            {
                var candidate = buffer[i];
                if (!IsStealthCandidate(attacker, candidate)) continue;
                if (!StealthTargetScoring.TryScore(yaw, attackerPoint, ToPVec2(candidate.transform.position),
                        out var score)) continue;
                if (score >= bestScore) continue;

                bestScore = score;
                target = candidate;
            }
        }

        private static PickpocketTarget PickPickpocketTarget(Unit thief)
        {
            var manager = UnitManager.Instance;
            if (manager == null) return PickpocketTarget.None;

            var thiefPosition = thief.transform.position;
            var thiefPoint = ToPVec2(thiefPosition);
            var yaw = YawDegrees(thief.transform.forward);

            var buffer = EnsureTargetBuffer();
            manager.FindNearbyUnits(thiefPosition, PickpocketReachMeters, buffer);
            var unitVictim = FindBestUnitVictim(thief, thiefPoint, yaw, buffer, out var bestScore);

            var civilianId = FindBestCivilian(thiefPosition, thiefPoint, yaw, bestScore, out var civilianScore);
            if (civilianId < 0)
                return unitVictim != null ? new PickpocketTarget(unitVictim, -1) : PickpocketTarget.None;
            if (unitVictim == null || civilianScore < bestScore) return new PickpocketTarget(null, civilianId);
            return new PickpocketTarget(unitVictim, -1);
        }

        private static Unit FindBestUnitVictim(
            Unit thief,
            PVec2 thiefPoint,
            float yaw,
            List<Unit> buffer,
            out float bestScore)
        {
            Unit best = null;
            bestScore = float.MaxValue;
            for (var i = 0; i < buffer.Count; i++)
            {
                var candidate = buffer[i];
                if (!IsStealthCandidate(thief, candidate)) continue;
                if (candidate.Role == UnitRole.Zombie) continue;

                if (!StealthTargetScoring.TryScore(yaw, thiefPoint, ToPVec2(candidate.transform.position),
                        out var score)) continue;
                if (score >= bestScore) continue;

                bestScore = score;
                best = candidate;
            }

            return best;
        }

        /// <summary>Nearest-in-cone civilian, or -1 when none scores below <paramref name="ceiling" />.</summary>
        private static int FindBestCivilian(
            Vector3 thiefPosition,
            PVec2 thiefPoint,
            float yaw,
            float ceiling,
            out float bestScore)
        {
            bestScore = ceiling;
            var adapter = _civilianAdapter;
            if (adapter == null) return -1;

            var buffer = EnsureCivilianBuffer();
            adapter.FindCiviliansNear(thiefPosition, PickpocketReachMeters, buffer);

            var bestId = -1;
            for (var i = 0; i < buffer.Count; i++)
            {
                var civilian = buffer[i];
                if (!StealthTargetScoring.TryScore(yaw, thiefPoint, ToPVec2(civilian.Position), out var score)) continue;
                if (score >= bestScore) continue;

                bestScore = score;
                bestId = civilian.Id;
            }

            return bestId;
        }

        /// <summary>Shared exclusions: never self, never the player's own, never a dead or already-downed body.</summary>
        private static bool IsStealthCandidate(Unit attacker, Unit candidate)
        {
            if (candidate == null || candidate == attacker) return false;
            if (candidate.Role == UnitRole.Player || candidate.Role == UnitRole.SquadMember) return false;
            if (!candidate.IsAlive) return false;
            return !IsTargetDowned(candidate);
        }

        private static List<Unit> EnsureTargetBuffer()
        {
            return _targetPickBuffer ??= new List<Unit>(32);
        }

        private static List<CivilianProbe> EnsureCivilianBuffer()
        {
            return _civilianPickBuffer ??= new List<CivilianProbe>(32);
        }

        /// <summary>Drops the per-frame picks and their buffers (world exit, domain reload).</summary>
        private static void ResetTargetingStatics()
        {
            _takedownPicks = null;
            _pickpocketPicks = null;
            _targetPickBuffer = null;
            _civilianPickBuffer = null;
        }
    }
}
