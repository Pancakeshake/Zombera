using System.Text;
using UnityEngine;

// Is the bench scene actually populated? Driveway requests come from placed buildings with
// door anchors, so if the city has no buildings then no driveways - and no aprons.
internal static class CheckCityScene
{
    public static string Run()
    {
        var sb = new StringBuilder();
        var all = Object.FindObjectsByType<Transform>(FindObjectsSortMode.None);
        sb.Append("TRANSFORMS_TOTAL=").Append(all.Length).Append('\n');

        int namedAreas = 0, lots = 0, anchors = 0, drivewaysFolder = 0;
        foreach (var t in all)
        {
            var n = t.name;
            if (n == "CityNamedAreas") namedAreas++;
            else if (n == "Lots") lots++;
            else if (n == "Driveways") drivewaysFolder++;
        }
        sb.Append("CityNamedAreas=").Append(namedAreas).Append('\n');
        sb.Append("Lots_folders=").Append(lots).Append('\n');
        sb.Append("Driveways_folders=").Append(drivewaysFolder).Append('\n');

        // Door anchors are what CollectDrivewayRequests filters on.
        foreach (var t in all)
        {
            if (t.GetComponent("LotBuildingAnchor") != null) anchors++;
        }
        sb.Append("LotBuildingAnchor_components=").Append(anchors).Append('\n');

        var builder = Object.FindFirstObjectByType<Zombera.World.Roads.CityPrefabRoadNetworkBuilder>();
        sb.Append("BUILDER=").Append(builder != null ? builder.name : "<none>").Append('\n');
        if (builder != null)
        {
            var areasRoot = builder.transform.Find("CityNamedAreas");
            sb.Append("BUILDER_HAS_NAMED_AREAS=").Append(areasRoot != null).Append('\n');
            if (areasRoot != null)
            {
                sb.Append("  named_area_children=").Append(areasRoot.childCount).Append('\n');
                var lotCount = 0;
                for (var a = 0; a < areasRoot.childCount; a++)
                {
                    var lr = areasRoot.GetChild(a).Find("Lots");
                    if (lr != null) lotCount += lr.childCount;
                }
                sb.Append("  total_lots=").Append(lotCount).Append('\n');
            }
        }
        return sb.ToString();
    }
}
