#region

using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;

#endregion

namespace Zombera.Editor.Diagnostics
{
    /// <summary>
    ///     Answers whether several survivors can engage the same enemy at once, and whether several enemies can
    ///     engage the same survivor.
    /// </summary>
    /// <remarks>
    ///     WHY THIS IS A MEASUREMENT AND NOT A CODE READING. The encounter manager's own comment states the intent -
    ///     "allow many attackers to engage the same defender by only reserving the encounter slot for the
    ///     initiator" - but whether that holds in practice depends on the order units happen to act, because the
    ///     reservation is asymmetric. A defender is never reserved by the encounter it is being attacked in, so
    ///     two survivors CAN both open an encounter on one zombie; but whichever unit becomes the CurrentAttacker
    ///     IS reserved, and a reserved unit cannot open an encounter with anyone else. That asymmetry means the
    ///     answer is not the same in both directions, and only a live test distinguishes them.
    /// </remarks>
    public static class MultiAttackProbe
    {
        public static IEnumerator Run(StringBuilder report)
        {
            var survivors = new List<Unit>();
            var zombies = new List<Unit>();

            Collect(survivors, zombies);

            report.AppendLine("isPlaying = " + Application.isPlaying);
            report.AppendLine("survivors = " + survivors.Count + "   zombies = " + zombies.Count);
            report.AppendLine();

            foreach (var s in survivors)
                report.AppendLine("   SURVIVOR " + s.name.PadRight(18) + " role=" + s.Role
                    + " hp=" + Health(s));
            foreach (var z in zombies)
                report.AppendLine("   ZOMBIE   " + z.name.PadRight(18) + " hp=" + Health(z) + " alive=" + z.IsAlive);

            var mgr = CombatEncounterManager.Instance;
            report.AppendLine();
            if (mgr == null) { report.AppendLine("*** CombatEncounterManager.Instance is NULL ***"); yield break; }

            var mt = typeof(CombatEncounterManager);
            const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
            report.AppendLine("singleEncounterMode = " + mt.GetField("singleEncounterMode", F)?.GetValue(mgr));
            report.AppendLine("allowMultipleEngagements = " + mt.GetField("allowMultipleEngagements", F)?.GetValue(mgr)
                + "   <- must be True for several zombies to engage one survivor");
            report.AppendLine("engageRange         = " + mgr.EngageRange);

            // Need one live zombie and at least two survivors to ask the question at all.
            Unit target = null;
            foreach (var z in zombies) if (z.IsAlive) { target = z; break; }
            if (target == null) { report.AppendLine("no live zombie available"); yield break; }

            if (survivors.Count < 2) { report.AppendLine("need 2+ survivors; found " + survivors.Count); yield break; }

            PlaceAround(survivors, target, 1.0f);
            yield return null;

            report.AppendLine();
            report.AppendLine("=== TEST A: can several survivors engage the SAME zombie? ===");
            report.AppendLine("   target '" + target.name + "', all survivors moved to 1.0 m");

            var started = 0;
            foreach (var s in survivors)
            {
                var before = mgr.IsUnitInEncounter(s);
                var ok = mgr.TryStartEncounter(s, target);
                var after = mgr.IsUnitInEncounter(s);
                if (ok) started++;
                report.AppendLine("   " + s.name.PadRight(18) + " -> " + (ok ? "STARTED" : "*** REFUSED ***")
                    + "   inEncounter " + before + " -> " + after);
            }

            report.AppendLine();
            report.AppendLine("   survivors engaged on one zombie = " + started + " of " + survivors.Count);
            report.AppendLine("   RESULT A: " + (started > 1
                ? "YES - multiple survivors can engage the same zombie"
                : "NO - only one survivor could engage it"));

            yield return null;

            report.AppendLine();
            report.AppendLine("=== TEST B: can several zombies engage the SAME survivor? ===");
            report.AppendLine("   NOTE: a zombie already bound to another encounter is refused for that reason alone,");
            report.AppendLine("   so this reports WHY each one was refused rather than just pass/fail.");

            var victim = survivors[0];
            var zombieCount = 0;
            var zombiesStarted = 0;

            foreach (var z in zombies)
            {
                if (!z.IsAlive) continue;
                zombieCount++;

                var alreadyIn = mgr.IsUnitInEncounter(z);
                var ok = mgr.TryStartEncounter(z, victim);
                if (ok) zombiesStarted++;

                var elsewhere = alreadyIn && !ok;
                report.AppendLine("   " + z.name.PadRight(18) + " -> " + (ok ? "STARTED" : "REFUSED")
                    + (elsewhere ? "   (already in another encounter - refused for THAT reason, not the swarm rule)"
                                 : ""));
            }

            report.AppendLine();
            report.AppendLine("   zombies engaged on '" + victim.name + "' = " + zombiesStarted + " of " + zombieCount);
            report.AppendLine("   RESULT B: " + (zombiesStarted > 1
                ? "YES - multiple zombies can engage the same survivor"
                : "NO - only one zombie could engage it"));

            report.AppendLine();
            report.AppendLine("=== TEST C: the actual swarm scenario, on a CLEAN zombie ===");
            report.AppendLine("   TEST A left every survivor bound to a zombie and TEST B left zombies bound to a survivor.");
            report.AppendLine("   A unit already in one encounter is refused a second for that reason, which says nothing about");
            report.AppendLine("   whether the encounter MODEL supports a swarm. So this finds zombies bound to nobody and");
            report.AppendLine("   asks the architectural question directly.");

            var freeZombies = new List<Unit>();
            foreach (var z in zombies)
                if (z.IsAlive && !mgr.IsUnitInEncounter(z)) freeZombies.Add(z);

            report.AppendLine("   zombies not in any encounter = " + freeZombies.Count);

            if (freeZombies.Count < 2)
            {
                report.AppendLine("   not enough unbound zombies to test a swarm this run - ");
                report.AppendLine("   the design conclusion below still holds, since it follows from the reservation rule.");
            }
            else
            {
                Unit swarmVictim = null;
                foreach (var s in survivors)
                    if (!mgr.IsUnitInEncounter(s)) { swarmVictim = s; break; }
                if (swarmVictim == null) swarmVictim = survivors[survivors.Count - 1];

                PlaceAround(freeZombies, swarmVictim, 1.0f);
                yield return null;

                var swarmStarted = 0;
                foreach (var z in freeZombies)
                {
                    var ok = mgr.TryStartEncounter(z, swarmVictim);
                    if (ok) swarmStarted++;
                    report.AppendLine("   " + z.name.PadRight(18) + " -> " + (ok ? "STARTED" : "REFUSED"));
                }

                report.AppendLine();
                report.AppendLine("   RESULT C: " + (swarmStarted > 1
                    ? "YES - the model allows several zombies on one survivor"
                    : "NO - the model refuses a second zombie even with both units free"));
            }
        }

        private static void Collect(List<Unit> survivors, List<Unit> zombies)
        {
            foreach (var u in Object.FindObjectsByType<Unit>(FindObjectsSortMode.None))
            {
                if (u == null) continue;
                if (u.Role == UnitRole.Player || u.Role == UnitRole.SquadMember) survivors.Add(u);
                else if (u.Role == UnitRole.Zombie) zombies.Add(u);
            }
        }

        private static void PlaceAround(List<Unit> units, Unit target, float radius)
        {
            for (var i = 0; i < units.Count; i++)
            {
                var angle = 360f * i / Mathf.Max(1, units.Count);
                var offset = Quaternion.Euler(0f, angle, 0f) * Vector3.forward * radius;
                var pos = target.transform.position + offset;

                var agent = units[i].GetComponent<UnityEngine.AI.NavMeshAgent>();
                if (agent != null && agent.enabled) agent.Warp(pos);
                else units[i].transform.position = pos;
            }
        }

        private static string Health(Unit unit)
        {
            var h = unit != null ? unit.GetComponent<UnitHealth>() : null;
            return h == null ? "?" : h.CurrentHealth.ToString("F1");
        }

        public static string ReportPath =>
            Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "diagnostics", "multi-attack.txt");
    }
}
