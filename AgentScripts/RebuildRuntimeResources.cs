// RebuildRuntimeResources.cs — regenerates Assets/Resources/World/StreamedCityCatalog.asset from its source
// catalogs, which is the step that was skipped after the 12-15 Oct proxy re-bakes left 26 of 52 entries with a
// null proxyPrefab. RuntimeResourcesBake.Bake() also re-runs the catalog rebuild through ExecuteMenuItem.
//
// Resolved by reflection so a namespace move cannot break this script.
// Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2).

using System;
using System.Reflection;
using System.Text;

public static class RebuildRuntimeResources
{
    public static object Run()
    {
        var builder = new StringBuilder();

        try
        {
            var type = FindType("RuntimeResourcesBake");
            if (type == null)
            {
                builder.AppendLine("RuntimeResourcesBake type NOT FOUND");
                return builder.ToString();
            }

            var method = type.GetMethod("Bake", BindingFlags.Public | BindingFlags.Static);
            if (method == null)
            {
                builder.AppendLine("Bake() NOT FOUND on " + type.FullName);
                return builder.ToString();
            }

            builder.AppendLine("invoking " + type.FullName + ".Bake()");
            var result = method.Invoke(null, null);
            builder.AppendLine("result: " + (result ?? "<null>"));
        }
        catch (Exception exception)
        {
            var inner = exception is TargetInvocationException && exception.InnerException != null
                ? exception.InnerException
                : exception;

            builder.AppendLine("EXCEPTION: " + inner.GetType().Name + ": " + inner.Message);
            builder.AppendLine(inner.StackTrace);
        }

        return builder.ToString();
    }

    private static Type FindType(string simpleName)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException partial)
            {
                types = partial.Types;
            }
            catch (Exception)
            {
                continue;
            }

            if (types == null) continue;

            for (var i = 0; i < types.Length; i++)
                if (types[i] != null && types[i].Name == simpleName)
                    return types[i];
        }

        return null;
    }
}
