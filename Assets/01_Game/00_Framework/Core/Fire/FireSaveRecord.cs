// Scope: F0 fire core - save record shape and structure/free-standing save filter.
namespace Zombera.Fire
{
    public enum FireSaveKind
    {
        Structure,
        FreeStanding,
    }

    /// <summary>One persisted fire. StructureId is null for a free-standing fire.</summary>
    public struct FireSaveRecord
    {
        public FireSaveKind Kind;

        public string StructureId;

        public string DefKey;

        public float X;

        public float Y;

        public float Z;

        public double BurnEndGameHour;

        public float RemainingSeconds;

        public FirePhase Phase;
    }

    /// <summary>Decides which fire records survive the save filter.</summary>
    public static class FireSaveRules
    {
        public static bool ShouldSave(in FireSaveRecord record, double nowGameHour)
        {
            if (record.Kind == FireSaveKind.FreeStanding) return record.RemainingSeconds > 10f;

            if (record.Phase != FirePhase.Igniting && record.Phase != FirePhase.Burning) return false;
            if (record.BurnEndGameHour > 0.0 && record.BurnEndGameHour <= nowGameHour) return false;

            return true;
        }
    }
}
