// SimSquadEngine.cs — Pure Step 7 Squad formation, order, follow, deconfliction, and combat-assist engine
// inside Zombera.Sim (noEngineReferences: true). Replaces the old sandbox/Squad mirror with canonical Sim code.

using System;
using System.Collections.Generic;
using Zombera.Combat;
using Zombera.Combat.Melee;
using Zombera.Sim.Zombie;
using Zombera.World.Population;

namespace Zombera.Sim.Squad
{
    public enum SimFormationType
    {
        Line = 0,
        Wedge = 1,
        DefensiveCircle = 2,
        DefaultMovement = 3,
        SpearWall = 4,
        Spread = 5
    }

    public enum SimSquadOrderKind
    {
        Follow = 0,
        MoveTo = 1,
        Hold = 2,
        AttackMove = 3
    }

    public enum SimSquadIntent
    {
        None = 0,
        Stop = 1,
        Assist = 2,
        Attack = 3,
        Retreat = 4
    }

    public sealed class SimSquadMember
    {
        public int Id;
        public string Name;
        public SimVec3 Position;
        public float YawDeg;
        public float Speed;
        public float Health = 100f;
        public float MaxHealth = 100f;
        public float MoveSpeedMps = 4.4f;
        public float AttackRangeMeters = 2.6f;
        public float DetectRangeMeters = 18f;
        public float AttackCooldown;
        public SimSquadOrderKind Order = SimSquadOrderKind.Follow;
        public SimSquadIntent ActiveIntent = SimSquadIntent.Stop;
        public SimVec3 OrderTarget;
        public SimVec3 AssignedSlot;
        public int TargetZombieId = -1;
        public bool IsDead => Health <= 0f;
    }

    public static class SimSquadEngine
    {
        public static float AdaptiveSlotSpacing(int unitCount, float slotSpacing = 1.4f, float adaptiveGain = 0.08f)
        {
            var step = SimMath.Max(0.5f, slotSpacing);
            return unitCount <= 4 ? step : step + (unitCount - 4) * SimMath.Max(0f, adaptiveGain);
        }

        public static void CalculateSlots(
            SimFormationType formation,
            SimVec3 center,
            SimVec3 forward,
            int unitCount,
            float slotSpacing,
            float depthSpacing,
            List<SimVec3> output)
        {
            output.Clear();
            if (unitCount <= 0) return;

            var fwdLen = SimMath.Sqrt(forward.x * forward.x + forward.z * forward.z);
            var fwd = fwdLen > 0.001f ? new SimVec3(forward.x / fwdLen, 0f, forward.z / fwdLen) : SimVec3.Forward;
            var right = new SimVec3(fwd.z, 0f, -fwd.x);
            var lateral = AdaptiveSlotSpacing(unitCount, slotSpacing);
            var depth = SimMath.Max(0.5f, depthSpacing);

            switch (formation)
            {
                case SimFormationType.Line:
                case SimFormationType.Spread:
                    BuildLine(output, center, right, unitCount, lateral);
                    break;
                case SimFormationType.Wedge:
                    BuildWedge(output, center, fwd, right, unitCount, lateral, depth);
                    break;
                case SimFormationType.DefensiveCircle:
                    BuildCircle(output, center, unitCount, lateral);
                    break;
                case SimFormationType.SpearWall:
                    BuildSpearWall(output, center, fwd, right, unitCount, lateral, depth);
                    break;
                default:
                    BuildGrid(output, center, fwd, right, unitCount, lateral, depth);
                    break;
            }
        }

        public static SimSquadIntent DecideIntent(bool canAct, int visibleEnemies, int nearbyAllies, float hpRatio,
            float retreatThreatRatio, bool woundedAllyNearby)
        {
            if (!canAct) return SimSquadIntent.None;
            var allies = SimMath.Max(1, nearbyAllies);
            if (visibleEnemies > 0 && (hpRatio < 0.25f || (float)visibleEnemies / allies >= retreatThreatRatio))
                return SimSquadIntent.Retreat;
            if (visibleEnemies > 0) return SimSquadIntent.Attack;
            if (woundedAllyNearby) return SimSquadIntent.Assist;
            return SimSquadIntent.Stop;
        }

