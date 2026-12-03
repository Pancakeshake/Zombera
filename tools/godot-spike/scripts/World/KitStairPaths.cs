// Expand a folded staircase into its straight walks and turning platforms, shared by every lot using the kit.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Zombera.GodotSpike
{
    internal sealed class KitStairPaths
    {
        private static readonly ConditionalWeakTable<KitGroundFloor, KitStairPaths> Cache = new();
        internal readonly KitStair[] Runs;
        internal readonly List<KitStairLanding> Turns = new();

        internal static KitStairPaths For(KitGroundFloor kit) => Cache.GetValue(kit, static k => new(k));

        private KitStairPaths(KitGroundFloor kit)
        {
            var runs = new List<KitStair>();
            foreach (var stair in kit.Stairs ?? Array.Empty<KitStair>())
            {
                if (stair.Segments is { Length: > 0 }) AddDogleg(stair, runs);
                else if (Valid(stair.Rect, stair.Bottom, stair.Top)) runs.Add(stair);
            }
            Runs = runs.ToArray();
        }

        private void AddDogleg(KitStair s, List<KitStair> runs)
        {
            if (s.Landings == null || s.Landings.Length + 1 != s.Segments.Length) return;
            foreach (var segment in s.Segments) if (!Valid(segment.Rect, segment.Bottom, segment.Top)) return;
            foreach (var turn in s.Landings) if (turn.Rect is not { Length: 4 }) return;
            int start = Turns.Count;
            Turns.AddRange(s.Landings);
            for (int i = 0; i < s.Segments.Length; i++)
            {
                var segment = s.Segments[i];
                bool first = i == 0, last = i == s.Segments.Length - 1;
                runs.Add(new KitStair
                {
                    FromLevel = first ? s.FromLevel : -(start + i),
                    ToLevel = last ? s.ToLevel : -(start + i + 1), Rect = segment.Rect,
                    Bottom = segment.Bottom, Top = segment.Top,
                    BottomLanding = first ? s.BottomLanding : s.Landings[i - 1].Rect,
                    TopLanding = last ? s.TopLanding : s.Landings[i].Rect,
                });
            }
        }

        private static bool Valid(float[] rect, float[] bottom, float[] top) =>
            rect is { Length: 4 } && bottom is { Length: 3 } && top is { Length: 3 } &&
            top[1] > bottom[1] && (top[0] != bottom[0] || top[2] != bottom[2]);
    }
}
