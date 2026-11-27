// SquadOrderRules.cs — the tick decision and the retreat/assist geometry from SquadController.
//
// Every rule carries its live file:line. `SquadOrderRules` is a mirror, not a fork: the live
// MonoBehaviour still runs the same logic in Unity. Two pieces are deliberately not mirrored because
// they need Unity/NavMesh and belong to later steps:
//   * perception (FindNearbyEnemies / FindNearbyAllies + HasLineOfSightToTransform) is caller-supplied;
//   * MoveTo -> NavMesh sampling + SetDestination is a STEP-C DEPENDENCY (see MoveIntent, which only
//     carries the intent state, not the agent).

using System.Collections.Generic;
using Vector3 = System.Numerics.Vector3;
using Vector2 = System.Numerics.Vector2;

namespace Zombera.Sim.Squad
{
    /// <summary>Ordered by priority: Retreat beats Attack beats Assist beats Stop (SquadController.cs:87-101).</summary>
    public enum SquadIntent
    {
        None = 0,
        Stop = 1,
        Assist = 2,
        Attack = 3,
        Retreat = 4
    }

    /// <summary>One nearby ally as the assist rule sees it (UnitHealth + transform.position).</summary>
    public readonly struct AssistCandidate
    {
        public AssistCandidate(string id, Vector3 position, float currentHealth, float maxHealth, bool isDead)
        {
            Id = id;
            Position = position;
            CurrentHealth = currentHealth;
            MaxHealth = maxHealth;
            IsDead = isDead;
        }

        public string Id { get; }
        public Vector3 Position { get; }
        public float CurrentHealth { get; }
        public float MaxHealth { get; }
        public bool IsDead { get; }
    }

    /// <summary>Movement intent only: the state UnitController.Stop() clears (MoveCommands.cs:247-269).</summary>
    public sealed class MoveIntent
    {
        public Vector3 MoveTarget { get; set; }
        public bool HasMoveTarget { get; set; }
        public bool IsMoving { get; set; }
        public Vector2 MoveInput { get; set; }
        public Vector3 DesiredMoveDirection { get; set; }
        public MoveArrivalProfile ActiveProfile { get; set; } = MoveArrivalProfile.Precise;
        public bool DoorReissuePending { get; set; }
        public bool DoorAutoOpenChecked { get; set; }

        /// <summary>Mirrors BeginMoveToRequest (MoveCommands.cs:147-160) + ApplyMoveArrivalProfile (80-98).</summary>
        public void BeginMoveTo(Vector3 target, MoveArrivalProfile profile)
        {
            MoveTarget = target;
            HasMoveTarget = true;
            IsMoving = true;
            ActiveProfile = profile;
            DoorAutoOpenChecked = false;
            DoorReissuePending = false;
        }

        /// <summary>Mirrors SetMoveInput (MoveCommands.cs:39-48): real input cancels an issued move target.</summary>
        public void SetMoveInput(Vector2 input)
        {
            MoveInput = input;
            if (input.LengthSquared() > 0f) HasMoveTarget = false;
        }

        /// <summary>Mirrors Stop (MoveCommands.cs:247-269): clear intent, motion flags and door state.</summary>
        public void Stop()
        {
            MoveInput = Vector2.Zero;
            HasMoveTarget = false;
            IsMoving = false;
            DesiredMoveDirection = Vector3.Zero;
            ActiveProfile = MoveArrivalProfile.Precise;
            DoorReissuePending = false;
            DoorAutoOpenChecked = false;
        }
    }

    public static class SquadOrderRules
    {
        /// <summary>Priority rank; higher wins. Mirrors the if-chain in SquadController.TickAI (78-102).</summary>
        public static int Priority(SquadIntent intent)
        {
            switch (intent)
            {
                case SquadIntent.Retreat: return 4;
                case SquadIntent.Attack: return 3;
                case SquadIntent.Assist: return 2;
                case SquadIntent.Stop: return 1;
                default: return 0;
            }
        }

        /// <summary>
        ///     The whole tick decision. Live: SquadController.cs:80 (can act), 87 (retreat), 93 (attack any
        ///     visible target), 99 (assist), 101 (stop). The caller supplies perception results.
        /// </summary>
        public static SquadIntent Decide(
            bool canRunAi,
            int visibleEnemyCount,
            int nearbyAllyCount,
            bool hasHealth,
            float retreatThreatRatio,
            bool assistTargetFound)
        {
            if (!canRunAi) return SquadIntent.None;

            if (ShouldRetreat(visibleEnemyCount, nearbyAllyCount, hasHealth, retreatThreatRatio))
                return SquadIntent.Retreat;

            if (visibleEnemyCount > 0) return SquadIntent.Attack;
            if (assistTargetFound) return SquadIntent.Assist;
            return SquadIntent.Stop;
        }

