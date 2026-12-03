// Raised concrete maintenance walks share their tapered kerb, invert drainage and walking height profile.
using System;
using Godot;

namespace Zombera.GodotSpike;

internal sealed partial class GodotCrossingMesh
{
    private const float WalkRamp = 4.5f;
    private static readonly Vector2[] WalkProfile =
    {
        new(0f,0.002f), new(0f,0.14f), new(0.035f,0.174f), new(0.075f,0.15f),
        new(0.135f,0.15f), new(0.17f,0.185f), new(1f,0.185f)
    };

    internal static float WalkWidth(float roadWidth) => Math.Clamp((roadWidth - 6.20f) * 0.5f, 0.11f, 0.90f);
    private static float WalkTaper(float station, float length) =>
        Mathf.Clamp(Mathf.Min(station, length - station) / Mathf.Min(WalkRamp, length * 0.5f), 0, 1);

    internal static float WalkHeight(RoadCrossing span, Vector2 position)
    {
        var delta = span.End - span.Start;
        float length = delta.Length();
        var direction = delta / length;
        var offset = position - span.Start;
        float station = offset.Dot(direction);
        if (station <= 0 || station >= length) return 0;
        float fromWall = span.Width * 0.5f - Mathf.Abs(offset.Cross(direction));
        float width = WalkWidth(span.Width);
        if (fromWall < 0 || fromWall > width) return 0;
        float t = 1f - fromWall / width;
        for (int i = 2; i < WalkProfile.Length; i++)
        {
            if (t > WalkProfile[i].X) continue;
            var a = WalkProfile[i - 1]; var b = WalkProfile[i];
            return Mathf.Lerp(a.Y, b.Y, (t - a.X) / (b.X - a.X)) * WalkTaper(station, length);
        }
        return 0;
    }

    private void BuildWalks()
    {
        float transition = Mathf.Min(WalkRamp, _length * 0.5f);
        var stations = new[] { 0f, transition, _length - transition, _length };
        foreach (int side in new[] {-1, 1})
        {
            for (int i = 1; i < stations.Length; i++)
                if (stations[i] - stations[i-1] > 0.001f)
                    WalkStrip(side, stations[i-1], stations[i]);
        }
    }

    private void WalkStrip(int side, float a, float b)
    {
        float width = WalkWidth(_span.Width);
        for (int i = 1; i < WalkProfile.Length; i++)
            Quad(Vertex(a,i-1), Vertex(a,i), Vertex(b,i), Vertex(b,i-1),side<0,_boreLining);
        Vector3 Vertex(float station, int i)
        {
            var profile = WalkProfile[i];
            float x = _half - width * (1f - profile.X);
            return Local(side * x, profile.Y * WalkTaper(station,_length),station);
        }
    }
}
