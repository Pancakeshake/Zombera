// GodotStreetscapeDresser.Assets.cs — prototype meshes: edge-kit GLBs (vegetation surfaces swapped to
// foliage_wind), gamesim vehicle GLBs merged into one multi-surface mesh, and procedural fence panels/posts.

using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private sealed class ProtoMesh
        {
            public string Name;
            public Mesh Mesh;
            public bool Shadow = true;
            public float VisibleM;
            public float BaseH;
            public bool IsTree;
        }

        private sealed class FenceStyleDef
        {
            public string Name;
            public float H;
            public Mesh Panel;
            public int Post;
        }

        // Placement prefabs with no edge-kit GLB of the same name.
        private static readonly Dictionary<string, string> Aliases = new()
        {
            ["SM_Traffic_Signal"] = "SM_PoleMountedTrafficLight",
            ["SM_Bush"] = "SM_Shrub_Mound",
        };

        private readonly string _vehiclesDir;
        private readonly List<ShaderMaterial> _foliage = new();
        private readonly List<FenceStyleDef> _fenceStyles = new();
        private Shader _foliageShader;
        private StandardMaterial3D _wireMat;

        public void SetWind(float strength)
        {
            foreach (var m in _foliage) m.SetShaderParameter("wind", strength);
        }

        private int Resolve(string prefab)
        {
            if (_protoByKey.TryGetValue(prefab, out var id)) return id;
            var name = prefab.Replace(" Variant", "").Trim();
            if (name.StartsWith("GA_Pine", StringComparison.Ordinal) || name.Contains("Conifer"))
                return _protoByKey[prefab] = AddPine(name);
            if (Aliases.TryGetValue(name, out var alias)) name = alias;
            var mesh = _edge.Raw(name);
            if (mesh == null) return _protoByKey[prefab] = -1;
            if (IsVegetation(name)) ApplyFoliage(mesh);
            return _protoByKey[prefab] = AddProto(new ProtoMesh
            {
                Name = name,
                Mesh = mesh,
                Shadow = !name.Contains("Shrub") && !name.Contains("Hedge"),
                VisibleM = VisibleRange(name),
                BaseH = mesh.GetAabb().Size.Y,
                IsTree = name.StartsWith("SM_Tree_", StringComparison.Ordinal),
            });
        }

        private int AddProto(ProtoMesh p)
        {
            _protos.Add(p);
            return _protos.Count - 1;
        }

        // A distinct conical dark-evergreen pine: dark-bark trunk + staggered irregular bough tiers, so wooded
        // hillsides read as conifers instead of repeating the pale street-tree umbrella.
        private int AddPine(string name)
        {
            var mesh = BuildPineMesh();
            ApplyFoliage(mesh);
            return AddProto(new ProtoMesh
            {
                Name = name, Mesh = mesh, Shadow = true, VisibleM = 0f, BaseH = mesh.GetAabb().Size.Y, IsTree = true,
            });
        }

        private static ArrayMesh BuildPineMesh()
        {
            var bark = new StandardMaterial3D { AlbedoColor = new Color(0.12f, 0.09f, 0.06f), Roughness = 0.9f, ResourceName = "Bark" };
            var pine = new StandardMaterial3D { AlbedoColor = new Color(0.09f, 0.18f, 0.09f), Roughness = 0.85f, ResourceName = "PineNeedle" };
            var mesh = new ArrayMesh();
            var ts = new SurfaceTool();
            ts.Begin(Mesh.PrimitiveType.Triangles);
            ts.AppendFrom(new CylinderMesh { TopRadius = 0.12f, BottomRadius = 0.22f, Height = 2.2f, RadialSegments = 6 }, 0,
                new Transform3D(Basis.Identity, new Vector3(0f, 1.1f, 0f)));
            ts.Commit(mesh);
            mesh.SurfaceSetMaterial(0, bark);
            var fs = new SurfaceTool();
            fs.Begin(Mesh.PrimitiveType.Triangles);
            float[] baseY = { 1.7f, 2.9f, 3.9f };
            float[] radius = { 1.7f, 1.25f, 0.8f };
            float[] height = { 1.9f, 1.55f, 1.25f };
            float[] jitterX = { 0.12f, -0.1f, 0.08f };
            float[] jitterZ = { -0.08f, 0.11f, -0.06f };
            for (var t = 0; t < 3; t++)
                fs.AppendFrom(new CylinderMesh { TopRadius = 0f, BottomRadius = radius[t], Height = height[t], RadialSegments = 7 }, 0,
                    new Transform3D(Basis.Identity, new Vector3(jitterX[t], baseY[t] + height[t] * 0.5f, jitterZ[t])));
            fs.Commit(mesh);
            mesh.SurfaceSetMaterial(1, pine);
            return mesh;
        }

        private int _wildPineProto = -1;
        private int _wildBroadleafProto = -1;

        // Procedural dark conifer for wild stands; cached so every hillside pine shares one MultiMesh proto.
        public int EnsureWildPineProto()
        {
            if (_wildPineProto >= 0) return _wildPineProto;
            var mesh = BuildPineMesh();
            ApplyFoliage(mesh);
            return _wildPineProto = AddProto(new ProtoMesh
            { Name = "WildPine", Mesh = mesh, Shadow = true, VisibleM = 0f, BaseH = mesh.GetAabb().Size.Y, IsTree = true });
        }

        // Procedural rounded broadleaf (asymmetric 3-lobe oak dome) for wild stands; cached like the pine.
        public int EnsureWildBroadleafProto()
        {
            if (_wildBroadleafProto >= 0) return _wildBroadleafProto;
            var mesh = BuildBroadleafOakMesh();
            ApplyFoliage(mesh);
            return _wildBroadleafProto = AddProto(new ProtoMesh
            { Name = "WildBroadleaf", Mesh = mesh, Shadow = true, VisibleM = 0f, BaseH = mesh.GetAabb().Size.Y, IsTree = true });
        }

        // Irregular asymmetric 3-lobe rounded dome crown on a darker sturdy trunk; swayed by foliage_wind.
        private static ArrayMesh BuildBroadleafOakMesh()
        {
            var bark = new StandardMaterial3D { AlbedoColor = new Color(0.24f, 0.16f, 0.09f), Roughness = 0.9f, ResourceName = "Bark" };
            var leaf = new StandardMaterial3D { AlbedoColor = new Color(0.16f, 0.30f, 0.12f), Roughness = 0.88f, Backlight = new Color(0.10f, 0.16f, 0.07f), ResourceName = "OakLeaf" };
            var mesh = new ArrayMesh();
            var ts = new SurfaceTool();
            ts.Begin(Mesh.PrimitiveType.Triangles);
            ts.AppendFrom(new CylinderMesh { TopRadius = 0.14f, BottomRadius = 0.30f, Height = 2.8f, RadialSegments = 6 }, 0,
                new Transform3D(Basis.Identity, new Vector3(0f, 1.4f, 0f)));
            for (var b = 0; b < 3; b++)  // 3 short angled limbs feeding the airy crown
            {
                float a = b * 2.0944f + 0.6f;
                var dir = new Vector3(MathF.Cos(a), 1.35f, MathF.Sin(a)).Normalized();
                ts.AppendFrom(new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.11f, Height = 1.4f, RadialSegments = 4 }, 0,
                    new Transform3D(BranchBasis(dir), new Vector3(0f, 2.7f, 0f) + dir * 0.7f));
            }
            ts.Commit(mesh);
            mesh.SurfaceSetMaterial(0, bark);
            var fs = new SurfaceTool();
            fs.Begin(Mesh.PrimitiveType.Triangles);
            for (var k = 0; k < 5; k++)  // 5 airy faceted crown lobes with deliberate sky gaps between them (~165 tris total)
            {
                float t = k * 2.39996323f;                       // golden-angle spread around the crown
                float rad = 1.1f + 0.7f * ((k * 7 % 5) / 4f);
                float cy = 3.3f + 1.0f * MathF.Sin(k * 1.3f);
                float cr = 1.05f + 0.4f * ((k * 3 % 4) / 3f);    // 1.05..1.45 m lobes
                var pos = new Vector3(MathF.Cos(t) * rad, cy, MathF.Sin(t) * rad) + Vector3.Up * 0.35f;  // lift undersides
                fs.AppendFrom(new SphereMesh { Radius = cr, Height = cr * 1.9f, RadialSegments = 5, Rings = 3 }, 0,
                    new Transform3D(Basis.Identity, pos));
            }
            fs.Commit(mesh);
            mesh.SurfaceSetMaterial(1, leaf);
            return mesh;
        }

        // Rotate a Y-axis cylinder (the limb) so its length points along dir.
        private static Basis BranchBasis(Vector3 dir)
        {
            var axis = Vector3.Up.Cross(dir);
            return axis.LengthSquared() < 1e-6f ? Basis.Identity : new Basis(axis.Normalized(), Vector3.Up.AngleTo(dir));
        }

        private static bool IsVegetation(string name) =>
            name.StartsWith("SM_Tree_", StringComparison.Ordinal) || name.StartsWith("SM_Shrub_", StringComparison.Ordinal)
            || name.StartsWith("SM_Hedge_", StringComparison.Ordinal);

        private static float VisibleRange(string name)
        {
            if (name.Contains("Shrub") || name.Contains("Hedge") || name.Contains("Planter") || name.Contains("Bollard")) return 280f;
            return name.StartsWith("SM_Rock_", StringComparison.Ordinal) ? 600f : 0f;
        }

        private void ApplyFoliage(Mesh mesh)
        {
            if (mesh is not ArrayMesh am) return;
            _foliageShader ??= GD.Load<Shader>("res://shaders/foliage_wind.gdshader");
            for (var s = 0; s < am.GetSurfaceCount(); s++)
            {
                var src = am.SurfaceGetMaterial(s) as BaseMaterial3D;
                var woody = src != null && (src.ResourceName.Contains("Bark") || src.ResourceName.Contains("Trunk"));
                var m = new ShaderMaterial { Shader = _foliageShader };
                var baseCol = src?.AlbedoColor ?? new Color(0.2f, 0.3f, 0.12f);
                if (woody && baseCol.R > 0.25f) // pale/glowing trunks -> warm dark bark
                    baseCol = new Color(baseCol.R * 0.42f, baseCol.G * 0.34f, baseCol.B * 0.26f);
                m.SetShaderParameter("albedo", baseCol);
                m.SetShaderParameter("roughness", src?.Roughness ?? 0.85f);
                m.SetShaderParameter("sway", woody ? 0.08f : 1f);
                am.SurfaceSetMaterial(s, m);
                _foliage.Add(m);
            }
        }

        // shortcut: Harley (motorbike) placements are skipped — no bike GLB in gamesim-assets/vehicles yet.
        private int ResolveVehicle(string prefab, float x, float z)
        {
            string family = prefab.Contains("Sedan") ? "svp_sedan" : prefab.Contains("Jeep") ? "svp_jeep" : prefab.Contains("Ute") ? "svp_car" : null;
            if (family == null) return -1;
            var id = family + (1 + (int)(Hash2(x, z) * 5f) % 5);
            if (_protoByKey.TryGetValue(id, out var cached)) return cached;
            var mesh = LoadMergedGlb(Path.Combine(_vehiclesDir ?? "", id + ".glb"));
            return _protoByKey[id] = mesh == null ? -1 : AddProto(new ProtoMesh { Name = id, Mesh = mesh, VisibleM = 650f, BaseH = 1.5f });
        }

        private static ArrayMesh LoadMergedGlb(string path)
        {
            if (!File.Exists(path)) return null;
            var gltf = new GltfDocument();
            var state = new GltfState();
            if (gltf.AppendFromFile(path, state) != Error.Ok) return null;
            var root = gltf.GenerateScene(state);
            var merged = new ArrayMesh();
            AppendMeshes(root, Transform3D.Identity, merged);
            root.Free();
            return merged.GetSurfaceCount() > 0 ? merged : null;
        }

        private static void AppendMeshes(Node n, Transform3D parent, ArrayMesh into)
        {
            var xform = n is Node3D n3 ? parent * n3.Transform : parent;
            if (n is MeshInstance3D mi && mi.Mesh != null)
                for (var s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
                {
                    var st = new SurfaceTool();
                    st.AppendFrom(mi.Mesh, s, xform);
                    st.Commit(into);
                    into.SurfaceSetMaterial(into.GetSurfaceCount() - 1, mi.GetActiveMaterial(s));
                }
            foreach (var c in n.GetChildren()) AppendMeshes(c, xform, into);
        }

        private int FenceStyle(string prefab)
        {
            for (var i = 0; i < _fenceStyles.Count; i++)
                if (_fenceStyles[i].Name == prefab) return i;
            var (h, col, alpha) = prefab.Contains("Chainlink") ? (1.5f, new Color(0.55f, 0.57f, 0.58f), 0.42f)
                : prefab.Contains("Paling") ? (1.18f, new Color(0.68f, 0.58f, 0.46f), 1f)
                : (1.8f, new Color(0.52f, 0.44f, 0.35f), 1f);  // pale cream-limestone perimeter wall reads clear of shaded house fronts (06 #10)
            var panelMat = new StandardMaterial3D { AlbedoColor = new Color(col.R, col.G, col.B, alpha), Roughness = 0.8f, CullMode = alpha < 1f ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Back };
            if (alpha < 1f) panelMat.Transparency = BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass;
            var postMat = new StandardMaterial3D { AlbedoColor = prefab.Contains("Paling") ? new Color(0.36f, 0.27f, 0.18f) : new Color(0.50f, 0.48f, 0.45f), Roughness = 0.6f };
            var post = AddProto(new ProtoMesh { Name = "FencePost_" + prefab, Mesh = new BoxMesh { Size = Vector3.One, Material = postMat }, VisibleM = 460f, BaseH = 1f });
            _fenceStyles.Add(new FenceStyleDef { Name = prefab, H = h, Panel = CapPanelMesh(panelMat), Post = post });
            return _fenceStyles.Count - 1;
        }

        private void AddPost(int style, Vector3 at)
        {
            var h = _fenceStyles[style].H + 0.1f;
            AddProp(_fenceStyles[style].Post, at.X, at.Y + h * 0.5f, at.Z, 0f, 0.22f, h, 0.22f);
            AddProp(FencePostCapProto(), at.X, at.Y + h + 0.035f, at.Z, 0f, 0.26f, 0.07f, 0.26f);
        }

        // Pale weathered-sandstone square cap on every fence post so ends read as a solid cap, not a tapering black spike.
        private int FencePostCapProto()
        {
            if (_fencePostCap >= 0) return _fencePostCap;
            var cap = new StandardMaterial3D { AlbedoColor = new Color(0.50f, 0.48f, 0.45f), Roughness = 0.85f, ResourceName = "FenceCap" };
            _fencePostCap = AddProto(new ProtoMesh { Name = "FenceCap", Mesh = new BoxMesh { Size = Vector3.One, Material = cap }, VisibleM = 460f, BaseH = 1f });
            return _fencePostCap;
        }
        private int _fencePostCap = -1;

        // Composite capped panel: warm-cedar body with a distinct lighter sandstone top rail so the top edge catches light
        // (a clean rail overhead in 04, and a crisp cap separating the perimeter boundary wall from shaded house fronts in 06).
        private static ArrayMesh CapPanelMesh(Material body)
        {
            var cap = new StandardMaterial3D { AlbedoColor = new Color(0.52f, 0.44f, 0.35f), Roughness = 0.85f, ResourceName = "FenceRail" };  // weathered warm-timber coping cap, no distant white glare (06 #11)
            var mesh = new ArrayMesh();
            // Build the pale body box from BoxMesh arrays and tilt the 4 vertical side-face normals toward the sky
            // (n + Up*0.5): from a 62 deg overhead pitch the sun-shaded west side renders pitch-black with a flat
            // side normal and spikes past the cap (04 #7); the lift lets it catch soft overhead sky light.
            var arr = new BoxMesh { Size = new Vector3(1f, 0.92f, 1f) }.SurfaceGetArrays(0);
            var verts = arr[(int)Mesh.ArrayType.Vertex].As<Vector3[]>();
            var norms = arr[(int)Mesh.ArrayType.Normal].As<Vector3[]>();
            for (int vi = 0; vi < verts.Length; vi++)
            {
                verts[vi] += new Vector3(0f, -0.04f, 0f);
                if (MathF.Abs(norms[vi].Y) < 0.5f) norms[vi] = (norms[vi] + Vector3.Up * 0.50f).Normalized();
            }
            arr[(int)Mesh.ArrayType.Vertex] = verts;
            arr[(int)Mesh.ArrayType.Normal] = norms;
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr);
            mesh.SurfaceSetMaterial(0, body);
            var cs = new SurfaceTool();
            cs.Begin(Mesh.PrimitiveType.Triangles);
            cs.AppendFrom(new BoxMesh { Size = new Vector3(1.22f, 0.13f, 1.0f) }, 0, new Transform3D(Basis.Identity, new Vector3(0f, 0.5f, 0f)));
            cs.Commit(mesh);
            mesh.SurfaceSetMaterial(1, cap);
            return mesh;
        }

        // Panels shear along the terrain: basis columns = thickness side, height, and the full A->B run.
        private void AddPanelPools(Node3D node, List<Panel> panels)
        {
            for (var s = 0; s < _fenceStyles.Count; s++)
            {
                var count = 0;
                foreach (var p in panels) if (p.Style == s) count++;
                if (count == 0) continue;
                var def = _fenceStyles[s];
                var buf = new float[count * 12];
                var j = 0;
                foreach (var p in panels)
                {
                    if (p.Style != s) continue;
                    var run = p.B - p.A;
                    var side = new Vector3(run.Z, 0f, -run.X).Normalized() * 0.18f;
                    var basis = new Basis(side, new Vector3(0f, def.H, 0f), run);
                    WriteRow(buf, j++ * 12, basis, (p.A + p.B) * 0.5f + new Vector3(0f, def.H * 0.5f, 0f));
                }
                var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = def.Panel, InstanceCount = count, Buffer = buf };
                node.AddChild(NewPool("Fence_" + def.Name, mm, new ProtoMesh { VisibleM = 460f }));
            }
        }

        // shortcut: wires are 1 px line primitives; thin ribbons would anti-alias better if the critic flags them.
        private void AddWires(Node3D node, List<Vector3> pts)
        {
            if (pts.Count < 2) return;
            _wireMat ??= new StandardMaterial3D { AlbedoColor = new Color(0.05f, 0.05f, 0.05f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = pts.ToArray();
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Lines, arrays);
            mesh.SurfaceSetMaterial(0, _wireMat);
            node.AddChild(new MeshInstance3D { Name = "Wires", Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
    }
}
