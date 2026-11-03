// Riding-skill effect bundle: every value lerped on the shared front-loaded skill curve.
using Zombera.Characters;

namespace Zombera.Riding
{
    /// <summary>Immutable rates, chances and multipliers produced by a Riding level; no allocation to read.</summary>
    public readonly struct RidingSkillEffects
    {
        private readonly float _gallopTopSpeed;
        private readonly float _staminaDrainMultiplier;
        private readonly float _gallopTurnRateDegrees;
        private readonly float _mountSeconds;
        private readonly float _thrownChanceAtGallop;
        private readonly float _gunSpreadMultiplierAtGallop;
        private readonly float _bowHitMultiplierAtGallop;
        private readonly float _lanceDamageMultiplier;

        private RidingSkillEffects(
            float gallopTopSpeed,
            float staminaDrainMultiplier,
            float gallopTurnRateDegrees,
            float mountSeconds,
            float thrownChanceAtGallop,
            float gunSpreadMultiplierAtGallop,
            float bowHitMultiplierAtGallop,
            float lanceDamageMultiplier)
        {
            _gallopTopSpeed = gallopTopSpeed;
            _staminaDrainMultiplier = staminaDrainMultiplier;
            _gallopTurnRateDegrees = gallopTurnRateDegrees;
            _mountSeconds = mountSeconds;
            _thrownChanceAtGallop = thrownChanceAtGallop;
            _gunSpreadMultiplierAtGallop = gunSpreadMultiplierAtGallop;
            _bowHitMultiplierAtGallop = bowHitMultiplierAtGallop;
            _lanceDamageMultiplier = lanceDamageMultiplier;
        }

        public float GallopTopSpeed => _gallopTopSpeed;

        public float StaminaDrainMultiplier => _staminaDrainMultiplier;

        public float GallopTurnRateDegrees => _gallopTurnRateDegrees;

        public float MountSeconds => _mountSeconds;

        public float ThrownChanceAtGallop => _thrownChanceAtGallop;

        public float GunSpreadMultiplierAtGallop => _gunSpreadMultiplierAtGallop;

        public float BowHitMultiplierAtGallop => _bowHitMultiplierAtGallop;

        public float LanceDamageMultiplier => _lanceDamageMultiplier;

        /// <summary>The same effects with only the gallop top speed scaled, for a horse whose gallop clip is slower.</summary>
        public RidingSkillEffects WithGallopSpeedScale(float scale)
        {
            return new RidingSkillEffects(
                _gallopTopSpeed * scale,
                _staminaDrainMultiplier,
                _gallopTurnRateDegrees,
                _mountSeconds,
                _thrownChanceAtGallop,
                _gunSpreadMultiplierAtGallop,
                _bowHitMultiplierAtGallop,
                _lanceDamageMultiplier);
        }

        /// <summary>Effects for a Riding level on the shared eased curve; clamped by the curve itself.</summary>
        public static RidingSkillEffects ForLevel(int level)
        {
            var eased = SkillProgressionCurve.Eased(level);
            return new RidingSkillEffects(
                Lerp(10.5f, 13.5f, eased),
                Lerp(1f, 0.6f, eased),
                Lerp(70f, 120f, eased),
                Lerp(1.2f, 0.5f, eased),
                Lerp(0.40f, 0.05f, eased),
                Lerp(3.2f, 1.6f, eased),
                Lerp(0.55f, 0.90f, eased),
                Lerp(1f, 1.25f, eased));
        }

        private static float Lerp(float from, float to, float t)
        {
            return from + ((to - from) * t);
        }
    }
}
