// Scope: vehicle host event payloads consumed by Stealth perception (Wanted), SFX and other hook owners.

#region

using UnityEngine;
using Zombera.Core;

#endregion

namespace Zombera.Characters.Vehicles
{
    /// <summary>How the driver got into the vehicle; drives the VehicleTheft severity Stealth reports.</summary>
    public enum VehicleEntryKind
    {
        Owned = 0,
        Hotwire = 1,
        Carjack = 2
    }

    /// <summary>
    ///     Published by the vehicle host when a unit takes the driver seat; consumed by Stealth perception,
    ///     which reports the theft to Wanted. <see cref="Driver" /> null means driverless, so no theft is
    ///     reported. <see cref="VehicleKey" /> is stable for the vehicle's lifetime and
    ///     <see cref="Position" /> is world space. <see cref="PreviousOccupant" /> is null in v1 (traffic cars
    ///     have no driver person). <see cref="IsPoliceVehicle" /> is true for VehicleKind Police/ArmedResponse.
    /// </summary>
    public struct VehicleEnteredEvent : IGameEvent
    {
        public Unit Driver { get; set; }
        public GameObject Vehicle { get; set; }
        public int VehicleKey { get; set; }
        public VehicleEntryKind EntryKind { get; set; }
        public Vector3 Position { get; set; }
        public Unit PreviousOccupant { get; set; }
        public bool IsPoliceVehicle { get; set; }
    }

    /// <summary>
    ///     Published by the vehicle host when the driver leaves the seat; consumed by Stealth perception and
    ///     SFX as the end of the driven state. <see cref="Driver" /> null means driverless (no report);
    ///     <see cref="VehicleKey" /> is stable for the vehicle's lifetime and <see cref="Position" /> is world space.
    /// </summary>
    public struct VehicleExitedEvent : IGameEvent
    {
        public Unit Driver { get; set; }
        public GameObject Vehicle { get; set; }
        public int VehicleKey { get; set; }
        public Vector3 Position { get; set; }
    }

    /// <summary>
    ///     Published by the vehicle host for each unit hit by a moving vehicle; consumed by Stealth perception,
    ///     which reports Assault/Murder to Wanted and dedupes against its own death report.
    ///     <see cref="Driver" /> null means driverless (no report); <see cref="VehicleKey" /> is stable for the
    ///     vehicle's lifetime; <see cref="Point" /> is world space.
    /// </summary>
    public struct VehicleHitEvent : IGameEvent
    {
        public Unit Driver { get; set; }
        public Unit Victim { get; set; }
        public int VehicleKey { get; set; }
        public Vector3 Point { get; set; }
        public float ImpactSpeed { get; set; }
        public bool Killed { get; set; }

        /// <summary>True for a street civilian, which has no <see cref="Unit" />; <see cref="Victim" /> is null.</summary>
        public bool IsCivilian { get; set; }

        /// <summary>Simulation id of the civilian hit, or -1 for a unit victim.</summary>
        public int CivilianId { get; set; }
    }

    /// <summary>
    ///     Published by the vehicle host when a hotwire rolls a car alarm; consumed by Stealth perception (as a
    ///     Horn noise) and SFX. <see cref="VehicleKey" /> is stable for the vehicle's lifetime and
    ///     <see cref="Position" /> is world space.
    /// </summary>
    public struct VehicleAlarmEvent : IGameEvent
    {
        public GameObject Vehicle { get; set; }
        public int VehicleKey { get; set; }
        public Vector3 Position { get; set; }
    }
}
