using UnityEngine;

namespace Zombera.World.Roads
{
    public sealed partial class RoadNetworkSettings
    {
        [Header("City grading")]
        public bool enablePartialCityGrading = true;

        // WB-FIX 17 (B2): the in-town street grade cap. Off by default would keep the rigid grid;
        // the design answer (2026-11-16) requires streets to follow the slope within this limit.
        [Header("Street grade cap (WB-FIX 17)")]
        [Tooltip("Enforce the in-town local/arterial grade cap. Separate from enableTerrainFollowingStreets.")]
        public bool enableStreetGradeCap = true;
        [Tooltip("WB-FIX 17: design grade the street profile tries to hold, in percent.")]
        [Range(1f, 60f)] public float streetMaxGradePercent = 8f;
        [Tooltip("WB-FIX 17: absolute street grade; an over-cap segment is switchbacked or dropped.")]
        [Range(1f, 60f)] public float streetHardGradePercent = 15f;
        [Tooltip("WB-FIX 17: most the capped street bed may cut below natural ground, in metres.")]
        [Range(0f, 30f)] public float streetMaxCutMeters = 2f;
        [Tooltip("WB-FIX 17: most the capped street bed may fill above natural ground, in metres.")]
        [Range(0f, 20f)] public float streetMaxFillMeters = 0.8f;

        public float StreetMaxGradeDegrees =>
            Mathf.Atan(StreetMaxGradePercent * 0.01f) * Mathf.Rad2Deg;

        public float StreetHardGradeDegrees =>
            Mathf.Atan(StreetHardGradePercent * 0.01f) * Mathf.Rad2Deg;

        /// <summary>One grade source for the city ground model and the hillside benches.</summary>
        public float StreetHardGradeFraction => StreetHardGradePercent * 0.01f;

        // An asset saved before these fields existed deserializes them as zero; the shipped
        // default is the B2 cap, so a zero pair means "not authored yet", not "switched off".
        public bool StreetCapOn =>
            enableStreetGradeCap || (streetMaxGradePercent <= 0f && streetHardGradePercent <= 0f);

        public float StreetMaxGradePercent => streetMaxGradePercent > 0f ? streetMaxGradePercent : 8f;

        public float StreetHardGradePercent =>
            streetHardGradePercent > 0f
                ? Mathf.Max(streetHardGradePercent, StreetMaxGradePercent)
                : 15f;

        public float StreetMaxCutMeters => streetMaxCutMeters > 0f ? streetMaxCutMeters : 2f;
        public float StreetMaxFillMeters => streetMaxFillMeters > 0f ? streetMaxFillMeters : 0.8f;
    }
}
