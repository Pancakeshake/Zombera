// Dress the curb at the real entrance. Doorways, awnings and sign boards on this frontage belong to the kit.
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private bool DressAuthoredShop(int building, WorldSimBuildingMeta lot, float townX, float townZ,
            List<Vector2> vehicles, List<Vector2> carts, ShopfrontBuffers buf)
        {
            if (_buildingKits == null) return false;
            // A signed kit supplies its own facade across the entire city. Only the foreground adds curb props.
            float reach = AbandonedCurbRadius + Mathf.Sqrt(lot.Width * lot.Width + lot.Depth * lot.Depth) + 16f;
            float dx = lot.X - townX, dz = lot.Z - townZ;
            if (dx * dx + dz * dz > reach * reach) return _buildingKits.HasAuthoredShopfront(building);
            if (!_buildingKits.TryGetArchitecture(building, out var floor, out var xf, out var kit) ||
                floor.Signs is not { Length: > 0 } || floor.Doors is not { Length: > 0 }) return false;
            var d = floor.Doors[0];
            var road = ResidentialPodiumGrader.FindNearestRoad(_scene, lot.X, lot.Z);
            if (road == null) return true;
            var threshold = xf * new Vector3(d.X, d.Y, d.Z);
            var normal = (xf.Basis.Inverse().Transposed() * new Vector3(d.Nx, 0, d.Nz)).Normalized();
            var face = new Vector2(normal.X, normal.Z);
            var toRoad = new Vector2(road.Value.X - threshold.X, road.Value.Z - threshold.Z);
            float gap = toRoad.Dot(face) - road.Value.HalfWidth;
            if (gap < 0 || gap > 24f) return true;

            var rings = d.Component < 0 ? floor.Holes : floor.Outlines;
            int component = d.Component < 0 ? -1-d.Component : d.Component;
            if (rings == null || (uint)component >= (uint)rings.Length) return true;
            var ring = rings[component];
            if ((uint)d.Segment >= (uint)ring.Length) return true;
            var a = ring[d.Segment];
            var b = ring[(d.Segment+1)%ring.Length];
            var start = xf * new Vector3(a[0], 0, a[1]);
            var end = xf * new Vector3(b[0], 0, b[1]);
            var center = (start+end)*0.5f;
            var right = Vector3.Up.Cross(normal);
            int trade = kit switch { "cafe" => 3, "bakery" => 2, "clinic" => 1, "pharmacy" => 5,
                "hardware-store" => 7, "butcher" => 6, "mechanic" => 4, _ => 0 };
            TryStageAbandonedCurbsideVignette(center.X, center.Z, start.DistanceTo(end), gap, road.Value.HalfWidth,
                right, normal, trade, townX, townZ, vehicles, carts, buf);
            return true;
        }
    }
}
