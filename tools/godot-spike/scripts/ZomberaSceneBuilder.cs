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

    public sealed class ZomberaSceneBuilder : IGodotWorldBuilder
    {
        private GodotForwardPlusDirector _director;
        private GodotVfxPool _vfx;
        private GodotTerrainAndWaterBuilder _terrain;
        private GodotKitBuildingStreamer _kits;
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

        // True while terrain tiles or street cells are still loading around the focus (QA waits on it).
        public bool StreamingBusy => (_terrain?.Busy ?? false) || (_street?.Busy ?? false);

        public void BuildWorld(Node3D parent, LoadedWorldSimScene scene, ZomberaAssetPaths paths, Vector2 focus)
        {
            _scene = scene;
            var data = GodotWorldSceneData.Load(paths.SceneJsonPath);
            _terrain = new GodotTerrainAndWaterBuilder(parent, scene, data);
            _director?.SetGround(scene.Terrain);
            _terrain.Update(focus, buildAll: true);
            _roadParent = parent;
            _roadNode = BuildRoadNetworkMesh(parent, scene, focus);
            _roadFocusXZ = focus;
            BuildKitBuildings(parent, scene, paths, data, focus);
            if (_kits == null) BuildCityBuildings(parent, scene, focus);
            if (File.Exists(paths.EdgeKitIndexPath) && data.Buildings.Length > 0)
            {
                var placements = Path.Combine(Path.GetDirectoryName(paths.SceneJsonPath) ?? "", "placements");
                _street = new GodotStreetscapeDresser(parent, new GodotKitLibrary(paths.EdgeKitIndexPath), placements, paths.VehiclesDir, data, scene, focus);
                _street.Update(focus, buildAll: true);
                _director?.SetLampSources(_street.LampHeads.ToArray());
            }
            ApplyAtmosphereNow(_lastSimHours, _lastWeather);
        }

        private void BuildKitBuildings(Node3D parent, LoadedWorldSimScene scene, ZomberaAssetPaths paths, GodotWorldSceneData data, Vector2 focus)
        {
            if (!File.Exists(paths.KitIndexPath) || data.Buildings.Length == 0) return;
            var lib = new GodotKitLibrary(paths.KitIndexPath);
            if (lib.Count == 0) return;
            _kits = new GodotKitBuildingStreamer(parent, lib, data, scene);
            _kits.Update(focus, force: true);
            RenderedBuildingCount = _kits.RenderedCount;
        }

        public void UpdateStreaming(Vector2 focusXZ, float dt) {
            _director?.Tick(dt, focusXZ);
            _vfx?.Tick(dt);
            _terrain?.Update(focusXZ);
            _street?.Update(focusXZ);
            // Roads build once around the city focus (radius 2200m); the dense town sits outside it.
            // Re-stream the deck around the camera so every anchor stands on asphalt, not bare grass.
            if ((focusXZ - _roadFocusXZ).LengthSquared() > 450f * 450f)
            {
                _roadNode?.Free();
                _roadNode = BuildRoadNetworkMesh(_roadParent, _scene, focusXZ, 1200f);
                _roadFocusXZ = focusXZ;
            }
            if (_kits == null) return;
            _kits.SetPlayerWorldPos(focusXZ, _scene?.Terrain);
            _kits.Update(focusXZ);
            RenderedBuildingCount = _kits.RenderedCount;
        }

        public void SetBuildingProxyExcluded(int buildingIndex, bool excluded) => _kits?.SetProxyExcluded(buildingIndex, excluded);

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
        public MeshInstance3D BuildRoadNetworkMesh(Node3D parent, LoadedWorldSimScene scene, Vector2 focus, float radius = 2200f)
        {
            if (_hairpinConditionedScene != scene) { RoadHairpinFilletPass.Condition(scene); _hairpinConditionedScene = scene; }
            var bin = RoadMeshStreamBuilder.BuildBinary(scene, focus.X, focus.Y, radius, out var tris, out var juncs, out _);
            RoadTriangleCount = tris;
            RoadJunctionCount = juncs;

            var node = new MeshInstance3D { Name = "ZomberaRoads", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            if (tris <= 0 || bin.Length < 16 + tris * 27 * 4)
            {
                parent.AddChild(node);
                return node;
            }

            var vertCount = tris * 3;
            var verts = new Vector3[vertCount];
            var norms = new Vector3[vertCount];
            var cols = new Color[vertCount];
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

            RoadHairpinFilletPass.BlendRoadMeshWithTerrain(scene, _terrain?.Grader, focus, radius, ref verts, ref norms, ref cols, ref tris);
            RoadTriangleCount = tris;

            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts;
            arrays[(int)Mesh.ArrayType.Normal] = norms;
            arrays[(int)Mesh.ArrayType.Color] = cols;

            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);

            _roadMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/road_asphalt.gdshader") };

            node.Mesh = mesh;
            node.MaterialOverride = _roadMat;
            parent.AddChild(node);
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
