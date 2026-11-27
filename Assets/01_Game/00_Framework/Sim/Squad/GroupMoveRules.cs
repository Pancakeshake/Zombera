// GroupMoveRules.cs — SquadMoveDeconfliction's slot pipeline in a generic (id, pos, radius) form.
//
// Live: SquadMoveDeconfliction.cs:127-141 (spacing), 145-199 (min separation), 93-115 (settings);
// SquadMoveDeconfliction.Preview.cs:31-131 (pipeline, deconflict, greedy assignment);
// SquadMoveDeconfliction.Slots.cs:13-53 (radial fallback), 55-99 (deconflict), 101-151 (push out).
//
// NavMesh pieces are STEP-C DEPENDENCIES and are replaced by the identity here:
//   * MovementDestinationResolver.TryValidateSlotPosition (destination + solo slot grounding);
//   * EnsureSlotsGrounded (run twice in the live pipeline);
//   * UnitNavUtils.TrySampleTieredNearReferenceY inside PushOutCollidingSlots.
// The push-out geometry itself is mirrored exactly, so the sampling slot can be filled in later without
// changing the assignment logic.

using System;
using System.Collections.Generic;
using Vector3 = System.Numerics.Vector3;

namespace Zombera.Sim.Squad
{
    /// <summary>One squad member as the assignment needs it; radius is the NavMeshAgent radius.</summary>
    public sealed class GroupMember
    {
        public string Id = string.Empty;
        public Vector3 Position;
        public float AgentRadius = SquadTuning.NavMeshRadius;
        public bool HasAgent = true;
        public bool Enabled = true;

        public GroupMember()
        {
        }

        public GroupMember(string id, Vector3 position, float agentRadius = SquadTuning.NavMeshRadius,
            bool hasAgent = true, bool enabled = true)
        {
            Id = id;
            Position = position;
            AgentRadius = agentRadius;
            HasAgent = hasAgent;
            Enabled = enabled;
        }
    }

    public readonly struct GroupAssignment
    {
        public GroupAssignment(string memberId, int slotIndex, Vector3 destination)
        {
            MemberId = memberId;
            SlotIndex = slotIndex;
            Destination = destination;
        }

        public string MemberId { get; }
        public int SlotIndex { get; }
        public Vector3 Destination { get; }
    }

    /// <summary>Mirrors SquadMoveDeconfliction.Settings + DefaultSettings (SquadMoveDeconfliction.cs:45-115).</summary>
    public sealed class GroupMoveSettings
    {
        public float GroupSpacingBaseline = SquadTuning.GroupSpacingBaseline;
        public float AdaptiveSpacingGain = SquadTuning.DeconflictionAdaptiveSpacingGain;
        public float MinSeparationFloor = SquadTuning.MinSeparationFloor;
        public float MinSeparationMultiplier = SquadTuning.MinSeparationMultiplier;
        public int MaxDeconflictionIterations = SquadTuning.MaxDeconflictionIterations;
        public float DeconflictionStepMeters = SquadTuning.DeconflictionStepMeters;
        public bool AdaptiveSpacingEnabled = SquadTuning.AdaptiveSpacingEnabled;

        public static GroupMoveSettings Default => new();
    }

    public static class GroupMoveRules
    {
        /// <summary>Live: SquadMoveDeconfliction.cs:127-141.</summary>
        public static float ComputeSlotSpacing(int unitCount, GroupMoveSettings settings)
        {
            settings ??= GroupMoveSettings.Default;
            var spacing = MathF.Max(0.5f, settings.GroupSpacingBaseline);
            if (!settings.AdaptiveSpacingEnabled || unitCount <= 4) return spacing;
            return spacing + (unitCount - 4) * MathF.Max(0f, settings.AdaptiveSpacingGain);
        }

        /// <summary>
        ///     Live: SquadMoveDeconfliction.cs:145-199. Starts from the hard-coded 0.35 m seed, sums each
        ///     member's agent radius, divides by the number of members that actually have an agent (the
        ///     seed is inside the sum but not the count — mirrored as-is), then
        ///     max(floor, average * max(0.5, multiplier)).
        /// </summary>
        public static float ComputeMinSeparation(IReadOnlyList<GroupMember> members, GroupMoveSettings settings)
        {
            settings ??= GroupMoveSettings.Default;
            var averageRadius = SquadTuning.MinSeparationRadiusSeed;
            var counted = 0;

            if (members != null)
            {
                for (var i = 0; i < members.Count; i++)
                {
                    var member = members[i];
                    if (member == null || !member.Enabled || !member.HasAgent) continue;
                    averageRadius += member.AgentRadius;
                    counted++;
                }
            }

            if (counted > 0) averageRadius /= counted;

            return MathF.Max(
                settings.MinSeparationFloor,
                averageRadius * MathF.Max(0.5f, settings.MinSeparationMultiplier));
        }

