// Plans one shot's pellet directions through the existing pure accuracy/pattern model.
using System;
using Zombera.Core;

namespace Zombera.Combat.Firearms
{
    /// <summary>
    /// Everything one shot needs to resolve spread. <see cref="Profile"/> and <see cref="Tuning"/>
    /// are required; either one null makes <see cref="FirearmShotPlanner.Plan"/> return 0.
    /// </summary>
    public struct FirearmShotPlannerInputs
    {
        /// <summary>Weapon accuracy profile; required.</summary>
        public FirearmAccuracyProfile Profile;

        /// <summary>Global accuracy tuning; required.</summary>
        public FirearmAccuracyTuning Tuning;

        /// <summary>Shooting skill already passed through the eased skill curve, 0..1.</summary>
        public float Skill01;

        /// <summary>Perception 0..1; reduces the cone by the tuning's maximum perception reduction.</summary>
        public float Perception01;

        /// <summary>Weapon asset spread angle in degrees.</summary>
        public float BaseSpreadDegrees;

        /// <summary>Movement speed as a fraction of the weapon's move speed, 0..1.</summary>
        public float MoveSpeedRatio;

        /// <summary>Remaining stamina 0..1; low stamina inflates the cone.</summary>
        public float StaminaRatio;

        /// <summary>Extra recoil bloom in degrees added after all multipliers.</summary>
        public float BloomDegrees;

        /// <summary>Whether the shooter is sprinting.</summary>
        public bool IsSprinting;

        /// <summary>Whether the shooter is aiming down sights.</summary>
        public bool IsAiming;

        /// <summary>
        /// Whether there is a target to cap the hit chance against. False skips the flinch roll
        /// and the hit-chance cap, so the centre is drawn from the plain aim cone.
        /// </summary>
        public bool HasTarget;

        /// <summary>Shooter stance for the accuracy multiplier.</summary>
        public FirearmStance Stance;

        /// <summary>Distance to the target in metres; used by the hit-chance-capped centre and flinch.</summary>
        public float TargetDistance;

        /// <summary>Target capsule radius in metres.</summary>
        public float TargetRadius;

        /// <summary>Target capsule height in metres.</summary>
        public float TargetHeight;

        /// <summary>Requested pellets; values &lt;= 0 mean one, clamped to the direction buffer.</summary>
        public int PelletCount;
    }

    /// <summary>
    /// Pure shot planner shared by the runtime and the offline curve model. It delegates every
    /// formula to <see cref="FirearmAccuracyModel"/> and <see cref="ShotPattern"/> and consumes
    /// randomness in exactly the order the offline model does.
    /// </summary>
    public static class FirearmShotPlanner
    {
        /// <summary>Hard upper bound for pellets planned in one shot.</summary>
        public const int MaxPellets = 32;

        /// <summary>
        /// Writes unit pellet directions into <paramref name="directions"/> in the aim-local frame
        /// (local +Z is the aim axis), in the same order the offline model consumes randomness.
        /// Returns the number of pellets written (0 when a required input is null or the buffer
        /// cannot hold a pellet).
        /// </summary>
        public static int Plan(
            in FirearmShotPlannerInputs inputs,
            IRandomSource random,
            Float3[] directions,
            out float coneHalfAngleDegrees)
        {
            coneHalfAngleDegrees = 0f;
            if (inputs.Profile == null || inputs.Tuning == null)
            {
                return 0;
            }

            if (random == null)
            {
                throw new ArgumentNullException(nameof(random));
            }

            if (directions == null)
            {
                throw new ArgumentNullException(nameof(directions));
            }

            var accuracyInputs = new FirearmAccuracyInputs(
                inputs.Skill01,
                inputs.Perception01,
                inputs.BaseSpreadDegrees,
                inputs.MoveSpeedRatio,
                inputs.IsSprinting,
                inputs.Stance,
                inputs.StaminaRatio,
                inputs.IsAiming,
                inputs.BloomDegrees);

            var cone = FirearmAccuracyModel.ComputeConeHalfAngleDegrees(accuracyInputs, inputs.Profile, inputs.Tuning);
            coneHalfAngleDegrees = cone;

            var pellets = ResolvePelletCount(inputs.PelletCount, directions.Length);
            if (pellets == 0)
            {
                return 0;
            }

            var pattern = inputs.Profile.PelletPatternDegreesAt(inputs.Skill01);
            var centre = SampleCentre(inputs, random, cone, pattern);
            for (var i = 0; i < pellets; i++)
            {
                directions[i] = ShotPattern.SamplePellet(random, centre, pattern);
            }

            return pellets;
        }

        private static ConeDirection SampleCentre(
            in FirearmShotPlannerInputs inputs,
            IRandomSource random,
            float coneHalfAngleDegrees,
            float pelletPatternHalfAngleDegrees)
        {
            if (!inputs.HasTarget)
            {
                return ShotPattern.SampleCentre(random, coneHalfAngleDegrees);
            }

            return ShotPattern.SampleShotCentre(
                random,
                inputs.Profile.MaxHitChance01,
                coneHalfAngleDegrees,
                inputs.TargetDistance,
                inputs.TargetRadius,
                inputs.TargetHeight,
                pelletPatternHalfAngleDegrees).Direction;
        }

        private static int ResolvePelletCount(int requested, int capacity)
        {
            if (capacity <= 0)
            {
                return 0;
            }

            var pellets = requested <= 0 ? 1 : requested;
            var limit = capacity < MaxPellets ? capacity : MaxPellets;
            return pellets > limit ? limit : pellets;
        }
    }
}
