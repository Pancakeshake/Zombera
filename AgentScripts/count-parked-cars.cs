var root = UnityEngine.GameObject.Find("ProceduralRoadNetwork/ParkedCars");
if (root == null) return "NO ParkedCars container found in the open scene(s)";
int total = root.transform.childCount, lod3 = 0, lod1 = 0, lodOther = 0, noLod = 0, renderers = 0, lod3Renderers = 0;
for (int i = 0; i < total; i++) {
    var c = root.transform.GetChild(i);
    int r = c.GetComponentsInChildren<UnityEngine.Renderer>(true).Length;
    renderers += r;
    var g = c.GetComponent<UnityEngine.LODGroup>();
    if (g == null) { noLod++; continue; }
    int n = g.GetLODs().Length;
    if (n >= 3) { lod3++; lod3Renderers += r; }
    else if (n == 1) { lod1++; }
    else { lodOther++; }
}
var sb = new System.Text.StringBuilder();
sb.Append("cars=").Append(total).Append(" totalRenderers=").Append(renderers);
sb.Append(" | threeTier=").Append(lod3).Append(" (renderers=").Append(lod3Renderers).Append(")");
sb.Append(" oneTier=").Append(lod1).Append(" otherLod=").Append(lodOther).Append(" noLod=").Append(noLod);
return sb.ToString();
