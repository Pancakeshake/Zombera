// SquadTuning.cs — every serialized squad default as data, cited to the live field initialiser.
//
// The brief (54-sandbox-p2-squad-rules) asks for the actual initialisers, not PHASE2.md's numbers.
// Every value below was read from the live file at the line in `Source`. `Override` records whether a
// prefab or scene can supersede the field default, and whether an authored override was actually found:
//
//   FIXED                    a const or a hard-coded literal; nothing can override it.
//   OVERRIDE-SEARCHED        a [SerializeField]; prefabs + scenes were grepped, no authored override found.
//                            An override is still possible at runtime, so the live value may differ.
//   UNVERIFIED-OVERRIDE      a [SerializeField] with an authored override observed; the live value can differ.
//   OVERRIDE-AUTHORED-SAME   a [SerializeField] authored in a prefab at exactly the default value.
//
// The grep that produced those labels (2026-10-28, no Unity):
//   rg -n "(retreatThreatRatio|retreatDistance|woundedHpThreshold|assistRadius|followDistance|
//          followSlotSmoothing|neighborRepulsionStrength|slotSpacing|depthSpacing|adaptiveSpacingGain):"
//          A:\Zombera\Assets -g '*.prefab' -g '*.unity'
// It found only `duplicateMoveCommandSuppressionSeconds: 0.2` (GameManager prefab). A wider probe for
// `aiTickInterval:` found `0.4` at Zombie_Hazmat.prefab:665 — hence the one UNVERIFIED-OVERRIDE below.

using System.Collections.Generic;
using System.Globalization;

namespace Zombera.Sim.Squad
{
    /// <summary>One tuning value: its default, the live file:line that declares it, and override status.</summary>
    public sealed class TuningEntry
    {
        public TuningEntry(string name, string value, string source, string overrideStatus)
        {
            Name = name;
            Value = value;
            Source = source;
            Override = overrideStatus;
        }

        public string Name { get; }
        public string Value { get; }
        public string Source { get; }
        public string Override { get; }

        public override string ToString() => Name + " = " + Value + "  [" + Source + "; " + Override + "]";
    }

    /// <summary>
    ///     The typed defaults the rules use, plus <see cref="All" /> — the same values as a documented
    ///     table. Keeping both in one file stops a rule from quietly using a literal that this table
    ///     does not cite.
    /// </summary>
    public static class SquadTuning
    {
        // SquadController.cs — fields lines 29, 30, 40, 42, 48, 50.
        public const float AiTickInterval = 0.2f;
        public const float DetectionRadius = 20f;
        public const float RetreatThreatRatio = 2.5f;
        public const float RetreatDistance = 8f;
        public const float WoundedHpThreshold = 0.4f;
        public const float AssistRadius = 30f;

        // FormationController.cs — fields lines 16-22.
        public const float SlotSpacing = 1.4f;
        public const float DepthSpacing = 1.4f;
        public const float AdaptiveSpacingGain = 0.08f;
        public const float LateralBias = 1f;
        public const float DepthBias = 1f;
        public const bool ApplyToWholeSquad = true;
        public const FormationType ActiveFormation = FormationType.DefaultMovement;

        // FollowController.cs — fields lines 19-30, plus the hard-coded lateral offsets at 64-66.
        public const FollowStyle DefaultFollowStyle = FollowStyle.Loose;
        public const float FollowDistance = 2.5f;
        public const float SprintCatchUpDistance = 6f;
        public const float FollowArrivalRadius = 0.8f;
        public const float NeighborRepulsionRadius = 2.5f;
        public const float NeighborRepulsionStrength = 0.85f;
        public const float OverlapLateralWidenPerNeighbor = 0.22f;
        public const float FollowSlotSmoothing = 0.4f;
        public const float FollowSlotMemoryRadius = 3.5f;
        public const float OrderedMarchLateralOffset = 0f;
        public const float LooseLateralOffset = 0.6f;
        public const float DefaultLateralOffset = 1.2f;

