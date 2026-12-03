// Verifies that the generated low-fill shoulders meet a sloping verge and that Godot keeps their contact.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public static partial class RoadHairpinFilletPass
    {
        internal static (bool Ok, string Detail) RunRoadShoulderSelfTest()
        {
            var scene = MakeInclinedRoad();
            var binary = RoadMeshStreamBuilder.BuildBinary(scene, 64f, 64f, 150f, out _, out _, out _);
            var data = MemoryMarshal.Cast<byte, float>(binary.AsSpan(16));
            var minHeight = float.PositiveInfinity;
            var maxHeight = float.NegativeInfinity;
            var contacts = 0;
            for (var i = 0; i < data.Length; i += 9)
            {
                var x = data[i];
                var y = data[i + 1];
                var z = data[i + 2];
                if (MathF.Abs(z - 64f) < 5.5f) continue;
                var embed = scene.Terrain.Sample(x, z) - y;
                if (embed < 0.18f || embed > 0.35f) continue;
                contacts++;
                minHeight = MathF.Min(minHeight, y);
                maxHeight = MathF.Max(maxHeight, y);
            }

            var normalError = CheckRoadIntegration(scene, out var triangles);
            var cutOk = RoadFollowsGradedCut(scene);
            var ok = cutOk && contacts >= 4 && maxHeight - minHeight > 3f && triangles == 2 && normalError < 0.001f;
            return (ok, $"ToeVertices={contacts} ToeRise={maxHeight - minHeight:F2}m ClippedTriangles={triangles} NormalError={normalError:F5} GradedCut={cutOk}");
        }

        private static bool RoadFollowsGradedCut(LoadedWorldSimScene scene)
        {
            // The coalesced shoulder endpoints sit on undisturbed ground; the 8 m cut lies inside their span.
            static float Ground(float x, float z) => 0.1f * x - MathF.Max(0f, 8f - MathF.Abs(x - 64f));
            var ground = new RoadMeshStreamBuilder.ShoulderSurface(Ground, GodotRoadShoulderGround.StepM);
            var mesh = RoadMeshStreamBuilder.BuildBinary(scene, 64f, 64f, 150f, out _, out _, out _, ground);
            var data = MemoryMarshal.Cast<byte, float>(mesh.AsSpan(16));
            bool left = false, right = false;
            for (var i = 0; i < data.Length; i += 9)
            {
                float x = data[i], z = data[i + 2];
                if (MathF.Abs(x - 64f) > 0.001f || MathF.Abs(z - 64f) < 5.5f) continue;
                float clearance = data[i + 1] + 0.08f - Ground(x, z);
                if (clearance > -1.26f || clearance < -1.28f) continue;
                if (z < 64f) left = true;
                else right = true;
            }
            return left && right;
        }

        private static LoadedWorldSimScene MakeInclinedRoad()
        {
            const int width = 33;
            var heights = new float[width * width];
            for (var z = 0; z < width; z++)
            for (var x = 0; x < width; x++)
                heights[z * width + x] = (x * 4f + 2f) * 0.10f;
            var road = new RoadPolyline { id = 1, roadClass = RoadClass.Local, widthMeters = 6.8f,
                pointsXZ = new List<UnityEngine.Vector2>(), profileY = new List<float>() };
            for (var x = 24; x <= 104; x += 4)
            {
                road.pointsXZ.Add(new UnityEngine.Vector2(x, 64));
                road.profileY.Add(x * 0.10f);
            }
            return new LoadedWorldSimScene
            {
                Terrain = new WorldTerrainSampler(heights, width, width, 4f, 0f, 0f),
                Polylines = new() { road }, RoadGrid = new() { [0L] = new() { 0 } }, Buildings = new()
            };
        }

        private static float CheckRoadIntegration(LoadedWorldSimScene scene, out int triangles)
        {
            // The first triangle is already clipped to its road. The second models the toe of a retaining face.
            var toe = new Vector3(64f, 6.16f, 70f);
            var verts = new[] { new Vector3(64, 7, 64), new Vector3(66, 7.2f, 64), new Vector3(64, 7, 66),
                toe, toe + new Vector3(2, 0.2f, 0), toe + Vector3.Up };
            var normals = new[] { Vector3.Up, Vector3.Up, Vector3.Up, Vector3.Back, Vector3.Back, Vector3.Back };
            var colors = new Color[verts.Length];
            triangles = 2;
            BlendRoadMeshWithTerrain(scene, null, new Vector2(64, 64), 150, ref verts, ref normals, ref colors, ref triangles);
            if (verts.Length < 6 || verts[3].DistanceTo(toe) > 0.001f) return 1f;
            return normals[0].DistanceTo(new Vector3(-0.1f, 1f, 0f).Normalized());
        }
    }
}
