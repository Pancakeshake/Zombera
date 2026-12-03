// Coordinates incoming blades independently while one shield receives successive impacts.
using System;
using Godot;
using Zombera.Combat.Melee.Actions;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatDojoAndLanceSystem
    {
        private sealed class SwordStroke
        {
            internal int Defender = -1, Swing = -1;
            internal bool Confirmed, Recorded, OneHandBlock, Settled, FollowingHit;
            internal long Tick;
            internal float Progress, ContactPhase;
            internal Vector3 Point, Normal, Slide;
            internal Vector3 FirstPoint, FirstNormal, FirstGrip, LastGrip;
            internal Quaternion FirstRotation, LastRotation;
            internal Vector3? BladeDirection, GuardAimOffset;

            internal void Begin(int defender, int swing)
            {
                if (Defender == defender && Swing == swing) return;
                Defender = defender;
                Swing = swing;
                Confirmed = Recorded = OneHandBlock = Settled = FollowingHit = false;
                BladeDirection = GuardAimOffset = null;
            }
        }

        private sealed class SwordGuardState
        {
            internal int Owner = -1;
            internal double TurnUntil = double.NegativeInfinity, OtherImpactUntil;
        }

        private SwordStroke[] _swordStrokes = Array.Empty<SwordStroke>();
        private SwordGuardState[] _swordGuards = Array.Empty<SwordGuardState>();

        private static bool IsHandheldSword(CombatWeaponKind weapon) =>
            weapon is CombatWeaponKind.Katana or CombatWeaponKind.SwordAndShield;

        private void QueueSwordParry(int attacker, int defender, CombatTraceEvent hit)
        {
            var guard = _duelViews[defender].SwordGuard;
            var sword = _duelViews[attacker].SwordReach;
            if (guard == null || sword == null) return;
            foreach (var pair in _clashPairs)
                if (pair.Shield == defender) pair.Clash?.Cancel();
            _duelViews[defender].CancelZombieBlock();
            var state = _swordGuards[defender] ??= new SwordGuardState();
            var stroke = _swordStrokes[attacker] ??= new SwordStroke();
            if (state.Owner != attacker) DetachSwordOwner(state);
            stroke.Begin(defender, _duel.Fighters[attacker].SwingSerial);
            state.Owner = attacker;
            state.OtherImpactUntil = 0;
            state.TurnUntil = hit.Tick * DuelFrameSeconds + 0.20;
            stroke.Tick = hit.Tick;
            stroke.Confirmed = true;
            stroke.Recorded = false;
            stroke.Settled = false;
            stroke.OneHandBlock = hit.Kind == CombatEventKind.Blocked && _duel.Fighters[attacker].Weapon == CombatWeaponKind.SwordAndShield;
            if (stroke.OneHandBlock)
            {
                stroke.ContactPhase = Mathf.Max(_duelViews[attacker].ClipProgress, _duel.Fighters[attacker].ReleaseStartNorm);
                _duelViews[attacker].CarryPoseIntoImpact(hit.Tick * DuelFrameSeconds);
                var origin = _duelViews[defender].Root.GlobalPosition;
                guard.CaptureBlock(hit.Tick * DuelFrameSeconds, origin + (stroke.GuardAimOffset ?? sword.GripWorld - origin));
                return;
            }
            if (hit.Kind == CombatEventKind.Parried && _duel.Fighters[attacker].Phase == MeleePhase.StaggerLight)
                _duelViews[attacker].CarryPoseIntoImpact(hit.Tick * DuelFrameSeconds);
            guard.Capture(hit.Tick * DuelFrameSeconds);
        }

        private void DetachSwordOwner(SwordGuardState state)
        {
            // A drawn strike can finish its own rebound against its last contact point.
            // If several events arrived before drawing, only the latest strike gets the shield.
            if (state.Owner >= 0 && _swordStrokes[state.Owner] is { Confirmed: true, Recorded: false } unseen)
                unseen.Confirmed = false;
            state.Owner = -1;
        }

        private void RelinquishSwordGuard(int defender)
        {
            var state = _swordGuards[defender];
            if (state == null) return;
            DetachSwordOwner(state);
            state.OtherImpactUntil = (_duel.Tick + 3) * DuelFrameSeconds;
            _duelViews[defender].SwordGuard?.Cancel();
        }

        private void InterruptSwordRebound(int fighter, long tick)
        {
            var stroke = _swordStrokes[fighter];
            if (stroke == null || _duel.Fighters[fighter].LastReactionEnteredTick != tick) return;
            var view = _duelViews[fighter];
            // A second hit can interrupt the first reaction while the sword hand is
            // still returning. Start that new reaction from what the player just saw.
            if (!stroke.Confirmed && !(stroke.FollowingHit && view.CarryingImpactPose)) return;
            if (stroke.Recorded)
            {
                view.CarryPoseIntoImpact(tick * DuelFrameSeconds, restart: true);
                stroke.FollowingHit = true;
            }
            if (_swordGuards[stroke.Defender]?.Owner == fighter)
                RelinquishSwordGuard(stroke.Defender);
            stroke.Confirmed = false;
        }

        private void PresentSwordParries(float alpha, double time, double dt)
        {
            for (int a = 0; a < _duelViews.Length; a++) PrepareSwordStroke(a, alpha, time);
            for (int d = 0; d < _duelViews.Length; d++) PresentSwordGuard(d, time, dt);
            for (int a = 0; a < _swordStrokes.Length; a++)
            {
                if (_swordStrokes[a] is not { Defender: >= 0 } stroke) continue;
                if (stroke.Confirmed) PresentSwordRebound(a, stroke, time, dt);
                else if (stroke.Progress > 0f && _swordGuards[stroke.Defender]?.Owner >= 0)
                    ApproachSwordFace(a, stroke);
            }
        }

        private void PrepareSwordStroke(int index, float alpha, double time)
        {
            var fighter = _duel.Fighters[index];
            if (!IsHandheldSword(fighter.Weapon)) return;
            var stroke = _swordStrokes[index] ??= new SwordStroke();
            stroke.Progress = 0f;
            bool withdrawing = stroke.OneHandBlock ? !stroke.Settled : time < stroke.Tick * DuelFrameSeconds + 0.34;
            if (stroke.Confirmed && withdrawing &&
                fighter.IsAlive && fighter.SwingSerial == stroke.Swing) return;
            stroke.Confirmed = false;
            if (stroke.Recorded && stroke.Swing == fighter.SwingSerial) return;
            if (_duelFinished || fighter.IsShove || fighter.Phase is not (MeleePhase.Windup or MeleePhase.Release)) return;
            var defender = BattleFighterIndex(MeleeDuelBrain.CurrentMeleeTargetId(fighter, _duel.Fighters));
            if (defender < 0) return;
            var target = _duel.Fighters[defender];
            if (target.Weapon != CombatWeaponKind.SwordAndShield || !target.IsBlocking ||
                !MeleeActionRules.IsFacingAttackerInBlockArc(fighter, target)) return;
            stroke.Begin(defender, fighter.SwingSerial);
            stroke.Progress = RenderClipTime(fighter, index, alpha) / Mathf.Max(0.01f, fighter.ReleaseStartNorm);
        }

        private void PresentSwordGuard(int defender, double time, double dt)
        {
            if (_duel.Fighters[defender].Weapon != CombatWeaponKind.SwordAndShield) return;
            var state = _swordGuards[defender] ??= new SwordGuardState();
            if (state.Owner >= 0 && _swordStrokes[state.Owner] is { Confirmed: true } stroke && stroke.Defender == defender)
            {
                if (ApplyConfirmedGuard(defender, state, stroke, time, dt)) return;
            }
            int incoming = time < state.OtherImpactUntil ? -1 : LeadingSword(defender);
            if (state.Owner != incoming && state.Owner >= 0)
                _duelViews[defender].SwordGuard?.Cancel();
            state.Owner = incoming;
            if (incoming < 0) return;
            var sword = _duelViews[incoming].SwordReach;
            var guard = _duelViews[defender].SwordGuard;
            if (sword == null || guard == null) { state.Owner = -1; return; }
            state.TurnUntil = time + 0.10;
            guard.Apply(sword.GripWorld, ApproachWeight(_swordStrokes[incoming]), time, dt);
        }

        private int LeadingSword(int defender)
        {
            foreach (var pair in _clashPairs)
                if (pair.Shield == defender && pair.Clash?.Active == true) return -1;
            float best = 0f;
            int attacker = -1;
            for (int i = 0; i < _swordStrokes.Length; i++)
            {
                var stroke = _swordStrokes[i];
                if (stroke == null || stroke.Defender != defender || stroke.Progress <= best) continue;
                best = stroke.Progress;
                attacker = i;
            }
            return attacker;
        }

        private static float ApproachWeight(SwordStroke stroke) => Mathf.SmoothStep(0.14f, 1.04f, stroke.Progress);

        private void ApproachSwordFace(int attacker, SwordStroke stroke)
        {
            var view = _duelViews[stroke.Defender];
            var guard = view.SwordGuard;
            var sword = _duelViews[attacker].SwordReach;
            if (guard == null || sword == null) return;
            float weight = ApproachWeight(stroke);
            stroke.GuardAimOffset = sword.GripWorld - view.Root.GlobalPosition;
            var clearance = Mathf.Lerp(0.24f, 0.055f, weight);
            sword.Apply(guard.FacePointWorld + guard.FaceNormalWorld * clearance, guard.FaceNormalWorld, weight);
            stroke.BladeDirection = (sword.EdgeWorld - sword.GripWorld).Normalized();
        }

        private bool ApplyConfirmedGuard(int defender, SwordGuardState state, SwordStroke stroke, double time, double dt)
        {
            var view = _duelViews[defender];
            var guard = view.SwordGuard;
            var age = time - stroke.Tick * DuelFrameSeconds;
            if (!guard.BlockActive && stroke.Recorded && (age >= 0.14 || !_duel.Fighters[defender].IsBlocking))
                return false;
            var origin = view.Root.GlobalPosition;
            stroke.GuardAimOffset ??= _duelViews[state.Owner].SwordReach.GripWorld - origin;
            guard.Apply(origin + stroke.GuardAimOffset.Value, 1f, time, dt);
            stroke.Point = guard.FacePointWorld;
            stroke.Normal = guard.FaceNormalWorld;
            return true;
        }

        private void PresentSwordRebound(int attacker, SwordStroke stroke, double time, double dt)
        {
            var age = (float)(time - stroke.Tick * DuelFrameSeconds);
            var sword = _duelViews[attacker].SwordReach;
            if (stroke.OneHandBlock && stroke.Recorded)
            {
                ReleaseCaughtBlade(stroke, sword, age, (float)dt);
                return;
            }
            if (!stroke.Recorded)
                stroke.Slide = (sword.EdgeWorld - stroke.Point).Slide(stroke.Normal).Normalized();
            float recoil = Mathf.SmoothStep(0.012f, 0.135f, age);
            // Accommodate world-position precision when the fighters are kilometres from the origin.
            float inset = 0.0015f * (1f - Mathf.SmoothStep(0f, 0.025f, age));
            var goal = stroke.Point + stroke.Normal * (0.18f * recoil - inset) + stroke.Slide * (0.085f * recoil);
            sword.Apply(goal, stroke.Normal, 1f - Mathf.SmoothStep(0.065f, 0.34f, age), stroke.BladeDirection);
            if (stroke.Recorded) return;
            stroke.BladeDirection = (sword.EdgeWorld - sword.GripWorld).Normalized();
            stroke.FirstPoint = stroke.Point;
            stroke.FirstNormal = stroke.Normal;
            stroke.FirstGrip = stroke.LastGrip = sword.GripWorld;
            stroke.FirstRotation = stroke.LastRotation = sword.GripRotation;
            stroke.Recorded = true;
            _duelArena.SetMeta("sword_parry_tick", stroke.Tick);
            _duelArena.SetMeta("sword_parry_attacker", _duel.Fighters[attacker].Id);
            _duelArena.SetMeta("sword_parry_defender", _duel.Fighters[stroke.Defender].Id);
            _duelArena.SetMeta("sword_parry_gap", sword.LastGapMeters);
        }

        private static void ReleaseCaughtBlade(SwordStroke stroke, GodotNpcSwordReach sword, float age, float dt)
        {
            var authoredGrip = sword.GripWorld;
            var authoredRotation = sword.GripRotation;
            var rebound = Mathf.SmoothStep(0.012f, 0.145f, age);
            var follow = (stroke.Point - stroke.FirstPoint).LimitLength(0.055f);
            var grip = stroke.FirstGrip + follow + (stroke.FirstNormal * 0.18f + stroke.Slide * 0.07f) * rebound;
            float release = Mathf.SmoothStep(0.06f, 0.29f, age);
            var wantedGrip = grip.Lerp(authoredGrip, release);
            var wantedRotation = stroke.FirstRotation.Slerp(authoredRotation, release);
            float arc = stroke.LastRotation.AngleTo(wantedRotation);
            var rotation = arc > 0.0001f ? stroke.LastRotation.Slerp(wantedRotation, Mathf.Min(1f, 6f * dt / arc)) : wantedRotation;
            sword.ApplyReleasedGrip(stroke.LastGrip.MoveToward(wantedGrip, 4.8f * dt), rotation);
            stroke.LastGrip = sword.GripWorld;
            stroke.LastRotation = sword.GripRotation;
            stroke.Settled = release >= 1f && stroke.LastGrip.DistanceSquaredTo(authoredGrip) < 0.000009f &&
                stroke.LastRotation.AngleTo(authoredRotation) < 0.01f;
        }
    }
}

