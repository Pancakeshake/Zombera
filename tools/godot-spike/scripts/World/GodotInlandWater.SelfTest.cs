// Exercises lake triangulation, river confinement, flow orientation and local bank elevation in native Godot.
using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotInlandWater
    {
        internal static (bool Ok, string Detail) RunSelfTest()
        {
            var water = new GodotInlandWater(new GodotWorldSceneData());
            Vector2[] shore = [new(0,0), new(90,0), new(90,30), new(30,30), new(30,90), new(0,90)];
            static float LakeBed(Vector2 p) => p.X > 0 && p.Y > 0 && p.X < 90 && p.Y < 90 && (p.X < 30 || p.Y < 30) ? 25f : 45f;
            water.AddLake(new(34f, shore), LakeBed);
            if (!water.TrySample(new(15,75), out var level) || level != 34f || water.TrySample(new(60,60), out _))
                return (false, "Concave lake surface does not follow its level and outline");
            if (!BreachedLakeSpills()) return (false, "A breached rim retained water above the outlet");
            if (!TurfMeetsLakeLevel(water)) return (false, "Submerged or raised ground used the wrong turf eligibility");

            Vector2[] guide = [new(80,80), new(160,80)];
            static float Bed(Vector2 p) => 16f - 0.025f * p.X + 0.18f * MathF.Abs(p.Y - 80f);
            water.AddRiver(guide, Bed);
            if (!water.TrySample(new(120,80), out level) || level <= Bed(new(120,80)) || water.TrySample(new(120,100), out _))
                return (false, "A banked channel did not keep water between its banks");
            if (!BadJoinsAreDry()) return (false, "Water crossed a concave bend or submerged rock sill");
            if (!ChannelSurvivesSmoothing()) return (false, "Streamed terrain smoothing buried the river bed");
            foreach (var t in water.Triangles)
            {
                // Godot uses clockwise front faces, so the right-hand cross product faces down in world space.
                if ((t.B-t.A).Cross(t.C-t.A).Y >= -0.001f) return (false, "Water face has inverted or degenerate winding");
                if (!t.IsLake && t.B.Y > t.A.Y + 0.001f) return (false, "Water rises downstream");
            }
            int count = water.Triangles.Count;
            water.AddRiver([new(80,200), new(160,200)], p => p.Y * 0.15f);
            if (count != water.Triangles.Count) return (false, "Water crossed an unconfined hillside");
            return GodotTerrainAndWaterBuilder.InlandBankHeightSelfTest()
                ? (true, "LakeLevel=True ConcaveShore=True SpillLevel=True DryTurf=True ChannelBanks=True Downhill=True Winding=True LocalBankLevel=True")
                : (false, "Inland bank texture lost its local water level");
        }

        private static bool BreachedLakeSpills()
        {
            var water = new GodotInlandWater(new GodotWorldSceneData());
            Vector2[] shore = [new(0,0), new(90,0), new(90,90), new(0,90)];
            static float Bed(Vector2 p)
            {
                if (p.X > 0 && p.X < 90 && p.Y > 0 && p.Y < 90) return 20f;
                if (p.X >= 90 && MathF.Abs(p.Y - 45f) < 10f) return 27f;
                return 40f;
            }
            water.AddLake(new(35f, shore), Bed);
            return water.TrySample(new(45,45), out float level) && level > 26.7f && level < 27f
                && !water.TrySample(new(120,45), out _);
        }

        private static bool BadJoinsAreDry()
        {
            var start = new Section(new(0,0), new(0,4), Vector2.Right, 1f);
            var bend = new Section(new(8,0), new(-1,7), Vector2.Right, 1f);
            var straight = new Section(new(8,0), new(8,4), Vector2.Right, 1f);
            return !CanJoin(start, bend, _ => 0f) && !CanJoin(start, straight, p => p.X == 4f ? 2f : 0f);
        }

        private static bool ChannelSurvivesSmoothing()
        {
            const int side = 17;
            var terrain = new WorldTerrainSampler(new float[side*side], side, side, 4f, 0f, 0f);
            var water = new GodotInlandWater(new GodotWorldSceneData());
            static float Bed(Vector2 p) => MathF.Abs(p.Y - 32f);
            static float Grade(float x, float z, float raw) => Bed(new(x,z));
            water.AddRiver([new(0,32),new(64,32)], Bed);
            if (!water.TrySample(new(32,32), out float level)) return false;
            var smoothing = GodotTerrainFastBuild.BuildTerrainTileCpu(terrain, 0, 0, 64, 4, 0, Grade);
            var drainage = GodotTerrainFastBuild.BuildTerrainTileCpu(terrain, 0, 0, 64, 4, 0, Grade, water.ProtectsBed);
            int center = 8*side+8;
            return smoothing.Verts[center].Y > level && drainage.Verts[center].Y < level;
        }

        private static bool TurfMeetsLakeLevel(GodotInlandWater water)
        {
            var map = new GodotTerrainContactMap { Freshwater = water };
            try
            {
                const int side = (int)(GodotTerrainAndWaterBuilder.TileM / GodotTerrainAndWaterBuilder.StepM) + 1;
                var ground = new Vector3[side * side];
                var normals = new Vector3[ground.Length];
                Array.Fill(normals, Vector3.Up);
                Array.Fill(ground, Vector3.Up * 33f);
                map.RememberTile(0, 0, ground, normals);
                if (map.TrySampleTurf(15, 75, out _, out _, out _)) return false;
                Array.Fill(ground, Vector3.Up * 35f);
                map.RememberTile(0, 0, ground, normals);
                return map.TrySampleTurf(15, 75, out _, out _, out _);
            }
            finally { map.Free(); }
        }
    }
}
