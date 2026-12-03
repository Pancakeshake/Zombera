// Follow real doorways and stair landings from the survivor's current room.
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController
    {
        private int _guideBuilding=-1;
        private KitVisitorPlan _guidePlan;
        private KitVisitorPlan.Room _guideTarget, _guideRoom;
        private List<(KitVisitorPlan.Room From,KitVisitorPlan.Link Step)> _guidePath;
        private Transform3D _guideFrame, _guideInverse;
        private Label3D _guideMarker;
        private CanvasLayer _guideLayer;
        private Label _guideCaption;
        private ulong _nextGuideTick;
        private bool _guideArrived;

        private void BeginIndoorGuide(KitVisitorPlan plan,KitVisitorPlan.Room target)
        {
            var kits=(_main.Subsystems.WorldBuilder as ZomberaSceneBuilder)?.BuildingKits;
            int building=_buildingDirectory.Building;
            if (_walkBuilding!=building || kits==null || !kits.TryGetArchitecture(building,out _,out var frame,out _)) return;
            var inverse=frame.AffineInverse();
            var local=inverse*new Vector3(_directPosXZ.X,frame.Origin.Y,_directPosXZ.Y);
            var room=plan.At(_storeyWalk.Level,new(local.X,local.Z));
            if (KitVisitorPlan.Between(room,target).Count==0)
            {
                SetInteractToast("No connected indoor route from your position.");
                return;
            }
            EnsureGuideDisplay();
            _guidePlan=plan; _guideTarget=target; _guideRoom=null; _guideArrived=false;
            _guideBuilding=building; _guideFrame=frame; _guideInverse=inverse;
            _buildingDirectory.Close();
            TickIndoorGuide(true);
        }

        private void EnsureGuideDisplay()
        {
            if (_guideLayer!=null) return;
            _guideMarker=new Label3D { Text="▼", Billboard=BaseMaterial3D.BillboardModeEnum.Enabled,
                Modulate=new Color("#f0c871"), OutlineModulate=new Color("#29221b"),OutlineSize=8,
                FontSize=52,PixelSize=.009f,Visible=false };
            _main.AddChild(_guideMarker);
            _guideLayer=new CanvasLayer { Layer=9,Visible=false }; _main.AddChild(_guideLayer);
            var panel=new PanelContainer { MouseFilter=Control.MouseFilterEnum.Ignore };
            _guideLayer.AddChild(panel);
            panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterTop);
            panel.GrowHorizontal=Control.GrowDirection.Both; panel.OffsetTop=54;
            panel.AddThemeStyleboxOverride("panel",new StyleBoxFlat {BgColor=GodotCrimsonTheme.PanelDeep,
                ContentMarginLeft=12,ContentMarginRight=12,ContentMarginTop=5,ContentMarginBottom=5});
            _guideCaption=GodotCrimsonTheme.MakeLabel("",15,GodotCrimsonTheme.Bone);
            _guideCaption.HorizontalAlignment=HorizontalAlignment.Center;
            panel.AddChild(_guideCaption);
        }

        private void TickIndoorGuide(bool force=false)
        {
            if (_guideTarget==null) return;
            if (_bootFlow.IsMenuActive || _walkBuilding!=_guideBuilding)
            {
                EndIndoorGuide();
                return;
            }
            bool visible=!IsAnyUiOverlayOpen && !IsBuildingDirectoryOpen;
            _guideLayer.Visible=visible;
            if (!visible) { _guideMarker.Visible=false; return; }
            ulong now=Time.GetTicksMsec();
            if (!force && now<_nextGuideTick) return;
            _nextGuideTick=now+200;
            var local=_guideInverse*new Vector3(_directPosXZ.X,_guideFrame.Origin.Y,_directPosXZ.Y);
            var room=_guidePlan.At(_storeyWalk.Level,new(local.X,local.Z));
            if (!_storeyWalk.OnFlight && room==_guideTarget)
            {
                _guideArrived=true;
                SetInteractToast($"Arrived at {_guideTarget.Label}.");
                EndIndoorGuide();
                return;
            }
            if (!_storeyWalk.OnFlight && room!=null && room!=_guideRoom)
            {
                _guideRoom=room;
                _guidePath=KitVisitorPlan.Between(room,_guideTarget);
            }
            ShowNextOpening();
        }

        private void ShowNextOpening()
        {
            if (_guidePath is not {Count:>0})
            {
                _guideMarker.Visible=false;
                _guideCaption.Text=$"{_guideTarget.Label} · No mapped passage from this room";
                return;
            }
            var (from,step)=_guidePath[0];
            var point=step.At;
            int level=from.Level;
            bool stairs=step.Kind=="stairs";
            if (stairs && _storeyWalk.OnFlight) { point=step.Arrive; level=step.To.Level; }
            float y=_guidePlan.Floors[level] is KitUpperFloor upper ? upper.BaseY : ((KitGroundFloor)_guidePlan.Floors[0]).GroundY;
            var marker=_guideFrame*new Vector3(point.X,y+.92f,point.Y);
            _guideMarker.GlobalPosition=marker; _guideMarker.Visible=true;
            float distance=new Vector2(marker.X,marker.Z).DistanceTo(_directPosXZ);
            string cue=stairs ? $"Stairs to {KitVisitorPlan.LevelName(step.To.Level)}" : $"Passage to {step.To.Label}";
            _guideCaption.Text=$"{_guideTarget.Label}  ·  {cue}  ·  {distance:0} m";
        }

        private void EndIndoorGuide()
        {
            _guideTarget=null; _guideRoom=null; _guidePath=null; _guidePlan=null; _guideBuilding=-1;
            if (_guideLayer!=null) { _guideLayer.Visible=false; _guideMarker.Visible=false; }
        }
    }
}
