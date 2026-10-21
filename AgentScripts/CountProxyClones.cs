// CountProxyClones.cs — decides proxy-vs-full by the placed object's NAME.
//
// WHY NOT COMPONENTS. StreamedCityBuildingProxySwap is only attached by WorldBuildingViewApplier, so its absence
// says nothing when buildings are placed directly by CityPrefabRoadNetworkBuilder.PlaceBuildingsInAreas. A placed
// proxy is a clone of '<Source>_<hash8>_Proxy', so its name carries '_Proxy'; a full building does not. That is
// the unambiguous test.
//
// One FindObjectsByType<Transform> pass - cheap enough for a direct call.

using System;
using System.Text;
using UnityEngine;

public static class CountProxyClones
{
    public static object Run()
    {
        var builder = new StringBuilder();

        var transforms = UnityEngine.Object.FindObjectsByType<Transform>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);

        var proxyClones = 0;
        var sample = new StringBuilder();

        for (var i = 0; i < transforms.Length; i++)
        {
            var transform = transforms[i];
            if (transform == null) continue;

            if (transform.name.IndexOf("_Proxy", StringComparison.Ordinal) < 0) continue;

            proxyClones++;

            if (proxyClones <= 8)
                sample.Append("    ").Append(transform.name).AppendLine();
        }

        builder.AppendLine("transforms in loaded scenes = " + transforms.Length);
        builder.AppendLine("objects whose name contains '_Proxy' = " + proxyClones);

        if (proxyClones > 0)
        {
            builder.AppendLine("first few:");
            builder.Append(sample.ToString());
        }
        else
        {
            builder.AppendLine("=> NO proxy clones placed: buildings are FULL prefabs");
        }

        return builder.ToString();
    }
}
