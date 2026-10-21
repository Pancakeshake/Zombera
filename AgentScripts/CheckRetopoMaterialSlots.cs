// Which texture slots does the retopo material actually sample, and is emission among them?
var sb = new global::System.Text.StringBuilder();
var matPath = @"Assets/00_Inbox/Models/Nurse_Retopo.fbm/Nurse_baked.mat";
var m = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Material>(matPath);
if (m == null) return "material not found: " + matPath;

sb.Append(m.name).Append("  shader=").Append(m.shader.name).Append('\n');
sb.Append("keywords=").Append(string.Join(",", m.shaderKeywords)).Append('\n');
foreach (var name in m.GetTexturePropertyNames())
{
    var t = m.GetTexture(name);
    sb.Append("  ").Append(name).Append(" = ").Append(t != null ? t.name : "<none>")
      .Append("  @ ").Append(t != null ? global::UnityEditor.AssetDatabase.GetAssetPath(t) : "-")
      .Append('\n');
}
foreach (var name in new string[] { "_EmissionColor", "_EmissionEnabled" })
    if (m.HasProperty(name)) sb.Append(name).Append(" = ").Append(m.GetColor(name)).Append('\n');

// Does the scene object's material differ from the .mat asset?
var sceneMat = global::UnityEngine.GameObject.Find("Nurse_Retopo/Nurse");
if (sceneMat != null)
{
    var r = sceneMat.GetComponent<global::UnityEngine.Renderer>();
    if (r != null && r.sharedMaterial != null)
    {
        var sm = r.sharedMaterial;
        sb.Append("\nscene material=").Append(sm.name).Append(" shader=").Append(sm.shader.name).Append('\n');
        sb.Append("scene keywords=").Append(string.Join(",", sm.shaderKeywords)).Append('\n');
        foreach (var name in sm.GetTexturePropertyNames())
        {
            var t = sm.GetTexture(name);
            sb.Append("  ").Append(name).Append(" = ").Append(t != null ? t.name : "<none>").Append('\n');
        }
        if (sm.HasProperty("_EmissionColor")) sb.Append("_EmissionColor = ").Append(sm.GetColor("_EmissionColor")).Append('\n');
    }
}

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\retopo-material-slots.txt", sb.ToString());
return sb.ToString();
