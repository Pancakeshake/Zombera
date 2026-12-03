// Retains one direct-input melee click until the current authored swing hands back control.
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController
    {
        private readonly record struct BufferedMeleeClick(string Clip, int Sequence, int SquadMask,
            GodotCameraControlMode Mode, Vector3? Aim);

        private BufferedMeleeClick? _bufferedMelee;
        private string _directMeleeItem;

        private void CancelBufferedMelee() => _bufferedMelee = null;

        private void SyncBufferedMeleeWeapon(string item)
        {
            if (_directMeleeItem != item || !_isMeleeWeaponEquipped) CancelBufferedMelee();
            _directMeleeItem = item;
        }

        private bool BufferDirectMeleeClick(Vector3? aim)
        {
            var clip = (_actors as GodotRealActorSystem)?.ActiveMeleeAttackClip;
            if (!_isMeleeWeaponEquipped || clip == null || !OnFootForMelee)
            {
                CancelBufferedMelee();
                return false;
            }
            // A second click updates the aim of the pending strike without adding another attack.
            _bufferedMelee = new BufferedMeleeClick(clip, _meleeComboSeq, _selectedSquadMask, ActiveCameraControlMode, aim);
            return true;
        }

        private void UpdateBufferedMelee(bool directActive, bool uiBlocked)
        {
            if (_bufferedMelee is not { } click) return;
            if (!directActive || uiBlocked || _crimsonUi.IsTacticalPaused || !OnFootForMelee ||
                _camera.ControlMode != click.Mode || _selectedSquadMask != click.SquadMask ||
                _meleeComboSeq != click.Sequence || _actors is not GodotRealActorSystem actors)
            {
                CancelBufferedMelee();
                return;
            }
            var active = actors.ActiveMeleeAttackClip;
            if (active == click.Clip) return;
            CancelBufferedMelee();
            if (active == null && !actors.IsOneShotActionActive) ExecuteAimedCombatAttack(click.Aim);
        }
    }
}
