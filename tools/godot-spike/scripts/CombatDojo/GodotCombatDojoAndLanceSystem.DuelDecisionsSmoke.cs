// Checks equipment decisions using the same fighters, AI, baked traces and collision loop as the live duel.
using System;
using System.Collections.Generic;
using Zombera.Combat.Melee.Actions;
using Zombera.Sim;
using Zombera.World.Population;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatDojoAndLanceSystem
    {
        private static void CheckDuelDecisions(SwingTraceSet traces)
        {
            CheckShieldDecisions(traces);
            CheckKickAndRetreat(traces);
            var miss = StartCloseKick(traces);
            miss.Fighters[0].Pos = new SimVec3(0f, 0f, -6f);
            for (var i = 0; i < 18; i++)
            {
                miss.Step();
                CheckDuel(miss.Fighters[0].StaggerCount == 0 && miss.Fighters[1].RetreatAfterKickUntil == 0f,
                    "missed polearm kick caused a stagger or queued a retreat");
            }
            CheckTrappedRetreat(traces);
        }

        private static void CheckShieldDecisions(SwingTraceSet traces)
        {
            var duel = new CombatArenaSim("1v1_human_duel", 42, traces);
            var shield = duel.Fighters[0];
            var pole = duel.Fighters[1];
            bool guarded = false, bash = false, light = false, defended = false;
            while (!duel.IsFinished && duel.Tick < 1200 && !(guarded && bash && light && defended))
            {
                var first = duel.Events.Count;
                duel.Step();
                guarded |= shield.Phase == MeleePhase.Guard && pole.Phase is (MeleePhase.Windup or MeleePhase.Release);
                for (var i = first; i < duel.Events.Count; i++)
                {
                    var e = duel.Events[i];
                    defended |= e.DefenderId == shield.Id && e.Kind is (CombatEventKind.Blocked or CombatEventKind.Parried);
                    if (e.Kind != CombatEventKind.ReleaseStart || e.AttackerId != shield.Id) continue;
                    bash |= e.ClipName == "KI_Shield_Bash_1" && shield.IsShove;
                    light |= e.ClipName is ("KI_1H_Slash_R1" or "KI_1H_Slash_R2" or "KI_1H_Slash_R3") && !shield.IsHeavySwing;
                }
            }
            CheckDuel(guarded && defended && bash && light,
                $"shield decisions guard={guarded} defended={defended} released bash={bash} released light cut={light}");
        }

        private static CombatArenaSim StartCloseKick(SwingTraceSet traces)
        {
            var duel = new CombatArenaSim("1v1_human_duel", 42, traces);
            var shield = duel.Fighters[0];
            var pole = duel.Fighters[1];
            shield.Pos = new SimVec3(0f, 0f, -0.48f);
            pole.Pos = new SimVec3(0f, 0f, 0.48f);
            // The exposed shield fighter is recovering its defense. The polearm still chooses the response itself.
            shield.GuardLockoutUntil = shield.DodgeCooldownUntil = shield.ShoveCooldownUntil = shield.NextDecisionTime = 2f;
            duel.Step();
            CheckDuel(pole.ActiveClip == "UAL_Kick" && pole.Phase == MeleePhase.Windup && pole.IsShove,
                "polearm failed to kick under close pressure");
            CheckDuel(pole.RetreatAfterKickUntil == 0f, "polearm queued a retreat before kick contact");
            return duel;
        }

        private static void CheckKickAndRetreat(SwingTraceSet traces)
        {
            var duel = StartCloseKick(traces);
            var shield = duel.Fighters[0];
            var pole = duel.Fighters[1];
            long hitTick = -1;
            var away = (pole.Pos.XZ - shield.Pos.XZ).Normalized;
            var atHit = pole.Pos.XZ;
            bool dodged = false;
            var travel = 0f;
            while (duel.Tick < 45)
            {
                var first = duel.Events.Count;
                duel.Step();
                if (hitTick < 0 && HasKickContact(duel, first))
                {
                    hitTick = duel.Tick;
                    atHit = pole.Pos.XZ;
                    CheckDuel(shield.IsIncapacitated && shield.LastReactionEnteredTick == hitTick,
                        "shield fighter did not stagger on kick contact");
                }
                if (hitTick < 0 || pole.Phase != MeleePhase.Dodge) continue;
                dodged |= pole.ActiveClip == "KI_Dodge";
                travel = Math.Max(travel, SimVec2.Dot(pole.Pos.XZ - atHit, away));
            }
            CheckDuel(hitTick >= 0 && dodged && travel > 0.45f,
                $"polearm kick contact tick={hitTick} dodge={dodged} backward movement={travel:F2}m");
        }

        private static bool HasKickContact(CombatArenaSim duel, int first)
        {
            for (var i = first; i < duel.Events.Count; i++)
            {
                var e = duel.Events[i];
                if (e.AttackerId == duel.Fighters[1].Id && e.DefenderId == duel.Fighters[0].Id && e.ClipName == "UAL_Kick" &&
                    e.Kind is (CombatEventKind.TraceHit or CombatEventKind.TraceGraze)) return true;
            }
            return false;
        }

        private static void CheckTrappedRetreat(SwingTraceSet traces)
        {
            var duel = new CombatArenaSim("1v1_human_duel", 42, traces);
            var pole = duel.Fighters[1];
            var back = CombatArenaSim.ArenaHalfExtent - 0.50f;
            pole.Pos = new SimVec3(0f, 0f, back);
            duel.Fighters[0].Pos = new SimVec3(0f, 0f, back - 1f);
            pole.RetreatAfterKickUntil = pole.ShoveCooldownUntil = 1f;
            var walls = new[] { new ArenaWall(-3f, back - 1f, -0.65f, back + 2f), new ArenaWall(0.65f, back - 1f, 3f, back + 2f) };
            int nextProjectile = 1;
            MeleeDuelBrain.TickFighterAI(pole, duel.Fighters, walls, traces, 0.1f, 3, new DeterministicRng(42),
                new List<CombatTraceEvent>(), new List<ArenaProjectile>(), ref nextProjectile);
            CheckDuel(pole.Phase != MeleePhase.Dodge, "polearm dodged into a walled dead end at the arena edge");
        }
    }
}
