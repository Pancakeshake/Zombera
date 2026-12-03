using System.Buffers.Binary;
using System.Text.Json;
using UnityEngine;
using Xunit;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public class DirtTrackSurfaceTests
{
    [Theory]
    [InlineData(40001, "", true)]
    [InlineData(40001, ",\"isDirtTrack\":false", false)]
    [InlineData(920, "", false)]
    [InlineData(920, ",\"isDirtTrack\":true", true)]
    public void SourceSurfaceSurvivesLoadingAndConditioning(int id, string flags, bool unpaved)
    {
        using var json = JsonDocument.Parse($$"""
            {"roads":[{"id":{{id}},"roadClass":"Local","widthMeters":4.5{{flags}},"points":[[20,0,110],[160,0,120],[460,0,120]]}]}
            """);
        var roads = WorldSimSceneLoader.LoadConditionedRoads(json.RootElement, FlatTerrain());
        Assert.NotEmpty(roads);
        Assert.All(roads, r => Assert.Equal(unpaved, r.isDirtTrack));
    }

    [Fact]
    public void ShortWildernessSpurJoinsBothStreetArmsAndRetainsItsCampTip()
    {
        using var json = JsonDocument.Parse("""
            {"roads":[
                {"roadClass":"Arterial","widthMeters":9,"points":[[20,0,120],[420,0,120]]},
                {"isDirtTrack":true,"roadClass":"Local","widthMeters":4.5,"points":[[160,0,121],[160,0,145]]}
            ]}
            """);
        var roads = WorldSimSceneLoader.LoadConditionedRoads(json.RootElement, FlatTerrain());
        var track = Assert.Single(roads, road => road.isDirtTrack);
        Assert.Equal(new Vector2(160, 145), track.pointsXZ[^1]);
        var mouth = track.pointsXZ[0];
        Assert.True((mouth - new Vector2(160, 120)).sqrMagnitude < 0.01f);
        Assert.Equal(2, roads.Count(r => !r.isDirtTrack && (r.pointsXZ[0] == mouth || r.pointsXZ[^1] == mouth)));
    }

    [Fact]
    public void AmbientRoadQueryUsesPavedStreetsWhileTheWorldRetainsCampAccess()
    {
        var tracks = new List<RoadPolyline>
        {
            new() { id = 1, isDirtTrack = true, pointsXZ = [new(20, 100), new(120, 100)] },
            new() { id = 2, pointsXZ = [new(20, 160), new(120, 160)] }
        };
        var scene = new LoadedWorldSimScene { Polylines = tracks, RoadGrid = new() { [0L] = [0, 1] } };
        var ambient = Assert.Single(scene.QueryPavedRoadsNear(70, 130, 150));
        Assert.Equal(2, ambient.id);
        Assert.Equal(2, scene.QueryPolylinesNear(70, 130, 150).Count);
        scene.Polylines.RemoveAt(1);
        scene.RoadGrid[0L].RemoveAt(1);
        Assert.Empty(scene.QueryPavedRoadsNear(70, 130, 150));
        Assert.True(Assert.Single(scene.QueryPolylinesNear(70, 130, 150)).isDirtTrack);
    }

    [Fact]
    public void DirtJunctionHasCompactedWheelPathsAndEarthenApron()
    {
        var roads = new List<RoadPolyline>();
        var hub = new Vector2(120, 120);
        foreach (var end in new[] { new Vector2(20, 120), new Vector2(220, 120), new Vector2(120, 220) })
            roads.Add(new RoadPolyline
            {
                id = roads.Count + 1, roadClass = RoadClass.Local, isDirtTrack = true, widthMeters = 4.5f,
                pointsXZ = [hub, end], profileY = [0, 0]
            });
        var scene = new LoadedWorldSimScene
        {
            Terrain = FlatTerrain(), Polylines = roads, Buildings = [],
            RoadGrid = new Dictionary<long, List<int>> { [0] = [0, 1, 2] }
        };
        var mesh = RoadMeshStreamBuilder.BuildBinary(scene, 120, 120, 220, out var triangles, out var junctions, out var count);
        Assert.Equal(3, count);
        Assert.Equal(1, junctions);
        Assert.True(triangles > 0);
        var rut = false;
        for (var off = 16; off < mesh.Length; off += 36)
        {
            float x = Single(mesh, off), z = Single(mesh, off + 8);
            Assert.True(RoadMeshStreamBuilder.IsDirtSurface(Single(mesh, off + 24), Single(mesh, off + 28), Single(mesh, off + 32)));
            Assert.Equal(0.23f, Single(mesh, off + 32), 4);
            if (MathF.Abs(z - 119.2f) < 0.01f && x < 110f && Single(mesh, off + 28) < 0.27f) rut = true;
        }
        Assert.True(rut);
    }

    [Fact]
    public void WornVergeVariesInWidthAndRestsOnTheRenderedGround()
    {
        var points = Enumerable.Range(0, 31).Select(i => new Vector2(30 + i * 5, 120)).ToList();
        var track = new RoadPolyline { id = 1, isDirtTrack = true, roadClass = RoadClass.Local, widthMeters = 4.5f,
            pointsXZ = points, profileY = points.Select(p => 0f).ToList() };
        var scene = new LoadedWorldSimScene { Terrain = FlatTerrain(), Polylines = [track], Buildings = [],
            RoadGrid = new Dictionary<long, List<int>> { [0] = [0] } };
        static float GradedGround(float x, float z) => 0.035f * x - 0.025f * z + 2f;
        var contact = new RoadMeshStreamBuilder.ShoulderSurface(GradedGround, 4f);
        var mesh = RoadMeshStreamBuilder.BuildBinary(scene, 100, 120, 160, out _, out _, out _, contact);
        var northFringe = new List<float>();
        for (int off = 16; off < mesh.Length; off += 36)
        {
            float x = Single(mesh, off), z = Single(mesh, off + 8), g = Single(mesh, off + 28);
            float clearance = Single(mesh, off + 4) - GradedGround(x, z);
            Assert.InRange(clearance, 0.017f, 0.051f);
            if (g > 0.46f && z > 120f) northFringe.Add(z);
        }
        Assert.NotEmpty(northFringe);
        Assert.True(northFringe.Max() - northFringe.Min() > 0.4f);
    }

    private static float Single(byte[] data, int offset) => BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(offset));
    private static WorldTerrainSampler FlatTerrain() => new(new float[64 * 64], 64, 64, 10, 0, 0);
}
