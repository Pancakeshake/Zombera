using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

// Export: write a real neighbourhood out of the open scene, for Blender.
//
// WHY FBX BINARY AND NOT OBJ. This started as an OBJ writer and produced a 377 MB
// text file for three city blocks - a size that makes the round trip impractical
// and is not worth the format's simplicity. FBX binary is roughly a fifth of that
// for the same geometry, keeps UVs and material slot names, and Blender's FBX
// importer is built in and stable. The format matters here because the file has
// to survive one hop into a Blender whose version we do not control.
//
// WHY A REGION AND NOT THE WHOLE CITY. The scene holds ~7300 meshes. The region
// below covers three adjacent named areas - two parallel streets with a cross
// street between them, so the result contains real intersections and real block
// corners. That is what the kerb and sidewalk questions need.
//
// Small props are excluded by size on the way in: the scene carries ~1000 pine
// trees and ~900 truck parts, and a neighbourhood export that keeps them is
// mostly foliage.
internal static class ExportRegionObj
{
    // Region to export, in world XZ.
    //
    // SIZED FOR WHAT THE EXPORTER CAN ACTUALLY FINISH. This is the window that
    // produced a complete, correct export; it is recorded with its measurement
    // because the limit is not a preference. Widening it to 360 x 320 m pulled in
    // ~1000 objects plus the city-spanning sidewalk mesh and wrote 1.13 GB before
    // the CLI's 30 s budget killed the call - a partial file that cannot be
    // trusted and will not open usefully.
    //
    // 266 objects / 2.15 M verts / 11 s is the working point.
    private const float MinX = -230f, MaxX = 20f;
    private const float MinZ = -230f, MaxZ = -30f;

    // Props smaller than this are skipped. At 6 m the export lost 819 objects - the
    // fences, lamps and street furniture that make a street look like a street -
    // leaving only buildings and the roads, which is why the Blender view read as an
    // empty grid. Measured: p50 renderer size is 3.0 m, p90 is 11.7 m, so a 4 m cut
    // keeps the meaningful fabric and still drops the scatter.
    private const float MinPropExtent = 4.0f;

    // The city's street fabric is ONE mesh - Combined_sidewalk_pavement is 479 m
    // across - and it overlaps every region, so an overlap test always keeps it.
    // Excluding it would remove the sidewalks, which are the subject. It is
    // therefore KEPT, and the consequence is recorded here rather than worked
    // around: the export's bounding box is the whole city even though its content
    // is local. Anything measuring this export by its bounds will be misled, so
    // measure by object centres instead.

    // OUTSIDE Assets/ on purpose: a file under Assets/ is imported by Unity and
    // becomes project content, which is the last thing wanted for an export.
    private const string OutDir = @"A:\Zombera\zombera_city_export";
    private const string ObjName = "CityBlocks.obj";
    private const string MtlName = "CityBlocks.mtl";

