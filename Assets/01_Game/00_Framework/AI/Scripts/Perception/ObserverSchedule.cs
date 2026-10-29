// Pure scheduling rules for registered squad observers: priority interval, distance LOD and capacity refusal.
// No UnityEngine here, so the truth table is unit-tested without a scene.
namespace Zombera.AI.Perception
{
    /// <summary>How often a registered squad observer evaluates its targets.</summary>
    public enum ObserverPriority
    {
        Low = 0,
        High = 1
    }

    /// <summary>Interval / level-of-detail / capacity rules of the squad-observer pass.</summary>
    public static class ObserverSchedule
    {
        /// <summary>A far observer ticks at this multiple of its interval (4x = one quarter of the work).</summary>
        public const float LodIntervalMultiplier = 4f;

        /// <summary>Base interval for a priority; a negative configured value falls back to 1 s.</summary>
        public static float BaseInterval(ObserverPriority priority, float highSeconds, float lowSeconds)
        {
            if (priority == ObserverPriority.High) return highSeconds > 0f ? highSeconds : 1f;
            return lowSeconds > 0f ? lowSeconds : 1f;
        }

        /// <summary>Interval including the distance LOD. A negative or zero config never produces a zero interval.</summary>
        public static float EffectiveInterval(
            ObserverPriority priority,
            bool beyondLodDistance,
            float highSeconds,
            float lowSeconds)
        {
            var interval = BaseInterval(priority, highSeconds, lowSeconds);
            return beyondLodDistance ? interval * LodIntervalMultiplier : interval;
        }

        /// <summary>True when the distance is strictly beyond the LOD radius (squared input, no square root).</summary>
        public static bool IsBeyondLod(float distanceSquared, float lodDistance)
        {
            if (lodDistance <= 0f) return false;
            return distanceSquared > lodDistance * lodDistance;
        }

        /// <summary>An existing registration is always accepted; a new one needs a free slot.</summary>
        public static bool HasCapacity(bool alreadyRegistered, int used, int capacity)
        {
            if (alreadyRegistered) return true;
            if (capacity <= 0) return false;
            return used < capacity;
        }
    }
}
