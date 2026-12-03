// Fits each sword's sampled sweep to its equipped blade and the confirmed recipient's visible torso.
using System;
using Godot;
using Zombera.Combat.Melee.Actions;
using Zombera.Sim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatDojoAndLanceSystem
    {
        private readonly record struct BladeLine(Vector3 Base, Vector3 Tip)
        {
            internal Vector3 At(float fraction) => Base.Lerp(Tip, fraction);
            internal BladeLine Blend(BladeLine other, float t) => new(Base.Lerp(other.Base, t), Tip.Lerp(other.Tip, t));
        }

        private sealed class SwordBodyCut
        {
            internal BladeLine Previous, Impact;
            internal bool HasPrevious, Bound;
            internal int Swing = -1, Target = -1;
            internal long Tick;
            internal Vector3 SimPoint, ChestLocal, Incoming;
            internal float Fraction;
            internal int ApproachSwing = -1, ApproachTarget = -1;
            internal long Checked = -1;
            internal double StartTime, ExpectedTime;
            internal Vector3 StartGrip, AimLocal, FrontLocal, InwardLocal, Direction;
            internal Quaternion StartRotation;
            internal float AimFraction;
        }

        private SwordBodyCut[] _bodyCuts = Array.Empty<SwordBodyCut>();
        private static Vector3 FromSim(SimVec3 point) => new(point.x, point.y, point.z);

        private void SavePreviousCut(int index)
        {
            var state = _duel.Fighters[index];
            if (!IsHandheldSword(state.Weapon)) return;
            var cut = _bodyCuts[index] ??= new SwordBodyCut();
            cut.HasPrevious = state.HasPrevBlade && state.Phase == MeleePhase.Release;
            if (cut.HasPrevious) cut.Previous = new(FromSim(state.LastBladeBase), FromSim(state.LastBladeTip));
        }

        private void QueueSwordBodyCut(int attacker, int defender, CombatTraceEvent hit, Vector3 point)
        {
            var source = _duel.Fighters[attacker];
            var recipient = _duel.Fighters[defender];
            if (source.IsShove || !IsHandheldSword(source.Weapon) || hit.Zone != BodyZone.Torso ||
                recipient.Faction == CombatFaction.Zombie) return;
            var cut = _bodyCuts[attacker] ??= new SwordBodyCut();
            var current = new BladeLine(FromSim(source.LastBladeBase), FromSim(source.LastBladeTip));
            var previous = cut.HasPrevious ? cut.Previous : current;
            var witness = LocateCut(previous, current, new Vector3(hit.ContactX, hit.ContactY, hit.ContactZ));
            cut.Fraction = witness.X;
            cut.Impact = previous.Blend(current, witness.Y);
            cut.Swing = source.SwingSerial;
            cut.Target = defender;
            cut.Tick = hit.Tick;
            cut.SimPoint = point;
            cut.Bound = false;
            var origin = _duelViews[attacker].SwordReach?.ShoulderWorld ?? _duelViews[attacker].WeaponHandPosition;
            cut.Incoming = (point - origin).Slide(Vector3.Up).Normalized();
            if (recipient.IsAlive && recipient.LastReactionEnteredTick == hit.Tick &&
                recipient.Phase is MeleePhase.StaggerLight or MeleePhase.StaggerHeavy)
            {
                var away = (_duelViews[defender].Root.GlobalPosition - _duelViews[attacker].Root.GlobalPosition).Slide(Vector3.Up);
                if (!away.IsZeroApprox()) _duelViews[defender].BeginTorsoHit(away.Normalized(), hit.Tick * DuelFrameSeconds, hit.Tick);
            }
        }

        // Match the exact swept tip, base, midpoint or stationary edge segment that generated the hit.
        private static Vector2 LocateCut(BladeLine previous, BladeLine current, Vector3 point)
        {
            float best = float.PositiveInfinity;
            var witness = Vector2.Zero;
            var middle = previous.Blend(current, 0.5f);
            Check(current.Base, current.Tip, new(0, 1), new(1, 1));
            Check(middle.Base, middle.Tip, new(0, 0.5f), new(1, 0.5f));
            Check(previous.Tip, current.Tip, new(1, 0), new(1, 1));
            Check(previous.At(0.5f), current.At(0.5f), new(0.5f, 0), new(0.5f, 1));
            Check(previous.Base, current.Base, Vector2.Zero, new(0, 1));
            return witness;

            void Check(Vector3 a, Vector3 b, Vector2 start, Vector2 end)
            {
                var line = b - a;
                float t = Mathf.Clamp((point - a).Dot(line) / Mathf.Max(line.LengthSquared(), 1e-10f), 0f, 1f);
                float gap = a.Lerp(b, t).DistanceSquaredTo(point);
                if (gap >= best) return;
                best = gap;
                witness = start.Lerp(end, t);
            }
        }

        private void PresentSwordCuts(double time)
        {
            for (int i = 0; i < _bodyCuts.Length; i++)
            {
                var state = _duel.Fighters[i];
                if (_bodyCuts[i] is not { } cut || !CanDrawCut(i, state)) continue;
                if (cut.Swing == state.SwingSerial) DrawConfirmedCut(i, cut, time);
                else if (!_duelFinished) PrepareBodyCut(i, state, cut, time);
            }
        }

        private bool CanDrawCut(int index, ArenaFighterState state)
        {
            if (_duelViews[index].SwordReach == null || !state.IsAlive || state.IsShove || HasShieldContact(index) ||
                state.Phase is not (MeleePhase.Windup or MeleePhase.Release or MeleePhase.Recovery)) return false;
            if (_swordStrokes[index] is { } parry && parry.Swing == state.SwingSerial &&
                (parry.Recorded || parry.Confirmed || parry.Progress > 0f)) return false;
            return true;
        }

        private void DrawConfirmedCut(int index, SwordBodyCut cut, double time)
        {
            var reach = _duelViews[index].SwordReach;
            float age = (float)(time - cut.Tick * DuelFrameSeconds);
            if (age >= 0.34f) return;
            var victim = _duelViews[cut.Target];
            if (!cut.Bound && victim.TryResolveTorsoContact(cut.SimPoint - cut.Incoming * 0.65f, cut.SimPoint, out var surface))
            {
                cut.ChestLocal = victim.ChestFrame.AffineInverse() * surface;
                cut.Bound = true;
            }
            var contact = cut.Bound ? victim.ChestFrame * cut.ChestLocal : cut.SimPoint;
            var direction = _duelArena.GlobalBasis * (cut.Impact.Tip - cut.Impact.Base);
            float follow = Mathf.SmoothStep(0.012f, 0.20f, age);
            var slide = direction.Slide(cut.Incoming).Normalized();
            contact += (slide * 0.12f - cut.Incoming * 0.09f) * follow;
            reach.FinishCut(direction, cut.Fraction, contact, cut.Incoming, time, age);
        }
    }
}
