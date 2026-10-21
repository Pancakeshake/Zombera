using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;
using Zombera.World.Roads;

/// <summary>
///     Re-runs the reported step — <c>Place Buildings</c> — as a queued editor job and reports how many
///     undo records it produced, so the "Action caused undo stack overflow" flood can be checked against a
///     number instead of against error spam.
/// </summary>
/// <remarks>
///     Queued rather than run inline: the step takes ~40 s, which is past the pipeline server's 30 s
///     main-thread abandon limit for <c>run_script</c>. Idempotent: the pass clears each area's placed
///     buildings before re-placing them, so a retry cannot stack a second city.
/// </remarks>
public static class QueuePlaceBuildingsVerify
{
    private const BindingFlags Flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    public static string Run()
    {
        var queued = EditorJobQueue.TryBegin("verify place-buildings undo records", () => RunStep(false), out var error);
        return queued ? "QUEUED -> " + EditorJobQueue.StatusPath : "REFUSED: " + error;
    }

    /// <summary>
    ///     Same as <see cref="Run" />, but discards the editor's undo history first. This session's stack was
    ///     already filled to capacity by runs made BEFORE the fix, and a push that crosses the cap logs the
    ///     overflow message exactly once however small the record is - so a clean stack is the only way to
    ///     see whether the step itself still overflows.
    /// </summary>
    public static string RunClearingUndoHistory()
    {
        var queued = EditorJobQueue.TryBegin("verify place-buildings undo records (clean stack)",
            () => RunStep(true), out var error);
        return queued ? "QUEUED -> " + EditorJobQueue.StatusPath : "REFUSED: " + error;
    }

    /// <summary>
    ///     Isolates the CLEAR half: same step, clean stack, but the previous pass's buildings are removed
    ///     without an undo record (the flag the builder already uses around Reset / Clear All). If the
    ///     overflow disappears here, the remaining oversized records are the clears, not the placements.
    /// </summary>
    public static string RunSuppressingClearUndo()
    {
        var queued = EditorJobQueue.TryBegin("verify place-buildings undo records (clear unrecorded)",
            () => RunStep(true, suppressClearUndo: true), out var error);
        return queued ? "QUEUED -> " + EditorJobQueue.StatusPath : "REFUSED: " + error;
    }

    /// <summary>
    ///     The production shape of the fix: what a pipeline run does. <c>PlaceBuildingsStage</c> sets
    ///     <c>RecordGeneratedContentUndo = false</c> from the run options, and the pass then records nothing
    ///     at all - neither placements nor the clears of the previous pass's output.
    /// </summary>
    public static string RunPipelineMode()
    {
        var queued = EditorJobQueue.TryBegin("verify place-buildings undo records (pipeline mode)",
            () => RunStep(true, pipelineMode: true), out var error);
        return queued ? "QUEUED -> " + EditorJobQueue.StatusPath : "REFUSED: " + error;
    }

    /// <summary>
    ///     The second heavy pass: lot decorations create one container per lot. Verifies the same policy
    ///     holds there (this is the step behind "Place City Trees").
    /// </summary>
    public static string RunTreesPipelineMode()
    {
        var queued = EditorJobQueue.TryBegin("verify place-city-trees undo records (pipeline mode)", RunTreesStep, out var error);
        return queued ? "QUEUED -> " + EditorJobQueue.StatusPath : "REFUSED: " + error;
    }

    private static EditorJobResult RunTreesStep()
    {
        var builder = ResolveBuilder(out var builderCount);
        if (builder == null)
            return EditorJobResult.Failure("no builder found (" + builderCount + " candidate(s))");

        Undo.ClearAll();
        var previous = builder.RecordGeneratedContentUndo;
        builder.RecordGeneratedContentUndo = false;
        try
        {
            builder.PlaceTrees();
        }
        finally
        {
            builder.RecordGeneratedContentUndo = previous;
        }

        var counters = ReadCounters();
        var details = new StringBuilder();
        details.AppendLine("pass=PlaceTrees pipelineMode=true undoHistoryCleared=true");
        details.AppendLine("undoRecords(made)=" + counters.made + " skipped=" + counters.skipped +
                           " suppressed=" + counters.suppressed);
        return EditorJobResult.Success(details.ToString());
    }

