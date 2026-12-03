using Godot;

namespace Zombera.GodotSpike;

// The UMA face includes animated lip joints, even on the crouched and leaning poses.
public sealed partial class GodotCharacterRigPool
{
    private Skeleton3D _breathSkeleton;
    private int _breathHead = -1, _upperLip = -1, _lowerLip = -1;
    private Basis _restHeadAxes;

    internal bool TryGetBreathMouth(out Vector3 mouth, out Vector3 forward)
    {
        mouth = forward = Vector3.Zero;
        if (!GodotObject.IsInstanceValid(_playerRoot) || !_playerRoot.IsVisibleInTree()) return false;
        if (_breathSkeleton != _playerSkeleton) BindBreathBones();
        forward = _playerRoot.GlobalBasis.Z.Normalized();
        var scale = _playerScale.Y;
        if (_breathHead < 0)
        {
            mouth = _playerRoot.GlobalPosition + Vector3.Up * (1.56f * scale) + forward * (.10f * scale);
            return true;
        }
        var toWorld = _playerSkeleton.GlobalTransform;
        var head = toWorld * _playerSkeleton.GetBoneGlobalPose(_breathHead);
        var rest = toWorld.Basis.Orthonormalized() * _restHeadAxes;
        var rotation = head.Basis.Orthonormalized() * rest.Inverse();
        var restForward = forward;
        forward = (rotation * restForward).Normalized();
        if (_upperLip >= 0 && _lowerLip >= 0)
        {
            var upper = _playerSkeleton.GetBoneGlobalPose(_upperLip).Origin;
            var lower = _playerSkeleton.GetBoneGlobalPose(_lowerLip).Origin;
            mouth = toWorld * ((upper + lower) * .5f) + forward * (.014f * scale);
        }
        else mouth = head.Origin + rotation * ((Vector3.Up * .03f + restForward * .125f) * scale);
        return true;
    }

    private void BindBreathBones()
    {
        _breathSkeleton = _playerSkeleton;
        _breathHead = GodotCharacterDnaApplier.ResolveHeadBoneIdx(_playerSkeleton);
        _upperLip = _playerSkeleton?.FindBone("LipsSuperior") ?? -1;
        _lowerLip = _playerSkeleton?.FindBone("LipsInferior") ?? -1;
        if (_breathHead >= 0) _restHeadAxes = _playerSkeleton.GetBoneGlobalRest(_breathHead).Basis.Orthonormalized();
    }
}
