using System.Text;
using UnityEngine;

/// <summary>Counts the generated parked cars and classifies them by LOD structure.</summary>
public static class CountParkedCars
{
    /// <summary>
    ///     The placer renames every instance to "ParkedCar_D{area}_{lot}", so the name says nothing about
    ///     which prefab it came from. The LOD TIER COUNT is what distinguishes them: the five generated
    ///     vehicles carry a 3-level chain, the two baked prefabs carry a single cull level.
    /// </summary>
    public static string Run()
    {
        var root = GameObject.Find("ProceduralRoadNetwork/ParkedCars");
        if (root == null) { return "NO ParkedCars container found in the open scene(s)"; }

        int total = root.transform.childCount;
        int threeTier = 0, oneTier = 0, otherLod = 0, noLod = 0;
        int renderers = 0, threeTierRenderers = 0;

        for (var i = 0; i < total; i++)
        {
            var child = root.transform.GetChild(i);
            var r = child.GetComponentsInChildren<Renderer>(true).Length;
            renderers += r;

            var group = child.GetComponent<LODGroup>();
            if (group == null) { noLod++; continue; }

            var levels = group.GetLODs().Length;
            if (levels >= 3) { threeTier++; threeTierRenderers += r; }
            else if (levels == 1) { oneTier++; }
            else { otherLod++; }
        }

        var sb = new StringBuilder();
        sb.Append("cars=").Append(total).Append(" totalRenderers=").Append(renderers);
        sb.Append(" | threeTier=").Append(threeTier).Append(" (renderers=").Append(threeTierRenderers).Append(")");
        sb.Append(" oneTier=").Append(oneTier).Append(" otherLod=").Append(otherLod).Append(" noLod=").Append(noLod);
        return sb.ToString();
    }
}