    /// <summary>
    ///     Write the region as OBJ, with the SAME axis conversion as the ground.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         This replaces an FBX export that could not be made to land in the
    ///         right place. Unity's FBX exporter bakes its axis conversion into the
    ///         vertex data, and Blender's importer then applies its own on top -
    ///         measured, the object centres came out at y = +134 median against the
    ///         ground's y = [-230, -30], a mirror apart. Turning Blender's
    ///         bake_space_transform on changed nothing at all, because the
    ///         conversion was already in the positions; and turning it off is the
    ///         same, so neither setting could fix it.
    ///     </para>
    ///     <para>
    ///         OBJ removes the ambiguity: the file is written here, in one known
    ///         frame, and read back with axes stated explicitly. It costs file size
    ///         - the region is ~21 MB as binary FBX and a few hundred MB as text -
    ///         which is a fair trade for two exports that actually line up. The
    ///         format was only abandoned earlier because the FULL city was attempted
    ///         as OBJ; at region scale it is tractable.
    ///     </para>
    /// </remarks>
    public static string Run()
    {
        var sb = new StringBuilder();
        Directory.CreateDirectory(OutDir);
        var inv = CultureInfo.InvariantCulture;

        var path = Path.Combine(OutDir, ObjName);
        var mtlPath = Path.Combine(OutDir, MtlName);
        int vBase = 1;
        int vtBase = 1;
        int objects = 0;
        long verts = 0;
        int tris = 0;
        int skipped = 0;

        // Material name -> index, so usemtl lines and newmtl entries agree. The
        // FIRST OBJ export omitted usemtl entirely and the whole city imported flat
        // grey - losing the materials was a worse outcome than the axis problem the
        // format change was meant to fix.
        var matIndex = new Dictionary<Material, int>();
        var matOrder = new List<Material>();

        // A buffered StreamWriter, not a StringBuilder. The first version built the
        // whole file in memory with ToString("F3") per component, which on 2 M
        // vertices is ~15 M formatted calls and blew the CLI's 30 s budget once the
        // window grew. Writing straight to a 1 MB-buffered stream avoids the
        // intermediate string and its allocations entirely, and keeps memory flat
        // instead of holding a gigabyte of text.
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write,
                                       FileShare.None, 1 << 20))
        using (var w = new StreamWriter(fs, new UTF8Encoding(false), 1 << 20))
        {
            w.Write("# Zombera city blocks, world frame\n");
            foreach (var mr in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                var mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                var b = mr.bounds;
                if (b.max.x < MinX || b.min.x > MaxX) continue;
                if (b.max.z < MinZ || b.min.z > MaxZ) continue;
                float extent = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                if (extent < MinPropExtent) { skipped++; continue; }

                var mesh = mf.sharedMesh;
                var vs = mesh.vertices;
                var ns = mesh.normals;
                var uvs = mesh.uv;
                var ts = mesh.triangles;
                if (vs.Length == 0 || ts.Length == 0) continue;

                var m = mr.transform.localToWorldMatrix;
                w.Write("o "); w.Write(Sanitize(mr.gameObject.name));
                w.Write('_'); w.Write(objects); w.Write('\n');

                // Material group. The name carries a numeric suffix so two Unity
                // materials that sanitise to the same string cannot collide, and the
                // Blender side strips it to find the real material in the TSV.
                var srcMat = mr.sharedMaterial;
                if (srcMat != null)
                {
                    if (!matIndex.TryGetValue(srcMat, out int mi))
                    {
                        mi = matOrder.Count;
                        matOrder.Add(srcMat);
                        matIndex[srcMat] = mi;
                    }
                    w.Write("usemtl "); w.Write(Sanitize(srcMat.name));
                    w.Write('_'); w.Write(mi); w.Write('\n');
                }

                for (int i = 0; i < vs.Length; i++)
                {
                    var p = m.MultiplyPoint3x4(vs[i]);
                    w.Write("v ");
                    w.Write(p.x.ToString("F3", inv)); w.Write(' ');
                    w.Write(p.y.ToString("F3", inv)); w.Write(' ');
                    w.Write((-p.z).ToString("F3", inv)); w.Write('\n');
                }
                for (int i = 0; i < vs.Length; i++)
                {
                    var n = i < ns.Length ? m.MultiplyVector(ns[i]) : Vector3.up;
                    w.Write("vn ");
                    w.Write(n.x.ToString("F3", inv)); w.Write(' ');
                    w.Write(n.y.ToString("F3", inv)); w.Write(' ');
                    w.Write((-n.z).ToString("F3", inv)); w.Write('\n');
                }
                for (int i = 0; i < vs.Length; i++)
                {
                    var uv = i < uvs.Length ? uvs[i] : Vector2.zero;
                    w.Write("vt ");
                    w.Write(uv.x.ToString("F5", inv)); w.Write(' ');
                    w.Write(uv.y.ToString("F5", inv)); w.Write('\n');
                }
                for (int i = 0; i + 2 < ts.Length; i += 3)
                {
                    int a = vBase + ts[i], b2 = vBase + ts[i + 1], c = vBase + ts[i + 2];
                    int ta = vtBase + ts[i], tb = vtBase + ts[i + 1], tc = vtBase + ts[i + 2];
                    w.Write("f ");
                    w.Write(a); w.Write('/'); w.Write(ta); w.Write(' ');
                    w.Write(b2); w.Write('/'); w.Write(tb); w.Write(' ');
                    w.Write(c); w.Write('/'); w.Write(tc); w.Write('\n');
                }

                vBase += vs.Length;
                vtBase += vs.Length;
                verts += vs.Length;
                tris += ts.Length / 3;
                objects++;
            }
        }

        // The MTL sidecar, so the OBJ carries its material slots.
        using (var mw = new StreamWriter(mtlPath, false, new UTF8Encoding(false)))
        {
            for (int i = 0; i < matOrder.Count; i++)
            {
                var mat = matOrder[i];
                mw.Write("newmtl "); mw.Write(Sanitize(mat.name));
                mw.Write('_'); mw.Write(i); mw.Write('\n');
                var c = Color.white;
                if (mat.HasProperty("_BaseColor")) c = mat.GetColor("_BaseColor");
                else if (mat.HasProperty("_Color")) c = mat.GetColor("_Color");
                mw.Write("Kd "); mw.Write(c.r.ToString("F4", inv)); mw.Write(' ');
                mw.Write(c.g.ToString("F4", inv)); mw.Write(' ');
                mw.Write(c.b.ToString("F4", inv)); mw.Write('\n');
                mw.Write("Ka 0.1 0.1 0.1\nKs 0.05 0.05 0.05\nNs 8.0\nd 1.0\nillum 2\n\n");
            }
        }

        sb.Append("EXPORT_OBJECTS=").Append(objects).Append('\n');
        sb.Append("EXPORT_VERTS=").Append(verts).Append('\n');
        sb.Append("EXPORT_TRIS=").Append(tris).Append('\n');
        sb.Append("EXPORT_SKIPPED_PROPS=").Append(skipped).Append('\n');
        sb.Append("EXPORT_PATH=").Append(path).Append('\n');
        if (File.Exists(path))
            sb.Append("EXPORT_MB=")
              .Append((new FileInfo(path).Length / 1048576.0).ToString("F1", inv))
              .Append('\n');
        return sb.ToString();
    }

    private static string Sanitize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
            sb.Append(char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_');
        return sb.ToString();
    }
}
