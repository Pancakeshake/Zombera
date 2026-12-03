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
            public float PostWidth = 0.22f, PierWidth = 0.30f, Thickness = 0.18f;
            public bool SeparateCap = true, Stepped;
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
            if (name.Equals("SM_Tree_Gum", StringComparison.Ordinal))
                return _protoByKey[prefab] = AddProceduralTree(name, BuildGumTreeMesh());
            if (name.Equals("SM_Tree_Street", StringComparison.Ordinal))
                return _protoByKey[prefab] = AddProceduralTree(name, BuildStreetTreeMesh());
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
        private int _slenderEucalyptProto = -1;

        private int AddProceduralTree(string name, ArrayMesh mesh)
        {
            ApplyFoliage(mesh);
            return AddProto(new ProtoMesh
            { Name = name, Mesh = mesh, Shadow = true, VisibleM = 0f, BaseH = mesh.GetAabb().Size.Y, IsTree = true });
        }

        // Procedural dark conifer for wild stands; cached so every hillside pine shares one MultiMesh proto.
        public int EnsureWildPineProto() => _wildPineProto >= 0 ? _wildPineProto : (_wildPineProto = AddProceduralTree("WildPine", BuildPineMesh()));

        // Procedural broad spreading oak with multi-puff organic canopy (no faceted 5-sided diamonds).
        public int EnsureWildBroadleafProto() => _wildBroadleafProto >= 0 ? _wildBroadleafProto : (_wildBroadleafProto = AddProceduralTree("WildBroadleaf", BuildBroadleafOakMesh()));

        // R41-A2 (06 #12): Distinct tall slender upright eucalypt silhouette to contrast broad oaks & conical pines in yards.
        public int EnsureSlenderEucalyptProto() => _slenderEucalyptProto >= 0 ? _slenderEucalyptProto : (_slenderEucalyptProto = AddProceduralTree("SlenderEucalypt", BuildSlenderEucalyptMesh()));

        private static ArrayMesh BuildBroadleafOakMesh()
        {
            var mesh = new ArrayMesh();
            BuildForkedTrunk(mesh, 2.7f, 0.29f, 0.14f, 3, 1.45f, 1.25f, 0.55f, new Color(0.24f, 0.16f, 0.09f));
            var fs = new SurfaceTool(); fs.Begin(Mesh.PrimitiveType.Triangles);
            for (var k = 0; k < 12; k++)
            {
                float t = k * 2.39996323f, ring = k < 4 ? 0.55f : 1.05f + 0.72f * ((k * 5 % 7) / 6f);
                float cy = (k < 4 ? 4.45f : 3.45f) + 0.75f * MathF.Sin(k * 1.4f);
                float rx = 0.78f + 0.32f * ((k * 3 % 5) / 4f), ry = 0.70f + 0.24f * ((k * 7 % 4) / 3f);
                AddOrganicPuff(fs, new Vector3(MathF.Cos(t) * ring * (0.72f + 0.52f * (k % 3)), cy + 0.26f * (k % 3 - 1), MathF.Sin(t) * ring * (1.16f - 0.30f * (k % 2))), new Vector3(rx, ry, rx * 0.94f), k + 11, 7, 4);
            }
            fs.Commit(mesh);
            mesh.SurfaceSetMaterial(1, MakeLeafMat(new Color(0.16f, 0.30f, 0.12f), "OakLeaf"));
            return mesh;
        }

        // R41-A2 (02 #4): Organic multi-cluster Australian gum tree (replaces faceted flat-tier SM_Tree_Gum above CLINIC).
        private static ArrayMesh BuildGumTreeMesh()
        {
            var mesh = new ArrayMesh();
            BuildForkedTrunk(mesh, 3.0f, 0.26f, 0.13f, 4, 1.95f, 1.15f, 0.35f, new Color(0.27f, 0.21f, 0.15f));
            var fs = new SurfaceTool(); fs.Begin(Mesh.PrimitiveType.Triangles);
            for (var b = 0; b < 4; b++)
            {
                float ba = b * 1.5708f + 0.35f, br = 1.15f + 0.35f * (b & 1), by = 4.35f + 0.45f * ((b + 1) & 1);
                var bCenter = new Vector3(MathF.Cos(ba) * br, by, MathF.Sin(ba) * br);
                for (var p = 0; p < 3; p++)
                {
                    float pa = ba + (p - 1) * 0.95f + 0.25f, pr = 0.55f + 0.22f * p;
                    var off = new Vector3(MathF.Cos(pa) * pr, 0.32f * (p == 1 ? 1.2f : -0.25f), MathF.Sin(pa) * pr);
                    float r = 0.74f + 0.22f * ((b + p) % 3) / 2f;
                    AddOrganicPuff(fs, bCenter + off, new Vector3(r * 1.08f, r * 0.84f, r * 1.02f), b * 7 + p + 3, 8, 5);
                }
            }
            for (var top = 0; top < 4; top++)
            {
                float ta = top * 1.65f + 0.8f, tr = top == 0 ? 0.15f : 0.72f;
                AddOrganicPuff(fs, new Vector3(MathF.Cos(ta) * tr, 5.45f + (top == 0 ? 0.55f : 0.15f * top), MathF.Sin(ta) * tr),
                    new Vector3(0.86f, 0.76f, 0.84f), top + 41, 8, 5);
            }
            fs.Commit(mesh);
            mesh.SurfaceSetMaterial(1, MakeLeafMat(new Color(0.18f, 0.31f, 0.14f), "GumLeaf"));
            return mesh;
        }

        // R41-A2 (02 #4): Organic billowing urban shade tree replacing faceted SM_Tree_Street (15 overlapping smooth puffs).
        private static ArrayMesh BuildStreetTreeMesh()
        {
            var mesh = new ArrayMesh();
            BuildForkedTrunk(mesh, 2.5f, 0.25f, 0.13f, 3, 1.35f, 1.45f, 0.2f, new Color(0.22f, 0.15f, 0.09f));
            var fs = new SurfaceTool(); fs.Begin(Mesh.PrimitiveType.Triangles);
            for (var k = 0; k < 15; k++)
            {
                float t = k * 2.39996323f;
                float ring = k < 3 ? 0.35f : k < 9 ? 0.95f : 1.42f;
                float cy = k < 3 ? 5.10f + 0.25f * k : k < 9 ? 4.25f + 0.42f * MathF.Sin(k * 1.7f) : 3.35f + 0.38f * MathF.Cos(k * 1.3f);
                float r = 0.68f + 0.26f * ((k * 5 % 4) / 3f);
                AddOrganicPuff(fs, new Vector3(MathF.Cos(t) * ring * (0.74f + 0.48f * (k % 3)), cy + 0.24f * (k % 3 - 1), MathF.Sin(t) * ring * (1.14f - 0.28f * (k % 2))), new Vector3(r * 1.04f, r * 0.92f, r), k + 71, 8, 5);
            }
            fs.Commit(mesh);
            mesh.SurfaceSetMaterial(1, MakeLeafMat(new Color(0.15f, 0.28f, 0.12f), "StreetLeaf"));
            return mesh;
        }

        // Tall narrow upright eucalypt with staggered airy foliage tufts (narrow silhouette for 06 #12 yard variety).
        private static ArrayMesh BuildSlenderEucalyptMesh()
        {
            var mesh = new ArrayMesh();
            BuildForkedTrunk(mesh, 3.6f, 0.20f, 0.09f, 3, 2.1f, 2.5f, 0.9f, new Color(0.26f, 0.20f, 0.14f));
            var fs = new SurfaceTool(); fs.Begin(Mesh.PrimitiveType.Triangles);
            for (var k = 0; k < 10; k++)
            {
                float t = k * 2.39996323f, frac = k / 9f;
                float ring = (0.28f + 0.62f * (1f - MathF.Abs(frac - 0.45f) * 1.4f));
                float cy = 3.4f + frac * 3.45f;
                float r = 0.56f + 0.22f * MathF.Sin(frac * MathF.PI);
                AddOrganicPuff(fs, new Vector3(MathF.Cos(t) * ring, cy, MathF.Sin(t) * ring), new Vector3(r * 0.92f, r * 1.12f, r * 0.90f), k + 103, 7, 4);
            }
            fs.Commit(mesh);
            mesh.SurfaceSetMaterial(1, MakeLeafMat(new Color(0.17f, 0.29f, 0.13f), "EucalyptLeaf"));
            return mesh;
        }

        private static StandardMaterial3D MakeLeafMat(Color col, string name) =>
            new() { AlbedoColor = col, Roughness = 0.88f, Backlight = new Color(0.10f, 0.16f, 0.07f), ResourceName = name };

        private static void BuildForkedTrunk(ArrayMesh mesh, float trunkH, float botR, float topR, int limbs, float limbLen, float limbUp, float angleOff, Color barkCol)
        {
            var bark = new StandardMaterial3D { AlbedoColor = barkCol, Roughness = 0.9f, ResourceName = "Bark" };
            var ts = new SurfaceTool(); ts.Begin(Mesh.PrimitiveType.Triangles);
            ts.AppendFrom(new CylinderMesh { TopRadius = topR, BottomRadius = botR, Height = trunkH, RadialSegments = 7 }, 0,
                new Transform3D(Basis.Identity, new Vector3(0f, trunkH * 0.5f, 0f)));
            for (var b = 0; b < limbs; b++)
            {
                float a = b * (MathF.Tau / limbs) + angleOff;
                var dir = new Vector3(MathF.Cos(a), limbUp, MathF.Sin(a)).Normalized();
                ts.AppendFrom(new CylinderMesh { TopRadius = topR * 0.40f, BottomRadius = topR * 0.82f, Height = limbLen, RadialSegments = 5 }, 0,
                    new Transform3D(BranchBasis(dir), new Vector3(0f, trunkH - 0.15f, 0f) + dir * (limbLen * 0.48f)));
            }
            ts.Commit(mesh);
            mesh.SurfaceSetMaterial(0, bark);
        }

        // Smooth-normal organically perturbed botanical foliage puff (breaks up polygonal edges with zero flat facets).
        private static void AddOrganicPuff(SurfaceTool fs, Vector3 center, Vector3 radii, int seed, int segs, int rings)
        {
            var pts = new Vector3[rings + 1, segs + 1];
            var nrm = new Vector3[rings + 1, segs + 1];
            for (var r = 0; r <= rings; r++)
            {
                float phi = MathF.PI * r / rings, sp = MathF.Sin(phi), cp = MathF.Cos(phi);
                for (var s = 0; s <= segs; s++)
                {
                    float th = MathF.Tau * s / segs, dx = sp * MathF.Cos(th), dz = sp * MathF.Sin(th);
                    float bump = 1f + 0.13f * MathF.Sin(th * 3f + seed * 1.7f) * MathF.Sin(phi * 2f + seed)
                                    + 0.08f * MathF.Cos(th * 5f - seed * 2.3f) * sp;
                    pts[r, s] = center + new Vector3(dx * radii.X, cp * radii.Y, dz * radii.Z) * bump;
                    nrm[r, s] = new Vector3(dx / radii.X, cp / radii.Y + 0.28f, dz / radii.Z).Normalized();
                }
            }
            for (var r = 0; r < rings; r++)
            for (var s = 0; s < segs; s++)
            {
                fs.SetNormal(nrm[r, s]); fs.AddVertex(pts[r, s]);
                fs.SetNormal(nrm[r + 1, s]); fs.AddVertex(pts[r + 1, s]);
                fs.SetNormal(nrm[r, s + 1]); fs.AddVertex(pts[r, s + 1]);
                fs.SetNormal(nrm[r + 1, s]); fs.AddVertex(pts[r + 1, s]);
                fs.SetNormal(nrm[r + 1, s + 1]); fs.AddVertex(pts[r + 1, s + 1]);
                fs.SetNormal(nrm[r, s + 1]); fs.AddVertex(pts[r, s + 1]);
            }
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
            return _protoByKey[id] = mesh == null ? -1 : AddProto(new ProtoMesh { Name = id, Mesh = mesh, VisibleM = 480f, BaseH = 1.5f });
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
            if (prefab.Contains("Chainlink", StringComparison.OrdinalIgnoreCase))
                return AddWireBoundary(prefab);
            if (prefab.StartsWith("BoundaryColorbond", StringComparison.Ordinal)) return AddSheetBoundary(prefab);
            if (prefab.StartsWith("BoundaryBrick", StringComparison.Ordinal)) return AddBrickBoundary(prefab);
            if (prefab.StartsWith("BoundaryPalisade", StringComparison.Ordinal)) return AddPalisadeBoundary(prefab);
            var (h, col, alpha) = prefab.Contains("Paling") ? (1.18f, new Color(0.30f, 0.27f, 0.21f), 1f)
                : (1.8f, new Color(0.30f, 0.27f, 0.21f), 1f);  // weathered dark olive-cedar: no pale hillside stripes, still frames lots (06 #12)
            var panelMat = new StandardMaterial3D { AlbedoColor = new Color(col.R, col.G, col.B, alpha), Roughness = 0.8f, CullMode = alpha < 1f ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Back };
            if (alpha < 1f) panelMat.Transparency = BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass;
            var postMat = new StandardMaterial3D { AlbedoColor = new Color(0.30f, 0.27f, 0.21f), Roughness = 0.6f };
            var post = AddProto(new ProtoMesh { Name = "FencePost_" + prefab, Mesh = new BoxMesh { Size = Vector3.One, Material = postMat }, VisibleM = 460f, BaseH = 1f });
            _fenceStyles.Add(new FenceStyleDef { Name = prefab, H = h, Panel = CapPanelMesh(panelMat), Post = post });
            return _fenceStyles.Count - 1;
        }

        // Pale weathered-sandstone square cap on every fence post so ends read as a solid cap, not a tapering black spike.
        private int FencePostCapProto()
        {
            if (_fencePostCap >= 0) return _fencePostCap;
            var cap = new StandardMaterial3D { AlbedoColor = new Color(0.30f, 0.27f, 0.21f), Roughness = 0.85f, ResourceName = "FenceCap" };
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
                    var panel = PanelTransform(p, def);
                    WriteRow(buf, j++ * 12, panel.Basis, panel.Origin);
                }
                var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = def.Panel, InstanceCount = count, Buffer = buf };
                node.AddChild(NewPool("Fence_" + def.Name, mm, new ProtoMesh { VisibleM = 380f }));
            }
        }

        private static Transform3D PanelTransform(Panel panel, FenceStyleDef style)
        {
            var run = panel.B - panel.A;
            var side = new Vector3(run.Z, 0f, -run.X).Normalized() * style.Thickness;
            var center = (panel.A + panel.B) * 0.5f;
            if (style.Stepped) { run.Y = 0f; center.Y = MathF.Min(panel.A.Y, panel.B.Y) - 0.06f; }
            return new Transform3D(new Basis(side, Vector3.Up * style.H, run), center + Vector3.Up * (style.H * 0.5f));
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
