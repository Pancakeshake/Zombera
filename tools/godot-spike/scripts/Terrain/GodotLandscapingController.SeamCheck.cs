// GodotLandscapingController.SeamCheck.cs — Lane L16: Deterministic cross-chunk trench/berm/bunker
// seam verification proving zero height gaps, continuous central-difference normals, matching
// excavation texture masks, Jolt HeightMapShape3D parity, bunker rim collars, and NavMesh rebakes.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotLandscapingController
    {
        private bool VerifyTrenchAndBunkerSeams(Vector2 centerXZ, SavedBunkerDto bunker)
        {
            const float span = GodotEditableTerrainChunk.ChunkSpanMeters;
            var rightCx = (int)MathF.Floor((centerXZ.X + 48f) / span) + 1;
            var seamX = rightCx * span;
            var rawZ = MathF.Floor(centerXZ.Y) + 18f;
            var seamCz = (int)MathF.Floor(rawZ / span);
            var localZ = rawZ - seamCz * span;
            var seamZ = localZ < 12f ? (seamCz * span + 18f) : (localZ > span - 12f ? (seamCz * span + span - 18f) : rawZ);

            var navBefore = _adapter.NavRebakeCount;
            var trenchRes = ApplyEdit("trench", seamX, seamZ + 1.5f, 4.8f, 1.45f, 90f);
            var bermRes = ApplyEdit("raise", seamX, seamZ - 4.5f, 3.2f, 0.95f);
            var navRebakedOk = trenchRes.Ok && bermRes.Ok && _adapter.NavRebakeCount >= navBefore + 2;

            if (!navRebakedOk
                || !_adapter.TryGetChunkByIndex(rightCx - 1, seamCz, out var leftChunk)
                || !_adapter.TryGetChunkByIndex(rightCx, seamCz, out var rightChunk))
                return false;

            var seamOk = CheckChunkSeamParity(leftChunk, rightChunk, seamZ - 6f, seamZ + 5f);
            var bunkerOk = CheckBunkerCollarAndCutout(bunker);
            return seamOk && bunkerOk;
        }

        private static bool CheckChunkSeamParity(
            GodotEditableTerrainChunk left, GodotEditableTerrainChunk right, float minZ, float maxZ)
        {
            const int lastGx = GodotEditableTerrainChunk.CellsPerSide;
            var minGz = Math.Clamp((int)MathF.Floor((minZ - left.OriginZ) / GodotEditableTerrainChunk.CellStepMeters), 1, lastGx - 1);
            var maxGz = Math.Clamp((int)MathF.Ceiling((maxZ - left.OriginZ) / GodotEditableTerrainChunk.CellStepMeters), 1, lastGx - 1);
            var sawCut = false;
            var sawBerm = false;

            for (var gz = minGz; gz <= maxGz; gz++)
            {
                var hGap = MathF.Abs(left.GetVertexHeight(lastGx, gz) - right.GetVertexHeight(0, gz));
                var nDot = left.GetVertexNormal(lastGx, gz).Dot(right.GetVertexNormal(0, gz));
                var colGap = MathF.Abs(left.GetColliderHeight(lastGx, gz) - right.GetColliderHeight(0, gz));
                var cL = left.GetVertexColor(lastGx, gz);
                var cR = right.GetVertexColor(0, gz);
                var maskDiff = MathF.Max(
                    MathF.Max(MathF.Abs(cL.R - cR.R), MathF.Abs(cL.G - cR.G)),
                    MathF.Max(MathF.Abs(cL.B - cR.B), MathF.Abs(cL.A - cR.A)));

                if (hGap > 0.001f || nDot < 0.999f || colGap > 0.001f || maskDiff > 0.002f)
                    return false;
                if (cL.R > 0.25f) sawCut = true;
                if (cL.G > 0.20f) sawBerm = true;
            }
            return sawCut && sawBerm;
        }

        private bool CheckBunkerCollarAndCutout(SavedBunkerDto bunker)
        {
            if (bunker == null || _adapter.Bunkers.RimCollarCount < 5) return false;
            if (!_adapter.TryGetChunkAt(bunker.X, bunker.Z, out var chunk)) return false;
            var gx = Math.Clamp((int)MathF.Round((bunker.X - chunk.OriginX) / GodotEditableTerrainChunk.CellStepMeters), 0, GodotEditableTerrainChunk.CellsPerSide);
            var gz = Math.Clamp((int)MathF.Round((bunker.Z - chunk.OriginZ) / GodotEditableTerrainChunk.CellStepMeters), 0, GodotEditableTerrainChunk.CellsPerSide);
            var expectedFloorY = bunker.SurfaceY - bunker.Depth;
            return chunk.GetColliderHeight(gx, gz) < expectedFloorY - 0.30f;
        }
    }
}
