// RebuildCatalogOnly.cs — runs the catalog builder through its own menu path, exactly as a human would, so the
// test exercises the production entry point rather than a special code path.
// Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2).

using System.Text;
using UnityEditor;

public static class RebuildCatalogOnly
{
    private const string MenuPath = "Tools/World/City/Rebuild Streamed City Catalog";

    public static object Run()
    {
        var builder = new StringBuilder();

        var executed = EditorApplication.ExecuteMenuItem(MenuPath);
        builder.AppendLine("ExecuteMenuItem('" + MenuPath + "') -> " + executed);

        var catalog = AssetDatabase.LoadAssetAtPath<Zombera.World.City.StreamedCityCatalog>(
            "Assets/Resources/World/StreamedCityCatalog.asset");

        if (catalog == null)
        {
            builder.AppendLine("catalog NOT FOUND after rebuild");
            return builder.ToString();
        }

        var wired = 0;
        for (var i = 0; i < catalog.Entries.Count; i++)
            if (catalog.Entries[i]?.proxyPrefab != null)
                wired++;

        builder.AppendLine("entries=" + catalog.Entries.Count + " wired=" + wired +
                           " unwired=" + (catalog.Entries.Count - wired));

        return builder.ToString();
    }
}
