// Places one mixed, individually cuttable verge patch on suitable ground near the starting player.
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTerrainGrassSystem
    {
        private const string AuthoredPatchScene = "res://assets/cuttable_grass/grass_verge_patch.tscn";
        private Node3D _authoredPatch;
        private Vector2 _patchCenter;
        private ulong _nextPatchSearch;

        private bool PlaceAuthoredPatchNearPlayer(Vector2 focus)
        {
            if (_authoredPatch != null || Time.GetTicksMsec() < _nextPatchSearch) return false;
            var player = _host.Subsystems?.ActorSystem?.PlayerRoot;
            if (player == null || !GodotObject.IsInstanceValid(player)) return false;
            var anchor = new Vector2(player.GlobalPosition.X, player.GlobalPosition.Z);
            if (anchor.DistanceSquaredTo(focus) > GuardRebuildDistM * GuardRebuildDistM) return false;
            _nextPatchSearch = Time.GetTicksMsec() + 5000;
            if (!FindPatchSite(anchor, out var location)) return false;
            if (!TrySampleTurf(_scene.Terrain, location.X, location.Y, out var groundY, out _)) return false;

            var scene = GD.Load<PackedScene>(AuthoredPatchScene);
            if (scene == null) return false;
            _authoredPatch = scene.Instantiate<Node3D>();
            foreach (var node in _authoredPatch.FindChildren("*", "MeshInstance3D", true, false))
                ((MeshInstance3D)node).MaterialOverride = _waysideMat;
            _root.AddChild(_authoredPatch);
            _patchCenter = location;
            _authoredPatch.GlobalPosition = new Vector3(location.X, groundY, location.Y);
            return true;
        }

        private void GroundStarterPatch()
        {
            if (_authoredPatch == null) return;
            for (var i = 0; i < _authoredPatch.GetChildCount(); i++)
            {
                if (_authoredPatch.GetChild(i) is not Node3D clump) continue;
                var pos = clump.GlobalPosition;
                var rooted = TrySampleTurf(_scene.Terrain, pos.X, pos.Z, out var y, out var up) && up.Y > 0f;
                if (clump.Visible != rooted)
                {
                    clump.Visible = rooted;
                    clump.ProcessMode = rooted ? Node.ProcessModeEnum.Inherit : Node.ProcessModeEnum.Disabled;
                }
                if (!rooted) continue;
                var basis = clump.GlobalBasis;
                var grounded = new Transform3D(RootBasis(up, basis.Z) * Basis.FromScale(basis.Scale), new Vector3(pos.X, y, pos.Z));
                if (!clump.GlobalTransform.IsEqualApprox(grounded)) clump.GlobalTransform = grounded;
            }
        }

        private bool FindPatchSite(Vector2 anchor, out Vector2 location)
        {
            for (var distance = 2; distance <= 32; distance += 3)
            {
                for (var direction = 0; direction < 8; direction++)
                {
                    location = anchor + Vector2.FromAngle(direction * Mathf.Tau / 8f) * distance;
                    if (ClearPatchFootprint(location)) return true;
                }
            }
            location = default;
            return false;
        }

        private bool ClearPatchFootprint(Vector2 center)
        {
            // Highland starting districts also get a patch. The continuous meadow keeps its normal treeline.
            if (!TryEvaluateGrassPlacement(_scene.Terrain, center.X, center.Y, out _, out _, out _, float.MaxValue, out var beach)) return false;
            if (beach.Influence > 0.25f) return false;
            for (var corner = 0; corner < 4; corner++)
            {
                var x = center.X + ((corner & 1) == 0 ? -1.3f : 1.3f);
                var z = center.Y + ((corner & 2) == 0 ? -1f : 1f);
                if (!TryEvaluateGrassPlacement(_scene.Terrain, x, z, out _, out _, out _, float.MaxValue)) return false;
            }
            return true;
        }

        private bool IsInAuthoredPatch(float x, float z) => _authoredPatch != null &&
            Mathf.Abs(x - _patchCenter.X) < 1.3f && Mathf.Abs(z - _patchCenter.Y) < 1f;

        private void ClearAuthoredPatch()
        {
            if (_authoredPatch != null && GodotObject.IsInstanceValid(_authoredPatch)) _authoredPatch.QueueFree();
            _authoredPatch = null;
            _nextPatchSearch = 0;
        }
    }
}
