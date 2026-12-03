// On-foot guard input and presentation of the simulation's accepted melee actions.
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController
    {
        private bool _keyGuard, _mouseGuard;
        private bool FacingCursor => _isAimingRmb || _mouseGuard;
        private bool OnFootForMelee => !_driveCtrl.IsActive && _main?.HorseRiding?.IsMounted != true &&
            _main?.WeatherWater?.AnyBoarded != true && _main?.WeatherWater?.Immersion != WeatherWater.ImmersionState.Swimming;

        private void SetLocalGuard(bool key, bool mouse)
        {
            var wasHeld = _keyGuard || _mouseGuard;
            _keyGuard = key;
            _mouseGuard = mouse;
            var held = key || mouse;
            if (wasHeld != held && held != (_cachedPlaytest?.Combat?.IsBlocking == true))
                DispatchPlaytest("combat.block", Args(("active", held)));
        }

        private bool HandleMeleeGuardMouse(InputEventMouseButton button, bool firstPerson)
        {
            if (button.ShiftPressed || !button.Pressed)
            {
                var wasGuarding = _mouseGuard;
                SetLocalGuard(_keyGuard, false);
                return wasGuarding && !button.ShiftPressed;
            }
            if (!_isMeleeWeaponEquipped || !OnFootForMelee) return false;
            if (firstPerson) _camera?.SetFirstPersonMouseCapture(true);
            else if (TryPickWorldAimPoint(button.Position, out var point))
            {
                _aimWorldPos = point;
                FaceTowardWorldPoint(point);
            }
            SetLocalGuard(_keyGuard, true);
            return true;
        }

        private void PresentMeleeAttack(PlaytestActionResult result, Dictionary<string, JsonElement> args, float aimYaw)
        {
            if (_actors is not GodotRealActorSystem actors) return;
            var key = ReadStrArg(args, "weaponId", result.State?.Combat?.EquippedWeaponId ?? "");
            var clip = actors.PlayMeleeAttack(key, _meleeComboSeq++);
            if (clip == null || _main?.Subsystems?.CombatSystem is not GodotCombatVisualBridge combat) return;
            combat.NotifyMeleeSwingStarted(clip, actors.PlayerRoot.GlobalPosition, aimYaw,
                ReadBoolArg(args, "heavy", false), followActor: true);
        }

        private void PresentDefenseAction(string action, PlaytestActionResult result)
        {
            if (result?.Ok != true) return;
            if (action == "combat.block") PresentGuardContact(result);
            if (action != "combat.dodge") return;
            CancelBufferedMelee();
            (_actors as GodotRealActorSystem)?.TriggerCombatOneShot("dodge", "");
        }

        private void PresentGuardContact(PlaytestActionResult result)
        {
            if (result.State?.Combat?.IsBlocking != true) return;
            if (result.State.RecentFx is not { Count: > 0 } events) return;
            var last = events[^1];
            var previous = _cachedPlaytest?.RecentFx;
            if (previous is { Count: > 0 } && last.Id <= previous[^1].Id) return;
            if (last.Kind is "block" or "parry")
                (_actors as GodotRealActorSystem)?.TriggerCombatOneShot("block", "");
        }
    }
}
