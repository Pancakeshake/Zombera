// Exterior footprint fallback and wall segments for active furnished rooms.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private void AppendFallbackExteriorWalls(EnterableBuildingProxy proxy, Basis invRot, float c, float s,
            float minX, float maxX, float minZ, float maxZ, List<WallCollisionSegment> outWalls)
        {
            AppendActiveExteriorFaceWall(proxy, invRot, _activeGroundOrigin.X, _activeGroundOrigin.Z, c, s, minX, maxX, minZ, alongX: true, defaultHasDoor: true, outWalls);
            AppendActiveExteriorFaceWall(proxy, invRot, _activeGroundOrigin.X, _activeGroundOrigin.Z, c, s, minX, maxX, maxZ, alongX: true, defaultHasDoor: _activeD >= 7.5f, outWalls);
            AppendActiveExteriorFaceWall(proxy, invRot, _activeGroundOrigin.X, _activeGroundOrigin.Z, c, s, minZ, maxZ, minX, alongX: false, defaultHasDoor: false, outWalls);
            AppendActiveExteriorFaceWall(proxy, invRot, _activeGroundOrigin.X, _activeGroundOrigin.Z, c, s, minZ, maxZ, maxX, alongX: false, defaultHasDoor: false, outWalls);
        }

        private void AppendActiveInteriorSegments(float c, float s, List<WallCollisionSegment> outWalls)
        {
            var intDoorW = MathF.Max(1.24f, GodotResidentialLayoutScaler.ResolveInteriorDoorwayWidth(_activeBuildingIsResidential));
            for (var i = 0; i < _activeInteriorWalls.Count; i++)
            {
                var w = _activeInteriorWalls[i];
                ResolveInteriorWallDoorSplit(in w, intDoorW, out var doorPos01, out var doorW, out var isOpen);
                BuildingWallSegmentBuilder.AppendSplitWallSegment(
                    _activeGroundOrigin.X, _activeGroundOrigin.Z, c, s,
                    w.Line.Ax, w.Line.Az, w.Line.Bx, w.Line.Bz,
                    doorPos01, doorW, BuildingWallSegmentBuilder.InteriorWallHalfThickM, isOpen, outWalls);
            }
        }
    }
}
