// Frame profiles: fixed 30/60/144/300 fps, seeded variable 1/300..1/20 s, and a 60 fps profile carrying
// one 0.5 s frame and one 2.0 s frame. Every profile emits UNSCALED deltas; SimClock applies TimeScale.

using System;
using System.Collections.Generic;

namespace Zombera.OfflineCombat
{
    public sealed class FrameProfile
    {
        private readonly Func<int, float> _next;
        private readonly System.Random _jitter;

        private FrameProfile(string name, int fps, Func<int, float> next, int seed)
        {
            Name = name;
            Fps = fps;
            _next = next;
            _jitter = new System.Random(seed);
        }

        public string Name { get; }
        public int Fps { get; }

        public float NextUnscaledDelta(int frameIndex) => _next(frameIndex);

        public static FrameProfile Fixed(int fps)
        {
            return new FrameProfile($"fixed{fps}", fps, _ => 1f / fps, 0);
        }

        public static FrameProfile Variable(int seed)
        {
            FrameProfile profile = null;
            profile = new FrameProfile("variable", 0,
                _ => 1f / 300f + (float)profile._jitter.NextDouble() * (1f / 20f - 1f / 300f), seed);
            return profile;
        }

        public static FrameProfile Hitch()
        {
            // 60 fps, plus one 0.5 s frame (index 30) and one 2.0 s frame (index 90).
            return new FrameProfile("hitch", 60, frame => frame == 30 ? 0.5f : frame == 90 ? 2.0f : 1f / 60f, 0);
        }

        public static IReadOnlyList<FrameProfile> All(int seed)
        {
            return new List<FrameProfile>
            {
                Fixed(30), Fixed(60), Fixed(144), Fixed(300), Variable(seed + 7919), Hitch()
            };
        }
    }
}