        // UnitController.cs — fields lines 27, 30, 32, 33, 48, 53, 54; tolerance literal MoveCommands:103-104.
        public const float StoppingDistance = 0.15f;
        public const float GroupMoveStoppingDistance = 0.75f;
        public const float GroupMoveAcceleration = 12f;
        public const float GroupMoveSettleStallSeconds = 0.5f;
        public const float SprintSpeedMultiplier = 1.65f;
        public const float NavMeshRadius = 0.35f;
        public const float NavMeshHeight = 2f;
        public const float ArrivalToleranceFloor = 0.35f;

        // SquadManager.cs — fields lines 21, 24, 26.
        public const bool FallbackToAllMembersWhenSelectionEmpty = false;
        public const float DuplicateMoveCommandSuppressionSeconds = 0.2f;
        public const float DuplicateMoveCommandPointThreshold = 0.5f;

        // SquadMoveDeconfliction.cs — consts lines 35, 37, 39, 41; DefaultSettings lines 105-113;
        // the hard-coded average-radius seed at line 149.
        public const float GroupSpacingBaseline = 1.4f;
        public const float DeconflictionAdaptiveSpacingGain = 0.08f;
        public const float MinSeparationFloor = 1.2f;
        public const float MinSeparationMultiplier = 2.4f;
        public const int MaxDeconflictionIterations = 8;
        public const float DeconflictionStepMeters = 0.5f;
        public const bool AdaptiveSpacingEnabled = true;
        public const bool SampleSlotsOnNavMesh = true;
        public const bool LogDeconflictionDiagnostics = false;
        public const float MinSeparationRadiusSeed = 0.35f;

        public const string OverrideSearched = "OVERRIDE-SEARCHED (no authored override found)";
        public const string Fixed = "FIXED";

