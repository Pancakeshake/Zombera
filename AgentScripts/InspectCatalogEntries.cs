// InspectCatalogEntries.cs — enumerates the authoritative catalog through Unity, so entry state is read from the
// loaded object instead of inferred from YAML with a regex that can match across entry boundaries.
// Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2).

using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.City;

public static class InspectCatalogEntries
{
    private const string CatalogPath = "Assets/Resources/World/StreamedCityCatalog.asset";

    public static object Run()
    {
        var builder = new StringBuilder();

        var catalog = AssetDatabase.LoadAssetAtPath<StreamedCityCatalog>(CatalogPath);
        if (catalog == null)
            return "catalog not found at " + CatalogPath;

        builder.AppendLine("catalog: " + CatalogPath);
        builder.AppendLine("entries=" + catalog.Entries.Count +
                           "  HasValidEntries=" + catalog.HasValidEntries);
        builder.AppendLine();

        var unwired = 0;
        var missingPrefab = 0;

        for (var i = 0; i < catalog.Entries.Count; i++)
        {
            var entry = catalog.Entries[i];
            if (entry == null)
            {
                builder.AppendLine("[" + i + "] NULL ENTRY");
                continue;
            }

            var prefabPath = entry.prefab != null ? AssetDatabase.GetAssetPath(entry.prefab) : null;
            var proxyPath = entry.proxyPrefab != null ? AssetDatabase.GetAssetPath(entry.proxyPrefab) : null;

            if (entry.prefab == null) missingPrefab++;
            if (entry.proxyPrefab == null) unwired++;

            // Only the interesting ones in detail; the rest get one compact line.
            builder.Append("[" + i.ToString("00") + "] id='").Append(entry.id).Append('\'');

            if (entry.prefab == null)
            {
                builder.AppendLine("   PREFAB MISSING");
                continue;
            }

            builder.Append("  prefab=").Append(prefabPath);

            if (entry.proxyPrefab == null)
                builder.AppendLine("\n      >> NO PROXY  (places as FULL building)");
            else
                builder.AppendLine("\n      proxy=").Append(proxyPath);
        }

        builder.AppendLine();
        builder.AppendLine("summary: unwired=" + unwired + "  missingPrefab=" + missingPrefab +
                           "  of " + catalog.Entries.Count);

        return builder.ToString();
    }
}
