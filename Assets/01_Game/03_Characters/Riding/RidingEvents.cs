// Scope: horse mount event payloads consumed by Stealth perception, SFX and other hook owners.
using UnityEngine;
using Zombera.Core;

namespace Zombera.Characters.Riding
{
    /// <summary>
    ///     Published by the riding host when a unit takes the saddle. <see cref="Rider" /> null means a
    ///     riderless horse, so no report is made. <see cref="HorseKey" /> is stable for the horse's lifetime
    ///     and <see cref="Position" /> is world space.
    /// </summary>
    public struct HorseMountedEvent : IGameEvent
    {
        public Unit Rider { get; set; }
        public GameObject Horse { get; set; }
        public int HorseKey { get; set; }
        public Vector3 Position { get; set; }
    }

    /// <summary>
    ///     Published by the riding host when a unit leaves the saddle; consumed by Stealth perception and
    ///     SFX as the end of the mounted state. <see cref="Rider" /> null means a riderless horse (no report);
    ///     <see cref="HorseKey" /> is stable for the horse's lifetime and <see cref="Position" /> is world space.
    /// </summary>
    public struct HorseDismountedEvent : IGameEvent
    {
        public Unit Rider { get; set; }
        public GameObject Horse { get; set; }
        public int HorseKey { get; set; }
        public Vector3 Position { get; set; }
    }

    /// <summary>
    ///     Published once when a horse reaches zero health. <see cref="Rider" /> is the unit that was seated
    ///     when it died, or null for a riderless horse; the horse stays dead and unavailable afterwards.
    /// </summary>
    public struct HorseKilledEvent : IGameEvent
    {
        public Unit Rider { get; set; }
        public GameObject Horse { get; set; }
        public int HorseKey { get; set; }
        public Vector3 Position { get; set; }
    }
}
