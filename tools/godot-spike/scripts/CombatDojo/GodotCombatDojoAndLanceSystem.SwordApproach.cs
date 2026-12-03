// Prepares the visible arm for a nearby sweep while leaving a gap until the simulation confirms contact.
using System;
using Godot;
using Zombera.Combat.Melee.Actions;
using Zombera.Sim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatDojoAndLanceSystem
    {
        private const float SwordApproachSeconds = 0.19f;

        private void PrepareBodyCut(int index, ArenaFighterState state, SwordBodyCut cut, double time)
        {
            var reach = _duelViews[index].SwordReach;
            if (cut.ApproachSwing != state.SwingSerial && cut.Checked != _duel.Tick)
            {
                cut.Checked = _duel.Tick;
                TryStartSwordApproach(index, state, cut, time);
            }
            if (cut.ApproachSwing != state.SwingSerial) return;
            float duration = Mathf.Max(0.001f, (float)(cut.ExpectedTime - cut.StartTime));
            float t = Mathf.SmoothStep(0f, duration, (float)(time - cut.StartTime));
            var chest = _duelViews[cut.ApproachTarget].ChestFrame;
            var surface = chest * cut.AimLocal;
            var inward = (chest.Basis * cut.InwardLocal).Normalized();
            var goal = surface - inward * 0.055f;
            float late = (float)(time - cut.ExpectedTime);
            if (late > 0.16f) return;
            reach.ApproachCut(cut.Direction, cut.AimFraction, goal, inward, cut.StartGrip,
                cut.StartRotation, t, 1f - Mathf.SmoothStep(0f, 0.16f, late), time, chest * cut.FrontLocal);
        }

        private void TryStartSwordApproach(int index, ArenaFighterState state, SwordBodyCut cut, double time)
        {
            if (state.Phase == MeleePhase.Recovery || _duelTraces == null) return;
            int target = BattleFighterIndex(MeleeDuelBrain.CurrentMeleeTargetId(state, _duel.Fighters));
            if (target < 0) return;
            var defender = _duel.Fighters[target];
            if (defender.Faction == CombatFaction.Zombie || !defender.IsAlive || defender.IsDown ||
                defender.IsBlocking || defender.Phase == MeleePhase.Dodge || state.HasHitTarget(defender.Id)) return;
            if (!ForecastSwordCut(state, defender, out var line, out var hit, out float fraction, out float delay)) return;
            var victim = _duelViews[target];
            var reach = _duelViews[index].SwordReach;
            var point = BattlePoint(hit.x, hit.y, hit.z);
            var inward = (point - reach.ShoulderWorld).Slide(Vector3.Up).Normalized();
            if (!victim.TryResolveTorsoContact(point - inward * 0.85f, point, out var surface)) return;
            cut.ApproachSwing = state.SwingSerial;
            cut.ApproachTarget = target;
            cut.StartTime = time;
            cut.ExpectedTime = _duel.Tick * DuelFrameSeconds + delay;
            var local = victim.ChestFrame.AffineInverse();
            cut.AimLocal = local * surface;
            cut.FrontLocal = local * (surface - inward * victim.TorsoFrontOffset(surface, inward));
            cut.InwardLocal = local.Basis * inward;
            cut.Direction = _duelArena.GlobalBasis * (line.Tip - line.Base);
            cut.AimFraction = fraction;
            cut.StartGrip = reach.GripWorld;
            cut.StartRotation = reach.GripRotation;
        }

        private bool ForecastSwordCut(ArenaFighterState state, ArenaFighterState target, out BladeLine line,
            out SimVec3 point, out float station, out float delay)
        {
            line = default; point = default; station = 0f;
            bool windup = state.Phase == MeleePhase.Windup;
            float step = (float)DuelFrameSeconds;
            delay = windup ? Mathf.Ceil((state.PhaseDuration - state.PhaseTimer) / step) * step : 0f;
            float phase = windup ? state.ReleaseStartNorm : state.ClipNormTime;
            float increment = windup ? 0.055f : (state.ReleaseEndNorm - state.ReleaseStartNorm) * step / state.PhaseDuration;
            var previous = SampleLine(phase);
            for (int i = 0; i < 7 && delay <= SwordApproachSeconds && phase <= state.ReleaseEndNorm; i++)
            {
                var current = SampleLine(phase);
                var result = BodyZoneContact.TestSweptWeaponAgainstDefender(previous.Base, previous.Tip,
                    current.Base, current.Tip, i > 0, target.Pos, target.IsDown, target.YawDeg, target.DownProgress01);
                if (result.Hit || result.Graze)
                {
                    if (result.Zone != BodyZone.Torso) return false;
                    var before = new BladeLine(FromSim(previous.Base), FromSim(previous.Tip));
                    var after = new BladeLine(FromSim(current.Base), FromSim(current.Tip));
                    point = result.ContactPoint;
                    var witness = LocateCut(before, after, FromSim(point));
                    station = witness.X;
                    line = before.Blend(after, witness.Y);
                    return true;
                }
                previous = current; phase += increment; delay += step;
            }
            return false;

            (SimVec3 Base, SimVec3 Tip) SampleLine(float norm)
            {
                _duelTraces.EvaluateWorldForSex(state.ActiveClip, state.Sex, norm, state.Pos, state.YawDeg,
                    out var a, out var b, out _, out _);
                return (a, b);
            }
        }
    }
}
