// Chooses stock for authored sales rooms and keeps the central approach to the service counter clear.
using Godot;
using System;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private const string OtcGondola = "shop-otc-gondola";
        private Vector2? _publicShopEntry;
        private static readonly Vector2[] IslandSites = { new(.19f,-.17f), new(.25f,.18f), new(.28f,-.26f),
            new(.22f,.01f), new(.32f,.12f), new(.12f,.26f) };
        private const string BreadDisplay = "shop-bread-display";
        private const string DispensaryDisplay = "shop-dispensary-display";
        private string TradeDisplay => _authoredKitId switch
        {
            "bakery" => BreadDisplay,
            "pharmacy" => DispensaryDisplay,
            _ => null,
        };

        private string PlaceTradeDisplay(CutawayRoomInfo room, PlaceFixture place, Basis rot, Vector3 origin, float maxX, float maxZ)
        {
            var key = TradeDisplay ?? "shop_shelf_grocery";
            var size = key switch
            {
                BreadDisplay => new Vector3(1.65f, 1.07f, 0.64f),
                DispensaryDisplay => new Vector3(1.75f, 1.64f, 0.53f),
                _ => new Vector3(1.75f, 1.6f, 0.62f),
            };
            if (!place(key, size)) return null;
            if (TradeDisplay != null && room.Role == "Sales" && room.Width * room.Depth > 25f)
                place(key, size, 2);
            if (key == DispensaryDisplay && room.Role == "Sales" && room.Width * room.Depth > 48f)
                FitPharmacyAisles(room, rot, origin, maxX, maxZ);
            return key;
        }

        private void FitPharmacyAisles(CutawayRoomInfo room, Basis rot, Vector3 origin, float maxX, float maxZ)
        {
            var facing = (_publicShopEntry ?? new Vector2(room.CenterX, room.MinZ)) - new Vector2(room.CenterX, room.CenterZ);
            float yaw = Mathf.Round(Mathf.RadToDeg(Mathf.Atan2(facing.X, facing.Y)) / 90f) * 90f;
            var size = new Vector3(1.61f, 1.04f, .64f);
            for (int side = -1; side <= 1; side += 2)
            {
                int fitted = 0;
                foreach (var site in IslandSites)
                {
                    var at = new Vector2(room.CenterX + site.X * side * room.Width, room.CenterZ + site.Y * room.Depth);
                    if (TryEmitRealPropInRoom(OtcGondola, rot, origin, at.X, 0, at.Y, yaw, size, room.CenterX, room.CenterZ,
                        room.Width, room.Depth, maxX, maxZ, exactPosition: true) && ++fitted == 2) break;
                }
            }
        }

        private bool ReserveFixtureApproach(string key, float x, float z, float yaw, Vector3 size,
            float minX, float maxX, float minZ, float maxZ)
        {
            bool retail = key.StartsWith("retail-",StringComparison.Ordinal);
            if (!retail && key is not (BreadDisplay or DispensaryDisplay or OtcGondola or "civic-exam-couch")) return true;
            float radius = key == "civic-exam-couch" ? .40f : .32f;
            bool sideAccess = key == "retail-diner-booth";
            var forward = Basis.FromEuler(new Vector3(0f, Mathf.DegToRad(yaw), 0f)) * (sideAccess ? Vector3.Right : Vector3.Back);
            var front = new Vector2(x, z) + new Vector2(forward.X, forward.Z) * ((sideAccess ? size.X : size.Z) * .5f + radius + .06f);
            if (front.X - radius < minX || front.X + radius > maxX || front.Y - radius < minZ || front.Y + radius > maxZ)
                return false;
            if (OverlapsAnyOccupied(front.X, front.Y, radius, radius, 0f)) return false;
            _walkwayCorridors.Add((front.X, front.Y, front.X, front.Y, radius));
            return true;
        }

        private bool FurnishSpecialtySalesRoom(Basis rotation, Vector3 origin, float cx, float cz,
            float width, float depth, float maxX, float maxZ)
        {
            var bread = TradeDisplay == BreadDisplay;
            var size = bread ? new Vector3(1.65f, 1.07f, 0.64f) : new Vector3(1.75f, 1.64f, 0.53f);
            // Present the open sides to the aisle. Preserve a minimum 1.2 m central aisle
            // and 0.9 m between fixtures. Tight rooms keep their single wall-fitted piece.
            if (width < 2f * (size.Z + 0.48f) + 1.2f) return true;
            float xOffset = width * 0.5f - 0.40f - size.Z * 0.5f;
            int rows = Mathf.Clamp(Mathf.FloorToInt((depth - 1.1f) / (size.X + 0.9f)), 0, 3);
            for (int row = 0; row < rows; row++)
            {
                float z = cz + (row - (rows - 1) * 0.5f) * (size.X + 0.9f);
                for (int side = -1; side <= 1; side += 2)
                {
                    float x = cx + side * xOffset;
                    TryEmitRealPropInRoom(TradeDisplay, rotation, origin, x, 0f, z, -90f * side,
                        size, cx, cz, width, depth, maxX, maxZ, exactPosition: true);
                }
            }
            return true;
        }
    }
}
