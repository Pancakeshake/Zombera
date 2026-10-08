#region

using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;

#endregion

namespace Zombera.Editor.Diagnostics
{
    /// <summary>
    ///     Records, frame by frame, when a melee attack plays and when its damage actually lands.
    /// </summary>
    /// <remarks>
    ///     THE QUESTION THIS ANSWERS. Damage timing is encounter-driven, not animation-driven: an attack tick
    ///     starts a windup of attackWindupSeconds, and the damage is applied when that expires. The animation is
    ///     started separately, from the CombatAttackWindupEvent. Nothing in the code guarantees those two line up,
    ///     and they cannot be made to line up by eye - a 0.37 s swing against a 0.32 s windup is a difference of
    ///     50 ms, well under the threshold where anyone can judge it by watching.
    ///
    ///     So this records the animator's state and normalised clip time every frame, plus the defender's health,
    ///     and reports where the health drop falls inside the swing. That is the number needed to place a hit
    ///     window or an animation event: "the hit lands at 0.86 of the swing" is actionable, "it feels slightly
    ///     early" is not.
    ///
    ///     It also records the state path, which is what reveals a swing that never reaches the intended state -
    ///     the failure mode where everything is wired correctly and the character punches anyway.
    /// </remarks>
    public static class CombatTimingProbe
    {
        public static IEnumerator Run(StringBuilder report, int sampleFrames)
        {
            var player = FindUnit(UnitRole.Player);
            if (player == null) { report.AppendLine("no player found"); yield break; }

            var enemy = FindLiveZombie(player, report);
            if (enemy == null) { report.AppendLine("no zombie available to fight"); yield break; }

            var animator = player.GetComponentInChildren<Animator>();
            if (animator == null) { report.AppendLine("player has no Animator"); yield break; }

            var enemyHealth = ResolveHealth(enemy);

            // PLACE THE FIGHT, DO NOT HOPE FOR ONE.
            //
            // The player's attack only fires from OnCombatAttackWindup, which the encounter manager publishes, so
            // an already-dead or distant zombie produces a probe that observes nothing and reports "no damage" -
            // which reads like a combat bug when it is really a setup problem. Measured: the first run picked a
            // zombie at hp 0.0 and stopped on frame 0.
            EnsureInRange(player, enemy, 1.2f);

            report.AppendLine("player   = '" + player.name + "'");
            report.AppendLine("enemy    = '" + enemy.name + "'");
            report.AppendLine("distance = " + Vector3.Distance(player.transform.position, enemy.transform.position).ToString("F2") + " m");
            report.AppendLine("enemy hp = " + (enemyHealth != null ? enemyHealth.CurrentHealth.ToString("F1") : "n/a"));
            report.AppendLine("animator applyRootMotion = " + animator.applyRootMotion);
            report.AppendLine();

            // Give the repaired setup a frame to settle before measuring.
            yield return null;
            yield return null;

            report.AppendLine("frame | t      | layer0 state          | norm  | enemyHP   | event");
            report.AppendLine(new string('-', 100));
            var lastStateHash = 0;
            var lastHealth = enemyHealth != null ? enemyHealth.CurrentHealth : 0f;
            var stateChanges = 0;
            var damageEvents = 0;

            // Per-swing bookkeeping: the swing whose damage we are trying to place.
            var swingStartedAtFrame = -1;
            var swingStateName = "";
            var recordedSwing = false;

            for (var i = 0; i < sampleFrames; i++)
            {
                yield return null;

                var stateInfo = animator.GetCurrentAnimatorStateInfo(0);
                var stateHash = stateInfo.shortNameHash;
                var normalised = stateInfo.normalizedTime;
                var healthNow = enemyHealth != null ? enemyHealth.CurrentHealth : 0f;

                var stateChanged = stateHash != lastStateHash;
                var damaged = healthNow < lastHealth - 0.0001f;

                if (stateChanged)
                {
                    stateChanges++;
                    var name = ResolveStateName(animator, stateHash);
                    report.AppendLine(i.ToString().PadLeft(5) + " | "
                        + Time.time.ToString("F2").PadRight(6) + " | "
                        + name.PadRight(21) + " | "
                        + normalised.ToString("F2").PadRight(5) + " | "
                        + healthNow.ToString("F1").PadRight(9) + " | "
                        + "STATE -> " + name);

                    // A swing starts when we enter an attack state; remember it so a later health drop can be
                    // expressed as a fraction of THAT swing rather than of arbitrary time.
                    if (name.IndexOf("Attack", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        swingStartedAtFrame = i;
                        swingStateName = name;
                        recordedSwing = false;
                    }
                }

                if (damaged)
                {
                    damageEvents++;
                    var detail = "DAMAGE " + (lastHealth - healthNow).ToString("F2")
                        + "  (hp " + lastHealth.ToString("F1") + " -> " + healthNow.ToString("F1") + ")";
                    if (swingStartedAtFrame >= 0 && !recordedSwing)
                    {
                        recordedSwing = true;
                        detail += "   at " + normalised.ToString("F2")
                            + " of swing '" + swingStateName + "'"
                            + "  (" + (i - swingStartedAtFrame) + " frames after the swing began)";
                    }
                    report.AppendLine(i.ToString().PadLeft(5) + " | "
                        + Time.time.ToString("F2").PadRight(6) + " | "
                        + ResolveStateName(animator, stateHash).PadRight(21) + " | "
                        + normalised.ToString("F2").PadRight(5) + " | "
                        + healthNow.ToString("F1").PadRight(9) + " | "
                        + detail);
                }

                lastStateHash = stateHash;
                lastHealth = healthNow;

                if (enemyHealth != null && enemyHealth.IsDead)
                {
                    report.AppendLine();
                    report.AppendLine("enemy died at frame " + i + " (t=" + Time.time.ToString("F2") + ")");
                    break;
                }
            }

            report.AppendLine();
            report.AppendLine("state transitions observed = " + stateChanges);
            report.AppendLine("damage events observed     = " + damageEvents);
            report.AppendLine();
            report.AppendLine(damageEvents > 0
                ? "RESULT: combat resolves damage - see the DAMAGE lines for where it lands in the swing."
                : "RESULT: *** no damage landed in this window *** - check range, facing, and whether the "
                  + "encounter started at all.");
        }

        /// <summary>Picks a zombie that can actually be fought, reviving one if every candidate is dead.</summary>
        private static Unit FindLiveZombie(Unit player, StringBuilder report)
        {
            Unit nearest = null;
            var nearestDistance = float.MaxValue;
            Unit nearestDead = null;
            var nearestDeadDistance = float.MaxValue;

            foreach (var u in Object.FindObjectsByType<Unit>(FindObjectsSortMode.None))
            {
                if (u == null || u.Role != UnitRole.Zombie) continue;
                var d = Vector3.Distance(player.transform.position, u.transform.position);
                var health = ResolveHealth(u);

                if (health != null && health.IsDead)
                {
                    if (d < nearestDeadDistance) { nearestDeadDistance = d; nearestDead = u; }
                    continue;
                }

                if (d < nearestDistance) { nearestDistance = d; nearest = u; }
            }

            if (nearest != null) return nearest;
            if (nearestDead == null) return null;

            // Every zombie in the scene is dead, so revive the closest one rather than reporting nothing.
            var deadHealth = ResolveHealth(nearestDead);
            if (deadHealth == null) return null;

            deadHealth.Revive(1f);
            report.AppendLine("NOTE: every zombie was dead; revived '" + nearestDead.name + "' to full health for this run.");
            return nearestDead;
        }

        /// <summary>Moves the enemy to within melee range so the hit-range gate can pass.</summary>
        private static void EnsureInRange(Unit player, Unit enemy, float range)
        {
            if (enemy == null || player == null) return;

            var toEnemy = enemy.transform.position - player.transform.position;
            toEnemy.y = 0f;

            var direction = toEnemy.sqrMagnitude > 0.0001f ? toEnemy.normalized : player.transform.forward;
            var target = player.transform.position + direction * Mathf.Max(0.2f, range);

            var agent = enemy.GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (agent != null && agent.enabled) agent.Warp(target);
            else enemy.transform.position = target;

            // Face the player so the facing gate can pass too.
            var toPlayer = player.transform.position - enemy.transform.position;
            toPlayer.y = 0f;
            if (toPlayer.sqrMagnitude > 0.0001f)
                enemy.transform.rotation = Quaternion.LookRotation(toPlayer.normalized, Vector3.up);
        }

        /// <summary>Resolves a state hash to its name.</summary>
        /// <remarks>
        ///     THE HASH MUST MATCH THE PROPERTY IT CAME FROM. AnimatorStateInfo exposes nameHash (the short name
        ///     hash), fullPathHash (layer path plus name) and shortNameHash. The first version of this compared
        ///     fullPathHash against AnimatorState.nameHash and printed raw numbers for every state, because the
        ///     two are different hashes and never match - a diagnostic that cannot name the state it is reporting
        ///     is worse than no diagnostic. shortNameHash is the one that corresponds to nameHash.
        /// </remarks>
        private static string ResolveStateName(Animator animator, int shortNameHash)
        {
            var controller = animator.runtimeAnimatorController as UnityEditor.Animations.AnimatorController;
            if (controller == null) return "#" + shortNameHash;

            for (var l = 0; l < controller.layers.Length; l++)
            {
                var found = FindByHash(controller.layers[l].stateMachine, shortNameHash);
                if (found != null) return found;
            }

            return "#" + shortNameHash;
        }

        private static string FindByHash(UnityEditor.Animations.AnimatorStateMachine sm, int shortNameHash)
        {
            foreach (var cs in sm.states)
                if (cs.state != null && cs.state.nameHash == shortNameHash) return cs.state.name;

            foreach (var sub in sm.stateMachines)
            {
                var found = FindByHash(sub.stateMachine, shortNameHash);
                if (found != null) return found;
            }

            return null;
        }

        private static UnitHealth ResolveHealth(Unit unit)
        {
            return unit != null ? unit.GetComponent<UnitHealth>() : null;
        }

        private static Unit FindUnit(UnitRole role)
        {
            foreach (var u in Object.FindObjectsByType<Unit>(FindObjectsSortMode.None))
                if (u != null && u.Role == role) return u;
            return null;
        }
    }
}
