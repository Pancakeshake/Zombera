// Player support follows an authored ramp and floor, independently of which floor the camera is inspecting.
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController
    {
        private readonly KitStairTraversal _storeyWalk = new();
        private int _walkBuilding = -1;

        private void PrepareWalkedStorey(Vector2 from)
        {
            var entries = _main?.EnterableBuildings;
            if (entries == null) return;
            int building = entries.PrimaryCutawayBuildingIndex;
            if (building != _walkBuilding && _walkBuilding >= 0 &&
                entries.TryGetActiveProxy(_walkBuilding, out var current) && current.ContainsXZ(from, 0f))
                building = _walkBuilding;
            if (building != _walkBuilding) BindWalkedBuilding(building);
            var dresser = _main.Subsystems?.InteriorSystem as GodotInteriorDresser;
            if (building >= 0 && dresser?.ActiveCutawayBuildingIndex == building && dresser.ActiveStoreyIndex != _storeyWalk.Level)
                dresser.SetWalkedStorey(building, _storeyWalk.Level);
        }

        private void BindWalkedBuilding(int building)
        {
            _walkBuilding = building;
            var stream = (_main?.Subsystems?.WorldBuilder as ZomberaSceneBuilder)?.BuildingKits;
            if (stream != null && stream.TryGetArchitecture(building, out var kit, out var xf, out _))
                _storeyWalk.Bind(kit, xf);
            else _storeyWalk.Bind(null, Transform3D.Identity);
        }

        private Vector2 FollowStorey(Vector2 previous, Vector2 desired)
        {
            int was = _storeyWalk.Level;
            if (!_storeyWalk.Move(previous, desired)) return previous;
            if (was != _storeyWalk.Level && _main?.Subsystems?.InteriorSystem is GodotInteriorDresser dresser)
                dresser.SetWalkedStorey(_walkBuilding, _storeyWalk.Level);
            return desired;
        }

        private bool InspectAdjacentStorey(Key key)
        {
            if (key is not (Key.Pageup or Key.Pagedown) || _buildModeActive ||
                _main?.Subsystems?.InteriorSystem is not GodotInteriorDresser dresser ||
                dresser.ActiveCutawayBuildingIndex < 0 || dresser.AvailableStoreyCount <= 1) return false;
            int target = Mathf.Clamp(dresser.ActiveStoreyIndex + (key == Key.Pageup ? 1 : -1), 0, dresser.AvailableStoreyCount - 1);
            if (!dresser.InspectStorey(target)) return false;
            _lastActionToast = target == 0 ? "Ground floor" : $"Floor {target}";
            return true;
        }
    }
}
