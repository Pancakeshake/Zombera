// Aims a two-handed thrust at the moving zombie and releases the pose after the confirmed contact.
using System;
using Godot;
using Zombera.Combat.Melee.Actions;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatDojoAndLanceSystem
    {
        private sealed class SpearStroke
        {
            internal int Swing = -1, Target = -1;
            internal bool Bound, Confirmed, ResolveHit;
            internal bool Withdrawing, Settled;
            internal long Tick;
            internal double LimitFacingUntil = double.NegativeInfinity;
            internal Vector3 ChestLocal, SimPoint, Incoming, LastTip;
            internal MeleePhase TargetPhase;

            internal void Begin(int swing, int target)
            {
                Swing = swing;
                Target = target;
                Bound = Confirmed = ResolveHit = Withdrawing = Settled = false;
            }
        }

        private SpearStroke[] _spearStrokes = Array.Empty<SpearStroke>();

        private void QueueSpearBodyContact(int attacker, int defender, CombatTraceEvent hit, Vector3 point)
        {
            var pole = _duel.Fighters[attacker];
            if (pole.Weapon != CombatWeaponKind.Polearm || pole.IsShove || hit.Zone != BodyZone.Torso ||
                _duel.Fighters[defender].Faction != CombatFaction.Zombie) return;
            var stroke = _spearStrokes[attacker] ??= new SpearStroke();
            if (stroke.Confirmed && stroke.Swing == pole.SwingSerial) return;
            if (stroke.Swing != pole.SwingSerial || stroke.Target != defender) stroke.Begin(pole.SwingSerial, defender);
            stroke.Confirmed = stroke.ResolveHit = true;
            stroke.SimPoint = point;
            stroke.Tick = hit.Tick;
            if (!_duel.Fighters[defender].IsAlive)
                stroke.LimitFacingUntil = (hit.Tick * DuelFrameSeconds) + 0.7;
        }

        private Transform3D LimitSpearRetarget(int index, Transform3D desired, double renderTime, double dt)
        {
            var stroke = _spearStrokes[index];
            if (stroke == null) return desired;
            // The simulation can choose an opponent behind the fighter in one tick after a kill.
            return LimitFacing(index, desired, renderTime, dt, ref stroke.LimitFacingUntil);
        }

        private Transform3D LimitFacing(int index, Transform3D desired, double renderTime, double dt, ref double until)
        {
            if (double.IsNegativeInfinity(until)) return desired;
            var oldForward = _duelViews[index].Root.Transform.Basis.Z;
            float yaw = Mathf.Atan2(oldForward.X, oldForward.Z);
            var forward = desired.Basis.Z;
            float turn = Mathf.AngleDifference(yaw, Mathf.Atan2(forward.X, forward.Z));
            float step = Mathf.DegToRad(260f) * (float)dt;
            if (Mathf.Abs(turn) <= step)
            {
                if (renderTime >= until) until = double.NegativeInfinity;
                return desired;
            }
            return new Transform3D(new Basis(Vector3.Up, yaw + Mathf.Clamp(turn, -step, step)), desired.Origin);
        }

        private void PresentSpearContacts(float alpha, double dt)
        {
            for (int i = 0; i < _duelViews.Length; i++)
            {
                var pole = _duel.Fighters[i];
                if (pole.Weapon != CombatWeaponKind.Polearm || pole.IsShove) continue;
                var stroke = _spearStrokes[i] ??= new SpearStroke();
                if (stroke.Swing != pole.SwingSerial) AcquireSpearTarget(stroke, pole);
                if (stroke.Target < 0 || HasShieldContact(i)) continue;
                ApplySpearStroke(stroke, pole, i, alpha, dt);
            }
        }

        private bool HasShieldContact(int index)
        {
            foreach (var pair in _clashPairs)
                if ((pair.Pole == index || pair.Shield == index) && pair.Clash?.Active == true) return true;
            return false;
        }

        private void AcquireSpearTarget(SpearStroke stroke, ArenaFighterState pole)
        {
            var target = BattleFighterIndex(MeleeDuelBrain.CurrentMeleeTargetId(pole, _duel.Fighters));
            if (target >= 0 && _duel.Fighters[target].Faction != CombatFaction.Zombie) target = -1;
            stroke.Begin(pole.SwingSerial, target);
        }

        private void ApplySpearStroke(SpearStroke stroke, ArenaFighterState pole, int index, float alpha, double dt)
        {
            var age = (float)((_duel.Tick - stroke.Tick + alpha) * DuelFrameSeconds);
            if (!CanPresentSpearStroke(stroke, pole)) return;
            var reach = _duelViews[index].SpearReach;
            if (reach == null) return;
            var recipient = _duelViews[stroke.Target];
            var chest = recipient.ChestFrame;
            var phase = _duel.Fighters[stroke.Target].Phase;
            bool impact = stroke.ResolveHit;
            if (!stroke.Bound || impact || (!stroke.Confirmed && stroke.TargetPhase != phase))
                BindSpearSurface(stroke, recipient, reach, chest, phase);
            if (!stroke.Bound) return;

            var surface = chest * stroke.ChestLocal;
            if (stroke.Confirmed)
            {
                WithdrawSpear(stroke, reach, surface, age, dt);
                if (impact) RecordSpearContact(stroke, reach);
                return;
            }
            ApproachWithSpear(pole, index, alpha, reach, surface);
        }

        private static void WithdrawSpear(SpearStroke stroke, GodotNpcSpearReach reach, Vector3 surface, float age, double dt)
        {
            var retreat = 0.26f * Mathf.SmoothStep(0.025f, 0.15f, age);
            var authored = reach.TipWorld;
            var goal = (surface - stroke.Incoming * retreat).Lerp(authored, Mathf.SmoothStep(0.055f, 0.22f, age));
            // The next guard clip can swing the mounted head metres in a few samples.
            // Limit its travel through that transition until it catches the moving authored pose.
            if (stroke.Withdrawing && age > 0.055f)
                goal = stroke.LastTip + (goal - stroke.LastTip).LimitLength(8f * (float)dt);
            reach.Apply(goal, 1f);
            stroke.LastTip = reach.TipWorld;
            stroke.Withdrawing = true;
            stroke.Settled = age >= 0.22f && stroke.LastTip.DistanceSquaredTo(authored) < 0.000004f;
        }

        private bool CanPresentSpearStroke(SpearStroke stroke, ArenaFighterState pole)
        {
            if (pole.Phase is not (MeleePhase.Windup or MeleePhase.Release or MeleePhase.Recovery)) return false;
            if (stroke.Confirmed) return !stroke.Settled;
            if (!_duel.Fighters[stroke.Target].IsAlive) return false;
            return pole.Phase != MeleePhase.Recovery || (stroke.Bound && pole.PhaseTimer < 0.15f);
        }

        private void ApproachWithSpear(ArenaFighterState pole, int index, float alpha, GodotNpcSpearReach reach, Vector3 surface)
        {
            var windup = RenderClipTime(pole, index, alpha) / Mathf.Max(0.01f, pole.ReleaseStartNorm);
            var weight = pole.Phase == MeleePhase.Recovery ? 1f - Mathf.SmoothStep(0f, 0.15f, pole.PhaseTimer + alpha * (float)DuelFrameSeconds)
                : Mathf.SmoothStep(0.23f, 1f, windup);
            // Leave air between the blade and the target until the simulated trace hits.
            var direction = (surface - reach.GripWorld).Normalized();
            reach.Apply(surface - direction * Mathf.Lerp(0.26f, 0.09f, weight), weight);
        }

        private static void BindSpearSurface(SpearStroke stroke, GodotNpcDuelFighter recipient,
            GodotNpcSpearReach reach, Transform3D chest, MeleePhase phase)
        {
            var aim = stroke.Bound ? chest * stroke.ChestLocal : chest.Origin;
            if (stroke.ResolveHit)
                aim = stroke.Bound ? aim + (stroke.SimPoint - aim).LimitLength(0.065f) : stroke.SimPoint;
            var grip = reach.GripWorld;
            stroke.Bound = recipient.TryResolveTorsoContact(grip, aim, out var point);
            if (stroke.Bound) stroke.ChestLocal = chest.AffineInverse() * point;
            if (stroke.ResolveHit) stroke.Incoming = (point - grip).Normalized();
            stroke.ResolveHit = false;
            stroke.TargetPhase = phase;
        }

        private void RecordSpearContact(SpearStroke stroke, GodotNpcSpearReach reach)
        {
            _duelArena.SetMeta("spear_body_tick", stroke.Tick);
            _duelArena.SetMeta("spear_body_defender", _duel.Fighters[stroke.Target].Id);
            _duelArena.SetMeta("spear_body_gap", reach.LastGapMeters);
        }
    }
}
