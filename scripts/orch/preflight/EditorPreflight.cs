// EditorPreflight.cs - one read-only snapshot for `orch preflight`.
// C# 9: no file-scoped namespace, no records, no IsExternalInit shim.
// Read-only: no scene open/close, no SaveAssets, no SetDirty, no Refresh,
// and no whole-world FindObjectsByType. Dirty assets use the explicit
// Resources.FindObjectsOfTypeAll walk the brief allows, with a hard budget.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class EditorPreflight
{
    private const int DirtyBudget = 300000;
    private const int DirtySampleLimit = 20;

    // The entry point. The CLI prints this return string under "result".
    public static string Run()
    {
        StringBuilder sb = new StringBuilder(4096);
        sb.Append('{');
        AppendBool(sb, "isPlaying", EditorApplication.isPlayingOrWillChangePlaymode);
        sb.Append(',');
        AppendBool(sb, "isCompiling", EditorApplication.isCompiling);
        sb.Append(',');
        AppendBool(sb, "isUpdating", EditorApplication.isUpdating);
        sb.Append(",\"activeScene\":");
        AppendActiveScene(sb);
        sb.Append(",\"scenes\":[");
        int sceneCount = SceneManager.sceneCount;
        for (int i = 0; i < sceneCount; i++)
        {
            if (i > 0) { sb.Append(','); }
            AppendScene(sb, SceneManager.GetSceneAt(i));
        }
        sb.Append("],\"tildeRoots\":[");
        AppendRootNames(sb, true);
        sb.Append("],\"hiddenRoots\":[");
        AppendRootNames(sb, false);
        sb.Append("],\"dirtyAssets\":");
        AppendDirtyAssets(sb);
        sb.Append('}');
        return sb.ToString();
    }

    private static void AppendActiveScene(StringBuilder sb)
    {
        Scene active = SceneManager.GetActiveScene();
        if (!active.IsValid())
        {
            sb.Append("null");
            return;
        }
        AppendScene(sb, active);
    }

    private static void AppendScene(StringBuilder sb, Scene scene)
    {
        sb.Append('{');
        AppendString(sb, "name", scene.name);
        sb.Append(',');
        AppendString(sb, "path", scene.path);
        sb.Append(',');
        AppendBool(sb, "isDirty", scene.isDirty);
        sb.Append(',');
        AppendBool(sb, "isLoaded", scene.isLoaded);
        sb.Append('}');
    }

    // Only loaded scenes are walked. Roots are read from the scene, never from a
    // whole-world object query, which is the operation the brief forbids.
    private static void AppendRootNames(StringBuilder sb, bool tilde)
    {
        bool first = true;
        int sceneCount = SceneManager.sceneCount;
        for (int i = 0; i < sceneCount; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded) { continue; }
            GameObject[] roots = scene.GetRootGameObjects();
            for (int r = 0; r < roots.Length; r++)
            {
                GameObject go = roots[r];
                if (go == null) { continue; }
                bool match;
                if (tilde) { match = go.name.StartsWith("~", StringComparison.Ordinal); }
                else { match = (go.hideFlags & HideFlags.HideInHierarchy) != 0; }
                if (!match) { continue; }
                if (!first) { sb.Append(','); }
                first = false;
                AppendQuoted(sb, go.name);
            }
        }
    }

    private static void AppendDirtyAssets(StringBuilder sb)
    {
        UnityEngine.Object[] all = Resources.FindObjectsOfTypeAll<UnityEngine.Object>();
        bool budgetExhausted = all.Length > DirtyBudget;
        int limit = all.Length;
        if (limit > DirtyBudget) { limit = DirtyBudget; }
        int count = 0;
        HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
        List<string> sample = new List<string>();
        for (int i = 0; i < limit; i++)
        {
            UnityEngine.Object obj = all[i];
            if (obj == null) { continue; }
            if (!EditorUtility.IsPersistent(obj)) { continue; }
            if (!EditorUtility.IsDirty(obj)) { continue; }
            count++;
            string path = AssetDatabase.GetAssetPath(obj);
            if (string.IsNullOrEmpty(path)) { path = obj.name; }
            if (path == null) { path = string.Empty; }
            if (seen.Add(path) && sample.Count < DirtySampleLimit) { sample.Add(path); }
        }
        // Stable order so two reads differ only when the set differs.
        sample.Sort(StringComparer.Ordinal);
        sb.Append("{\"count\":");
        sb.Append(count.ToString(CultureInfo.InvariantCulture));
        sb.Append(",\"sample\":[");
        for (int i = 0; i < sample.Count; i++)
        {
            if (i > 0) { sb.Append(','); }
            AppendQuoted(sb, sample[i]);
        }
        sb.Append("],\"budgetExhausted\":");
        sb.Append(budgetExhausted ? "true" : "false");
        sb.Append('}');
    }

    private static void AppendBool(StringBuilder sb, string name, bool value)
    {
        AppendName(sb, name);
        sb.Append(value ? "true" : "false");
    }

    private static void AppendString(StringBuilder sb, string name, string value)
    {
        AppendName(sb, name);
        AppendQuoted(sb, value);
    }

    private static void AppendName(StringBuilder sb, string name)
    {
        AppendQuoted(sb, name);
        sb.Append(':');
    }

    // Hand-rolled JSON: JsonUtility silently drops nested custom-class arrays, so
    // the brief forbids it here. Escaping is explicit and culture-independent.
    private static void AppendQuoted(StringBuilder sb, string value)
    {
        if (value == null) { sb.Append("null"); return; }
        sb.Append('"');
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < ' ')
                    {
                        sb.Append("\\u");
                        sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else { sb.Append(c); }
                    break;
            }
        }
        sb.Append('"');
    }
}
