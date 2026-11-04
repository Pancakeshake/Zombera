// L4 order seam: the one post call the order controller makes. Kept free of Zombera.Jobs so the pure
// state machine and the lab compile without the live Jobs folder; the live/Squad-Jobs side maps this
// request onto JobSpec and registers the handler (see LandscapeJobPoster).
namespace Zombera.Landscaping
{
    /// <summary>Everything §3.1 step 2 puts on one posted landscape job.</summary>
    public struct LandscapeJobPostRequest
    {
        /// <summary>Zombera.Jobs.OwnerKind.BrushOp (2). The enum itself lives in the live-only Jobs folder.</summary>
        public const byte BrushOpOwnerKind = 2;

        public string TypeId;
        public string ColumnId;
        public string SkillKey;
        public float PositionX;
        public float PositionZ;
        public float Radius;
        public float RectWidth;
        public float RectHeight;
        public float WorkAmountGameMinutes;
        public int MaxWorkers;
        public byte OwnerKind;
        public long OwnerId;
    }

    /// <summary>
    ///     Posts exactly one job and registers its handler against the returned board id. Implementations must
    ///     not leave a posted job without a handler: return false (and discard/cancel) instead.
    /// </summary>
    public interface ILandscapeJobPostPort
    {
        bool TryPost(in LandscapeJobPostRequest request, LandscapeWorkHandler handler, out long boardJobId);
    }

    /// <summary>The refusal each UI can show; None means the last validation accepted.</summary>
    public static class LandscapeOrderRefusalText
    {
        public static string Describe(LandscapeRefusal refusal)
        {
            switch (refusal)
            {
                case LandscapeRefusal.OceanRing:
                    return "Outside the buildable core: this tile is in the ocean ring.";
                case LandscapeRefusal.BrushTooSmall:
                    return "Brush is under 2 m across.";
                case LandscapeRefusal.BrushTooLarge:
                    return "Brush exceeds the 64 m hard cap or this crew's brush-side limit.";
                case LandscapeRefusal.VolumeTooLarge:
                    return "Volume exceeds this crew's per-job limit.";
                case LandscapeRefusal.AllProtected:
                    return "Every sample is protected (road, building, water or structure).";
                case LandscapeRefusal.ProtectionUnavailable:
                    return "Structure protection is not registered; player landscaping is off until " +
                           "Base Building registers its structure list.";
                case LandscapeRefusal.NoTerrain:
                    return "No terrain under the brush yet.";
                default:
                    return string.Empty;
            }
        }
    }
}
