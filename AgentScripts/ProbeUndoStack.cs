using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Read-only probe: what does UnityEditor.Undo expose about the stack's size, and how loaded is the
///     current session's undo stack? Answers "did the overflow message come from this step, or from a stack
///     a previous run had already filled?" without touching anything.
/// </summary>
public static class ProbeUndoStack
{
    private const BindingFlags All = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    public static string Run()
    {
        var sb = new StringBuilder();
        var type = typeof(Undo);

        sb.AppendLine("currentGroup=" + Undo.GetCurrentGroup());
        sb.AppendLine("groupName=" + Undo.GetCurrentGroupName());

        sb.AppendLine("--- Undo members mentioning size/count/record/byte/memory ---");
        foreach (var m in type.GetMethods(All))
        {
            var n = m.Name;
            if (n.Contains("Size") || n.Contains("Count") || n.Contains("Record") ||
                n.Contains("Byte") || n.Contains("Memory") || n.Contains("Limit") || n.Contains("Capacity"))
                sb.AppendLine("  method " + n + "(" + m.ReturnType.Name + ")");
        }

        foreach (var p in type.GetProperties(All))
        {
            var n = p.Name;
            if (n.Contains("Size") || n.Contains("Count") || n.Contains("Record") ||
                n.Contains("Byte") || n.Contains("Memory") || n.Contains("Limit"))
                sb.AppendLine("  prop " + n + " : " + p.PropertyType.Name);
        }

        // Any internal undo-window / undo-history type that can report the stack's weight.
        foreach (var t in type.Assembly.GetTypes())
        {
            if (!t.IsClass || t.Namespace == null || !t.Namespace.StartsWith("UnityEditor"))
                continue;
            if (!t.Name.Contains("Undo"))
                continue;

            foreach (var m in t.GetMethods(All))
                if (m.Name.Contains("Size") || m.Name.Contains("Bytes") || m.Name.Contains("Count"))
                    sb.AppendLine("  " + t.FullName + "." + m.Name + " -> " + m.ReturnType.Name);

            foreach (var p in t.GetProperties(All))
                if (p.Name.Contains("Size") || p.Name.Contains("Bytes") || p.Name.Contains("Count"))
                    sb.AppendLine("  " + t.FullName + "." + p.Name + " -> " + p.PropertyType.Name);
        }

        Debug.Log("[ProbeUndoStack]\n" + sb);
        return sb.ToString();
    }
}
