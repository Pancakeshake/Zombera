// The plot rectangles include roof and yard area. Check the authored perimeter before diverting a stair.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private int _lastEntryBlocker;
        private readonly record struct EntryFootprint(Vector3 Mid, Vector3 Forward, float HalfWidth, float HalfLength, float Yaw);
        private bool EntryFootprintClear(int record, Vector3 start, Vector3 heading, float width, float length)
        {
            _lastEntryBlocker = -1;
            var mid = start + heading * (length * 0.5f);
            var box = new EntryFootprint(mid, heading, MathF.Max(0.04f,width * 0.5f - 0.045f),
                MathF.Max(0.01f,length * 0.5f - 0.045f), MathF.Atan2(heading.X, heading.Z));
            int gx = Mathf.FloorToInt(mid.X / SpatialGridCellM), gz = Mathf.FloorToInt(mid.Z / SpatialGridCellM);
            for (int x = gx - 1; x <= gx + 1; x++)
                for (int z = gz - 1; z <= gz + 1; z++)
                    if (_bldgGrid.TryGetValue(GridKey(x,z), out var bucket) && EntryBucketBlocked(record, box, bucket)) return false;
            return true;
        }

        private bool EntryBucketBlocked(int record, EntryFootprint box, List<int> bucket)
        {
            foreach (int other in bucket)
            {
                ref readonly var fitting = ref (_checkingOriginalNeighbours && other != record ? ref _entrySource[other] : ref _assign[other]);
                AssignedFootprint(other, fitting, out float cx, out float cz, out float hw, out float hd, out float yaw);
                if (ObbOverlapDepthM(box.Mid.X,box.Mid.Z,box.HalfWidth,box.HalfLength,box.Yaw,cx,cz,hw,hd,yaw) <= 0f) continue;
                int kit = _assign[other].Kit;
                if (kit < 0 || !_lib.GroundFloors.TryGetValue(_lib.Entries[kit].Name, out var floor))
                {
                    if (other != record) { _lastEntryBlocker = other; return true; }
                    continue;
                }
                if (!EntryTouchesOutline(box, KitTransform(other, fitting).AffineInverse(), floor)) continue;
                _lastEntryBlocker = other;
                return true;
            }
            return false;
        }

        private static bool EntryTouchesOutline(EntryFootprint box, Transform3D inverse, KitGroundFloor floor)
        {
            var lateral = Vector3.Up.Cross(box.Forward) * box.HalfWidth;
            var reach = box.Forward * box.HalfLength;
            Span<Vector2> corners = stackalloc Vector2[4];
            Vector2 Local(Vector3 p) { var q = inverse * p; return new Vector2(q.X,q.Z); }
            corners[0] = Local(box.Mid-reach-lateral); corners[1] = Local(box.Mid-reach+lateral);
            corners[2] = Local(box.Mid+reach+lateral); corners[3] = Local(box.Mid+reach-lateral);
            if (InRings(Local(box.Mid),floor.Outlines) && !InRings(Local(box.Mid),floor.Holes)) return true;
            return CrossesRing(corners,floor.Outlines) || CrossesRing(corners,floor.Holes);
        }

        private static bool InRings(Vector2 p, float[][][] rings)
        {
            if (rings == null) return false;
            foreach (var ring in rings)
            {
                bool inside = false;
                for (int i=0, j=ring.Length-1; i<ring.Length; j=i++)
                {
                    var a=ring[i]; var b=ring[j];
                    if ((a[1]>p.Y)!=(b[1]>p.Y) && p.X<(b[0]-a[0])*(p.Y-a[1])/(b[1]-a[1])+a[0]) inside=!inside;
                }
                if (inside) return true;
            }
            return false;
        }

        private static bool CrossesRing(ReadOnlySpan<Vector2> corners, float[][][] rings)
        {
            if (rings == null) return false;
            foreach (var ring in rings)
                if (CrossesEdges(corners,ring)) return true;
            return false;
        }

        private static bool CrossesEdges(ReadOnlySpan<Vector2> corners, float[][] ring)
        {
            for (int i=0,j=ring.Length-1; i<ring.Length; j=i++)
            {
                var a = new Vector2(ring[i][0],ring[i][1]); var b = new Vector2(ring[j][0],ring[j][1]);
                for (int k=0; k<4; k++)
                {
                    var c=corners[k]; var d=corners[(k+1)%4];
                    if ((b-a).Cross(c-a)*(b-a).Cross(d-a)<0 && (d-c).Cross(a-c)*(d-c).Cross(b-c)<0) return true;
                }
            }
            return false;
        }
    }
}
