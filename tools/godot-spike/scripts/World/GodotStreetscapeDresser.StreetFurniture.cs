// Seat authored lamps, signs and signals beside the conditioned carriageway and keep access routes clear.
using System;
using System.Collections.Generic;
using Godot;
using Zombera.World.Roads;

namespace Zombera.GodotSpike;

public sealed partial class GodotStreetscapeDresser
{
    // At its widest the urban footpath ends 2.65 m outside the carriageway.
    private const float PoleVergeM = 3.05f;
    private const float PoleRadiusM = 0.30f;
    private readonly record struct StreetEdge(Vector2 Center, Vector2 Tangent, float HalfWidth, float Clearance);

    private void AddPlain(List<RawItem> items)
    {
        foreach (var item in items)
        {
            var proto = Resolve(item.Prefab);
            if (proto < 0) { Skip(item.Prefab); continue; }
            if (!TryStreetPoleSite(item, out var point)) { Skip("pole-no-clear-frontage"); continue; }
            var y = _yardHeight?.Invoke(point.X, point.Y) ?? _ground.Sample(point.X, point.Y);
            AddProp(proto, point.X, y, point.Y, item.Yaw * Deg, item.Sx, item.Sy, item.Sz);
            if (_protos[proto].Name.Contains("StreetLamp", StringComparison.Ordinal))
                LampHeads.Add(new Vector3(point.X, y + _protos[proto].BaseH * item.Sy * 0.95f, point.Y));
            if (point.DistanceSquaredTo(new Vector2(item.X, item.Z)) > 0.01f) Skip("relocated-street-pole");
        }
    }

    private bool TryStreetPoleSite(RawItem item, out Vector2 point)
    {
        point = new Vector2(item.X, item.Z);
        var roads = _scene.QueryPolylinesNear(item.X, item.Z, 32f);
        var edge = ClosestStreetEdge(roads, point);
        if (edge.Clearance >= PoleVergeM && PoleSiteClear(point)) return true;
        if (edge.Clearance > 12f) return false;
        var outward = new Vector2(-edge.Tangent.Y, edge.Tangent.X);
        if ((point - edge.Center).Dot(outward) < 0f) outward = -outward;
        var verge = edge.Center + outward * (edge.HalfWidth + MathF.Max(edge.Clearance, PoleVergeM));
        // Keep regulatory posts near their authored approach. Lamps can move one more frontage interval.
        int steps = item.Prefab.Contains("Lamp", StringComparison.Ordinal) ? 4 : 2;
        for (int i = 0; i <= steps * 2; i++)
        {
            float along = (i + 1) / 2 * ((i & 1) == 0 ? -1.8f : 1.8f);
            var candidate = verge + edge.Tangent * along;
            if (ClosestStreetEdge(roads, candidate).Clearance < PoleVergeM - 0.05f || !PoleSiteClear(candidate)) continue;
            point = candidate;
            return true;
        }
        return false;
    }

    private bool PoleSiteClear(Vector2 point) =>
        !_fields.InsideScaledBuilding(point.X, point.Y, PoleRadiusM) && !InDriveway(point.X, point.Y)
        && _residentialAccess?.Contains(point, PoleRadiusM) != true
        && !_transitWorldData.InTransitStop(point, PoleRadiusM);

    private static StreetEdge ClosestStreetEdge(List<RoadPolyline> roads, Vector2 p)
    {
        var best = new StreetEdge(default, default, 0f, float.PositiveInfinity);
        foreach (var road in roads)
        {
            var pts = road.pointsXZ;
            float half = road.widthMeters * 0.5f;
            for (int i = 1; i < pts.Count; i++)
            {
                var a = new Vector2(pts[i - 1].x, pts[i - 1].y);
                var b = new Vector2(pts[i].x, pts[i].y);
                var delta = b - a;
                float length2 = delta.LengthSquared();
                if (length2 < 0.0001f) continue;
                var center = a + delta * Math.Clamp((p - a).Dot(delta) / length2, 0f, 1f);
                float clearance = p.DistanceTo(center) - half;
                if (clearance < best.Clearance) best = new(center, (b - a).Normalized(), half, clearance);
            }
        }
        return best;
    }
}
