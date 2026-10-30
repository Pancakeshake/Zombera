// Weapon shot/reload event payloads for CoreEventBus (Unity-facing; not part of the pure core).
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.Combat
{
    public enum WeaponKind
    {
        Pistol = 0,
        Rifle = 1,
        Shotgun = 2,
        Bow = 3
    }

    public enum WeaponReloadPhase
    {
        Started = 0,
        Completed = 1,
        Cancelled = 2
    }

    /// <summary>Published once per shot, after the round has been consumed.</summary>
    public struct WeaponFiredEvent : IGameEvent
    {
        public Unit Shooter { get; set; }
        public Vector3 MuzzlePosition { get; set; }
        public Vector3 Direction { get; set; }
        public WeaponKind Kind { get; set; }
        public bool Suppressed { get; set; }
        public int PelletCount { get; set; }
    }

    /// <summary>
    /// Published once per shot per victim: shotgun pellets that land on the same victim
    /// collapse into a single event carrying PelletCount, not one event per pellet.
    /// </summary>
    public struct WeaponHitEvent : IGameEvent
    {
        public Unit Shooter { get; set; }

        /// <summary>The victim's root object; may be null for an environment hit.</summary>
        public GameObject Victim { get; set; }

        public Vector3 Point { get; set; }
        public Vector3 Normal { get; set; }
        public WeaponKind Kind { get; set; }
        public bool HitUnit { get; set; }
        public int PelletCount { get; set; }
    }

    public struct WeaponReloadEvent : IGameEvent
    {
        public Unit Shooter { get; set; }
        public Vector3 Position { get; set; }
        public WeaponKind Kind { get; set; }
        public WeaponReloadPhase Phase { get; set; }
    }

    public struct WeaponDryFireEvent : IGameEvent
    {
        public Unit Shooter { get; set; }
        public Vector3 Position { get; set; }
        public WeaponKind Kind { get; set; }
    }
}