        /// <summary>
        ///     Live: SquadController.cs:141-147. <c>ratio = visible / max(1, allies)</c>; retreat when
        ///     <c>ratio &gt;= retreatThreatRatio</c>. Guarded exactly as live: no visible target, no ally
        ///     or no health component returns false even if the division would pass the threshold.
        /// </summary>
        public static bool ShouldRetreat(
            int visibleEnemyCount,
            int nearbyAllyCount,
            bool hasHealth,
            float retreatThreatRatio)
        {
            if (visibleEnemyCount <= 0 || nearbyAllyCount <= 0 || !hasHealth) return false;
            return ThreatRatio(visibleEnemyCount, nearbyAllyCount) >= retreatThreatRatio;
        }

        /// <summary>Live: SquadController.cs:145 — (float)visible / Mathf.Max(1, allies).</summary>
        public static float ThreatRatio(int visibleEnemyCount, int nearbyAllyCount)
        {
            return visibleEnemyCount / (float)(nearbyAllyCount > 1 ? nearbyAllyCount : 1);
        }

        /// <summary>
        ///     Live: SquadController.cs:149-166. Retreat point = position + normalize(position - centroid)
        ///     * retreatDistance. The centroid is the mean of the visible threats' positions. If the unit
        ///     sits on the centroid (`sqrMagnitude &lt; 0.001`) live falls back to transform.forward — this
        ///     mirrors that fallback and keeps its Y (live does not flatten the fallback vector). Returns
        ///     false with no threats, matching the live early return.
        /// </summary>
        public static bool TryRetreatPoint(
            Vector3 selfPosition,
            IReadOnlyList<Vector3> threatPositions,
            Vector3 selfForward,
            float retreatDistance,
            out Vector3 point)
        {
            point = selfPosition;
            if (threatPositions == null || threatPositions.Count == 0) return false;

            var centroid = Vector3.Zero;
            for (var i = 0; i < threatPositions.Count; i++) centroid += threatPositions[i];
            centroid /= threatPositions.Count;

            var away = selfPosition - centroid;
            away.Y = 0f;
            if (away.LengthSquared() < 0.001f) away = selfForward;
            if (away.LengthSquared() < 1e-12f) away = Vector3.UnitZ;
            away = Vector3.Normalize(away);

            point = selfPosition + away * retreatDistance;
            return true;
        }

        /// <summary>Live: SquadController.cs:183-185 — max health above zero, otherwise a ratio of 1.</summary>
        public static float HpRatio(float currentHealth, float maxHealth)
        {
            return maxHealth > 0f ? currentHealth / maxHealth : 1f;
        }

        /// <summary>
        ///     Live: SquadController.cs:168-198. Lowest HP ratio strictly below the threshold, among allies
        ///     inside the assist radius (a 3D sphere: UnitManager.AppendCellUnitsWithinRadius compares
        ///     <c>offset.sqrMagnitude &lt;= radiusSqr</c>, UnitManager.cs:378-391). Dead allies are skipped;
        ///     an exact tie keeps the first candidate because live only replaces on a strict <c>&lt;</c>.
        ///     Returns the candidate index, or -1. Distance and HP ratio are the only inputs used.
        /// </summary>
        public static int SelectAssistTarget(
            Vector3 selfPosition,
            IReadOnlyList<AssistCandidate> candidates,
            float woundedHpThreshold,
            float assistRadius)
        {
            if (candidates == null || candidates.Count == 0) return -1;

            var radiusSqr = assistRadius * assistRadius;
            var best = -1;
            var lowestRatio = 1f;

            for (var i = 0; i < candidates.Count; i++)
            {
                var ally = candidates[i];
                if (ally.IsDead) continue;
                var offset = ally.Position - selfPosition;
                if (offset.LengthSquared() > radiusSqr) continue;

                var hpRatio = HpRatio(ally.CurrentHealth, ally.MaxHealth);
                if (hpRatio < woundedHpThreshold && hpRatio < lowestRatio)
                {
                    lowestRatio = hpRatio;
                    best = i;
                }
            }

            return best;
        }
    }

    /// <summary>Mirrors the live enum (UnitController.MoveCommands.cs:87-96 switch).</summary>
    public enum MoveArrivalProfile
    {
        Precise = 0,
        GroupCommand = 1
    }
}
