// Resolves the rendered GLB’s authored ground-floor cells in the cutaway frame.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private readonly Dictionary<string, InteriorRectXZ[]> _kitRoomRects = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _kitRoomRoles = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _logicalRoomIds = new(StringComparer.Ordinal);
        private string _authoredKitId = "";
        internal IReadOnlyList<CutawayRoomInfo> ActiveReviewRooms => _activeRooms;
        internal string AuthoredKitId => _authoredKitId;
        internal IReadOnlyDictionary<string, string> AuthoredRoomRoles => _kitRoomRoles;

        private IReadOnlyDictionary<string, InteriorRectXZ[]> ResolveRenderedRooms(int index, MeshInstance3D cut,
            Vector3 origin, float yaw, WorldSimBuildingMeta building, string blueprint, float w, float d,
            out Vector2 center, out float storeyHeight)
        {
            _authoredPassages.Clear();
            _authoredEntrances.Clear();
            _publicShopEntry = null;
            _hasAuthoredPassages = false;
            _kitRoomRects.Clear();
            _kitRoomRoles.Clear();
            _logicalRoomIds.Clear();
            _authoredKitId = "";
            var floor = _selectedPlan;
            if (cut != null && floor?.Rooms is { Length: > 0 })
            {
                var invRot = Basis.FromEuler(new Vector3(0f, -yaw, 0f));
                var local = new Transform3D(invRot, invRot * -origin) * cut.GlobalTransform;
                foreach (var room in floor.Rooms) AddAuthoredRoom(room, local);
                if (_kitRoomRects.Count > 0)
                {
                    _authoredKitId = _selectedKit.KitId;
                    center = Vector2.Zero;
                    storeyHeight = MathF.Max(2.1f, (_selectedUpper != null ? _selectedUpper.CeilingY - _selectedUpper.BaseY : _selectedKit.StoreyHeight) * cut.GlobalTransform.Basis.Y.Length());
                    foreach (var entrance in floor.Thresholds)
                    {
                        var pos = local * new Vector3(entrance.X, 0f, entrance.Z);
                        _authoredEntrances.Add(new(pos.X, pos.Z));
                        if (entrance.Kind == "storefront") _publicShopEntry = new(pos.X, pos.Z);
                    }
                    ReserveStoreyStairs(local);
                    return _kitRoomRects;
                }
            }
            return BuildRoomRectsForBuilding(building, blueprint, w, d, out center, out storeyHeight);
        }

        private KitGroundFloor ResolveAuthoredFloor(int index, MeshInstance3D cut)
        {
            if (_world is ZomberaSceneBuilder world && world.BuildingKits != null &&
                world.BuildingKits.TryGetArchitecture(index, out var authored, out _, out _)) return authored;
            if (cut?.Mesh == null) return null;
            if (KitGroundFloor.ByMesh.TryGetValue(cut.Mesh, out var floor)) return floor;
            if (_cutCache.TryGetValue(index, out var cached) && cached.SourceFullMesh != null
                && KitGroundFloor.ByMesh.TryGetValue(cached.SourceFullMesh, out floor)) return floor;
            return null;
        }

        private void AddAuthoredRoom(KitRoom room, Transform3D local)
        {
            if (room?.Rects == null || string.IsNullOrEmpty(room.Id)) return;
            if (room.Passages != null)
            {
                _hasAuthoredPassages = true;
                foreach (var link in room.Passages)
                {
                    var pos = local * new Vector3(link.X, 0f, link.Z);
                    _authoredPassages.Add((room.Id, link.To, link.Kind, new(pos.X, pos.Z)));
                }
            }
            for (var i = 0; i < room.Rects.Length; i++)
            {
                var rect = room.Rects[i];
                if (rect?.Length != 4) continue;
                var a = local * new Vector3(rect[0], 0f, rect[1]);
                var b = local * new Vector3(rect[2], 0f, rect[3]);
                // The cutaway yaw removes the shell rotation; the two axes now differ only in sign/scale.
                var name = i == 0 ? room.Id : $"{room.Id}#{i}";
                _kitRoomRects[name] = new[] { new InteriorRectXZ(MathF.Min(a.X, b.X), -MathF.Max(a.Z, b.Z), MathF.Abs(a.X - b.X), MathF.Abs(a.Z - b.Z), minimumSize: 0f) };
                _kitRoomRoles[name] = FurnishingRole(room);
                _logicalRoomIds[name] = room.Id;
            }
        }

        private static string FurnishingRole(KitRoom room)
        {
            if (room.Role is "Reception" or "SalesFloor")
            {
                var label = $"{room.Id} {room.Label}";
                if (label.Contains("counter", StringComparison.OrdinalIgnoreCase) || label.Contains("checkout", StringComparison.OrdinalIgnoreCase))
                    return "Checkout";
            }
            return room.Role switch { "SalesFloor" => "Sales", "ColdRoom" or "Stockroom" => "Storage",
                "CommercialKitchen" => "Kitchen", "Lounge" => "LivingRoom", _ => room.Role ?? "" };
        }

        private bool IsSalesRoom(string role, float width, float depth) =>
            role == "Sales" || (_authoredKitId.Length == 0 && width >= 4.4f && depth >= 3.6f);
    }
}