        /// <summary>
        ///     Live: SquadMoveDeconfliction.Slots.cs:13-53. Ring 0 is the centre; later rings have
        ///     max(4, round(2*PI*radius/spacing)) evenly spaced slots on WORLD axes — `forward` is unused
        ///     live and is unused here too.
        /// </summary>
        public static List<Vector3> BuildRadialFallbackSlots(
            Vector3 center, Vector3 forward, int unitCount, float spacing)
        {
            _ = forward;
            var slots = new List<Vector3>(unitCount < 0 ? 0 : unitCount);
            if (unitCount <= 0) return slots;
            if (unitCount == 1)
            {
                slots.Add(center);
                return slots;
            }

            var ringSpacing = MathF.Max(0.5f, spacing);
            var placed = 0;
            var ring = 0;

            while (placed < unitCount)
            {
                var ringRadius = ringSpacing * (ring + 1);
                var slotsInRing = ring == 0
                    ? 1
                    : Math.Max(4, RoundToInt(2f * MathF.PI * ringRadius / ringSpacing));

                for (var i = 0; i < slotsInRing && placed < unitCount; i++, placed++)
                {
                    if (ring == 0)
                    {
                        slots.Add(center);
                        continue;
                    }

                    var angle = i * MathF.PI * 2f / slotsInRing;
                    var offset = new Vector3(MathF.Cos(angle), 0f, MathF.Sin(angle)) * ringRadius;
                    slots.Add(center + offset);
                }

                ring++;
            }

            return slots;
        }

        /// <summary>Live: SquadMoveDeconfliction.Slots.cs:55-99, pass-for-pass.</summary>
        public static void DeconflictSlots(
            List<Vector3> slots, float minSeparation, int maxIterations, float stepMeters)
        {
            if (slots == null || slots.Count < 2) return;

            var minSep = MathF.Max(0.25f, minSeparation);
            var minSepSqr = minSep * minSep;
            var iterations = Math.Max(1, maxIterations);
            var step = MathF.Max(0.05f, stepMeters);

            for (var pass = 0; pass < iterations; pass++)
            {
                var movedAny = false;

                for (var i = 0; i < slots.Count; i++)
                {
                    for (var j = i + 1; j < slots.Count; j++)
                    {
                        var delta = slots[j] - slots[i];
                        delta.Y = 0f;
                        var distSqr = delta.LengthSquared();
                        if (distSqr >= minSepSqr) continue;

                        Vector3 push;
                        if (distSqr < 0.0001f)
                        {
                            var angle = (i + j + pass) * 0.85f;
                            push = new Vector3(MathF.Cos(angle), 0f, MathF.Sin(angle));
                        }
                        else
                        {
                            push = Vector3.Normalize(delta);
                        }

                        var overlap = minSep - MathF.Sqrt(distSqr);
                        var correction = push * (overlap * 0.5f * step);
                        slots[i] -= correction;
                        slots[j] += correction;
                        movedAny = true;
                    }
                }

                if (!movedAny) break;
            }
        }

        /// <summary>
        ///     Live: SquadMoveDeconfliction.Slots.cs:101-151. Pushes the higher-index slot away from the
        ///     group centre by one step. The live NavMesh re-sample after each push is omitted (STEP-C).
        ///     Returns the number of pushes, matching the live count.
        /// </summary>
        public static int PushOutCollidingSlots(
            List<Vector3> slots, Vector3 center, float minSeparation, int maxIterations, float stepMeters)
        {
            if (slots == null || slots.Count < 2) return 0;

            var minSep = MathF.Max(0.25f, minSeparation);
            var minSepSqr = minSep * minSep;
            var pushCount = 0;
            var step = MathF.Max(0.1f, stepMeters);

            for (var pass = 0; pass < Math.Max(1, maxIterations); pass++)
            {
                var movedAny = false;

                for (var i = 0; i < slots.Count; i++)
                {
                    for (var j = i + 1; j < slots.Count; j++)
                    {
                        var delta = slots[j] - slots[i];
                        delta.Y = 0f;
                        if (delta.LengthSquared() >= minSepSqr) continue;

                        var awayFromCenter = slots[j] - center;
                        awayFromCenter.Y = 0f;
                        if (awayFromCenter.LengthSquared() < 0.0001f)
                        {
                            var angle = (i + j + pass) * 1.17f;
                            awayFromCenter = new Vector3(MathF.Cos(angle), 0f, MathF.Sin(angle));
                        }

                        slots[j] += Vector3.Normalize(awayFromCenter) * step;
                        pushCount++;
                        movedAny = true;
                    }
                }

                if (!movedAny) break;
            }

            return pushCount;
        }

