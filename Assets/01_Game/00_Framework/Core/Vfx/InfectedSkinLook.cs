namespace Zombera.Vfx
{
    /// <summary>Material property names and per-twin values for the infected-skin shader.</summary>
    public static class InfectedSkinLook
    {
        public const string ShaderName = "Zombera/Zombie/InfectedSkin";
        public const string SourceShaderName = "UMA/Cutout_Diffuse_Normal_Metallic";

        public const string MaskProperty = "_InfectedMask";
        public const string SeedProperty = "_InfectedSeed";
        public const string VeinColorProperty = "_VeinColor";
        public const string VeinStrengthProperty = "_VeinStrength";
        public const string VeinScaleProperty = "_VeinScale";
        public const string BruiseColorProperty = "_BruiseColor";
        public const string BruiseStrengthProperty = "_BruiseStrength";
        public const string BruiseScaleProperty = "_BruiseScale";
        public const string WoundColorProperty = "_WoundColor";
        public const string WoundStrengthProperty = "_WoundStrength";
        public const string WoundScaleProperty = "_WoundScale";
        public const string HueJitterProperty = "_HueJitter";
        public const string WetSheenProperty = "_WetSheen";
        public const string PulseStrengthProperty = "_PulseStrength";
        public const string PulseGlobalName = "_ZomberaInfectedPulse";

        public const float VeinStrengthDefault = 0.35f;
        public const float BruiseStrengthDefault = 0.3f;
        public const float WoundStrengthDefault = 0.2f;
        public const float HueJitterDefault = 0.06f;
        public const float WetSheenDefault = 0.25f;
        public const float PulseStrengthDefault = 0f;

        /// <summary>Same seed gives the same values; no allocation and no System.Random.</summary>
        public static InfectedSkinValues For(int seed)
        {
            var vein = VeinStrengthDefault * Factor(Hash((uint)seed ^ 0x51u));
            var bruise = BruiseStrengthDefault * Factor(Hash((uint)seed ^ 0x2Bu));
            var wound = WoundStrengthDefault * Factor(Hash((uint)seed ^ 0x77u));
            return new InfectedSkinValues(seed, vein, bruise, wound);
        }

        private static uint Hash(uint value)
        {
            unchecked
            {
                value ^= value >> 16;
                value *= 0x7feb352du;
                value ^= value >> 15;
                value *= 0x846ca68bu;
                value ^= value >> 16;
                return value;
            }
        }

        private static float Factor(uint hash)
        {
            return 0.8f + (hash & 0xFFFFFFu) * (0.4f / 16777215f);
        }
    }

    /// <summary>Per-twin infected-skin material values written onto the baked twin materials.</summary>
    public readonly struct InfectedSkinValues
    {
        public readonly float Seed;
        public readonly float VeinStrength;
        public readonly float BruiseStrength;
        public readonly float WoundStrength;
        public readonly float HueJitter;
        public readonly float WetSheen;
        public readonly float PulseStrength;

        public InfectedSkinValues(int seed, float veinStrength, float bruiseStrength, float woundStrength)
        {
            Seed = seed;
            VeinStrength = veinStrength;
            BruiseStrength = bruiseStrength;
            WoundStrength = woundStrength;
            HueJitter = InfectedSkinLook.HueJitterDefault;
            WetSheen = InfectedSkinLook.WetSheenDefault;
            PulseStrength = InfectedSkinLook.PulseStrengthDefault;
        }
    }
}
