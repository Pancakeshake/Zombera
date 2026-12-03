// Retains the nearest world contact and the authored surface used by firearm presentation.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController
    {
        internal bool TryShotSurface(Vector3 origin, Vector3 dir, float range, out BallisticSurfaceContact contact)
        {
            contact = default;
            var nearest = range;
            bool hasHit = _physicsNav.TryRaycastWorld(origin, origin + dir * range, out var point, out var normal, out var collider);
            if (hasHit)
            {
                nearest = origin.DistanceTo(point);
                var building = collider?.HasMeta("building_idx") == true ? collider.GetMeta("building_idx").AsInt32() : -1;
                var material = collider?.HasMeta("ballistic_material") == true
                    ? (CoverMaterialKind)collider.GetMeta("ballistic_material").AsInt32() : CoverMaterialKind.None;
                contact = new(point, normal, material, building);
            }
            var horizontal = new Vector2(dir.X, dir.Z);
            var horizontalLength = horizontal.Length();
            if (horizontalLength < 0.0001f) return hasHit;
            var along = horizontal / horizontalLength;
            var reach = range * horizontalLength;
            var center = new Vector2(origin.X, origin.Z) + along * (reach * 0.5f);
            QueryNearbyStaticSegments(center, reach * 0.5f + 1f);
            CollectDynamicWallSegments(center, MathF.Max(0f, reach * 0.5f - 15f));
            foreach (var index in _colQueryScratch)
            {
                var seg = _colSegs[index];
                if (_hasEnterableWallsNear && !seg.IsFence) continue;
                hasHit |= CheckShotSegment(origin, dir, along, horizontalLength, seg, ref nearest, ref contact);
            }
            foreach (var seg in _dynamicWallScratch)
                hasHit |= CheckShotSegment(origin, dir, along, horizontalLength, seg, ref nearest, ref contact);
            if (hasHit && contact.BuildingIndex >= 0 && MathF.Abs(contact.Normal.Y) < 0.15f)
                contact = contact with { Material = BuildingImpactMaterial(contact.BuildingIndex) };
            return hasHit;
        }

        private bool CheckShotSegment(Vector3 origin, Vector3 dir, Vector2 along, float horizontalLength,
            in WorldCollisionSegment seg, ref float nearest, ref BallisticSurfaceContact contact)
        {
            var normal = new Vector2(seg.Bz - seg.Az, seg.Ax - seg.Bx).Normalized();
            if (normal.Dot(along) > 0f) normal = -normal;
            // Authored kit outlines are already on the facade. Fences use their collision centreline.
            var faceOffset = seg.ExteriorBuildingIndex >= 0 ? 0f : seg.HalfThicknessM;
            var ray = new Vector2(origin.X, origin.Z) - normal * faceOffset;
            if (!TryIntersectRay2DSegment(ray, along, nearest * horizontalLength, seg, out var dist)) return false;
            var t = dist / horizontalLength;
            var point = origin + dir * t;
            var ground = SampleWalkableGroundY(point.X, point.Z);
            if (point.Y < ground - 0.2f || point.Y > ground + seg.HeightM) return false;
            if (t >= nearest) return false;
            nearest = t;
            contact = new(point, new Vector3(normal.X, 0f, normal.Y), seg.Material, seg.ExteriorBuildingIndex);
            return true;
        }

        private CoverMaterialKind BuildingImpactMaterial(int building)
        {
            var kits = (_main?.Subsystems?.WorldBuilder as ZomberaSceneBuilder)?.BuildingKits;
            if (kits == null || !kits.TryGetKitPlan(building, out _, out var kit, out _)) return CoverMaterialKind.None;
            return GodotKitLibrary.WallFinish(kit) switch
            {
                GodotKitLibrary.Finish.Concrete => CoverMaterialKind.ConcreteWall,
                GodotKitLibrary.Finish.Galvanised => CoverMaterialKind.SheetMetal,
                GodotKitLibrary.Finish.WeatheredWood or GodotKitLibrary.Finish.PaintedBoards => CoverMaterialKind.WoodFence,
                _ => CoverMaterialKind.None
            };
        }

        private static CoverMaterialKind BuildPieceImpactMaterial(string piece) =>
            piece is "wall" or "barricade" ? CoverMaterialKind.WoodFence : CoverMaterialKind.None;

        private static CoverMaterialKind FenceImpactMaterial(string prefab)
        {
            if (string.IsNullOrEmpty(prefab)) return CoverMaterialKind.None;
            if (prefab.Contains("paling", StringComparison.OrdinalIgnoreCase) || prefab.Contains("wood", StringComparison.OrdinalIgnoreCase) ||
                prefab.Contains("timber", StringComparison.OrdinalIgnoreCase)) return CoverMaterialKind.WoodFence;
            if (prefab.Contains("metal", StringComparison.OrdinalIgnoreCase) || prefab.Contains("chainlink", StringComparison.OrdinalIgnoreCase) ||
                prefab.Contains("colorbond", StringComparison.OrdinalIgnoreCase) || prefab.Contains("guardrail", StringComparison.OrdinalIgnoreCase)) return CoverMaterialKind.SheetMetal;
            if (prefab.Contains("palisade", StringComparison.OrdinalIgnoreCase)) return CoverMaterialKind.SheetMetal;
            if (prefab.Contains("brick", StringComparison.OrdinalIgnoreCase)) return CoverMaterialKind.ConcreteWall;
            if (prefab.Contains("concrete", StringComparison.OrdinalIgnoreCase)) return CoverMaterialKind.ConcreteWall;
            return CoverMaterialKind.None;
        }
    }
}
