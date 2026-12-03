// ZomberaSceneBuilder.cs — Builds Godot 4 Forward+ 3D environment, procedural terrain mesh,
// ZRM1 conditioned road network mesh, batched city buildings, and dynamic weather/lighting.

using System;
using System.IO;
using System.Buffers.Binary;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public enum WeatherPreset { Clear, Overcast, Storm }

    public sealed partial class ZomberaSceneBuilder : IGodotWorldBuilder
    {
        private GodotForwardPlusDirector _director;
        private GodotVfxPool _vfx;
        private GodotTerrainAndWaterBuilder _terrain;
        private GodotKitBuildingStreamer _kits;
        internal GodotKitBuildingStreamer BuildingKits => _kits;
        private GodotStreetscapeDresser _street;
        private LoadedWorldSimScene _scene;
        private LoadedWorldSimScene _hairpinConditionedScene;
        private const float AtmosphereStepH = 0.02f;
        private float _lastSimHours = 10.5f;
        private WeatherPreset _lastWeather = WeatherPreset.Clear;
        private ShaderMaterial _roadMat;
        private MeshInstance3D _roadNode;
        private Node3D _roadParent;
        private Vector2 _roadFocusXZ = new Vector2(float.MaxValue, float.MaxValue);

        public int RoadTriangleCount { get; private set; }
        public int RoadJunctionCount { get; private set; }
        public int RenderedBuildingCount { get; private set; }
        public int LoadedKitCount => _kits?.LoadedKitCount ?? 0;

        internal bool BoatHitsSeaStack(Vector3 from, Vector3 to) => _terrain?.SeaStacks.BlocksBoat(from, to) == true;

        internal bool TrySampleWaterSurface(float x, float z, out float y, out bool inlandWater)
        {
            y = 0f;
            inlandWater = false;
            return _terrain?.TrySampleWaterSurface(x, z, out y, out inlandWater) == true;
        }

        // True while terrain tiles or street cells are still loading around the focus (QA waits on it).
        public bool StreamingBusy => (_terrain?.Busy ?? false) || (_street?.Busy ?? false) || (Railway?.Busy ?? false);

        public void BuildWorld(Node3D parent, LoadedWorldSimScene scene, ZomberaAssetPaths paths, Vector2 focus)
        {
            _scene = scene;
            var bwSw = System.Diagnostics.Stopwatch.StartNew();
            var data = GodotWorldSceneData.Load(paths.SceneJsonPath);
            var bwSceneMs = bwSw.ElapsedMilliseconds; bwSw.Restart();
            var edgeKit = BuildTerrainAndRoutes(parent, scene, data, paths, focus);
            var bwTerrainMs = bwSw.ElapsedMilliseconds; bwSw.Restart();
            if (_hairpinConditionedScene != scene)
            {
                GodotRoadHairpinDiskCache.ConditionOrRestore(scene, typeof(RoadHairpinFilletPass), RoadHairpinFilletPass.Condition, out _, out _);
                _hairpinConditionedScene = scene;
            }
            BuildKitBuildings(parent, scene, paths, data, focus);
            if (_kits == null) BuildCityBuildings(parent, scene, focus);
            var bwKitsMs = bwSw.ElapsedMilliseconds; bwSw.Restart();
            _residentialAccess = data.ResidentialAccess = new ResidentialStreetAccess(scene, data, _terrain?.Grader,
                _kits == null ? null : _kits.FrontFootpathEntry, _kits == null ? null : _kits.PrepareStreetEntrances,
                _kits == null ? null : _kits.AlternateFootpathEntries);
            _residentialAccess.WriteAudit();
            _roadParent = parent;
            if (edgeKit != null && data.Buildings.Length > 0)
            {
                var placements = Path.Combine(Path.GetDirectoryName(paths.SceneJsonPath) ?? "", "placements");
                _street = new GodotStreetscapeDresser(parent, edgeKit, placements, paths.VehiclesDir, data, scene, focus, _kits, _terrain.Grader);
                _director?.SetLampSources(_street.LampHeads.ToArray());
            }
            var bwStreetMs = bwSw.ElapsedMilliseconds; bwSw.Restart();
            _roadNode = BuildRoadNetworkMesh(parent, scene, focus);
            _roadFocusXZ = focus;
            var bwRoadMs = bwSw.ElapsedMilliseconds; bwSw.Restart();
            _street?.Update(focus, buildAll: true);
            ApplyAtmosphereNow(_lastSimHours, _lastWeather);
            GD.Print($"[BUILD_WORLD_PROFILE] sceneJsonMs={bwSceneMs} terrainMs={bwTerrainMs} roadMs={bwRoadMs} kitsMs={bwKitsMs} streetMs={bwStreetMs} atmoMs={bwSw.ElapsedMilliseconds}");
        }

        private static bool IsKitMeshCacheDisabled() =>
            string.Equals(System.Environment.GetEnvironmentVariable("ZOMBERA_DISABLE_WORLDSIM_CACHE"), "1", StringComparison.Ordinal) ||
            string.Equals(System.Environment.GetEnvironmentVariable("ZOMBERA_DISABLE_KIT_MESH_CACHE"), "1", StringComparison.Ordinal);

        private const string RoadMeshFormatVersion = "ZRD1-GEOM-v3.6";

        // EXP-072: Geometry-only SHA256 road cache fingerprint hashing ONLY RoadHairpinFilletPass*.cs,
        // GodotWorldSceneData.cs, RoadMeshStreamBuilder*.cs, WorldSim counts & RoadMeshFormatVersion
        // (NEVER hashes ZomberaSceneBuilder.cs, eliminating false 12.2s misses from non-road edits!).
        public static string ComputeRoadGeomOnlyFingerprint(LoadedWorldSimScene scene, Vector2 focus, float radius, out string fpSummary)
        {
            var scriptsDir = Godot.ProjectSettings.GlobalizePath("res://scripts");
            var worldDir = string.IsNullOrEmpty(scriptsDir) ? "" : Path.Combine(scriptsDir, "World");
            var spikeDir = string.IsNullOrEmpty(scriptsDir) ? null : Path.GetDirectoryName(scriptsDir);
            var toolsDir = string.IsNullOrEmpty(spikeDir) ? null : Path.GetDirectoryName(spikeDir);
            var wsDir = string.IsNullOrEmpty(toolsDir) ? "" : Path.Combine(toolsDir, "orch-hub", "src", "ZomberaOrchHub.WorldSim");
            return ComputeRoadGeomOnlyFingerprintFromDirs(scene, focus, radius, worldDir, wsDir, out fpSummary);
        }

        public static string ComputeRoadGeomOnlyFingerprintFromDirs(LoadedWorldSimScene scene, Vector2 focus, float radius, string worldDir, string wsDir, out string fpSummary)
        {
            int fxB = (int)MathF.Round(focus.X / 100f), fzB = (int)MathF.Round(focus.Y / 100f), radI = (int)MathF.Round(radius);
            using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            GodotWorldSceneData.AppendCoastalGrade(sha, scene);
            sha.AppendData(System.Text.Encoding.UTF8.GetBytes($"{RoadMeshFormatVersion}|seed={scene?.Seed ?? 0}|r={scene?.Polylines?.Count ?? 0}|b={scene?.Buildings?.Count ?? 0}|c={scene?.Cities?.Count ?? 0}|fx={fxB}|fz={fzB}|rad={radI}\n"));
            var srcCount = 0;
            if (!string.IsNullOrEmpty(worldDir) && Directory.Exists(worldDir))
            {
                var hp = Directory.GetFiles(worldDir, "RoadHairpinFilletPass*.cs", SearchOption.TopDirectoryOnly);
                Array.Sort(hp, StringComparer.OrdinalIgnoreCase);
                foreach (var f in hp) { AppendRoadGeomFileHash(sha, "World/" + Path.GetFileName(f), f); srcCount++; }
                var graders = Directory.GetFiles(worldDir, "GodotLotGrader*.cs", SearchOption.TopDirectoryOnly);
                Array.Sort(graders, StringComparer.OrdinalIgnoreCase);
                foreach (var file in graders) { AppendRoadGeomFileHash(sha, "World/" + Path.GetFileName(file), file); srcCount++; }
                foreach (var file in new[] { "GodotWorldSceneData.cs", "GodotRoadShoulderGround.cs", "../WorldCache/GodotTerrainFastBuild.cs" })
                {
                    var path = Path.Combine(worldDir, file);
                    if (File.Exists(path)) { AppendRoadGeomFileHash(sha, file, path); srcCount++; }
                }
            }
            if (!string.IsNullOrEmpty(wsDir) && Directory.Exists(wsDir))
            {
                var rms = Directory.GetFiles(wsDir, "RoadMeshStreamBuilder*.cs", SearchOption.TopDirectoryOnly);
                Array.Sort(rms, StringComparer.OrdinalIgnoreCase);
                foreach (var f in rms) { AppendRoadGeomFileHash(sha, "WorldSim/" + Path.GetFileName(f), f); srcCount++; }
            }
            fpSummary = $"{RoadMeshFormatVersion} fx={fxB} fz={fzB} rad={radI} src={srcCount}";
            return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
        }

        private static void AppendRoadGeomFileHash(System.Security.Cryptography.IncrementalHash sha, string label, string path)
        {
            var txt = File.ReadAllText(path).Replace("\r\n", "\n");
            sha.AppendData(System.Text.Encoding.UTF8.GetBytes($"road-geom:{label}:{txt.Length}\n{txt}\n"));
        }

        private void BuildKitBuildings(Node3D parent, LoadedWorldSimScene scene, ZomberaAssetPaths paths, GodotWorldSceneData data, Vector2 focus)
        {
            if (!File.Exists(paths.KitIndexPath) || data.Buildings.Length == 0) return;
            var lib = new GodotKitLibrary(paths.KitIndexPath);
            if (lib.Count == 0) return;
            if (!IsKitMeshCacheDisabled())
                lib.SavedExteriors = new KitExteriorDiskCache(Path.Combine(GodotRoadMeshDiskCache.ResolveCacheDirectory(), "kit-mesh-res"), lib.ArchitectureFingerprint);
            _kits = new GodotKitBuildingStreamer(parent, lib, data, scene, _terrain.SampleEntrySurface);
            _kits.Update(focus, force: true);
            GD.Print($"[KitMeshCache] exterior hits={lib.SavedExteriors?.Hits ?? 0} saved={lib.SavedExteriors?.Saves ?? 0} warmMs={lib.SavedExteriors?.ReadMs ?? 0} loadedKits={_kits.LoadedKitCount}");
            RenderedBuildingCount = _kits.RenderedCount;
        }

        public void UpdateStreaming(Vector2 focusXZ, float dt) {
            _director?.Tick(dt, focusXZ);
            _vfx?.Tick(dt);
            _terrain?.Update(focusXZ);
            Railway?.Update(focusXZ);
            // Roads build once around the city focus (radius 2200m); the dense town sits outside it.
            // Re-stream the deck around the camera so every anchor stands on asphalt, not bare grass.
            if ((focusXZ - _roadFocusXZ).LengthSquared() > 450f * 450f)
            {
                _roadNode?.Free();
                _roadNode = BuildRoadNetworkMesh(_roadParent, _scene, focusXZ, 1200f);
                _roadFocusXZ = focusXZ;
            }
            _street?.Update(focusXZ);
            if (_kits == null) return;
            _kits.SetPlayerWorldPos(focusXZ, _scene?.Terrain);
            _kits.Update(focusXZ);
            RenderedBuildingCount = _kits.RenderedCount;
        }

        public void SetBuildingProxyExcluded(int buildingIndex, bool excluded) => _kits?.SetProxyExcluded(buildingIndex, excluded);

        internal bool FitAuthoredEntrances(EnterableBuildingProxy proxy) =>
            _kits?.FitAuthoredEntrances(_scene, proxy) == true;

        internal void UpdateActiveEntranceMasks(IReadOnlyList<EnterableBuildingProxy> proxies) =>
            _kits?.UpdateActiveEntranceMasks(proxies);

        public void SetBuildingRoofCutaway(int buildingIndex, int maxVisibleFloor) =>
            _kits?.SetRoofCutaway(_scene, buildingIndex, maxVisibleFloor);
        public void TriggerVfxEvent(string kind, Vector3 worldPos, float scale = 1f) => _vfx?.Trigger(kind, worldPos, scale);

        public Vector2 ComputeCityFocus(LoadedWorldSimScene scene)
        {
            if (scene.Buildings == null || scene.Buildings.Count == 0)
                return Vector2.Zero;

            var xs = new float[scene.Buildings.Count];
            var zs = new float[scene.Buildings.Count];
            for (var i = 0; i < scene.Buildings.Count; i++)
            {
                xs[i] = scene.Buildings[i].X;
                zs[i] = scene.Buildings[i].Z;
            }
            Array.Sort(xs);
            Array.Sort(zs);
            return new Vector2(xs[xs.Length / 2], zs[zs.Length / 2]);
        }

        public void BuildLightingAndSky(Node3D parent)
        {
            _director = new GodotForwardPlusDirector(parent);
            _vfx = new GodotVfxPool(parent) { Lightning = _director.Strike };
            ApplyAtmosphereNow(10.5f, WeatherPreset.Clear);
        }

        public void ApplyGraphicsPreset(bool highQuality) => _director?.ApplyGraphicsPreset(highQuality);

        // Called every frame with a slowly advancing sim clock: re-aiming the sun re-renders the sky radiance and
        // rewrites environment/material state, so only apply after ~1 game-minute of change or a weather switch.
        public void ApplyAtmosphere(float simHours, WeatherPreset weather, Vector3? focusPos = null)
        {
            if (focusPos.HasValue) _kits?.SetPlayerWorldPos(focusPos.Value + new Vector3(0f, 1.1f, 0f));
            if (weather == _lastWeather && Mathf.Abs(simHours - _lastSimHours) < AtmosphereStepH) return;
            ApplyAtmosphereNow(simHours, weather);
        }

        private void ApplyAtmosphereNow(float simHours, WeatherPreset weather)
        {
            _lastSimHours = simHours;
            _lastWeather = weather;
            if (_director == null) return;
            _director.ApplyAtmosphere(simHours, weather);
            var isDay = _director.IsDay;
            var wetness = weather == WeatherPreset.Storm ? 0.92f : weather == WeatherPreset.Overcast ? 0.25f : 0.0f;
            _terrain?.SetWetness(wetness);
            _kits?.SetWetness(wetness);
            _kits?.SetNight(isDay ? 0f : 1f);
            _street?.SetNightShopGlow(!isDay || wetness > 0.25f);
            _street?.SetWind(weather == WeatherPreset.Storm ? 1f : weather == WeatherPreset.Overcast ? 0.5f : 0.25f);
            if (_roadMat == null) return;
            _roadMat.SetShaderParameter("rain_wetness", wetness);
        }

        // 2200f = RoadMeshStreamBuilder radius clamp ceiling: covers the whole town so the dense cluster (QA shot target) gets paved streets, not grass.
        private ResidentialStreetAccess _residentialAccess;

        public MeshInstance3D BuildRoadNetworkMesh(Node3D parent, LoadedWorldSimScene scene, Vector2 focus, float radius = 2200f)
        {
            var rdSw = System.Diagnostics.Stopwatch.StartNew(); long rdHairpinMs = 0;
            if (_hairpinConditionedScene != scene) { GodotRoadHairpinDiskCache.ConditionOrRestore(scene, typeof(RoadHairpinFilletPass), RoadHairpinFilletPass.Condition, out rdHairpinMs, out _); _hairpinConditionedScene = scene; }
            rdSw.Restart();
            var node = new MeshInstance3D { Name = "ZomberaRoads", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            var rdCacheDir = GodotRoadMeshDiskCache.ResolveCacheDirectory();
            var rdFp = ComputeRoadGeomOnlyFingerprint(scene, focus, radius, out var rdFpSum);
            if (_residentialAccess != null)
                rdFp = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rdFp + _residentialAccess.Fingerprint))).ToLowerInvariant();
            Vector3[] verts; Vector3[] norms; Color[] cols; int tris; int juncs;
            if (GodotRoadMeshDiskCache.TryLoad(rdCacheDir, rdFp, out var rdHit, out var rdHitMs))
            {
                RoadTriangleCount = tris = rdHit.Tris; RoadJunctionCount = juncs = rdHit.Juncs;
                verts = rdHit.Verts; norms = rdHit.Norms; cols = rdHit.Cols;
                GD.Print($"[RoadMeshCache] HIT road-{rdFp.Substring(0, 16)}.zrd1 ({rdHit.FileBytes / 1048576.0:F2} MB, tris={tris}, juncs={juncs}) in {rdHitMs} ms");
                if (tris <= 0) { parent.AddChild(node); return node; }
            }
            else
            {
            var ground = _terrain?.Grader == null ? null : new GodotRoadShoulderGround(scene.Terrain, _terrain.Grader);
            var contact = ground == null ? null : new RoadMeshStreamBuilder.ShoulderSurface(ground.HeightAt, GodotRoadShoulderGround.StepM);
            var bin = RoadMeshStreamBuilder.BuildBinary(scene, focus.X, focus.Y, radius, out tris, out juncs, out _, contact, _residentialAccess?.Frontages);
            RoadTriangleCount = tris;
            RoadJunctionCount = juncs;

            if (tris <= 0 || bin.Length < 16 + tris * 27 * 4)
            {
                parent.AddChild(node);
                return node;
            }

            var vertCount = tris * 3;
            verts = new Vector3[vertCount];
            norms = new Vector3[vertCount];
            cols = new Color[vertCount];
            var span = bin.AsSpan(16);

            for (var i = 0; i < vertCount; i++)
            {
                var off = i * 36;
                var x = BinaryPrimitives.ReadSingleLittleEndian(span.Slice(off, 4));
                var y = BinaryPrimitives.ReadSingleLittleEndian(span.Slice(off + 4, 4)) + 0.08f;
                var z = BinaryPrimitives.ReadSingleLittleEndian(span.Slice(off + 8, 4));
                var nx = BinaryPrimitives.ReadSingleLittleEndian(span.Slice(off + 12, 4));
                var ny = BinaryPrimitives.ReadSingleLittleEndian(span.Slice(off + 16, 4));
                var nz = BinaryPrimitives.ReadSingleLittleEndian(span.Slice(off + 20, 4));
                var r = BinaryPrimitives.ReadSingleLittleEndian(span.Slice(off + 24, 4));
                var g = BinaryPrimitives.ReadSingleLittleEndian(span.Slice(off + 28, 4));
                var b = BinaryPrimitives.ReadSingleLittleEndian(span.Slice(off + 32, 4));
                verts[i] = new Vector3(x, y, z);
                norms[i] = new Vector3(nx, ny, nz);
                // Floor dark asphalt so daylight/moonlit road reads above pitch-black; leave bright lane paint/curbs crisp.
                if (MathF.Max(r, MathF.Max(g, b)) < 0.5f)
                {
                    r = MathF.Max(r, 0.22f); g = MathF.Max(g, 0.22f); b = MathF.Max(b, 0.22f);
                }
                cols[i] = new Color(r, g, b);
            }

            // Road strips arrive with mixed winding. Flat road/sidewalk decks get a forced +Y shading normal; steep
            // curb/guardrail/embankment faces keep the orch-hub's real 3D outward normal so their raised 3D detail
            // survives. Degenerate acute "folded return" slivers near junctions collapse to a point either way.
            for (var t = 0; t + 2 < vertCount; t += 3)
            {
                var fn = (verts[t + 1] - verts[t]).Cross(verts[t + 2] - verts[t]);
                var nlen = norms[t].Length();
                var steep = nlen > 1e-4f && MathF.Abs(norms[t].Y) < 0.65f * nlen;
                if (steep)
                {
                    // Vertical curb/guardrail face: only re-wind the strongly up/down-facing ones, never the side walls.
                    if (fn.Y > 0f && MathF.Abs(fn.Y) > 0.35f * fn.Length())
                    {
                        (verts[t + 1], verts[t + 2]) = (verts[t + 2], verts[t + 1]);
                        (cols[t + 1], cols[t + 2]) = (cols[t + 2], cols[t + 1]);
                        (norms[t + 1], norms[t + 2]) = (norms[t + 2], norms[t + 1]);
                        fn = -fn;
                    }
                    if (fn.Length() < 1e-3f) { verts[t + 1] = verts[t]; verts[t + 2] = verts[t]; }
                    norms[t] = norms[t].Normalized(); norms[t + 1] = norms[t + 1].Normalized(); norms[t + 2] = norms[t + 2].Normalized();
                }
                else
                {
                    if (fn.Y > 0f)
                    {
                        (verts[t + 1], verts[t + 2]) = (verts[t + 2], verts[t + 1]);
                        (cols[t + 1], cols[t + 2]) = (cols[t + 2], cols[t + 1]);
                        fn = -fn;
                    }
                    if (fn.Length() < 1e-3f) { verts[t + 1] = verts[t]; verts[t + 2] = verts[t]; }
                    norms[t] = norms[t + 1] = norms[t + 2] = Vector3.Up;
                }
            }

            RoadHairpinFilletPass.BlendRoadMeshWithTerrain(scene, _terrain?.Grader, focus, radius, ref verts, ref norms, ref cols, ref tris, ground == null ? null : ground.HeightAt);
            if (GodotRoadMeshDiskCache.Save(rdCacheDir, rdFp, tris, juncs, verts, norms, cols, out var rdSaveMs, out var rdBytes))
                GD.Print($"[RoadMeshCache] MISS ({rdFpSum}) SAVED road-{rdFp.Substring(0, 16)}.zrd1 ({rdBytes / 1048576.0:F2} MB) in {rdSaveMs} ms");
            }

            RoadTriangleCount = tris;
            _residentialAccess?.FitCrossings(verts,norms,cols,focus,radius);
            var railCuts = Railway?.FitRoadCrossings(scene, focus, radius, verts, cols);
            _street?.FitTransitDecks(focus,radius,verts,norms);
            var rdDataMs = rdSw.ElapsedMilliseconds; rdSw.Restart();
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts;
            arrays[(int)Mesh.ArrayType.Normal] = norms;
            arrays[(int)Mesh.ArrayType.Color] = cols;
            if (railCuts != null) arrays[(int)Mesh.ArrayType.TexUV] = railCuts;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);

            _roadMat = GD.Load<ShaderMaterial>("res://assets/shared_surface_library/Ground/road_network.tres");

            node.Mesh = mesh;
            mesh.SurfaceSetMaterial(0, _roadMat);
            _residentialAccess?.AddPaving(mesh, focus, radius);
            parent.AddChild(node);
            GD.Print($"[ROAD_PROFILE] radius={radius:F0} tris={tris} hairpinMs={rdHairpinMs} dataMs={rdDataMs} uploadMs={rdSw.ElapsedMilliseconds} totalMs={rdHairpinMs + rdDataMs + rdSw.ElapsedMilliseconds}");
            return node;
        }

        public void BuildCityBuildings(Node3D parent, LoadedWorldSimScene scene, Vector2 focus, float radius = 560f)
        {
            if (scene.Buildings == null || scene.Buildings.Count == 0) return;
            var r2 = radius * radius;
            var filtered = new List<WorldSimBuildingMeta>(512);
            foreach (var b in scene.Buildings)
            {
                var dx = b.X - focus.X;
                var dz = b.Z - focus.Y;
                if (dx * dx + dz * dz <= r2)
                    filtered.Add(b);
            }

            RenderedBuildingCount = filtered.Count;
            if (filtered.Count == 0) return;

            var wallMm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = filtered.Count,
                Mesh = new BoxMesh { Size = Vector3.One }
            };
            var roofMm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = filtered.Count,
                Mesh = new BoxMesh { Size = Vector3.One }
            };

            for (var i = 0; i < filtered.Count; i++)
            {
                var b = filtered[i];
                var groundY = scene.Terrain.Sample(b.X, b.Z);
                var foundationSink = 1.6f;
                var baseY = groundY - foundationSink;
                var w = Math.Clamp(b.Width, 4f, 65f);
                var d = Math.Clamp(b.Depth, 4f, 65f);
                var h = Math.Clamp(b.Height, 3.8f, 34f) + foundationSink;

                var rot = Basis.FromEuler(new Vector3(0f, -b.YawRad, 0f));
                var wallBasis = rot * Basis.FromScale(new Vector3(w, h, d));
                wallMm.SetInstanceTransform(i, new Transform3D(wallBasis, new Vector3(b.X, baseY + h * 0.5f, b.Z)));
                wallMm.SetInstanceColor(i, PickWallColor(b, i).SrgbToLinear());

                var roofBasis = rot * Basis.FromScale(new Vector3(w + 0.5f, 0.55f, d + 0.5f));
                roofMm.SetInstanceTransform(i, new Transform3D(roofBasis, new Vector3(b.X, baseY + h + 0.25f, b.Z)));
                roofMm.SetInstanceColor(i, PickRoofColor(b, i).SrgbToLinear());
            }

            var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.82f };
            parent.AddChild(new MultiMeshInstance3D { Name = "CityBuildingWalls", Multimesh = wallMm, MaterialOverride = mat });
            parent.AddChild(new MultiMeshInstance3D { Name = "CityBuildingRoofs", Multimesh = roofMm, MaterialOverride = mat });
        }

        private static Color PickWallColor(WorldSimBuildingMeta b, int idx)
        {
            var use = b.Use ?? "";
            var jitter = ((idx * 37) % 11 - 5) * 0.012f;
            if (use.Contains("Commercial", StringComparison.OrdinalIgnoreCase))
                return new Color(0.56f + jitter, 0.58f + jitter, 0.62f + jitter);
            if (use.Contains("Industrial", StringComparison.OrdinalIgnoreCase))
                return new Color(0.44f + jitter, 0.42f + jitter, 0.40f + jitter);
            return new Color(0.70f + jitter, 0.64f + jitter, 0.56f + jitter);
        }

        private static Color PickRoofColor(WorldSimBuildingMeta b, int idx)
        {
            var use = b.Use ?? "";
            if (use.Contains("Commercial", StringComparison.OrdinalIgnoreCase))
                return new Color(0.24f, 0.26f, 0.29f);
            return (idx % 3) switch
            {
                0 => new Color(0.32f, 0.20f, 0.17f),
                1 => new Color(0.23f, 0.25f, 0.28f),
                _ => new Color(0.36f, 0.29f, 0.22f)
            };
        }
    }
}
