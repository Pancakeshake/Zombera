using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.Roads;

/// <summary>
///     Proves the contract <c>CityGeneratedUndo</c> exists for: one undo record on a container removes the
///     whole subtree, and an object with no registered container still gets a record of its own.
/// </summary>
/// <remarks>
///     WHY THIS IS A TEST AND NOT A MEASUREMENT. The undo-stack overflow being fixed is a COUNT, and the
///     count cannot be read from Unity - there is no public API for "how many records are on the undo
///     stack". What is checkable is the behaviour the count reduction must not break: Ctrl+Z after a
///     content step still removes every placed object. So this creates a container plus N children through
///     the real helper (reached by reflection: it is internal to Zombera.World.City), collapses the group
///     exactly as <c>CityPipelineRunnerWindow.FinishStep</c> does, and performs the undo.
/// </remarks>
public static class VerifyCityGeneratedUndo
{
    private const BindingFlags Flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const int Children = 50;

    public static string Run()
    {
        var type = typeof(CityPrefabRoadNetworkBuilder).Assembly
            .GetType("Zombera.World.Roads.CityGeneratedUndo", true);

        var registerRoot = type.GetMethod("RegisterRoot", Flags);
        var registerChild = type.GetMethod("RegisterChild", Flags);
        var destroyGenerated = type.GetMethod("DestroyGenerated", Flags);
        var resetCounters = type.GetMethod("ResetCounters", Flags);
        var made = type.GetProperty("RecordsMade", Flags);
        var skipped = type.GetProperty("RecordsSkipped", Flags);

        if (registerRoot == null || registerChild == null || destroyGenerated == null ||
            resetCounters == null || made == null || skipped == null)
            return "FAIL: CityGeneratedUndo does not expose the expected members.";

        var sb = new StringBuilder();

        // ── A. Covered: one record on the container, none for its children ──
        Undo.IncrementCurrentGroup();
        resetCounters.Invoke(null, null);
        var root = new GameObject("[VerifyUndo] Container");
        registerRoot.Invoke(null, new object[] { root, "verify container" });

        var children = new List<GameObject>(Children);
        for (var i = 0; i < Children; i++)
        {
            var child = new GameObject("Child_" + i);
            child.transform.SetParent(root.transform, false);
            registerChild.Invoke(null, new object[] { child, "verify child" });
            children.Add(child);
        }

        var coveredRecords = (int)made.GetValue(null);
        var coveredSkipped = (int)skipped.GetValue(null);
        Undo.CollapseUndoOperations(Undo.GetCurrentGroup());
        Undo.PerformUndo();

        var rootGone = root == null;
        var allChildrenGone = true;
        for (var i = 0; i < children.Count; i++)
            if (children[i] != null)
                allChildrenGone = false;

        var coveredPass = coveredRecords == 1 && coveredSkipped == Children && rootGone && allChildrenGone;
        sb.AppendLine("A covered subtree: records=" + coveredRecords + " skipped=" + coveredSkipped +
                      " of " + Children + " children; rootUndone=" + rootGone +
                      " childrenUndone=" + allChildrenGone + " -> " + (coveredPass ? "PASS" : "FAIL"));

        // ── B. Uncovered: an object under a parent this pass did NOT register ──
        Undo.IncrementCurrentGroup();
        resetCounters.Invoke(null, null);
        var preExistingParent = new GameObject("[VerifyUndo] Pre-existing parent");
        var leaf = new GameObject("[VerifyUndo] Uncovered leaf");
        leaf.transform.SetParent(preExistingParent.transform, false);
        registerChild.Invoke(null, new object[] { leaf, "verify leaf" });

        var leafRecords = (int)made.GetValue(null);
        var leafSkipped = (int)skipped.GetValue(null);
        Undo.CollapseUndoOperations(Undo.GetCurrentGroup());
        Undo.PerformUndo();

        var leafGone = leaf == null;
        var parentKept = preExistingParent != null;
        var uncoveredPass = leafRecords == 1 && leafSkipped == 0 && leafGone && parentKept;
        sb.AppendLine("B uncovered leaf: records=" + leafRecords + " skipped=" + leafSkipped +
                      "; leafUndone=" + leafGone + " parentKept=" + parentKept +
                      " -> " + (uncoveredPass ? "PASS" : "FAIL"));
        if (preExistingParent != null)
            Object.DestroyImmediate(preExistingParent);

        // ── C. Rejected candidate inside a covered container costs nothing ──
        Undo.IncrementCurrentGroup();
        resetCounters.Invoke(null, null);
        var rejectRoot = new GameObject("[VerifyUndo] Container C");
        registerRoot.Invoke(null, new object[] { rejectRoot, "verify container C" });
        var rejected = new GameObject("[VerifyUndo] Rejected");
        rejected.transform.SetParent(rejectRoot.transform, false);
        var beforeReject = (int)made.GetValue(null);
        destroyGenerated.Invoke(null, new object[] { rejected });
        var rejectPass = rejected == null && (int)made.GetValue(null) == beforeReject;
        sb.AppendLine("C rejected candidate: recordsBefore=" + beforeReject +
                      " recordsAfter=" + (int)made.GetValue(null) + " destroyed=" + (rejected == null) +
                      " -> " + (rejectPass ? "PASS" : "FAIL"));
        if (rejectRoot != null)
            Object.DestroyImmediate(rejectRoot);
        Undo.CollapseUndoOperations(Undo.GetCurrentGroup());

        var pass = coveredPass && uncoveredPass && rejectPass;
        sb.AppendLine(pass ? "RESULT: PASS" : "RESULT: FAIL");

        Directory.CreateDirectory("artifacts/probes");
        File.WriteAllText("artifacts/probes/city-generated-undo.txt", sb.ToString());
        Debug.Log("[VerifyCityGeneratedUndo] " + sb.ToString().Replace("\r\n", " | "));
        return sb.ToString();
    }
}