        public static void StepSquad(
            List<SimSquadMember> members,
            SimVec3 leaderPos,
            float leaderYawDeg,
            SimFormationType formation,
            float dt,
            IReadOnlyList<SimZombieAgent> zombies,
            INavQuery nav,
            GameSimTuning tuning,
            DeterministicRng rng,
            long tick,
            ISimIntentSink intents,
            List<SimVec3> slotScratch,
            List<SimVec3> pathScratch)
        {
            if (members == null || members.Count == 0) return;

            var aliveCount = 0;
            for (var i = 0; i < members.Count; i++) if (!members[i].IsDead) aliveCount++;
            if (aliveCount == 0) return;

            var fwd2 = SimMath.ForwardXZFromYawDeg(leaderYawDeg);
            var fwd3 = new SimVec3(fwd2.x, 0f, fwd2.y);
            var spacing = tuning != null ? tuning.SquadSlotSpacingMeters : 1.4f;
            var followDist = tuning != null ? tuning.SquadFollowDistanceMeters : 2.5f;

            var followCenter = leaderPos - fwd3 * followDist;
            CalculateSlots(formation, followCenter, fwd3, aliveCount, spacing, spacing, slotScratch);

            var slotCursor = 0;
            for (var i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m.IsDead) continue;
                if (m.AttackCooldown > 0f) m.AttackCooldown = SimMath.Max(0f, m.AttackCooldown - dt);

                var slot = slotCursor < slotScratch.Count ? slotScratch[slotCursor++] : followCenter;
                if (m.Order == SimSquadOrderKind.MoveTo || m.Order == SimSquadOrderKind.AttackMove)
                    slot = m.OrderTarget + (slot - followCenter);
                else if (m.Order == SimSquadOrderKind.Hold)
                    slot = m.OrderTarget;

                m.AssignedSlot = slot;
                StepMember(m, aliveCount, dt, zombies, nav, rng, tick, intents, pathScratch);
            }
        }

        private static void StepMember(
            SimSquadMember m,
            int aliveAllies,
            float dt,
            IReadOnlyList<SimZombieAgent> zombies,
            INavQuery nav,
            DeterministicRng rng,
            long tick,
            ISimIntentSink intents,
            List<SimVec3> pathScratch)
        {
            var nearCount = 0;
            SimZombieAgent nearestZ = null;
            var bestD2 = m.DetectRangeMeters * m.DetectRangeMeters;

            if (zombies != null)
            {
                for (var i = 0; i < zombies.Count; i++)
                {
                    var z = zombies[i];
                    if (z.Health <= 0f) continue;
                    var d2 = SimVec3.SqrDistanceXZ(m.Position, z.Position);
                    if (d2 > m.DetectRangeMeters * m.DetectRangeMeters) continue;
                    nearCount++;
                    if (d2 < bestD2) { bestD2 = d2; nearestZ = z; }
                }
            }

            m.ActiveIntent = DecideIntent(true, nearCount, aliveAllies, m.Health / SimMath.Max(1f, m.MaxHealth), 2.5f, false);

            var canEngage = nearestZ != null && m.Order != SimSquadOrderKind.MoveTo;
            if (canEngage && m.ActiveIntent == SimSquadIntent.Attack)
            {
                m.TargetZombieId = nearestZ.Id;
                var d = SimVec3.DistanceXZ(m.Position, nearestZ.Position);
                if (d <= m.AttackRangeMeters)
                {
                    m.Speed = 0f;
                    m.YawDeg = SimMath.YawDegFromXZ(nearestZ.Position.x - m.Position.x, nearestZ.Position.z - m.Position.z);
                    if (m.AttackCooldown <= 0f)
                    {
                        m.AttackCooldown = 0.65f;
                        var res = CombatDecisionCore.ResolveMeleeSwing(rng, MeleeClass.Blade, 26f, 35f, 30f, 8f, 5f, false, 0f);
                        if (res.FinalDamage > 0f) nearestZ.Health = SimMath.Max(0f, nearestZ.Health - res.FinalDamage);
                        intents?.Emit(new SimIntent(tick, SimIntentKind.Attack, new SimId(m.Id), new SimId(nearestZ.Id),
                            nearestZ.Position, res.FinalDamage, nearestZ.Health <= 0f ? "squad_kill" : "squad_hit"));
                    }
                    return;
                }

                if (m.Order != SimSquadOrderKind.Hold)
                {
                    SteerMember(m, nearestZ.Position, m.MoveSpeedMps, dt, nav, pathScratch);
                    return;
                }
            }

            m.TargetZombieId = -1;
            if (m.ActiveIntent == SimSquadIntent.Retreat && nearestZ != null)
            {
                var away = (m.Position - nearestZ.Position).Normalized;
                SteerMember(m, m.Position + away * 6f, m.MoveSpeedMps * 1.15f, dt, nav, pathScratch);
                return;
            }

            SteerMember(m, m.AssignedSlot, m.MoveSpeedMps, dt, nav, pathScratch);
        }

