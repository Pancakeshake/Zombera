// Taper the concrete parapet into a flared W-beam on either bank, following the actual approach grade.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike;

internal sealed partial class GodotCrossingMesh
{
    private const int BankRailPosts = 7;
    private const float BankPostPitch = 2f;
    private static readonly Vector2[] BeamFold =
    {
        new(0, -0.16f), new(-0.076f, -0.09f), new(0, 0), new(-0.076f, 0.09f), new(0, 0.16f)
    };

    internal static float RailOffset(int post, int count) =>
        Mathf.Lerp(0.42f, 1.10f, Mathf.SmoothStep(0, 1, post / (float)(count - 1)));

    internal static List<Vector3> BankRailPath(RoadCrossing span, Vector2 bank,
        Dictionary<Vector2, List<Vector3>> ramps, WorldTerrainSampler terrain)
    {
        bool first = bank == span.Start;
        var start = first ? span.A : span.B;
        var direction = (bank - (first ? span.End : span.Start)).Normalized();
        ramps.TryGetValue(bank, out var path);
        var points = new List<Vector3>(BankRailPosts) { start };
        float consumed = 0;
        int j = 1;
        for (int i = 1; i < BankRailPosts; i++)
        {
            float station = i * BankPostPitch;
            while (path != null && j < path.Count)
            {
                var delta = new Vector2(path[j].X - path[j - 1].X, path[j].Z - path[j - 1].Z);
                float length = delta.Length();
                if (length > 0.01f) direction = delta / length;
                if (consumed + length >= station) break;
                consumed += length;
                j++;
            }
            if (path != null && j < path.Count)
            {
                var a = path[j - 1]; var b = path[j];
                float length = new Vector2(b.X - a.X, b.Z - a.Z).Length();
                points.Add(a.Lerp(b, (station - consumed) / length));
                continue;
            }
            var last = path is { Count: > 0 } ? path[^1] : start;
            var p = new Vector2(last.X, last.Z) + direction * (station - consumed);
            points.Add(new(p.X, terrain.SampleSurfaceMax(p.X, p.Y) + 0.19f, p.Y));
        }
        return points;
    }

    private void BuildBankRails(Dictionary<Vector2, List<Vector3>> ramps, WorldTerrainSampler terrain)
    {
        _guardSteel = BeginSurface();
        foreach (var bank in new[] { _span.Start, _span.End })
        {
            var path = BankRailPath(_span, bank, ramps, terrain);
            for (int k = -1; k <= 1; k += 2) EmitBankRail(path, k);
        }
    }

    private void EmitBankRail(List<Vector3> path, int side)
    {
        Vector3 previous = default, previousOut = default;
        for (int i = 0; i < path.Count; i++)
        {
            var along = path[Math.Min(i + 1, path.Count - 1)] - path[Math.Max(i - 1, 0)];
            var outward = Vector3.Up.Cross(along).Normalized() * side;
            var ground = path[i] - _span.A + outward * (_half + RailOffset(i, path.Count));
            float head = Mathf.Lerp(0.72f, 0.28f, Mathf.SmoothStep(path.Count - 3, path.Count - 1, i));
            var beam = ground + Vector3.Up * head;
            if (i > 0)
            {
                for (int j = 1; j < BeamFold.Length; j++)
                    Quad(Fold(previous, previousOut, j-1), Fold(previous, previousOut, j),
                        Fold(beam, outward, j), Fold(beam, outward, j-1), side < 0, _guardSteel);
                EmitPost(ground + outward * 0.09f, outward, head);
            }
            previous = beam; previousOut = outward;
        }

        static Vector3 Fold(Vector3 center, Vector3 outward, int j) =>
            center + outward * BeamFold[j].X + Vector3.Up * BeamFold[j].Y;
    }

    private void EmitPost(Vector3 ground, Vector3 outward, float height)
    {
        var across = outward * 0.055f;
        var along = Vector3.Up.Cross(outward) * 0.076f;
        var a = ground - Vector3.Up * 0.50f;
        var b = ground + Vector3.Up * (height + 0.04f);
        Quad(a-across-along, a+across-along, b+across-along, b-across-along, false, _guardSteel);
        Quad(a+across-along, a+across+along, b+across+along, b+across-along, false, _guardSteel);
        Quad(a+across+along, a-across+along, b-across+along, b+across+along, false, _guardSteel);
        Quad(a-across+along, a-across-along, b-across-along, b-across+along, false, _guardSteel);
        Quad(b-across-along, b+across-along, b+across+along, b-across+along, false, _guardSteel);
    }
}
