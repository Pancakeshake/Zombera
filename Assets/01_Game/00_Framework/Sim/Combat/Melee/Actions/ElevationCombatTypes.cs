// ElevationCombatTypes.cs — Stance enum and elevated rooftop/parapet/ramp platform geometry.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    public enum CombatStance
    {
        Standing = 0,
        Crouched = 1,
        Prone = 2
    }

    /// <summary>Elevated rooftop platform with a front parapet lip and optional flank access ramp.</summary>
    public readonly struct ArenaPlatform
    {
        public readonly int Id;
        public readonly float MinX;
        public readonly float MaxX;
        public readonly float MinZ;
        public readonly float MaxZ;
        public readonly float TopY;
        public readonly float ParapetHeightM;
        public readonly float ParapetEdgeZ;
        public readonly float ParapetThicknessM;
        public readonly bool HasRamp;
        public readonly float RampMinX;
        public readonly float RampMaxX;
        public readonly float RampBottomZ;
        public readonly float RampTopZ;
        public readonly float RampTopY;

        public ArenaPlatform(
            int id,
            float minX,
            float maxX,
            float minZ,
            float maxZ,
            float topY,
            float parapetHeightM,
            float parapetEdgeZ,
            float parapetThicknessM = 0.28f,
            bool hasRamp = false,
            float rampMinX = 0f,
            float rampMaxX = 0f,
            float rampBottomZ = 0f,
            float rampTopZ = 0f,
            float rampTopY = 0f)
        {
            Id = id;
            MinX = minX;
            MaxX = maxX;
            MinZ = minZ;
            MaxZ = maxZ;
            TopY = topY;
            ParapetHeightM = parapetHeightM;
            ParapetEdgeZ = parapetEdgeZ;
            ParapetThicknessM = parapetThicknessM;
            HasRamp = hasRamp;
            RampMinX = rampMinX;
            RampMaxX = rampMaxX;
            RampBottomZ = rampBottomZ;
            RampTopZ = rampTopZ;
            RampTopY = rampTopY;
        }

        public float ParapetTopY => TopY + ParapetHeightM;

        public bool ContainsDeckXZ(float x, float z)
        {
            return x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ;
        }

        public bool ContainsRampXZ(float x, float z)
        {
            if (!HasRamp) return false;
            var loZ = SimMath.Min(RampBottomZ, RampTopZ);
            var hiZ = SimMath.Max(RampBottomZ, RampTopZ);
            return x >= RampMinX && x <= RampMaxX && z >= loZ && z <= hiZ;
        }

        /// <summary>Returns surface Y along the flank access ramp, or 0 if outside the ramp footprint.</summary>
        public float SampleRampY(float x, float z)
        {
            if (!ContainsRampXZ(x, z)) return 0f;
            var span = RampTopZ - RampBottomZ;
            if (SimMath.Abs(span) < 1e-4f) return RampTopY;
            var t = SimMath.Clamp01((z - RampBottomZ) / span);
            return t * RampTopY;
        }
    }
}
