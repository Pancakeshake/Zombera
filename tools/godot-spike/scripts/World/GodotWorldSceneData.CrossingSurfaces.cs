// Runtime grades, spatial queries, and the exact tunnel clearance volume used by terrain rendering.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotWorldSceneData
    {
        private const int CrossingCellM = 128;
        private readonly Dictionary<Vector2I, List<RoadCrossing>> _bridgeGrid = new();
        private readonly Dictionary<Vector2I, List<RoadCrossing>> _bridgeGuardGrid = new();

        internal void GradeCrossings(LoadedWorldSimScene scene, GodotInlandWater water)
        {
            var terrain = scene.Terrain;
            if (terrain == null) return;
            _bridgeGrid.Clear();
            _bridgeGuardGrid.Clear();
            BankRamps.Clear();
            FitBridgeNetwork(scene, water);
            FitTunnelNetwork(scene);
            var lowCrossings = new List<RoadCrossing>();
            for (int i = RoadBridges.Count - 1; i >= 0; i--)
            {
                var span = ClearWater(GroundBanks(RoadBridges[i], terrain), terrain, water);
                if (!HasDryReturn(span.A,terrain,water) || !HasDryReturn(span.B,terrain,water))
                {
                    BankRamps.Remove(span.Start); BankRamps.Remove(span.End);
                    lowCrossings.Add(span);
                    RoadBridges.RemoveAt(i);
                    continue;
                }
                RoadBridges[i] = span;
                IndexBridge(span);
                IndexRaisedApproach(span,span.Start);
                IndexRaisedApproach(span,span.End);
                IndexBankRails(span, terrain);
            }
            FitCoastalCauseways(scene, water, lowCrossings);
        }

        private static RoadCrossing GroundBanks(RoadCrossing span, WorldTerrainSampler terrain)
        {
            // The road renderer grades on the terrain sampler. Exported bore/deck Y can be from an earlier grading pass.
            var a = span.A; var b = span.B;
            a.Y = terrain.SampleSurfaceMax(a.X, a.Z) + 0.19f;
            b.Y = terrain.SampleSurfaceMax(b.X, b.Z) + 0.19f;
            return span with { A = a, B = b };
        }

        private void IndexBridge(RoadCrossing span) => IndexSpan(_bridgeGrid, span);

        private void IndexBankRails(RoadCrossing span, WorldTerrainSampler terrain)
        {
            foreach (var bank in new[] { span.Start, span.End })
            {
                var points = GodotCrossingMesh.BankRailPath(span, bank, BankRamps, terrain);
                for (int i = 1; i < points.Count; i++)
                {
                    var rail = points[i - 1];
                    var width = span.Width + 2f * GodotCrossingMesh.RailOffset(i - 1, points.Count);
                    IndexSpan(_bridgeGuardGrid, span with { A = rail, B = points[i], Width = width });
                }
            }
        }

        private static void IndexSpan(Dictionary<Vector2I, List<RoadCrossing>> grid, RoadCrossing span)
        {
            var bounds = new Rect2(span.Start, span.End - span.Start).Abs().Grow(span.Width);
            var first = CrossingCell(bounds.Position); var last = CrossingCell(bounds.End);
            for (int z = first.Y; z <= last.Y; z++)
                for (int x = first.X; x <= last.X; x++)
                {
                    var key = new Vector2I(x, z);
                    if (!grid.TryGetValue(key, out var spans)) grid[key] = spans = new();
                    spans.Add(span);
                }
        }

        private static Vector2I CrossingCell(Vector2 pos) => (Vector2I)(pos / CrossingCellM).Floor();

        internal float WithBridgeDeck(float x, float z, float ground)
        {
            var p = new Vector2(x, z);
            if (!_bridgeGrid.TryGetValue(CrossingCell(p), out var spans)) return ground;
            foreach (var span in spans)
                if (span.TryFloor(p, out float floor)) ground = MathF.Max(ground, floor);
            return ground;
        }

        internal bool TryTunnelCarPose(Vector2 p, float laneY, Vector2 forward, out float height, out float pitch)
        {
            foreach (var span in _tunnelCuts)
            {
                if (!span.TryFloor(p, out height, -0.5f) || MathF.Abs(laneY - height) > 0.20f) continue;
                var delta = span.End - span.Start;
                pitch = -MathF.Atan((span.B.Y - span.A.Y) * forward.Dot(delta) / delta.LengthSquared());
                return true;
            }
            height = pitch = 0f;
            return false;
        }

        internal bool TunnelDisplacesGrass(Vector2 p, float terrainY)
        {
            foreach (var cutting in _openCuts)
                if (cutting.TryFloor(p, out _, -GodotCrossingMesh.WallOuterEdge - 0.3f)) return true;
            foreach (var cut in RoadTunnels)
            {
                if (!cut.TryFloor(p, out float y, -GodotCrossingMesh.WallOuterEdge - 0.3f)) continue;
                var direction = (cut.End - cut.Start).Normalized();
                float toMouth = MathF.Min((p - cut.Start).Dot(direction), (cut.End - p).Dot(direction));
                if (toMouth <= 1.5f || terrainY < y + GodotCrossingMesh.Spring + GodotCrossingMesh.Vault + 0.3f) return true;
            }
            return false;
        }

        internal bool TryTunnelFloor(Vector2 p, float previousY, out float floor)
        {
            floor = 0;
            float nearest = 2.8f;
            foreach (var span in _tunnelCuts)
            {
                if (!span.TryFloor(p, out float y)) continue;
                float difference = MathF.Abs(previousY - y);
                if (difference < nearest) { floor = y; nearest = difference; }
            }
            if (TryRailTunnelFloor(p, previousY, out var railY) && MathF.Abs(previousY - railY) < nearest)
            { floor = railY; return true; }
            if (nearest < 2.8f)
                foreach (var span in RoadTunnels)
                    if (span.TryFloor(p, out float roadY) && MathF.Abs(roadY - floor) < 0.02f)
                    { floor += GodotCrossingMesh.WalkHeight(span, p); break; }
            return nearest < 2.8f;
        }

        internal Vector2 ConstrainCrossingSide(Vector2 previous, Vector2 next, float previousY)
        {
            if (_bridgeGrid.TryGetValue(CrossingCell(previous), out var spans))
                next = SlideAlongWalls(spans, previous, next, previousY);
            if (_bridgeGuardGrid.TryGetValue(CrossingCell(previous), out var guards))
                next = SlideAlongWalls(guards, previous, next, previousY);
            return ConstrainRailTunnelSide(previous, SlideAlongWalls(RoadTunnels, previous, next, previousY), previousY);
        }

        private static Vector2 SlideAlongWalls(List<RoadCrossing> spans, Vector2 previous, Vector2 next, float previousY)
        {
            foreach (var span in spans)
            {
                if (span.IsApproach || !span.TryFloor(previous, out float y) || MathF.Abs(previousY - y) >= 2.8f) continue;
                var delta = span.End - span.Start;
                var direction = delta.Normalized();
                float distance = (next - span.Start).Dot(direction);
                if (distance < 0 || distance > delta.Length()) continue;
                var side = direction.Orthogonal();
                float offset = (next - span.Start).Dot(side);
                float limit = span.Width * 0.5f - 0.45f;
                return span.Start + direction * distance + side * Mathf.Clamp(offset, -limit, limit);
            }
            return next;
        }

    }
}
