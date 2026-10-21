// What LOD capability does THIS Unity actually have, and does the retopo mesh use it?
//
// Unity 6 introduced an importer-level mesh LOD pipeline (the importer generates simplified levels), as
// opposed to the older LODGroup workflow where every level is a mesh you author yourself. Which one is
// available decides whether "do I need to create variants" has a no for an answer, so this asks the
// runtime and the importer directly instead of trusting release notes.
var sb = new global::System.Text.StringBuilder();

sb.Append("Unity ").Append(global::UnityEngine.Application.unityVersion).Append('\n');

// ---- API surface: does Mesh expose a LOD count, and does the importer expose an LOD setting?
var meshType = typeof(global::UnityEngine.Mesh);
var lodProps = new global::System.Collections.Generic.List<string>();
foreach (var p in meshType.GetProperties())
{
    if (p.Name.IndexOf("Lod", global::System.StringComparison.OrdinalIgnoreCase) >= 0 ||
        p.Name.IndexOf("LOD", global::System.StringComparison.OrdinalIgnoreCase) >= 0)
        lodProps.Add("prop " + p.Name + " : " + p.PropertyType.Name);
}
foreach (var m in meshType.GetMethods())
{
    if (m.Name.IndexOf("Lod", global::System.StringComparison.OrdinalIgnoreCase) >= 0)
        lodProps.Add("method " + m.Name + "(" + m.GetParameters().Length + " args)");
}
sb.Append("Mesh LOD API: ").Append(lodProps.Count > 0 ? string.Join(", ", lodProps) : "<none>").Append('\n');

var impType = typeof(global::UnityEditor.ModelImporter);
var impLod = new global::System.Collections.Generic.List<string>();
foreach (var p in impType.GetProperties())
    if (p.Name.IndexOf("Lod", global::System.StringComparison.OrdinalIgnoreCase) >= 0)
        impLod.Add(p.Name + ":" + p.PropertyType.Name);
foreach (var m in impType.GetMethods())
    if (m.Name.IndexOf("Lod", global::System.StringComparison.OrdinalIgnoreCase) >= 0)
        impLod.Add("method " + m.Name);
sb.Append("ModelImporter LOD API: ").Append(impLod.Count > 0 ? string.Join(", ", impLod) : "<none>").Append('\n');

// ---- The live mesh: how many LOD levels does it actually have, and what are their vertex counts?
var go = global::UnityEngine.GameObject.Find("Nurse_Retopo");
var smr = go != null ? go.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>() : null;
if (smr != null && smr.sharedMesh != null)
{
    var mesh = smr.sharedMesh;
    sb.Append("\nretopo mesh '").Append(mesh.name).Append("'\n");
    sb.Append("  vertexCount=").Append(mesh.vertexCount)
      .Append(" isReadable=").Append(mesh.isReadable)
      .Append('\n');

    var lodCountProp = meshType.GetProperty("lodCount");
    if (lodCountProp != null)
    {
        var lodCount = (int)lodCountProp.GetValue(mesh);
        sb.Append("  mesh.lodCount=").Append(lodCount).Append("  (1 = single level, no generated LODs)\n");
        var getIdx = meshType.GetMethod("GetLodIndexCount") ?? meshType.GetMethod("GetLodIndexCount", new global::System.Type[] { typeof(int) });
        if (getIdx != null && lodCount > 1)
        {
            for (int i = 0; i < lodCount; i++)
            {
                try
                {
                    var idx = getIdx.Invoke(mesh, new object[] { i });
                    var arr = idx as int[];
                    sb.Append("    lod").Append(i).Append(" indices=").Append(arr != null ? arr.Length : -1)
                      .Append(" tris=").Append(arr != null ? arr.Length / 3 : -1).Append('\n');
                }
                catch (global::System.Exception e) { sb.Append("    lod").Append(i).Append(" <err ").Append(e.GetType().Name).Append(">\n"); }
            }
        }

        // Which LOD does the renderer ask for, and what selects it?
        var lodSelProp = meshType.GetProperty("lodSelection");
        if (lodSelProp != null)
        {
            var sel = lodSelProp.GetValue(mesh);
            sb.Append("  mesh.lodSelection=").Append(sel != null ? sel.ToString() : "<null>").Append('\n');
        }
    }
    else sb.Append("  mesh has NO lodCount property - this Unity has no importer mesh-LOD pipeline\n");

    // Renderer-side knobs that matter regardless of which LOD system is in use.
    sb.Append("  renderer: quality=").Append(smr.quality)
      .Append(" updateWhenOffscreen=").Append(smr.updateWhenOffscreen)
      .Append(" forceMatrixRecalculation=").Append(smr.forceMatrixRecalculationPerRender)
      .Append('\n');
}

// ---- The importer for the FBX, to see whether LOD generation is exposed as a setting.
var fbx = @"Assets/00_Inbox/Models/Nurse_Retopo.fbx";
var mi = global::UnityEditor.AssetImporter.GetAtPath(fbx) as global::UnityEditor.ModelImporter;
if (mi != null)
{
    sb.Append("\nModelImporter for ").Append(fbx).Append('\n');
    var t = mi.GetType();
    foreach (var name in new string[] { "meshLodEnabled", "generateMeshLods", "meshLodLevels", "lodScreenRelativeTransitionHeight", "importLights" })
    {
        var p = t.GetProperty(name);
        if (p != null) sb.Append("  ").Append(name).Append(" = ").Append(p.GetValue(mi)).Append('\n');
    }
    // Anything LOD-shaped in the serialized data, which is the ground truth for what the importer stores.
    var so = new global::UnityEditor.SerializedObject(mi);
    var it = so.GetIterator();
    bool any = false;
    while (it.NextVisible(true))
    {
        if (it.name.IndexOf("lod", global::System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            it.name.IndexOf("Lod", global::System.StringComparison.OrdinalIgnoreCase) >= 0)
        {
            sb.Append("  serialized: ").Append(it.propertyPath).Append(" = ").Append(it.propertyType).Append('\n');
            any = true;
        }
    }
    if (!any) sb.Append("  no LOD-shaped serialized fields on the importer\n");
}
else sb.Append("\nno ModelImporter at ").Append(fbx).Append('\n');

// ---- What the project's quality level would do to LOD selection.
sb.Append("\nQualitySettings: lodBias=").Append(global::UnityEngine.QualitySettings.lodBias)
  .Append(" maximumLODLevel=").Append(global::UnityEngine.QualitySettings.maximumLODLevel)
  .Append(" (maximumLODLevel>0 forcibly drops LODs 0..n-1)\n");

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\lod-capability.txt", sb.ToString());
return sb.ToString();
