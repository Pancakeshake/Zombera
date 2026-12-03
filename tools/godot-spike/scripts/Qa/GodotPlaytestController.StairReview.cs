// Run the player's collision, height, foot and room paths on a real streamed house.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController
    {
        internal object ReviewHouseStairs(int building, KitGroundFloor kit, Transform3D xf)
        {
            var s = kit.Stairs[0];
            var from = xf * new Vector3(s.Bottom[0], s.Bottom[1], s.Bottom[2]);
            var to = xf * new Vector3(s.Top[0], s.Top[1], s.Top[2]);
            var dir = new Vector2(s.Top[0] - s.Bottom[0], s.Top[2] - s.Bottom[2]).Normalized();
            var start = new Vector2(s.Bottom[0], s.Bottom[2]) - dir * 0.4f;
            var top = new Vector2(s.Top[0], s.Top[2]) + dir * 0.4f;
            var floor = kit.GetUpperFloor(1);
            var stairRoom = Array.Find(floor.Rooms, r => r.Role == "Stairwell");
            var hall = Array.Find(floor.Rooms, r => r.Id == stairRoom.Passages[0].To);
            var lounge = Array.Find(floor.Rooms, r => r.Role == "Lounge");
            var opening = Array.Find(hall.Passages, p => p.To == lounge.Id);
            var boundary = new Vector2(opening.X, opening.Z);
            var rect = lounge.Rects[0];
            var inward = (new Vector2((rect[0] + rect[2]) * .5f, (rect[1] + rect[3]) * .5f) - boundary).Normalized();
            var hallEntry = new Vector2(stairRoom.Passages[0].X, stairRoom.Passages[0].Z);
            var targets = new[] { new Vector2(s.Bottom[0],s.Bottom[2]), top, hallEntry, boundary - inward * .55f, boundary + inward * .65f };
            var startW = xf * new Vector3(start.X, s.Bottom[1], start.Y);
            _main.Subsystems.WorldBuilder.UpdateStreaming(new(startW.X,startW.Z), 0f);
            ApplyWindowClimbPose(new(startW.X,startW.Z), 0, true);
            _main.EnterableBuildings.RefreshProximity(startW);
            var dresser = (GodotInteriorDresser)_main.Subsystems.InteriorSystem;
            _main.Subsystems.WorldBuilder.SetBuildingRoofCutaway(building, 0);
            dresser.SyncExternalCutawayNow(building, 0);
            var trace = new List<float>();
            foreach (var point in targets) WalkReviewLeg(xf, point, trace);
            float upstairsY = SampleWalkableGroundY(_directPosXZ.X, _directPosXZ.Y);
            int props = dresser.RealPropsMatchedCount;
            var atLounge = $"walk={_storeyWalk.Level} owner={_walkBuilding}/{building} view={dresser.ActiveStoreyIndex} " +
                $"available={dresser.AvailableStoreyCount} active={dresser.ActiveCutawayBuildingIndex} kit={dresser.AuthoredKitId} props={props}";
            bool upstairs = _storeyWalk.Level == 1 && dresser.ActiveStoreyIndex == 1 && props > 0;
            int routeSteps = CheckOccupiedDirectory(dresser,lounge.Id);
            int guidedSteps=GuideToLanding(kit,s);
            bool inspect = dresser.InspectStorey(0) && Mathf.Abs(SampleWalkableGroundY(_directPosXZ.X,_directPosXZ.Y) - upstairsY) < .01f;
            for (int i = targets.Length - 2; i >= 0; i--) WalkReviewLeg(xf, targets[i], trace);
            WalkReviewLeg(xf, start, trace);
            float downstairsY = SampleWalkableGroundY(_directPosXZ.X,_directPosXZ.Y);
            if (!upstairs || !inspect || _storeyWalk.Level != 0 || Mathf.Abs(upstairsY - to.Y) > .05f ||
                Mathf.Abs(downstairsY - from.Y) > .25f || !_guideArrived)
                throw new InvalidOperationException($"Stair handoff failed: {atLounge}, upper={upstairs} inspect={inspect} Y={upstairsY}/{to.Y} ground={downstairsY}/{from.Y} level={_storeyWalk.Level}");
            return new { building, kit = kit.KitId, room = lounge.Id, fittedProps = props, downstairsY, upstairsY,
                rise = to.Y - from.Y, peakStepM = LargestStep(trace), samples = trace.Count, inspectionKeptFeet = inspect,
                directoryExitSteps = routeSteps, guidedSteps, arrivedAtGroundLanding=_guideArrived };
        }

        private int CheckOccupiedDirectory(GodotInteriorDresser dresser,string room)
        {
            using var open = new InputEventKey {Keycode=Key.M, CtrlPressed=true, Pressed=true};
            _main._UnhandledInput(open);
            if (!IsBuildingDirectoryOpen || _buildingDirectory.SelectedRoom?.Source.Id!=room)
                throw new InvalidOperationException("The floor directory did not open on the player's room.");
            _buildingDirectory.TraceExit();
            int steps=_buildingDirectory.RouteLength;
            _buildingDirectory.ViewLevel(0);
            if (steps<2 || dresser.ActiveStoreyIndex!=1 || _storeyWalk.Level!=1)
                throw new InvalidOperationException("Changing directory floors lost the occupied-floor route.");
            using var close=new InputEventKey {Keycode=Key.Escape,Pressed=true};
            _main._UnhandledInput(close);
            if (IsBuildingDirectoryOpen) throw new InvalidOperationException("Escape did not close the directory.");
            return steps;
        }

        private int GuideToLanding(KitGroundFloor kit,KitStair flight)
        {
            using var open=new InputEventKey {Keycode=Key.M,CtrlPressed=true,Pressed=true};
            _main._UnhandledInput(open);
            var r=flight.BottomLanding;
            var plan=new KitVisitorPlan(kit);
            var landing=plan.At(0,new((r[0]+r[2])*.5f,(r[1]+r[3])*.5f));
            _buildingDirectory.Search(landing.Label.ToUpperInvariant());
            var target=System.Linq.Enumerable.First(_buildingDirectory.SearchResults,
                room=>room.Level==0 && room.Source.Id==landing.Source.Id);
            _buildingDirectory.SelectRoom(target);
            _buildingDirectory.TraceToSelected();
            int steps=_buildingDirectory.RouteLength;
            _buildingDirectory.FollowSelected();
            if (steps==0 || _guideTarget!=target || IsBuildingDirectoryOpen || _guideMarker?.Visible!=true)
                throw new InvalidOperationException("Cross-floor room search or walking guidance failed to start.");
            return steps;
        }

        private void WalkReviewLeg(Transform3D xf, Vector2 localTarget, List<float> trace)
        {
            var v = xf * new Vector3(localTarget.X, 0, localTarget.Y);
            var target = new Vector2(v.X,v.Z);
            for (int i = 0; i < 160; i++)
            {
                var delta = target - _directPosXZ;
                if (delta.LengthSquared() < .0016f) return;
                AdvanceDirectPosition(delta.Normalized(), 2f, .04f, delta.Length());
                float y = SampleWalkableGroundY(_directPosXZ.X, _directPosXZ.Y);
                trace.Add(y);
                if (_guideTarget!=null) TickIndoorGuide(true);
                if (_actors?.PlayerRoot is { } player) player.GlobalPosition = new(_directPosXZ.X, y, _directPosXZ.Y);
            }
            var loc = xf.AffineInverse() * new Vector3(_directPosXZ.X,xf.Origin.Y,_directPosXZ.Y);
            throw new InvalidOperationException($"Blocked walking to local {localTarget} at {loc}, storey {_storeyWalk.Level} flight={_storeyWalk.OnFlight} owner={_walkBuilding}.");
        }

        private static float LargestStep(List<float> points)
        {
            float max = 0;
            for (int i=1; i<points.Count; i++) max = Mathf.Max(max, Mathf.Abs(points[i] - points[i-1]));
            return max;
        }
    }
}
