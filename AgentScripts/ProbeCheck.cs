// ProbeCheck.cs — reflection-only check that an editor type exists in the loaded assemblies.
// Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2) so running it does not trigger a project recompile.
// Reflection is used deliberately: a direct type reference is resolved at compile time against whatever
// assembly the Roslyn host already loaded, which is exactly the staleness being investigated.

using System;
using System.Text;

public static class ProbeCheck
{
    public static object Run()
    {
        var builder = new StringBuilder();
        builder.AppendLine("isCompiling=" + UnityEditor.EditorApplication.isCompiling);
        builder.AppendLine("isUpdating=" + UnityEditor.EditorApplication.isUpdating);
        builder.AppendLine("assemblies=" + AppDomain.CurrentDomain.GetAssemblies().Length);

        var found = false;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type type = null;
            try
            {
                type = assembly.GetType("Zombera.Editor.Diagnostics.LoadTimelineProbe", false);
            }
            catch (Exception)
            {
                continue;
            }

            if (type == null)
                continue;

            found = true;
            builder.AppendLine("FOUND in '" + assembly.GetName().Name + "' isPublic=" + type.IsPublic +
                               " isAbstract=" + type.IsAbstract);

            try
            {
                var status = type.GetMethod("Status", System.Reflection.BindingFlags.Public |
                                                     System.Reflection.BindingFlags.Static);
                if (status != null)
                    builder.AppendLine("Status() = " + status.Invoke(null, null));
            }
            catch (Exception exception)
            {
                builder.AppendLine("Status() threw: " + exception.Message);
            }
        }

        if (!found)
            builder.AppendLine("TYPE NOT FOUND in any loaded assembly");

        return builder.ToString();
    }
}
