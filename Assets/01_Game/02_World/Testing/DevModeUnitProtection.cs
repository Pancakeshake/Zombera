#region

using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Debugging;

#endregion

namespace Zombera.Testing
{
    /// <summary>
    ///     Makes the player and squad unkillable during dev/Quick Play sessions.
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS. Quick Play spawns the squad into a fully live world — <c>SpawnZombies</c> runs in the
    ///     same bootstrap — so the player is being attacked from the first second. Every session therefore ended
    ///     with the player dead before there was time to inspect equipment or animation, and the workaround in use
    ///     was to reach into <c>UnitHealth</c> by reflection and set a private field mid-run. That is fragile and
    ///     has to be redone every session.
    ///
    ///     This applies the protection at spawn instead, so it holds for the whole run regardless of what the
    ///     zombies do.
    ///
    ///     DAMAGE STILL RESOLVES. <c>UnitHealth.TakeDamage</c> returns early on an invulnerable unit, so this does
    ///     NOT simply inflate health: hit reactions, damage numbers and AI aggro all still occur, and the units
    ///     stay in the fight. Only the health deduction and the death transition are suppressed.
    ///
    ///     Gated on the same predicate as the dev-mode inventory (<c>DebugManager.DebugEnabled</c>, else
    ///     <c>Debug.isDebugBuild</c>), so a release build is unaffected and no flag needs remembering.
    /// </remarks>
    public static class DevModeUnitProtection
    {
        /// <summary>True when dev/Quick Play behaviour should apply. Mirrors the dev-inventory gate.</summary>
        public static bool IsEnabled =>
            DebugManager.Instance != null ? DebugManager.Instance.DebugEnabled : Debug.isDebugBuild;

        /// <summary>
        ///     Makes every <see cref="UnitHealth"/> under <paramref name="root"/> invulnerable, including
        ///     components on inactive children. The player character is a nested rig (the UMA body hangs under
        ///     an armature), so a plain <c>GetComponent</c> on the unit root is not enough to find it.
        /// </summary>
        /// <returns>The number of health components protected.</returns>
        public static int GrantInvulnerability(GameObject root, bool log = true)
        {
            if (root == null) return 0;

            var healths = root.GetComponentsInChildren<UnitHealth>(true);
            for (var i = 0; i < healths.Length; i++)
            {
                var health = healths[i];
                if (health == null) continue;

                health.IsInvulnerable = true;
                // A unit that already died before this ran stays dead — invulnerability stops further damage,
                // it does not resurrect. Reviving here keeps a late call useful rather than silently useless.
                if (health.IsDead) health.ResetHealthToMax();
            }

            if (log && healths.Length > 0)
                Debug.Log($"[DevModeUnitProtection] Invulnerability granted to {healths.Length} " +
                          $"UnitHealth component(s) under '{root.name}'.", root);

            return healths.Length;
        }

        /// <summary>
        ///     Protects the player and every squad member. Used by the Quick Play bootstrap, which spawns the
        ///     squad itself and therefore cannot rely on the spawner having done it.
        /// </summary>
        /// <returns>How many units were protected, and how many health components that covered.</returns>
        public static (int units, int healths) GrantToSquad(Unit player, IEnumerable<Unit> squadMembers = null)
        {
            if (!IsEnabled) return (0, 0);

            var units = 0;
            var healths = 0;

            if (player != null)
            {
                var n = GrantInvulnerability(player.gameObject);
                if (n > 0) units++;
                healths += n;
            }

            if (squadMembers != null)
            {
                foreach (var member in squadMembers)
                {
                    if (member == null) continue;

                    var n = GrantInvulnerability(member.gameObject, log: false);
                    if (n > 0) units++;
                    healths += n;
                }
            }

            if (units > 0)
                Debug.Log($"[DevModeUnitProtection] Unlimited health active for {units} unit(s) " +
                          $"({healths} health component(s)). Zombies still attack; damage is not deducted.");

            return (units, healths);
        }
    }
}
