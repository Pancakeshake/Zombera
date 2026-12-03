// Verify the live visibility segments against the actual panes, including a reversible opaque barricade.
using Godot;
using System;
using System.Collections.Generic;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotEnterableBuildingSystem
    {
        private bool VerifyAuthoredWindowSight(EnterableBuildingProxy proxy,List<SightBlockerSegment> blockers)
        {
            EnterableWindowRecord candidate=null;
            Vector2 midpoint=default;
            var opaque=false;
            foreach (var segment in blockers)
            {
                if (!segment.IsWindow) { opaque=true; continue; }
                var center=(segment.A+segment.B)*0.5f;
                var pane=SightPaneAt(proxy,center);
                if (pane == null) return false;
                candidate=pane;
                midpoint=center;
            }
            if (!opaque) return false;
            if (candidate == null) return !proxy.Windows.Exists(w=>w.State!=EnterableWindowState.Barricaded || w.PlankCount<3);
            var state=candidate.State;
            int planks=candidate.PlankCount;
            try
            {
                candidate.State=EnterableWindowState.Barricaded;
                candidate.PlankCount=3;
                InvalidateSightBlockers();
                blockers.Clear();
                CollectSightBlockers(blockers);
                foreach (var segment in blockers)
                {
                    var nearest=Geometry2D.GetClosestPointToSegment(midpoint,segment.A,segment.B);
                    if (midpoint.DistanceSquaredTo(nearest)<0.0001f) return !segment.IsWindow;
                }
                return false;
            }
            finally { candidate.State=state; candidate.PlankCount=planks; InvalidateSightBlockers(); }
        }

        private static EnterableWindowRecord SightPaneAt(EnterableBuildingProxy proxy,Vector2 point)
        {
            foreach (var pane in proxy.Windows)
            {
                if (pane.State==EnterableWindowState.Barricaded && pane.PlankCount>=3) continue;
                float yaw=proxy.YawRad+pane.LocalYawRad;
                var right=new Vector2(MathF.Cos(yaw),-MathF.Sin(yaw));
                var delta=point-new Vector2(pane.WorldPos.X,pane.WorldPos.Z);
                if (MathF.Abs(delta.Dot(right))<=pane.WidthM*0.5f+0.03f && MathF.Abs(delta.Cross(right))<0.55f) return pane;
            }
            return null;
        }
    }
}
