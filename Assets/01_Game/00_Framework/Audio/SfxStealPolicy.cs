namespace Zombera.Audio
{
    /// <summary>One pooled voice as the steal policy sees it. Allocatable only as part of a pooled array.</summary>
    public struct SfxVoiceState
    {
        public bool Active;
        public int Priority;
        public float SqrDistance;
        public float StartTime;
        public bool Loop;
    }

    /// <summary>
    ///     Chooses a voice for a one-shot: a free slot first, else the lowest priority, then the
    ///     farthest, then the oldest. Never steals a loop, and returns -1 when every voice is a loop.
    /// </summary>
    public static class SfxStealPolicy
    {
        public static int Select(SfxVoiceState[] voices)
        {
            if (voices == null || voices.Length == 0) return -1;

            for (var i = 0; i < voices.Length; i++)
            {
                if (!voices[i].Active) return i;
            }

            var best = -1;
            for (var i = 0; i < voices.Length; i++)
            {
                if (!voices[i].Active || voices[i].Loop) continue;
                if (best < 0 || Outranks(voices[i], voices[best])) best = i;
            }

            return best;
        }

        private static bool Outranks(SfxVoiceState candidate, SfxVoiceState current)
        {
            if (candidate.Priority != current.Priority) return candidate.Priority < current.Priority;
            if (candidate.SqrDistance != current.SqrDistance) return candidate.SqrDistance > current.SqrDistance;
            return candidate.StartTime < current.StartTime;
        }
    }
}
