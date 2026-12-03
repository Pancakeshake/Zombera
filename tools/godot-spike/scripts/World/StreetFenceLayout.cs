// Accepted boundary spans feed render-independent walking, driving, spawn clearance and sight queries.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    internal readonly record struct StreetFenceSpan(Vector2 A, Vector2 B, string Name, float Height, float HalfWidth, bool Opaque);

    internal sealed class StreetFenceLayout
    {
        private static readonly ConditionalWeakTable<List<WorldSimBuildingMeta>,StreetFenceLayout> Worlds = new();
        internal readonly List<StreetFenceSpan> Spans = new();

        internal static StreetFenceLayout For(List<WorldSimBuildingMeta> buildings) =>
            buildings != null && Worlds.TryGetValue(buildings,out var value) ? value : null;

        internal void Publish(List<WorldSimBuildingMeta> buildings)
        {
            if (buildings != null) Worlds.AddOrUpdate(buildings,this);
        }

        internal void Add(StreetFenceSpan next)
        {
            if (Spans.Count > 0 && Joins(Spans[^1],next)) Spans[^1] = next with { A = Spans[^1].A };
            else Spans.Add(next);
        }

        private static bool Joins(StreetFenceSpan previous, StreetFenceSpan next)
        {
            if (previous.Name != next.Name || previous.B.DistanceSquaredTo(next.A) > 0.009f) return false;
            var a = (previous.B-previous.A).Normalized();
            var b = (next.B-next.A).Normalized();
            return a.Dot(b) > 0.99995f && Mathf.Abs(a.Cross(next.B-previous.A)) < 0.035f;
        }
    }
}
