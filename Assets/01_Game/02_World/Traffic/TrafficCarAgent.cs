using UnityEngine;
using Zombera.Vfx;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Runtime state for one pooled car: its pooled instance, the visual binding, the four cached wheel
    ///     contacts and the smoothed contact-plane pose. Plain C# — <see cref="TrafficSystem" /> is the only
    ///     <c>Update</c> in the system. The lane-graph state itself (kinematics, reservations) lives in the
    ///     pure <see cref="TrafficSimCar" />.
    /// </summary>
    internal sealed class TrafficCarAgent
    {
        /// <summary>Stable id shared with the simulation; list indices shift when a car returns to the pool.</summary>
        public int Id;

        public GameObject Instance;
        public TrafficCarVisual Visual;

        /// <summary>Renderers and animator cached once per pooled instance, with the gate's hide applied to them.</summary>
        public AgentVisualView View;

        /// <summary>Cached visibility of the car body and of its rider (a rider is keyed by the car id).</summary>
        public AgentVisualFlip VisualFlip;
        public AgentVisualFlip RiderFlip;

        public Vector3 Position;
        public Vector3 Tangent = Vector3.forward;

        /// <summary>Local-space wheel contacts (FL, FR, RL, RR) cached once on the pooled instance.</summary>
        public Vector3[] Contacts;

        public float WheelbaseMeters = 1f;
        public float TrackMeters = 1f;

        /// <summary>Pose the last 4-contact sample asked for; smoothed into <see cref="Grounding" />.</summary>
        public TrafficCarGrounding.Target GroundTarget;

        /// <summary>Smoothed body height and contact-plane pitch/roll applied to the transform.</summary>
        public TrafficCarGrounding.State Grounding;

        public float HeightSampleCooldown;

        /// <summary>Simulation speed copied from the last step, for the read-only snapshot.</summary>
        public float SpeedMetersPerSecond;

        /// <summary>True when the player held the car at the end of the last step (directly or via the queue).</summary>
        public bool IsBlockedByPlayer;

        /// <summary>True when a squad member or civilian held the car at the end of the last step.</summary>
        public bool IsBlockedByPerson;

        /// <summary>True while the last step had the car in a give-up U-turn.</summary>
        public bool IsUTurning;

        /// <summary>Wheel-dust emitter while this car is in the nearest moving set; default when none.</summary>
        public VfxHandle WheelDust;

        /// <summary>True only while <see cref="WheelDust" /> is a valid handle, so it is acquired and released once.</summary>
        public bool WheelDustActive;

        /// <summary>
        ///     <c>Time.time</c> before which a refused acquire is not retried. Reset on release so a car
        ///     re-entering the set tries at once.
        /// </summary>
        public float WheelDustRetryAt;

        /// <summary>True when the last wheel-dust pass selected this car (last frame's set membership).</summary>
        public bool WheelDustSelected;

        /// <summary>Bike rider binding, or null when this prefab never carries a rider.</summary>
        public TrafficRiderAttachment RiderAttachment;

        /// <summary>True while the bike is waiting for the civilian catalog to hand it a rider body.</summary>
        public bool RiderPending;
    }
}
