// Verifies the two consecutive seed-42 group hits against the recipient’s posed chest armour.
using Godot;
using Zombera.Combat.Melee.Actions;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatDojoAndLanceSystem
    {
        private void TrackSwordWithdrawal(GodotNpcSwordReach blade, int tick, ref float maxTip, ref float maxWrist)
        {
            while (_duel.Tick < tick && !_duelFinished)
            {
                var tip = blade.EdgeWorld;
                var wrist = blade.GripWorld;
                AdvanceNpcDuel(DuelFrameSeconds * 0.5);
                maxTip = Mathf.Max(maxTip, blade.EdgeWorld.DistanceTo(tip));
                maxWrist = Mathf.Max(maxWrist, blade.GripWorld.DistanceTo(wrist));
            }
        }

        private void CheckGroupBodyCut(int tick, int attackerId, MeleePhase reaction)
        {
            int attacker = BattleFighterIndex(attackerId), defender = BattleFighterIndex(1);
            CheckDuelCount(_duelArena, "last_contact_tick", tick);
            CheckDuelCount(_duelArena, "last_attacker", attackerId);
            CheckDuelCount(_duelArena, "last_defender", 1);
            var target = _duel.Fighters[defender];
            CheckDuel(target.Phase == reaction && target.LastReactionEnteredTick == tick &&
                      _duelArena.GetMeta("last_contact").AsString() == "TraceHit",
                $"group sword hit at tick {tick} lost the defender’s {reaction} reaction");
            var cut = _bodyCuts[attacker];
            CheckDuel(cut is { Bound: true } && cut.Tick == tick && cut.Target == defender,
                $"group sword hit at tick {tick} lost the posed chest contact");
            var surface = _duelViews[defender].ChestFrame * cut.ChestLocal;
            float gap = _duelViews[attacker].SwordReach.DistanceToCuttingSpan(surface);
            CheckDuel(gap < 0.035f, $"fighter {attackerId} missed the posed chest by {gap:F3} m at tick {tick}");
            GD.Print($"[NpcGroupBodyCut] SelfTest=PASS Tick={tick} Attacker={attackerId} Defender=1 Reaction={reaction} BladeToChestM={gap:F4}");
        }
    }
}
