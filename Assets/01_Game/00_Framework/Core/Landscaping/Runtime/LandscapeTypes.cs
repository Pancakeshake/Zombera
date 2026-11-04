// Small runtime value types shared by the order validator, the job and the work
// handler. Public fields are deliberate: LandscapeJobState is serialized by
// Unity's JsonUtility, which only sees public fields.
using System;

namespace Zombera.Landscaping
{
    public enum LandscapeTileContentState
    {
        NoRecord,
        PendingReapply,
        Applied,
        FingerprintMismatch,
    }

    public enum LandscapeWorkStep
    {
        Continue,
        Retarget,
        BlockedNeedsDirt,
        BlockedNeedsBreakTool,
        Completed,
    }

    public enum LandscapeRefusal
    {
        None,
        OceanRing,
        BrushTooSmall,
        BrushTooLarge,
        VolumeTooLarge,
        AllProtected,
        ProtectionUnavailable,
        NoTerrain,
    }

    /// <summary>Per-job limits fixed at post time from the best crew's eased skill.</summary>
    [Serializable]
    public struct LandscapeLimits
    {
        public float MaxDepth;
        public float MaxHeight;
        public float MaxVolume;
        public float MaxBrushSide;
        public float Eased01;

        public static LandscapeLimits FromEased(float eased01)
        {
            float eased = eased01 < 0f ? 0f : (eased01 > 1f ? 1f : eased01);
            return new LandscapeLimits
            {
                MaxDepth = LandscapingSkill.MaxDepth(eased),
                MaxHeight = LandscapingSkill.MaxHeight(eased),
                MaxVolume = LandscapingSkill.MaxVolume(eased),
                MaxBrushSide = LandscapingSkill.MaxBrushSide(eased),
                Eased01 = eased,
            };
        }

        public ConstraintLimits ToConstraintLimits()
        {
            return new ConstraintLimits(MaxDepth, MaxHeight, LandscapeConstants.MaxSlopeDegrees, 2);
        }
    }

    /// <summary>Outcome of order validation; Brush is the lattice-snapped brush.</summary>
    public readonly struct LandscapeValidation
    {
        public readonly bool Accepted;
        public readonly LandscapeRefusal Refusal;
        public readonly BrushShape Brush;
        public readonly float VolumeM3;
        public readonly LandscapeLimits Limits;

        public LandscapeValidation(bool accepted, LandscapeRefusal refusal, BrushShape brush,
                                   float volumeM3, in LandscapeLimits limits)
        {
            Accepted = accepted;
            Refusal = refusal;
            Brush = brush;
            VolumeM3 = volumeM3;
            Limits = limits;
        }

        public static LandscapeValidation Refuse(LandscapeRefusal refusal, BrushShape brush,
                                                 in LandscapeLimits limits)
        {
            return new LandscapeValidation(false, refusal, brush, 0f, limits);
        }
    }

    /// <summary>An unposted landscaping order: brush + op + site tile.</summary>
    public sealed class LandscapeOrder
    {
        public int TileX;
        public int TileZ;
        public LandscapeOp Op;
        public BrushShape Brush;
        public OpParams Params;
        public bool Stone;
        public SurfaceFamily Family;
        public float DistanceToWater;

        public LandscapeOrder(int tileX, int tileZ, LandscapeOp op, BrushShape brush,
                              OpParams parameters, bool stone = false,
                              SurfaceFamily family = SurfaceFamily.Soil,
                              float distanceToWater = 1000f)
        {
            TileX = tileX;
            TileZ = tileZ;
            Op = op;
            Brush = brush;
            Params = parameters;
            Stone = stone;
            Family = family;
            DistanceToWater = distanceToWater;
        }
    }
}
