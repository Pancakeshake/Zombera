using System.Collections;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Reflectively dumps the 1-bedroom building template so its room mix and sizing fields can be read
///     without knowing the template type's shape.
/// </summary>
public static class ProbeTemplateDump
{
    private const string Path =
        "Assets/02_Shared/ScriptableObjects/Buildings/Templates/Residential/Residential_1BR.asset";

    public static void Run()
    {
        var sb = new StringBuilder();
        var so = AssetDatabase.LoadAssetAtPath<ScriptableObject>(Path);
        if (so == null)
        {
            sb.AppendLine("MISSING " + Path);
        }
        else
        {
            sb.AppendLine("type = " + so.GetType().FullName);
            sb.AppendLine("name = " + so.name);
            sb.AppendLine();
            Dump(sb, so, 0, 3);
        }

        File.WriteAllText("artifacts/probe-template.txt", sb.ToString());
        Debug.Log("ProbeTemplateDump wrote artifacts/probe-template.txt");
    }

    private static void Dump(StringBuilder sb, object o, int depth, int maxDepth)
    {
        if (o == null || depth > maxDepth) return;

        var indent = new string(' ', depth * 2);
        var type = o.GetType();
        foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            var v = f.GetValue(o);
            if (v is string || v == null)
            {
                sb.AppendLine(indent + f.Name + " = " + (v ?? "null"));
                continue;
            }

            if (f.FieldType.IsEnum || f.FieldType.IsPrimitive)
            {
                sb.AppendLine(indent + f.Name + " = " + v);
                continue;
            }

            if (v is IEnumerable list)
            {
                var count = 0;
                foreach (var item in list)
                {
                    sb.AppendLine(indent + f.Name + "[" + count + "]:");
                    Dump(sb, item, depth + 2, maxDepth);
                    if (++count > 24)
                    {
                        sb.AppendLine(indent + "  ...");
                        break;
                    }
                }

                if (count == 0) sb.AppendLine(indent + f.Name + " = (empty)");
                continue;
            }

            if (f.FieldType.IsClass && f.FieldType.Namespace != null &&
                f.FieldType.Namespace.StartsWith("UnityEngine"))
            {
                sb.AppendLine(indent + f.Name + " = " + v);
                continue;
            }

            sb.AppendLine(indent + f.Name + " (" + f.FieldType.Name + "):");
            Dump(sb, v, depth + 1, maxDepth);
        }
    }
}
