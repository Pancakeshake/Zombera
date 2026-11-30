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
        private DirectionalLight3D _sun;
        private WorldEnvironment _worldEnv;
        private Godot.Environment _env;
        private PhysicalSkyMaterial _skyMat;
        private GodotTerrainAndWaterBuilder _terrain;
        private GodotKitBuildingStreamer _kits;
        private GodotStreetscapeDresser _street;
        private LoadedWorldSimScene _scene;
        private float _lastSimHours = 10.5f;
        private WeatherPreset _lastWeather = WeatherPreset.Clear;
        private StandardMaterial3D _roadMat;
        private GpuParticles3D _rainParticles;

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
            _terrain.Update(focus, buildAll: true);
            BuildRoadNetworkMesh(parent, scene, focus);
            BuildKitBuildings(parent, scene, paths, data, focus);
            if (_kits == null) BuildCityBuildings(parent, scene, focus);
            if (File.Exists(paths.EdgeKitIndexPath) && data.Buildings.Length > 0)
            {
                var placements = Path.Combine(Path.GetDirectoryName(paths.SceneJsonPath) ?? "", "placements");
                _street = new GodotStreetscapeDresser(parent, new GodotKitLibrary(paths.EdgeKitIndexPath), placements, paths.VehiclesDir, data, scene);
                _street.Update(focus, buildAll: true);
            }
            ApplyAtmosphere(_lastSimHours, _lastWeather);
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

        public void UpdateStreaming(Vector2 focusXZ, float dt)
        {
            _terrain?.Update(focusXZ);
            _street?.Update(focusXZ);
            if (_kits == null) return;
            _kits.Update(focusXZ);
            RenderedBuildingCount = _kits.RenderedCount;
        }

        public void SetBuildingRoofCutaway(int buildingIndex, int maxVisibleFloor) =>
            _kits?.SetRoofCutaway(_scene, buildingIndex, maxVisibleFloor);
        public void TriggerVfxEvent(string kind, Vector3 worldPos, float scale = 1f) { }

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
            _skyMat = new PhysicalSkyMaterial
            {
                RayleighCoefficient = 2.0f,
                MieCoefficient = 0.006f,
                Turbidity = 8.0f,
                SunDiskScale = 1.2f,
                GroundColor = new Color(0.16f, 0.17f, 0.14f)
            };

            var sky = new Sky { SkyMaterial = _skyMat };
            _env = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Sky,
                Sky = sky,
                AmbientLightSource = Godot.Environment.AmbientSource.Sky,
                AmbientLightSkyContribution = 0.78f,
                TonemapMode = Godot.Environment.ToneMapper.Aces,
                TonemapExposure = 1.05f,
                SsaoEnabled = true,
                SsaoRadius = 1.4f,
                SsaoIntensity = 1.3f,
                GlowEnabled = true,
                GlowIntensity = 0.45f,
                GlowBloom = 0.12f,
                FogEnabled = true,
                FogLightColor = new Color(0.68f, 0.76f, 0.86f),
                FogDensity = 0.0012f,
                VolumetricFogEnabled = true,
                VolumetricFogDensity = 0.0035f,
                VolumetricFogAlbedo = new Color(0.75f, 0.80f, 0.86f)
            };

            _worldEnv = new WorldEnvironment { Name = "WorldEnvironment", Environment = _env };
            parent.AddChild(_worldEnv);

            _sun = new DirectionalLight3D
            {
                Name = "SunLight",
                ShadowEnabled = true,
                DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits,
                DirectionalShadowMaxDistance = 320f,
                DirectionalShadowBlendSplits = true,
                ShadowBias = 0.03f,
                ShadowNormalBias = 1.4f,
                LightEnergy = 1.8f,
                LightColor = new Color(1.0f, 0.96f, 0.88f)
            };
            parent.AddChild(_sun);
            BuildRainParticles(parent);
            ApplyAtmosphere(10.5f, WeatherPreset.Clear);
        }

        public void ApplyGraphicsPreset(bool highQuality)
        {
            if (_env == null || _sun == null) return;
            _env.SsaoEnabled = highQuality;
            _env.VolumetricFogEnabled = highQuality;
            _env.GlowEnabled = highQuality;
            _sun.DirectionalShadowMode = highQuality
                ? DirectionalLight3D.ShadowMode.Parallel4Splits
                : DirectionalLight3D.ShadowMode.Parallel2Splits;
            _sun.DirectionalShadowMaxDistance = highQuality ? 320f : 180f;
        }

        public void ApplyAtmosphere(float simHours, WeatherPreset weather, Vector3? focusPos = null)
        {
            _lastSimHours = simHours;
            _lastWeather = weather;
            if (_sun == null || _env == null) return;
            if (_rainParticles != null && focusPos.HasValue)
                _rainParticles.GlobalPosition = focusPos.Value + new Vector3(0f, 32f, 0f);

            var h = ((simHours % 24f) + 24f) % 24f;
            var dayAngle = (h - 6f) / 12f * Mathf.Pi;
            var elev = Mathf.Sin(dayAngle);
            var isDay = elev > -0.05f;
            var pitchDeg = isDay ? Mathf.Lerp(-8f, -68f, Mathf.Clamp(elev, 0f, 1f)) : -35f;
            var yawDeg = Mathf.Lerp(-120f, 120f, Mathf.Clamp((h - 6f) / 12f, 0f, 1f));
            _sun.RotationDegrees = new Vector3(pitchDeg, yawDeg, 0f);

            var sunset = 1f - Mathf.Clamp(Mathf.Abs(elev) * 2.5f, 0f, 1f);
            var weatherDim = weather == WeatherPreset.Storm ? 0.36f : weather == WeatherPreset.Overcast ? 0.62f : 1.0f;
            var sunCol = isDay
                ? new Color(1.0f, 0.96f, 0.88f).Lerp(new Color(1.0f, 0.56f, 0.28f), sunset * 0.75f)
                : new Color(0.45f, 0.56f, 0.85f);

            _sun.LightColor = sunCol;
            _sun.LightEnergy = (isDay ? Mathf.Lerp(0.45f, 2.0f, Mathf.Clamp(elev, 0f, 1f)) : 0.22f) * weatherDim;

            _env.FogDensity = weather == WeatherPreset.Storm ? 0.0052f : weather == WeatherPreset.Overcast ? 0.0026f : 0.0010f;
            _env.VolumetricFogDensity = weather == WeatherPreset.Storm ? 0.014f : weather == WeatherPreset.Overcast ? 0.006f : 0.0022f;
            _env.FogLightColor = weather == WeatherPreset.Storm
                ? new Color(0.28f, 0.33f, 0.40f)
                : isDay ? new Color(0.70f, 0.78f, 0.88f) : new Color(0.08f, 0.11f, 0.18f);

            var wetness = weather == WeatherPreset.Storm ? 0.92f : weather == WeatherPreset.Overcast ? 0.25f : 0.0f;
            _terrain?.SetWetness(wetness);
            _kits?.SetNight(isDay ? 0f : 1f);
            _street?.SetWind(weather == WeatherPreset.Storm ? 1f : weather == WeatherPreset.Overcast ? 0.5f : 0.25f);
            if (_roadMat != null)
            {
                _roadMat.Roughness = Mathf.Lerp(0.84f, 0.22f, wetness);
                _roadMat.Metallic = Mathf.Lerp(0.02f, 0.14f, wetness);
            }
            if (_rainParticles != null)
                _rainParticles.Emitting = weather == WeatherPreset.Storm;
        }

        public MeshInstance3D BuildRoadNetworkMesh(Node3D parent, LoadedWorldSimScene scene, Vector2 focus, float radius = 560f)
        {
            var bin = RoadMeshStreamBuilder.BuildBinary(scene, focus.X, focus.Y, radius, out var tris, out var juncs, out _);
            RoadTriangleCount = tris;
            RoadJunctionCount = juncs;

            var node = new MeshInstance3D { Name = "ZomberaRoads" };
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
                norms[i] = new Vector3(nx, MathF.Abs(ny) < 0.01f ? 1f : ny, nz).Normalized();
                cols[i] = new Color(r, g, b);
            }

            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts;
            arrays[(int)Mesh.ArrayType.Normal] = norms;
            arrays[(int)Mesh.ArrayType.Color] = cols;

            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);

            _roadMat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                Roughness = 0.84f,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            };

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
                wallMm.SetInstanceColor(i, PickWallColor(b, i));

                var roofBasis = rot * Basis.FromScale(new Vector3(w + 0.5f, 0.55f, d + 0.5f));
                roofMm.SetInstanceTransform(i, new Transform3D(roofBasis, new Vector3(b.X, baseY + h + 0.25f, b.Z)));
                roofMm.SetInstanceColor(i, PickRoofColor(b, i));
            }

            var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.82f };
            parent.AddChild(new MultiMeshInstance3D { Name = "CityBuildingWalls", Multimesh = wallMm, MaterialOverride = mat });
            parent.AddChild(new MultiMeshInstance3D { Name = "CityBuildingRoofs", Multimesh = roofMm, MaterialOverride = mat });
        }

        private void BuildRainParticles(Node3D parent)
        {
            var proc = new ParticleProcessMaterial
            {
                EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box,
                EmissionBoxExtents = new Vector3(45f, 2f, 45f),
                Direction = new Vector3(0.12f, -1f, 0.05f),
                Spread = 3f,
                InitialVelocityMin = 24f,
                InitialVelocityMax = 32f,
                Gravity = new Vector3(0f, -12f, 0f)
            };

            var streak = new BoxMesh { Size = new Vector3(0.03f, 0.9f, 0.03f) };
            streak.Material = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.75f, 0.85f, 0.95f, 0.42f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
            };

            _rainParticles = new GpuParticles3D
            {
                Name = "StormRain",
                Amount = 1400,
                Lifetime = 1.3f,
                Emitting = false,
                ProcessMaterial = proc,
                DrawPass1 = streak,
                VisibilityAabb = new Aabb(new Vector3(-60f, -45f, -60f), new Vector3(120f, 60f, 120f))
            };
            parent.AddChild(_rainParticles);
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
