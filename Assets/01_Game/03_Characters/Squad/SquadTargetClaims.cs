#region

using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;

#endregion

namespace Zombera.Systems
{
    /// <summary>
    ///     Meters how many squad members may focus the same target at once.
    /// </summary>
    /// <remarks>
    ///     WHY THIS IS NEEDED AT ALL. UnitCombat already limits how fast ONE unit attacks - a 0.5 s cooldown, so
    ///     about 18 damage per second with a katana. That is a sane number for a single fighter and it was never a
    ///     problem while the squad stood still. Once squad members engage on their own they all pick the nearest
    ///     enemy, and four of them focus-firing one zombie multiply that rate by four. The damage was not wrong;
    ///     the concentration was.
    ///
    ///     Spreading the squad is also simply better behaviour. Four survivors surrounding one zombie looks wrong
    ///     and wastes the rest of the fight, whereas a squad that spreads across the enemies in front of it clears
    ///     the group and puts several of them inside the multi-attacker model that already supports it.
    ///
    ///     Held centrally because the question "how many are already on that target" is not answerable from any one
    ///     member. Any squad member that stops, dies or switches target gives its claim back, so a slot cannot leak.
    /// </remarks>
    public static class SquadTargetClaims
    {
        /// <summary>Target -> number of members currently claiming it.</summary>
        private static readonly Dictionary<Unit, int> ClaimsByTarget = new(32);

        /// <summary>Member -> target it currently holds a claim on.</summary>
        private static readonly Dictionary<Unit, Unit> TargetByMember = new(32);

        /// <summary>
        ///     Tries to take a share of a target. Returns false when it is already at capacity.
        /// </summary>
        /// <param name="member">The unit wanting to engage.</param>
        /// <param name="target">The intended target.</param>
        /// <param name="maxSharers">How many members may focus one target.</param>
        public static bool TryClaim(Unit member, Unit target, int maxSharers)
        {
            if (member == null || target == null) return false;

            // Already holding this exact target: keep it, do not consume another slot.
            if (TargetByMember.TryGetValue(member, out var held))
            {
                if (held == target) return true;
                Release(member);
            }

            // Single-sharer means the target is exclusive; otherwise allow up to the cap.
            var limit = maxSharers <= 1 ? 1 : maxSharers;

            ClaimsByTarget.TryGetValue(target, out var count);
            if (count >= limit) return false;

            ClaimsByTarget[target] = count + 1;
            TargetByMember[member] = target;
            return true;
        }

        /// <summary>Gives back whatever this member was holding.</summary>
        public static void Release(Unit member)
        {
            if (member == null) return;
            if (!TargetByMember.TryGetValue(member, out var target)) return;

            TargetByMember.Remove(member);

            if (target == null) return;
            if (!ClaimsByTarget.TryGetValue(target, out var count)) return;

            if (count <= 1) ClaimsByTarget.Remove(target);
            else ClaimsByTarget[target] = count - 1;
        }

        /// <summary>How many members are currently focused on a target.</summary>
        public static int SharerCount(Unit target)
        {
            if (target == null) return 0;
            return ClaimsByTarget.TryGetValue(target, out var count) ? count : 0;
        }

        /// <summary>
        ///     Drops claims held on units that are gone, so a destroyed member cannot hold a slot forever.
        /// </summary>
        /// <remarks>
        ///     Called from the same sweep that attaches the engagement components. Without this a member destroyed
        ///     while holding a claim would leave its count behind, and a target that keeps being killed would
        ///     eventually look permanently full.
        /// </remarks>
        public static void PruneDestroyed()
        {
            if (TargetByMember.Count == 0) return;

            ReleaseBuffer.Clear();
            foreach (var pair in TargetByMember)
                if (pair.Key == null) ReleaseBuffer.Add(pair.Key);

            for (var i = 0; i < ReleaseBuffer.Count; i++) Release(ReleaseBuffer[i]);
            ReleaseBuffer.Clear();

            // Dead targets hold no meaning once their claimants have moved on.
            TargetBuffer.Clear();
            foreach (var pair in ClaimsByTarget)
                if (pair.Key == null) TargetBuffer.Add(pair.Key);

            for (var i = 0; i < TargetBuffer.Count; i++) ClaimsByTarget.Remove(TargetBuffer[i]);
            TargetBuffer.Clear();
        }

        /// <summary>Clears everything. For tests and for a world teardown.</summary>
        public static void Reset()
        {
            ClaimsByTarget.Clear();
            TargetByMember.Clear();
        }

        private static readonly List<Unit> ReleaseBuffer = new(16);
        private static readonly List<Unit> TargetBuffer = new(16);
    }
}
