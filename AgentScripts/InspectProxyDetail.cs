// InspectProxyDetail.cs — exact-name proxy matching plus collider type reporting for the new buildings.
//
// TWO QUESTIONS THIS ANSWERS:
//  1. Which proxy belongs to which building, by the SAME parse the catalog builder uses
//     ('<Source>_<hash8>_Proxy'), not by prefix. Prefix matching hands 'Residential_1_Bedroom_5x3'
//     the proxy for 'Residential_1_Bedroom_5x3_2', which is the ambiguity the catalog fix exists to avoid.
//  2. What the shell blocker collider actually is. The proxy is documented to carry ONE box covering the shell;
//     if it is not a BoxCollider that is worth knowing before a navmesh bake relies on it.
//
// Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2).

using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static class InspectProxyDetail
{
    private static readonly string[] BuildingNames =
    {
        "Residential_1_Bedroom_4x3",
        "Residential_1_Bedroom_5x3",
        "Residential_1_Bedroom_4x4",
        "Residential_1_Bedroom_4x6",
        "Residential_1_Bedroom_5x3_2"
    };

    public static object Run()
    {
        var builder = new StringBuilder();
        var proxyBySource = CollectProxiesBySourceName();

        builder.AppendLine("proxies on disk=" + proxyBySource.Count);

        var claimed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < BuildingNames.Length; i++)
        {
            var buildingName = BuildingNames[i];
            builder.AppendLine("--------------------------------------------------");
            builder.AppendLine(buildingName);

            if (!proxyBySource.TryGetValue(buildingName, out var proxyPath) || proxyPath == null)
            {
                builder.AppendLine("  NO PROXY with an exact source-name match");
                continue;
            }

            if (claimed.TryGetValue(proxyPath, out var other))
                builder.AppendLine("  !! SHARED with " + other);
            else
                claimed[proxyPath] = buildingName;

            builder.AppendLine("  proxy: " + System.IO.Path.GetFileName(proxyPath));

            var proxy = AssetDatabase.LoadAssetAtPath<GameObject>(proxyPath);
            if (proxy == null) continue;

            AppendColliderDetail(builder, proxy);

            var blocker = proxy.transform.Find("ProxyShellBlocker");
            if (blocker == null)
            {
                builder.AppendLine("  ProxyShellBlocker child: ABSENT");
            }
            else
            {
                builder.AppendLine("  ProxyShellBlocker child present: " +
                                   DescribeColliders(blocker.GetComponentsInChildren<Collider>(true)));
            }
        }

        return builder.ToString();
    }

    private static void AppendColliderDetail(StringBuilder builder, GameObject proxy)
    {
        var colliders = proxy.GetComponentsInChildren<Collider>(true);
        builder.AppendLine("  colliders on proxy=" + colliders.Length + " -> " + DescribeColliders(colliders));
    }

    private static string DescribeColliders(Collider[] colliders)
    {
        if (colliders == null || colliders.Length == 0)
            return "(none)";

        var builder = new StringBuilder(96);
        for (var i = 0; i < colliders.Length; i++)
        {
            var collider = colliders[i];
            if (i > 0) builder.Append("; ");
            if (collider == null) { builder.Append("<null>"); continue; }

            builder.Append(collider.GetType().Name).Append(" on '").Append(collider.gameObject.name).Append('\'');

            if (collider is MeshCollider meshCollider)
                builder.Append(meshCollider.sharedMesh != null
                    ? " (mesh verts=" + meshCollider.sharedMesh.vertexCount + ", convex=" + meshCollider.convex + ")"
                    : " (NO MESH)");
            else if (collider is BoxCollider box)
                builder.Append(" size=" + box.size.ToString("F2"));
        }

        return builder.ToString();
    }

    /// <summary>Proxy paths keyed by the source building name parsed out of the file name.</summary>
    private static Dictionary<string, string> CollectProxiesBySourceName()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/02_Shared/Proxies/Buildings_Complete" });

        for (var i = 0; i < guids.Length; i++)
        {
            var path = AssetDatabase.GUIDToAssetPath(guids[i]);
            if (string.IsNullOrWhiteSpace(path)) continue;

            var name = System.IO.Path.GetFileNameWithoutExtension(path);
            if (!TryParseProxySourceName(name, out var sourceName)) continue;

            if (!result.ContainsKey(sourceName))
                result[sourceName] = path;
        }

        return result;
    }

    /// <summary>Same parse the catalog builder uses: strip '_Proxy', then the 8-char content hash.</summary>
    private static bool TryParseProxySourceName(string proxyName, out string sourceName)
    {
        sourceName = null;
        const string Suffix = "_Proxy";

        if (string.IsNullOrEmpty(proxyName) ||
            !proxyName.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase))
            return false;

        var withoutSuffix = proxyName.Substring(0, proxyName.Length - Suffix.Length);
        var lastSeparator = withoutSuffix.LastIndexOf('_');
        if (lastSeparator <= 0) return false;

        var hash = withoutSuffix.Substring(lastSeparator + 1);
        if (hash.Length != 8) return false;

        for (var i = 0; i < hash.Length; i++)
        {
            var c = char.ToLowerInvariant(hash[i]);
            if ((c < '0' || c > '9') && (c < 'a' || c > 'f')) return false;
        }

        sourceName = withoutSuffix.Substring(0, lastSeparator);
        return sourceName.Length > 0;
    }
}
