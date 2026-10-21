// VerifyRescanFix.cs — confirms WorldManager reloaded with the bounded-rescan members.
// Reflection rather than a direct reference, so this proves what is LOADED, not what compiles.
// Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2).

using System;
using System.Reflection;
using System.Text;

public static class VerifyRescanFix
{
    public static object Run()
    {
        var builder = new StringBuilder();
        var type = FindType("WorldManager");

        if (type == null)
            return "WorldManager type NOT FOUND";

        builder.AppendLine("type=" + type.FullName + " assembly=" + type.Assembly.GetName().Name);

        Report(builder, type, "_referenceResolveAttempts", MemberTypes.Field);
        Report(builder, type, "_loggedUnresolvedRuntimeReferences", MemberTypes.Field);
        Report(builder, type, "MaxReferenceResolveAttempts", MemberTypes.Field);
        Report(builder, type, "DescribeMissingRuntimeReferences", MemberTypes.Method);
        Report(builder, type, "LogUnresolvedRuntimeReferencesOnce", MemberTypes.Method);

        return builder.ToString();
    }

    private static void Report(StringBuilder builder, Type type, string name, MemberTypes kind)
    {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static |
                                   BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        MemberInfo[] found = kind == MemberTypes.Field
            ? type.GetFields(Flags)
            : (MemberInfo[])type.GetMethods(Flags);

        var present = false;
        foreach (var member in found)
        {
            if (member.Name != name)
                continue;

            present = true;
            break;
        }

        builder.AppendLine((present ? "  OK   " : "  MISS ") + kind + " " + name);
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

            if (types == null)
                continue;

            for (var i = 0; i < types.Length; i++)
                if (types[i] != null && types[i].Name == simpleName)
                    return types[i];
        }

        return null;
    }
}
