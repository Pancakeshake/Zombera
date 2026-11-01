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
    ///     A bigger priority NUMBER is more important; the request overload additionally refuses to
    ///     evict a voice when the request is lower than every stealable voice.
    /// </summary>
    public static class SfxStealPolicy
    {
        /// <summary>Legacy selection: no request-priority guard, so existing callers keep their exact behaviour.</summary>
        public static int Select(SfxVoiceState[] voices)
        {
            return SelectInternal(voices, false, 0);
        }

        /// <summary>
        ///     Selection for a request of <paramref name="requestPriority" />. A free slot is always used.
        ///     With no free slot, returns -1 when the request priority is lower than every stealable voice;
        ///     equal priority keeps the legacy lowest/farthest/oldest ordering.
        /// </summary>
        public static int Select(SfxVoiceState[] voices, int requestPriority)
        {
            return SelectInternal(voices, true, requestPriority);
        }

        private static int SelectInternal(SfxVoiceState[] voices, bool hasRequestPriority, int requestPriority)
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

            if (best >= 0 && hasRequestPriority && requestPriority < voices[best].Priority) return -1;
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