    private static EditorJobResult RunStep(
        bool clearUndoHistory, bool suppressClearUndo = false, bool pipelineMode = false)
    {        var builder = ResolveBuilder(out var builderCount);
        if (builder == null)
            return EditorJobResult.Failure(
                "no CityPrefabRoadNetworkBuilder with a CityNamedAreas child in the open scenes (" +
                builderCount + " builder(s) found)");

        if (clearUndoHistory)
            Undo.ClearAll();

        var previousRecordUndo = builder.RecordGeneratedContentUndo;
        if (pipelineMode)
            builder.RecordGeneratedContentUndo = false;

        var suppressProperty = typeof(CityPrefabRoadNetworkBuilder)
            .GetProperty("SuppressEditorDestroyUndo", Flags);
        var previousSuppress = suppressProperty != null && (bool)suppressProperty.GetValue(null);
        if (suppressClearUndo && suppressProperty != null)
            suppressProperty.SetValue(null, true);

        var areasRoot = builder.transform.Find("CityNamedAreas");
        var containersBefore = CountContainers(areasRoot);
        var before = CountPlacedBuildings(areasRoot);

        try
        {
            builder.PlaceBuildingsInAreas();
        }
        finally
        {
            builder.RecordGeneratedContentUndo = previousRecordUndo;
            if (suppressProperty != null)
                suppressProperty.SetValue(null, previousSuppress);
        }

        var after = CountPlacedBuildings(areasRoot);
        var containersAfter = CountContainers(areasRoot);
        var counters = ReadCounters();

        var details = new StringBuilder();
        details.AppendLine("builder=" + builder.name);
        details.AppendLine("undoHistoryCleared=" + clearUndoHistory);
        details.AppendLine("clearUndoSuppressed=" + suppressClearUndo);
        details.AppendLine("pipelineMode(no content undo)=" + pipelineMode);
        details.AppendLine("areas=" + areasRoot.childCount);
        details.AppendLine("placedBuildings=" + before + " -> " + after);
        details.AppendLine("placedBuildingsContainers=" + containersBefore + " -> " + containersAfter);
        details.AppendLine("undoRecords(made)=" + counters.made + " skipped=" + counters.skipped +
                           " suppressed=" + counters.suppressed);
        return EditorJobResult.Success(details.ToString());
    }

    private static CityPrefabRoadNetworkBuilder ResolveBuilder(out int found)
    {
        var builders = Object.FindObjectsByType<CityPrefabRoadNetworkBuilder>(FindObjectsSortMode.None);
        found = builders.Length;
        for (var i = 0; i < builders.Length; i++)
            if (builders[i] != null && builders[i].transform.Find("CityNamedAreas") != null)
                return builders[i];

        return null;
    }

    private static int CountPlacedBuildings(Transform areasRoot)
    {
        var total = 0;
        for (var i = 0; i < areasRoot.childCount; i++)
        {
            var container = areasRoot.GetChild(i).Find("PlacedBuildings");
            if (container != null)
                total += container.childCount;
        }

        return total;
    }

    private static int CountContainers(Transform areasRoot)
    {
        var total = 0;
        for (var i = 0; i < areasRoot.childCount; i++)
            if (areasRoot.GetChild(i).Find("PlacedBuildings") != null)
                total++;

        return total;
    }

    /// <summary>Reads the helper's counters by reflection — it is internal to Zombera.World.City.</summary>
    private static (int made, int skipped, int suppressed) ReadCounters()
    {
        var type = typeof(CityPrefabRoadNetworkBuilder).Assembly
            .GetType("Zombera.World.Roads.CityGeneratedUndo", false);
        if (type == null)
            return (-1, -1, -1);

        var made = type.GetProperty("RecordsMade", Flags);
        var skipped = type.GetProperty("RecordsSkipped", Flags);
        var suppressed = type.GetProperty("RecordsSuppressed", Flags);
        if (made == null || skipped == null || suppressed == null)
            return (-1, -1, -1);

        return ((int)made.GetValue(null), (int)skipped.GetValue(null), (int)suppressed.GetValue(null));
    }
}