        /// <summary>
        ///     Live: SquadMoveDeconfliction.Preview.cs:95-128. Members sorted by id (Ordinal), then each
        ///     takes the nearest free slot; the tie rule prefers the lower slot index (the live
        ///     `Mathf.Approximately` clause). The original index is the final tie-break so this is
        ///     deterministic even when two ids are empty (live would depend on List.Sort's stability).
        /// </summary>
        public static List<GroupAssignment> AssignGreedy(
            IReadOnlyList<GroupMember> members, IReadOnlyList<Vector3> slots)
        {
            var assignments = new List<GroupAssignment>();
            if (members == null || members.Count == 0 || slots == null || slots.Count == 0)
                return assignments;

            var order = new List<int>(members.Count);
            for (var i = 0; i < members.Count; i++) order.Add(i);
            order.Sort((a, b) =>
            {
                var byId = string.CompareOrdinal(members[a].Id, members[b].Id);
                return byId != 0 ? byId : a.CompareTo(b);
            });

            var available = new List<int>(slots.Count);
            for (var i = 0; i < slots.Count; i++) available.Add(i);

            for (var m = 0; m < order.Count; m++)
            {
                var member = members[order[m]];
                var bestListIndex = -1;
                var bestDist = float.MaxValue;
                var bestSlotIndex = int.MaxValue;

                for (var s = 0; s < available.Count; s++)
                {
                    var slotIndex = available[s];
                    var dist = HorizontalSqrDistance(member.Position, slots[slotIndex]);
                    if (dist < bestDist || (Approximately(dist, bestDist) && slotIndex < bestSlotIndex))
                    {
                        bestDist = dist;
                        bestSlotIndex = slotIndex;
                        bestListIndex = s;
                    }
                }

                if (bestListIndex < 0) continue;

                assignments.Add(new GroupAssignment(member.Id, bestSlotIndex, slots[bestSlotIndex]));
                available.RemoveAt(bestListIndex);
            }

            return assignments;
        }

        /// <summary>
        ///     Live: SquadMoveDeconfliction.Preview.cs:31-131, in order. Grounding validation and the two
        ///     EnsureSlotsGrounded calls are identity here (STEP-C), so the slot set differs from live only
        ///     when a slot is off the NavMesh or below the terrain.
        /// </summary>
        public static List<GroupAssignment> ResolveGroupMove(
            IReadOnlyList<GroupMember> members,
            Vector3 destination,
            Vector3 groupForward,
            IReadOnlyList<Vector3> rawSlots,
            GroupMoveSettings settings)
        {
            settings ??= GroupMoveSettings.Default;
            var assignments = new List<GroupAssignment>();
            if (members == null || members.Count == 0) return assignments;

            var orderable = new List<GroupMember>(members.Count);
            for (var i = 0; i < members.Count; i++)
                if (members[i] != null && members[i].Enabled)
                    orderable.Add(members[i]);

            if (orderable.Count == 0) return assignments;
            if (orderable.Count == 1)
            {
                assignments.Add(new GroupAssignment(orderable[0].Id, 0, destination));
                return assignments;
            }

            var slots = new List<Vector3>();
            if (rawSlots != null && rawSlots.Count > 0)
                slots.AddRange(rawSlots);
            else
                slots.AddRange(BuildRadialFallbackSlots(
                    destination, groupForward, orderable.Count,
                    ComputeSlotSpacing(orderable.Count, settings)));

            while (slots.Count < orderable.Count) slots.Add(destination);

            var minSeparation = ComputeMinSeparation(orderable, settings);
            DeconflictSlots(slots, minSeparation, settings.MaxDeconflictionIterations,
                settings.DeconflictionStepMeters);
            PushOutCollidingSlots(slots, destination, minSeparation,
                settings.MaxDeconflictionIterations, settings.DeconflictionStepMeters);
            DeconflictSlots(slots, minSeparation, settings.MaxDeconflictionIterations,
                settings.DeconflictionStepMeters);

            return AssignGreedy(orderable, slots);
        }

        /// <summary>Live: SquadMoveDeconfliction.Slots.cs:172-188 (horizontal pairwise minimum).</summary>
        public static float ComputeMinPairwiseSeparation(IReadOnlyList<Vector3> slots)
        {
            if (slots == null || slots.Count < 2) return float.PositiveInfinity;

            var minSep = float.PositiveInfinity;
            for (var i = 0; i < slots.Count; i++)
            {
                for (var j = i + 1; j < slots.Count; j++)
                {
                    var delta = slots[j] - slots[i];
                    delta.Y = 0f;
                    minSep = MathF.Min(minSep, delta.Length());
                }
            }

            return minSep;
        }

        private static float HorizontalSqrDistance(Vector3 a, Vector3 b)
        {
            var dx = b.X - a.X;
            var dz = b.Z - a.Z;
            return dx * dx + dz * dz;
        }

        /// <summary>Unity Mathf.Approximately, so the live tie rule is reproduced rather than guessed.</summary>
        private static bool Approximately(float a, float b)
        {
            return MathF.Abs(b - a) < MathF.Max(1e-6f * MathF.Max(MathF.Abs(a), MathF.Abs(b)), float.Epsilon * 8f);
        }

        private static int RoundToInt(float value) => (int)MathF.Round(value, MidpointRounding.ToEven);
    }
}
