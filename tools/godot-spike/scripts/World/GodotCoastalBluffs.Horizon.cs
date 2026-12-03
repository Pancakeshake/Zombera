// Keep the distant rock crests on the same three-pass, 4 m smoothed surface that the player walks.
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotCoastalBluffs
    {
        private readonly Dictionary<Vector2I, float> _horizonHeights = new();

        internal void BakeHorizon(WorldTerrainSampler terrain, GodotLotGrader grader)
        {
            const float tileM = GodotTerrainAndWaterBuilder.TileM;
            const float step = GodotTerrainAndWaterBuilder.StepM;
            const int side = (int)(tileM / step) + 1;
            var tiles = new HashSet<Vector2I>();
            foreach (var site in Sites)
            {
                // Shore knots can move 26 m in the coast-normal direction and the inland taper extends another 35 m.
                var extent = site.Along.Abs() * site.HalfLength + site.Inland.Abs() * 62f + Vector2.One * step;
                var lo = (Vector2I)((site.Origin - extent) / tileM).Floor();
                var hi = (Vector2I)((site.Origin + extent) / tileM).Floor();
                for (int z = lo.Y; z <= hi.Y; z++)
                for (int x = lo.X; x <= hi.X; x++) tiles.Add(new Vector2I(x,z));
            }
            foreach (var tile in tiles)
            {
                var surface = GodotTerrainFastBuild.SampleNearSurface(terrain, tile.X*tileM, tile.Y*tileM, side, step,
                    0f, grader.Grade, grader.ProtectGroundShelf);
                foreach (var point in surface.Vertices)
                {
                    if (Rock(point.X,point.Z) <= 0f) continue;
                    _horizonHeights[new Vector2I(Mathf.RoundToInt(point.X),Mathf.RoundToInt(point.Z))] = point.Y;
                }
            }
        }

        internal float Horizon(float x, float z, float raw)
        {
            var vertex = new Vector2I(Mathf.RoundToInt(x),Mathf.RoundToInt(z));
            return _horizonHeights.TryGetValue(vertex,out float y) ? y : Grade(x,z,raw);
        }
    }
}
