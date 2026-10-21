// VerifyTestingToggle.cs — confirms the new Testing controls are compiled in and the menu path is registered,
// WITHOUT executing the menu item (executing it would queue a full rebuild + destructive trim).
// Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2).

using System;
using System.Reflection;
using System.Text;
using UnityEditor;

public static class VerifyTestingToggle
{
    public static object Run()
    {
        var builder = new StringBuilder();
        var type = FindType("CityPipelineRunnerWindow");

        if (type == null) return "CityPipelineRunnerWindow NOT FOUND";
        builder.AppendLine("type=" + type.FullName);

        ReportField(builder, type, "trimForQuickplay");
        ReportField(builder, type, "quickplayKeepRadiusMeters");
        ReportField(builder, type, "testingFoldout");

        var method = type.GetMethod("RunQuickplayTrimFromMenu",
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

        if (method == null)
        {
            builder.AppendLine("menu method: NOT FOUND");
            return builder.ToString();
        }

        var attribute = method.GetCustomAttribute<MenuItem>();
        builder.AppendLine("menu method found; MenuItem path = " +
                           (attribute != null ? "'" + attribute.menuItem + "'" : "<no MenuItem attribute>"));

        // Existence check only. ExecuteMenuItem would QUEUE a rebuild plus a destructive trim.
        builder.AppendLine("menu item registered = " + (attribute != null) + "  (not executed)");

        return builder.ToString();
    }

    private static void ReportField(StringBuilder builder, Type type, string name)
    {
        var field = type.GetField(name,
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);

        builder.AppendLine("field " + name.PadRight(28) + (field == null ? "MISSING" : "present (" + field.FieldType.Name + ")"));
    }

    private static Type FindType(string simpleName)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException partial) { types = partial.Types; }
            catch (Exception) { continue; }

            if (types == null) continue;

            for (var i = 0; i < types.Length; i++)
                if (types[i] != null && types[i].Name == simpleName)
                    return types[i];
        }

        return null;
    }
}
