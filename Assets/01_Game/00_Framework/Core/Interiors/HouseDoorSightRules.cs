// Perception contract for one doorway, kept registry-free so it is testable without a scene: a bound door that is
// closed (or barricaded) is opaque to sight and half audible; an open door — or an unbound pooled trigger —
// transmits both. The live component feeds these flags from HouseRegistry on every read, so nothing can go stale.
// Also sizes the hover trigger so the 1.2 m x 2.1 m opening is fully covered by a sight ray.
// Value types and constants only: resolving the contract allocates nothing.

using UnityEngine;

namespace Zombera.Interiors
{
    /// <summary>One doorway's transmission values. A value type: resolving it does not touch the heap.</summary>
    public readonly struct HouseDoorSight
    {
        public HouseDoorSight(float sightTransmission01, float soundTransmission01, bool isOpen)
        {
            SightTransmission01 = sightTransmission01;
            SoundTransmission01 = soundTransmission01;
            IsOpen = isOpen;
        }

        /// <summary>Fraction of sight crossing the doorway: 0 blocks, 1 passes.</summary>
        public float SightTransmission01 { get; }

        /// <summary>Audible-radius multiplier crossing the doorway.</summary>
        public float SoundTransmission01 { get; }

        /// <summary>True when the doorway passes perception unchanged.</summary>
        public bool IsOpen { get; }
    }

    /// <summary>Pure rules for a doorway's perception values and the trigger box that carries them.</summary>
    public static class HouseDoorSightRules
    {
        /// <summary>Clear width of a Door edge (mirrors HouseProxyBlocker.DoorOpeningWidth).</summary>
        public const float OpeningWidthMeters = 1.2f;

        /// <summary>Head height of a door opening above its floor (mirrors the window head band).</summary>
        public const float HeadMeters = 2.1f;

        /// <summary>Minimum trigger thickness across the wall; the obstacle is only 0.28 m deep.</summary>
        public const float MinTriggerThicknessMeters = 0.7f;

        public const float ClosedSightTransmission01 = 0f;
        // Never attenuates sound: Stealth's sound cast ignores triggers, and a focused house's DoorController leaf
        // already muffles a closed door, so a value below 1 here would count the door twice.
        public const float ClosedSoundTransmission01 = 1f;
        public const float OpenSightTransmission01 = 1f;
        public const float OpenSoundTransmission01 = 1f;

        /// <summary>Open doorway, and the recycled/unbound trigger: never blocks.</summary>
        public static readonly HouseDoorSight Transparent =
            new(OpenSightTransmission01, OpenSoundTransmission01, true);

        /// <summary>Closed or barricaded doorway: no sight, half sound.</summary>
        public static readonly HouseDoorSight Blocked =
            new(ClosedSightTransmission01, ClosedSoundTransmission01, false);

        /// <summary>
        ///     Maps a doorway's live flags to perception values. An unbound trigger is always transparent; a
        ///     barricade outranks a stale open flag, so boards can never leak sight.
        /// </summary>
        public static HouseDoorSight Resolve(bool bound, bool open, bool barricaded)
        {
            if (!bound) return Transparent;
            if (barricaded || !open) return Blocked;
            return Transparent;
        }

        /// <summary>
        ///     Hover-trigger size that covers the whole doorway: the wide horizontal axis is at least the 1.2 m
        ///     opening, the thin axis at least 0.7 m, and the height at least 2.1 m above the floor. Wider than the
        ///     opening is harmless (hover picking and sight both still work); narrower would let a sight ray slip by.
        /// </summary>
        public static Vector3 TriggerSize(Vector3 obstacleSize)
        {
            var along = Mathf.Max(Mathf.Max(obstacleSize.x, obstacleSize.z), OpeningWidthMeters);
            var thin = Mathf.Max(Mathf.Min(obstacleSize.x, obstacleSize.z), MinTriggerThicknessMeters);
            var height = Mathf.Max(obstacleSize.y, HeadMeters);

            return obstacleSize.x >= obstacleSize.z
                ? new Vector3(along, height, thin)
                : new Vector3(thin, height, along);
        }

        /// <summary>
        ///     Local Y of the trigger centre when the obstacle root is centred on the obstacle box: keeps the
        ///     trigger's bottom on the floor when the height had to grow past the obstacle's.
        /// </summary>
        public static float TriggerCenterOffsetY(Vector3 obstacleSize) =>
            (Mathf.Max(obstacleSize.y, HeadMeters) - obstacleSize.y) * 0.5f;
    }
}