        private static void SteerMember(SimSquadMember m, SimVec3 goal, float speed, float dt,
            INavQuery nav, List<SimVec3> pathScratch)
        {
            var distToGoal = SimVec3.DistanceXZ(m.Position, goal);
            if (distToGoal <= 0.45f) { m.Speed = 0f; return; }

            var wp = goal;
            if (nav != null && pathScratch != null && nav.TryPath(m.Position, goal, -1, pathScratch) && pathScratch.Count >= 2)
                wp = pathScratch[1];

            var dx = wp.x - m.Position.x;
            var dz = wp.z - m.Position.z;
            var d = SimMath.Sqrt(dx * dx + dz * dz);
            if (d < 0.05f) { m.Speed = 0f; return; }

            m.YawDeg = SimMath.YawDegFromXZ(dx, dz);
            m.Speed = speed;
            var step = SimMath.Min(d, speed * dt);
            var next = new SimVec3(m.Position.x + (dx / d) * step, wp.y, m.Position.z + (dz / d) * step);
            if (nav != null && nav.TrySample(next, 1.5f, -1, out var snapped)) next = snapped;
            m.Position = next;
        }

        private static void BuildLine(List<SimVec3> slots, SimVec3 c, SimVec3 right, int n, float step)
        {
            for (var i = 0; i < n; i++)
            {
                var offset = (i - (n - 1) * 0.5f) * step;
                slots.Add(c + right * offset);
            }
        }

        private static void BuildWedge(List<SimVec3> slots, SimVec3 c, SimVec3 fwd, SimVec3 right, int n, float lat, float dep)
        {
            slots.Add(c);
            for (var i = 1; i < n; i++)
            {
                var rank = (i + 1) / 2;
                var side = (i % 2 == 1) ? 1f : -1f;
                slots.Add(c - fwd * (rank * dep) + right * (side * rank * lat));
            }
        }

        private static void BuildCircle(List<SimVec3> slots, SimVec3 c, int n, float lat)
        {
            var r = SimMath.Max(lat, (n * lat) / SimMath.TwoPi);
            for (var i = 0; i < n; i++)
            {
                var ang = (SimMath.TwoPi * i) / n;
                slots.Add(new SimVec3(c.x + SimMath.Sin(ang) * r, c.y, c.z + SimMath.Cos(ang) * r));
            }
        }

        private static void BuildSpearWall(List<SimVec3> slots, SimVec3 c, SimVec3 fwd, SimVec3 right, int n, float lat, float dep)
        {
            var cols = SimMath.Min(4, n);
            var idx = 0;
            var row = 0;
            while (idx < n)
            {
                var rowCount = SimMath.Min(cols, n - idx);
                for (var col = 0; col < rowCount; col++)
                {
                    var off = (col - (rowCount - 1) * 0.5f) * (lat * 0.75f);
                    slots.Add(c - fwd * (row * dep) + right * off);
                    idx++;
                }
                row++;
            }
        }

        private static void BuildGrid(List<SimVec3> slots, SimVec3 c, SimVec3 fwd, SimVec3 right, int n, float lat, float dep)
        {
            var cols = SimMath.Max(1, SimMath.CeilToInt(SimMath.Sqrt(n)));
            for (var i = 0; i < n; i++)
            {
                var row = i / cols;
                var col = i % cols;
                var rowLen = SimMath.Min(cols, n - row * cols);
                var off = (col - (rowLen - 1) * 0.5f) * lat;
                slots.Add(c - fwd * (row * dep) + right * off);
            }
        }
    }
}
