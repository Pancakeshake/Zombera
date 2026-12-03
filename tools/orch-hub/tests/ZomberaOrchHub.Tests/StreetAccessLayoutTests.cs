using System.Text.Json;
using UnityEngine;
using Xunit;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class StreetAccessLayoutTests
{
    // Two flat parallel streets. The nearest points on the arterial lie midway along a long segment.
    private static List<RoadPolyline> Build(string obstacle)
    {
        const int size = 96;
        const float cell = 5f;
        var water = new byte[size * size];
        var height = new float[size * size];
        for (int z = 0; z < size; z++)
        for (int x = 0; x < size; x++)
        {
            if (obstacle == "canal" && z == 26) water[z * size + x] = 1;
            if (obstacle == "ridge" && z == 26) height[z * size + x] = 12f;
        }
        var points = new[] { new[] { new[] { 10, 0, 100 }, new[] { 460, 0, 100 } },
            new[] { new[] { 160, 0, 160 }, new[] { 310, 0, 160 } } };
        var scene = new
        {
            water = new { data = Convert.ToBase64String(water) },
            roads = points.Select((p, i) => new { roadClass = i == 0 ? "Arterial" : "Town", widthMeters = 7, points = p }),
            buildings = obstacle == "house" ? new[] { new { rect = new[] { 149, 119, 22, 22 }, yaw = 0.42f } } : []
        };
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(scene));
        return WorldSimSceneLoader.LoadConditionedRoads(document.RootElement, new WorldTerrainSampler(height, size, size, cell, 0, 0));
    }

    [Theory]
    [InlineData("canal")]
    [InlineData("ridge")]
    public void NoSurfaceLinkAcrossImpassableLand(string obstacle)
    {
        var roads = Build(obstacle);
        Assert.Contains(roads, r => r.pointsXZ.Any(p => p.y >= 158f));
        Assert.DoesNotContain(roads, r => r.pointsXZ.Any(p => p.y > 110f && p.y < 150f));
    }

    [Fact]
    public void JoinsTheArterialMidBlockWhereThereIsRoom()
    {
        var roads = Build("house");
        var middle = roads.SelectMany(r => r.pointsXZ).Where(p => p.y > 125f && p.y < 135f).ToList();
        Assert.NotEmpty(middle);
        Assert.All(middle, p => Assert.InRange(p.x, 300f, 320f));
        Assert.True(roads.Count(r => r.pointsXZ.Any(p => Math.Abs(p.x - 310f) < 2 && Math.Abs(p.y - 100f) < 2)) >= 3);
    }
}