        private static readonly TuningEntry[] Entries =
        {
            E("aiTickInterval", AiTickInterval, "SquadController.cs:29",
                "UNVERIFIED-OVERRIDE (Zombie_Hazmat.prefab:665 authors 0.4)"),
            E("detectionRadius", DetectionRadius, "SquadController.cs:30", OverrideSearched),
            E("retreatThreatRatio", RetreatThreatRatio, "SquadController.cs:40", OverrideSearched),
            E("retreatDistance", RetreatDistance, "SquadController.cs:42", OverrideSearched),
            E("woundedHpThreshold", WoundedHpThreshold, "SquadController.cs:48", OverrideSearched),
            E("assistRadius", AssistRadius, "SquadController.cs:50", OverrideSearched),

            E("activeFormation", ActiveFormation, "FormationController.cs:16", OverrideSearched),
            E("slotSpacing", SlotSpacing, "FormationController.cs:17", OverrideSearched),
            E("depthSpacing", DepthSpacing, "FormationController.cs:18", OverrideSearched),
            E("adaptiveSpacingGain", AdaptiveSpacingGain, "FormationController.cs:19", OverrideSearched),
            E("lateralBias", LateralBias, "FormationController.cs:20", OverrideSearched),
            E("depthBias", DepthBias, "FormationController.cs:21", OverrideSearched),
            E("applyToWholeSquad", ApplyToWholeSquad, "FormationController.cs:22", OverrideSearched),

            E("followStyle", DefaultFollowStyle, "FollowController.cs:19", OverrideSearched),
            E("followDistance", FollowDistance, "FollowController.cs:20", OverrideSearched),
            E("sprintCatchUpDistance", SprintCatchUpDistance, "FollowController.cs:21", OverrideSearched),
            E("arrivalRadius", FollowArrivalRadius, "FollowController.cs:22", OverrideSearched),
            E("neighborRepulsionRadius", NeighborRepulsionRadius, "FollowController.cs:25", OverrideSearched),
            E("neighborRepulsionStrength", NeighborRepulsionStrength, "FollowController.cs:27", OverrideSearched),
            E("overlapLateralWidenPerNeighbor", OverlapLateralWidenPerNeighbor, "FollowController.cs:28",
                OverrideSearched),
            E("followSlotSmoothing", FollowSlotSmoothing, "FollowController.cs:29", OverrideSearched),
            E("followSlotMemoryRadius", FollowSlotMemoryRadius, "FollowController.cs:30", OverrideSearched),
            E("lateralOrderedMarch", OrderedMarchLateralOffset, "FollowController.cs:64", Fixed),
            E("lateralLoose", LooseLateralOffset, "FollowController.cs:65", Fixed),
            E("lateralDefault", DefaultLateralOffset, "FollowController.cs:66", Fixed),

            E("stoppingDistance", StoppingDistance, "UnitController.cs:27", OverrideSearched),
            E("groupMoveStoppingDistance", GroupMoveStoppingDistance, "UnitController.cs:30", OverrideSearched),
            E("groupMoveAcceleration", GroupMoveAcceleration, "UnitController.cs:32", OverrideSearched),
            E("groupMoveSettleStallSeconds", GroupMoveSettleStallSeconds, "UnitController.cs:33",
                OverrideSearched),
            E("sprintSpeedMultiplier", SprintSpeedMultiplier, "UnitController.cs:48", OverrideSearched),
            E("navMeshRadius", NavMeshRadius, "UnitController.cs:53", OverrideSearched),
            E("navMeshHeight", NavMeshHeight, "UnitController.cs:54", OverrideSearched),
            E("arrivalToleranceFloor", ArrivalToleranceFloor, "UnitController.MoveCommands.cs:103", Fixed),

            E("fallbackToAllMembersWhenSelectionEmpty", FallbackToAllMembersWhenSelectionEmpty,
                "SquadManager.cs:21", OverrideSearched),
            E("duplicateMoveCommandSuppressionSeconds", DuplicateMoveCommandSuppressionSeconds,
                "SquadManager.cs:24", "OVERRIDE-AUTHORED-SAME ([GameManager].prefab:8633 = 0.2)"),
            E("duplicateMoveCommandPointThreshold", DuplicateMoveCommandPointThreshold, "SquadManager.cs:26",
                OverrideSearched),

            E("groupSpacingBaseline", GroupSpacingBaseline, "SquadMoveDeconfliction.cs:35", Fixed),
            E("deconflictionAdaptiveSpacingGain", DeconflictionAdaptiveSpacingGain, "SquadMoveDeconfliction.cs:37",
                Fixed),
            E("minSeparationFloor", MinSeparationFloor, "SquadMoveDeconfliction.cs:39", Fixed),
            E("minSeparationMultiplier", MinSeparationMultiplier, "SquadMoveDeconfliction.cs:41", Fixed),
            E("maxDeconflictionIterations", MaxDeconflictionIterations, "SquadMoveDeconfliction.cs:105", Fixed),
            E("deconflictionStepMeters", DeconflictionStepMeters, "SquadMoveDeconfliction.cs:107", Fixed),
            E("adaptiveSpacingEnabled", AdaptiveSpacingEnabled, "SquadMoveDeconfliction.cs:109", Fixed),
            E("sampleSlotsOnNavMesh", SampleSlotsOnNavMesh, "SquadMoveDeconfliction.cs:111", Fixed),
            E("logDiagnostics", LogDeconflictionDiagnostics, "SquadMoveDeconfliction.cs:113", Fixed),
            E("minSeparationRadiusSeed", MinSeparationRadiusSeed, "SquadMoveDeconfliction.cs:149", Fixed)
        };

        public static IReadOnlyList<TuningEntry> All => Entries;

        private static TuningEntry E(string name, float value, string source, string overrideStatus) =>
            new(name, value.ToString("0.####", CultureInfo.InvariantCulture), source, overrideStatus);

        private static TuningEntry E(string name, int value, string source, string overrideStatus) =>
            new(name, value.ToString(CultureInfo.InvariantCulture), source, overrideStatus);

        private static TuningEntry E(string name, bool value, string source, string overrideStatus) =>
            new(name, value ? "true" : "false", source, overrideStatus);

        private static TuningEntry E(string name, FormationType value, string source, string overrideStatus) =>
            new(name, value.ToString(), source, overrideStatus);

        private static TuningEntry E(string name, FollowStyle value, string source, string overrideStatus) =>
            new(name, value.ToString(), source, overrideStatus);
    }
}
