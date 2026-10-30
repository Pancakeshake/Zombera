// All perception / stealth / thievery / takedown tuning in one plain data object (no UnityEngine, no ScriptableObject).
namespace Zombera.Perception
{
    public sealed class PerceptionTuning
    {
        // Normalised day (hour / 24) -> sun strength, linear between keys (shipped DayNightDefaultsProfile keys).
        public float[] SunCurveTimes = { 0f, 0.22f, 0.27f, 0.5f, 0.73f, 0.78f, 1f };
        public float[] SunCurveValues = { 0f, 0f, 0.30f, 1f, 0.30f, 0f, 0f };

        public float MoonlightFloor = 0.08f;
        public float IndoorAmbientFactor = 0.35f;
        public float MinLightVisibility = 0.15f;

        public float FocusedHalfAngle = 35f;
        public float PeripheralHalfAngle = 100f;
        public float PeripheralFactor = 0.35f;
        public float ProximitySenseRadius = 1.5f;
        public float ProximitySenseFactor = 0.6f;

        public float PostureFactorUpright = 1f;
        public float PostureFactorCrouching = 0.65f;
        public float PostureFactorCrawling = 0.35f;

        public float MotionStillSpeed = 0.2f;
        public float MotionWalkSpeed = 2.5f;
        public float MotionRunSpeed = 5f;
        public float MotionStillFactor = 0.55f;
        public float MotionWalkFactor = 1f;
        public float MotionRunFactor = 1.4f;

        public float StealthVisibilityAt100 = 0.4f;
        public float StealthNoiseAt100 = 0.5f;
        public float MinEffectiveVisibility = 0.02f;

        // Perception skill: level 1 = baseline detection, level 100 = this multiplier.
        public float PerceptionMultiplierAt100 = 1.75f;

        public float RiseRatePerSecond = 1.2f;
        public float DecayGraceSeconds = 2f;
        public float DecayPerSecond = 0.15f;
        public float SuspiciousThreshold = 0.30f;
        public float SearchingThreshold = 0.65f;
        public float DowngradeHysteresis = 0.10f;
        public float AlertedHoldSeconds = 8f;

        public float NoiseImpulseGain = 0.8f;
        public float NoiseOnlyCap = 0.95f;

        public float FootstepRadiusCrawl = 0.5f;
        public float FootstepRadiusCrouch = 1.5f;
        public float FootstepRadiusWalk = 4f;
        public float FootstepRadiusRun = 10f;

        public float NoiseRadiusGunshot = 60f;
        public float NoiseRadiusMelee = 6f;
        public float NoiseRadiusDoor = 6f;
        public float NoiseRadiusGlassBreak = 20f;
        public float NoiseRadiusHorn = 40f;
        public float NoiseRadiusEngine = 20f;
        public float NoiseRadiusVoice = 12f;
        public float NoiseRadiusExplosion = 80f;
        public float NoiseRadiusGeneric = 8f;

        public float WindowSightTransmission = 0.8f;
        public float WallSoundTransmission = 0.35f;
        public float ClosedDoorSoundTransmission = 0.55f;
        public float WindowSoundTransmission = 0.7f;

        // Container / burglary keep their v1 rule; pickpocket is the v2 skill contest.
        public float TheftBaseSuccessPickpocket = 0.55f;
        public float TheftBaseSuccessContainer = 0.85f;
        public float TheftBaseSuccessBurglary = 0.75f;
        public float TheftSkillBonusAt100 = 0.4f;
        public float TheftAwarenessPenalty = 0.9f;
        public float TheftDarknessBonus = 0.10f;
        public float TheftWitnessDetectScale = 1f;
        public float TheftFailDetectBonus = 0.35f;
        public float TheftNoiseRadiusPickpocket = 0.5f;
        public float TheftNoiseRadiusContainer = 3f;
        public float TheftNoiseRadiusBurglary = 6f;

        public float PickpocketBase = 0.30f;
        public float PickpocketThiefWeight = 0.50f;
        public float PickpocketPerceptionWeight = 0.50f;
        public float PickpocketDarknessWeight = 0.30f;
        public float PickpocketBehindBonus = 0.10f;
        public float PickpocketCrouchBonus = 0.05f;
        public float PickpocketBystanderBonus = 0.03f;
        public int PickpocketBystanderMax = 3;
        public float PickpocketSuspiciousPenalty = 0.30f;
        public float PickpocketSearchingPenalty = 0.60f;
        public float PickpocketFailShoutRadius = 12f;

        public float ThievingXpSuccess = 1f;
        public float ThievingXpFail = 0.25f;
        public float StealthXpPerSecondUndetected = 0.04f;

        // Takedown (assassination / knockout) skill contest.
        public float TakedownBase = 0.45f;
        public float TakedownSkillWeight = 0.55f;
        public float TakedownPerceptionWeight = 0.45f;
        public float TakedownDarknessWeight = 0.20f;
        public float TakedownSuspiciousPenalty = 0.35f;
        public float TakedownRearHalfAngle = 60f;
        public float TakedownArmedGuardPenalty = 0.20f;
        public float TakedownHeavyZombiePenalty = 0.30f;
        public float TakedownBladeBonus = 0.10f;
        public float TakedownBluntBonus = 0.05f;
        public float TakedownChokeActWindowSeconds = 2.5f;
        public float TakedownSuccessNoiseBlade = 2f;
        public float TakedownSuccessNoiseBlunt = 4f;
        public float TakedownSuccessNoiseUnarmed = 1f;
        public float TakedownFailNoise = 10f;
        public float TakedownFailShoutHuman = 12f;
        public float TakedownFailShoutZombie = 15f;
        public float TakedownXpSuccess = 2f;
        public float TakedownXpFail = 0.5f;
        public int TakedownStandingAssassinate = -15;
        public int TakedownStandingKnockout = -5;
        public float WitnessMinVisibility = 0.10f;
        public float BodySightFactor = 0.6f;

        public static PerceptionTuning CreateDefault()
        {
            return new PerceptionTuning();
        }
    }
}
