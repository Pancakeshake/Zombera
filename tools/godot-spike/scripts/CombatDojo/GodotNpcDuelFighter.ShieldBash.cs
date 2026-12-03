// Carries the current stance into the authored bash contact and back to guard on a single render clock.
using System;
using Godot;
using Zombera.Combat.Melee.Actions;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotNpcDuelFighter
    {
        private const double BashGuardBlendSeconds = 0.19;
        internal bool StartingBash(int swing) => _bashSwing != swing;

        internal float ShieldClearance(Transform3D plate, GodotNpcShieldSurface face) =>
            _torsoContact?.ShieldClearance(plate, face) ?? 0f;

        internal void BeginShieldBash(ArenaFighterState state, GodotNpcDuelFighter opponent, double time, double tick)
        {
            _bashSwing = state.SwingSerial;
            _gaitClip = null;
            _bashStart = time;
            double remaining = state.Phase == MeleePhase.Windup ? state.PhaseDuration - state.PhaseTimer : tick;
            _bashArrival = time + (Math.Ceiling(Math.Max(0.0, remaining) / tick) + 1) * tick;
            _bashRecover = _bashArrival + 0.050;
            _bashReturning = false;
            _bashStep?.Begin();
            CarryPoseIntoImpact(time, restart: true, duration: _bashArrival - time);
            _bashReach ??= GodotNpcShieldBash.Bind(_skeleton);
            _bashReach?.Begin(opponent);
            if (_pendingBash is { } hit && hit.Swing == _bashSwing)
                ConfirmShieldBash(hit.Swing, hit.Target, hit.Point, hit.Time);
            _pendingBash = null;
        }

        internal void ConfirmShieldBash(int swing, GodotNpcDuelFighter opponent, Vector3 point, double time)
        {
            if (_bashSwing != swing)
            {
                // A long render frame can consume the windup and the contact in one simulation batch.
                _pendingBash = (swing, opponent, point, time);
                return;
            }
            _bashReach?.Confirm(opponent, point);
            _bashRecover = time + 0.050;
        }

        internal void SampleShieldBash(ArenaFighterState state, double time, double dt)
        {
            _bashPressure = time < _bashRecover + BashGuardBlendSeconds;
            if (!_bashReturning && time >= _bashRecover)
            {
                // Capture the actual braced wrist before the fitted pose is removed.
                CarryPoseIntoImpact(time, restart: true, duration: BashGuardBlendSeconds);
                _bashReturning = true;
            }
            if (_bashReturning)
            {
                Select(_guard);
                if (_length > 0) Sample((_time + dt) % _length, dt, state, time);
                return;
            }
            Select(state.ActiveClip);
            // In the shipped clip the shield faces forward at 30.4%; the later sweep turns it across the body.
            Sample(0.304 * _length, dt, state, time);
            _bashStride = Mathf.Clamp((float)((time - _bashStart) / (_bashArrival - _bashStart)), 0f, 1f);
            _bashReach?.SetWeight(Mathf.SmoothStep(0f, 1f, _bashStride));
        }

        internal void PlaceShieldBash(bool attacking, double dt)
        {
            if (attacking && !_bashReturning)
            {
                _bashReach?.Apply();
            }
            else _bashStep?.Release();
            _bashStep?.Apply(_bashStride, dt);
            if (attacking && _bashPressure) _bashReach?.OfferDeflection();
        }

        internal void OfferShieldPressure(GodotNpcShieldBash bash, float distance)
        {
            if (_polearm == null || (_pressingBash != null && distance >= _pressDistance)) return;
            _pressingBash = bash;
            _pressDistance = distance;
        }

        internal void PresentShieldPressure(ArenaFighterState state, double dt)
        {
            if (state.IsBlocking || state.Phase == MeleePhase.Dodge) _pressingBash = null;
            if (_pressingBash == null) _bashDeflection?.Release(dt);
            else
            {
                _bashDeflection ??= new GodotNpcBashDeflection(_skeleton);
                _pressingBash.Deflect(_bashDeflection, dt);
                _pressingBash = null;
            }
        }
    }

}
