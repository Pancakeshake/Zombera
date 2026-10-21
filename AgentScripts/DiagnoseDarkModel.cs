// Read-only audit of every renderer in the open scene, detailed enough to explain
// "one model looks flat-dark, the other is lit".
//
// Statement-mode eval file (the CLI wraps this in PipelineEval.Execute with its own
// usings), so no using directives and every type is global::-qualified.
// Writes artifacts/renderer-audit.txt and returns a one-line summary.
var sb = new global::System.Text.StringBuilder();
int count = 0;

foreach (var r in global::UnityEngine.Object.FindObjectsByType<global::UnityEngine.Renderer>(global::UnityEngine.FindObjectsSortMode.None))
{
    count++;
    var go = r.gameObject;
    var m = r.sharedMaterial;

    string path = r.transform.name;
    var p = r.transform.parent;
    while (p != null) { path = p.name + "/" + path; p = p.parent; }

    sb.Append("== ").Append(path).Append('\n');
    sb.Append("   active=").Append(go.activeInHierarchy)
      .Append(" rendererEnabled=").Append(r.enabled)
      .Append(" type=").Append(r.GetType().Name)
      .Append(" staticFlags=").Append((int)global::UnityEditor.GameObjectUtility.GetStaticEditorFlags(go))
      .Append('\n');

    if (m == null)
    {
        sb.Append("   material=<null>\n\n");
        continue;
    }

    sb.Append("   material=").Append(m.name)
      .Append("  shader=").Append(m.shader != null ? m.shader.name : "<null>")
      .Append('\n');
    sb.Append("   shaderSupported=").Append(m.shader != null && m.shader.isSupported)
      .Append(" renderQueue=").Append(m.renderQueue)
      .Append('\n');
    sb.Append("   tags: RenderType=").Append(m.GetTag("RenderType", false, "<none>"))
      .Append(" Queue=").Append(m.GetTag("Queue", false, "<none>"))
      .Append('\n');
    sb.Append("   keywords=").Append(string.Join(",", m.shaderKeywords)).Append('\n');

    var floats = new string[] { "_Surface", "_Blend", "_SrcBlend", "_DstBlend", "_Cull", "_ZWrite", "_Smoothness", "_Metallic", "_EnvironmentReflections", "_SpecularHighlights" };
    foreach (var fn in floats)
        if (m.HasProperty(fn)) sb.Append("   ").Append(fn).Append('=').Append(m.GetFloat(fn));
    sb.Append('\n');

    foreach (var cn in new string[] { "_BaseColor", "_Color" })
    {
        if (!m.HasProperty(cn)) continue;
        var c = m.GetColor(cn);
        sb.Append("   ").Append(cn).Append("=(").Append(c.r).Append(',').Append(c.g).Append(',').Append(c.b).Append(',').Append(c.a).Append(')');
    }
    sb.Append('\n');

    foreach (var tn in new string[] { "_BaseMap", "_MainTex" })
    {
        if (!m.HasProperty(tn)) continue;
        var t = m.GetTexture(tn);
        sb.Append("   ").Append(tn).Append('=').Append(t != null ? t.name : "<null>")
          .Append(" @ ").Append(t != null ? global::UnityEditor.AssetDatabase.GetAssetPath(t) : "<none>");
    }
    sb.Append('\n');

    global::UnityEngine.Mesh mesh = null;
    var mf = r.GetComponent<global::UnityEngine.MeshFilter>();
    if (mf != null) mesh = mf.sharedMesh;
    else
    {
        var smr = r as global::UnityEngine.SkinnedMeshRenderer;
        if (smr != null) mesh = smr.sharedMesh;
    }

    if (mesh == null) { sb.Append("   mesh=<null>\n\n"); continue; }

    sb.Append("   mesh=").Append(mesh.name)
      .Append(" verts=").Append(mesh.vertexCount)
      .Append(" tris=").Append(mesh.triangles.Length / 3)
      .Append(" subMeshes=").Append(mesh.subMeshCount)
      .Append('\n');
    sb.Append("   attrs: normals=").Append(mesh.HasVertexAttribute(global::UnityEngine.Rendering.VertexAttribute.Normal))
      .Append(" tangents=").Append(mesh.HasVertexAttribute(global::UnityEngine.Rendering.VertexAttribute.Tangent))
      .Append(" uv0=").Append(mesh.HasVertexAttribute(global::UnityEngine.Rendering.VertexAttribute.TexCoord0))
      .Append(" uv1=").Append(mesh.HasVertexAttribute(global::UnityEngine.Rendering.VertexAttribute.TexCoord1))
      .Append(" colors=").Append(mesh.HasVertexAttribute(global::UnityEngine.Rendering.VertexAttribute.Color))
      .Append('\n');
    sb.Append("   bounds=").Append(mesh.bounds.center).Append(" size=").Append(mesh.bounds.size)
      .Append(" localBounds=").Append(r.localBounds.center).Append(" size=").Append(r.localBounds.size)
      .Append('\n');

    var normals = mesh.normals;
    var verts = mesh.vertices;
    if (normals != null && normals.Length > 0 && verts != null && verts.Length == normals.Length)
    {
        var c = mesh.bounds.center;
        float sumDot = 0f; int n = 0; int outward = 0;
        for (int i = 0; i < normals.Length; i++)
        {
            var radial = verts[i] - c;
            if (radial.sqrMagnitude < 1e-8f) continue;
            float d = global::UnityEngine.Vector3.Dot(normals[i].normalized, radial.normalized);
            sumDot += d; n++;
            if (d > 0f) outward++;
        }
        sb.Append("   normalVsRadial: mean=").Append(n > 0 ? sumDot / n : 0f)
          .Append(" outwardVerts=").Append(outward).Append('/').Append(n)
          .Append(" (outward > 0.5 => normals point out)\n");
    }
    else sb.Append("   normalVsRadial: <no usable normals> normals=").Append(normals != null ? normals.Length : -1)
           .Append(" verts=").Append(verts != null ? verts.Length : -1).Append('\n');

    sb.Append('\n');
}

global::System.IO.Directory.CreateDirectory(@"A:\Zombera\artifacts");
global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\renderer-audit.txt", sb.ToString());
return "RENDERERS=" + count + " -> A:\\Zombera\\artifacts\\renderer-audit.txt";
