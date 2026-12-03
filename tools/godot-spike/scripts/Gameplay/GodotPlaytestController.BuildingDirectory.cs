// Open the surveyed floor map for an active cutaway without changing the actor's physical storey.
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController
    {
        private BuildingVisitorDirectory _buildingDirectory;
        internal bool IsBuildingDirectoryOpen => _buildingDirectory?.Visible == true;

        internal bool HandleDirectoryInput(InputEvent input)
        {
            bool toggle = input is InputEventKey { Keycode: Key.M, CtrlPressed: true, Pressed: true, Echo: false };
            if (IsBuildingDirectoryOpen)
            {
                if (toggle || input is InputEventKey { Keycode: Key.Escape, Pressed: true }) _buildingDirectory.Close();
                return true;
            }
            if (!toggle || IsAnyUiOverlayOpen || _main?.GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) return false;
            if (_main?.Subsystems.InteriorSystem is not GodotInteriorDresser dresser || dresser.ActiveCutawayBuildingIndex < 0)
            {
                SetInteractToast("Open a building cutaway to view its floor plan.");
                return true;
            }
            int building=dresser.ActiveCutawayBuildingIndex;
            var kits=(_main.Subsystems.WorldBuilder as ZomberaSceneBuilder)?.BuildingKits;
            if (kits == null || !kits.TryGetArchitecture(building,out var kit,out var transform,out _)) return false;
            var plan=new KitVisitorPlan(kit);
            if (plan.Rooms.Count==0) return false;
            if (_buildingDirectory==null)
            {
                _buildingDirectory=new BuildingVisitorDirectory();
                _main.AddChild(_buildingDirectory);
                _buildingDirectory.FollowRequested += BeginIndoorGuide;
                _buildingDirectory.StopRequested += EndIndoorGuide;
            }
            int level=dresser.ActiveStoreyIndex;
            var local=transform.AffineInverse()*new Vector3(_directPosXZ.X,transform.Origin.Y,_directPosXZ.Y);
            var start=_walkBuilding==building && _storeyWalk.Level==level ? plan.At(level,new(local.X,local.Z)) : null;
            CancelTransientDirectInputs();
            _buildingDirectory.Open(building,plan,level,start,_guideTarget!=null);
            return true;
        }

        private void CheckDirectoryContext()
        {
            TickIndoorGuide();
            if (!IsBuildingDirectoryOpen) return;
            if (_bootFlow.IsMenuActive || _main?.Subsystems.InteriorSystem is not GodotInteriorDresser dresser ||
                dresser.ActiveCutawayBuildingIndex != _buildingDirectory.Building) _buildingDirectory.Close();
        }
    }
}
