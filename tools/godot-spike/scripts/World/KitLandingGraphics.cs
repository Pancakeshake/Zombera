// Paint communal stair landing numbers into the full building mesh using spare space in the shop atlas.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class KitLandingGraphics
    {
        internal readonly record struct Band(int Level, Vector3 Center, Vector3 Forward, float Width)
        {
            internal Vector3 Right => Forward.Cross(Vector3.Up);
            internal float Depth => Width * 55f / 127f;
        }

        internal static List<Band> Plan(KitGroundFloor kit)
        {
            List<Band> bands = new();
            if (kit?.Stairs is not { Length: > 0 } || !Communal(kit.KitId)) return bands;
            foreach (var flight in kit.Stairs)
            {
                Fit(kit, bands, flight.FromLevel, flight.Bottom, flight.BottomLanding);
                Fit(kit, bands, flight.ToLevel, flight.Top, flight.TopLanding);
            }
            return bands;
        }

        private static void Fit(KitGroundFloor kit, List<Band> bands, int level, float[] lip, float[] rect)
        {
            if (level is < 0 or > 31 || lip?.Length != 3 || rect?.Length != 4) return;
            var center = new Vector3((rect[0]+rect[2])*.5f, lip[1]+.006f, (rect[1]+rect[3])*.5f);
            var direction = center - new Vector3(lip[0], center.Y, lip[2]);
            if (direction.LengthSquared() < .001f) return;
            var forward = Mathf.Abs(direction.X) > Mathf.Abs(direction.Z)
                ? new Vector3(Mathf.Sign(direction.X), 0, 0) : new Vector3(0, 0, Mathf.Sign(direction.Z));
            var size = new Vector3(rect[2]-rect[0], 0, rect[3]-rect[1]);
            float width = Mathf.Min(.87f, Mathf.Min(size.Dot(forward.Cross(Vector3.Up).Abs())-.06f,
                (size.Dot(forward.Abs())-.06f)*127f/55f));
            if (width < .32f) return;
            foreach (var prior in bands)
                if (prior.Level == level && prior.Center.DistanceSquaredTo(center) < .16f) return;
            var band = new Band(level, center, forward, width);
            KitFloorPlan plan = level == 0 ? kit : kit.GetUpperFloor(level);
            if (InStairwell(plan, band)) bands.Add(band);
        }

        private static bool InStairwell(KitFloorPlan plan, Band band)
        {
            var extent = (band.Right.Abs() * band.Width + band.Forward.Abs() * band.Depth) * .5f;
            var lo = band.Center - extent;
            var hi = band.Center + extent;
            foreach (var room in plan?.Rooms ?? Array.Empty<KitRoom>())
            {
                if (room.Role != "Stairwell" || room.Rects == null) continue;
                foreach (var rect in room.Rects)
                    if (rect is { Length: 4 } && lo.X >= rect[0] && lo.Z >= rect[1] && hi.X <= rect[2] && hi.Z <= rect[3])
                        return true;
            }
            return false;
        }

        private static bool Communal(string kit) => kit != null && (kit.StartsWith("apartment", StringComparison.Ordinal)
            || kit is "office" or "office-tower" or "skyscraper" or "hospital" or "hotel" or "high-school" or "multistorey-carpark");

        internal static void Append(KitGroundFloor floor, List<Vector3> verts, List<Vector3> normals,
            List<Color> colors, List<Vector2> uvs, List<Vector2> keys, List<int> indices)
        {
            foreach (var band in Plan(floor))
            {
                int start = verts.Count;
                Add(-1,-1); Add(-1,1); Add(1,1); Add(1,-1);
                indices.Add(start); indices.Add(start+1); indices.Add(start+2);
                indices.Add(start); indices.Add(start+2); indices.Add(start+3);
                void Add(int x, int z)
                {
                    verts.Add(band.Center + band.Right * (x * band.Width * .5f) + band.Forward * (z * band.Depth * .5f));
                    normals.Add(Vector3.Up);
                    colors.Add(new Color(1,1,1,0));
                    uvs.Add(new Vector2((band.Level%16*256 + (x < 0 ? 3f : 253f))/4096f,
                        (1792 + band.Level/16*128 + (z > 0 ? 3f : 109f))/2048f));
                    keys.Add(new Vector2((int)GodotKitLibrary.Finish.FlatPaint+1,18));
                }
            }
        }
    }
}
