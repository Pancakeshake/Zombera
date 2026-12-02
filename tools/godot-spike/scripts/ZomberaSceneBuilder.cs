// ZomberaSceneBuilder.cs — Builds Godot 4 Forward+ 3D environment, procedural terrain mesh,
// ZRM1 conditioned road network mesh, batched city buildings, and dynamic weather/lighting.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Godot;
using Zombera.GodotSpike.WeatherWater;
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
        private ShaderMaterial _terrainMat;
        private StandardMaterial3D _roadMat;
        private GpuParticles3D _rainParticles;

        public int RoadTriangleCount { get; private set; }
        public int RoadJunctionCount { get; private set; }
        public int RenderedBuildingCount { get; private set; }
        public int LoadedKitCount => 0;

        public void BuildWorld(Node3D parent, LoadedWorldSimScene scene, ZomberaAssetPaths paths, Vector2 focus)
        {
            BuildTerrainMesh(parent, scene.Terrain, focus);
            BuildRoadNetworkMesh(parent, scene, focus);
            BuildCityBuildings(parent, scene, focus);
        }

        public void UpdateStreaming(Vector2 focusXZ, float dt) { }
        public void SetBuildingRoofCutaway(int buildingIndex, int maxVisibleFloor) { }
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
                FogDensity = 0.00018f,
                FogAerialPerspective = 0.25f,
                FogSkyAffect = 0.34f,
                VolumetricFogEnabled = true,
                VolumetricFogDensity = 0.00060f,
                VolumetricFogLength = 128f,
                VolumetricFogAlbedo = new Color(0.75f, 0.80f, 0.86f)
            };

            _worldEnv = new WorldEnvironment { Name = "WorldEnvironment", Environment = _env };
            parent.AddChild(_worldEnv);

            _sun = new DirectionalLight3D
            {
                Name = "SunLight",
                ShadowEnabled = true,
                DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits,
                DirectionalShadowSplit1 = 0.06f,
                DirectionalShadowSplit2 = 0.18f,
                DirectionalShadowSplit3 = 0.45f,
                DirectionalShadowMaxDistance = 320f,
                DirectionalShadowBlendSplits = true,
                DirectionalShadowFadeStart = 0.85f,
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
            if (_sun == null || _env == null) return;
            if (_rainParticles != null && focusPos.HasValue)
                _rainParticles.GlobalPosition = focusPos.Value + new Vector3(0f, 32f, 0f);

            var overWater = focusPos.HasValue && focusPos.Value.Y <= WeatherWaterMath.SeaLevel + 2.0f;
            var atmo = WeatherAtmosphereCurve.Evaluate(simHours, weather, overWater);

            _sun.RotationDegrees = new Vector3(atmo.SunPitchDeg, atmo.SunYawDeg, 0f);
            _sun.LightColor = atmo.SunColor;
            _sun.LightEnergy = atmo.SunEnergy;
            _sun.DirectionalShadowBlendSplits = true;
            _sun.DirectionalShadowFadeStart = 0.85f;

            if (_skyMat != null)
            {
                _skyMat.GroundColor = atmo.GroundColor;
                _skyMat.EnergyMultiplier = Mathf.Lerp(1.0f, 0.18f, atmo.NightFactor);
            }
            _env.AmbientLightColor = atmo.AmbientColor;
            _env.AmbientLightEnergy = atmo.AmbientEnergy;
            _env.AmbientLightSkyContribution = atmo.AmbientSkyContribution;
            _env.FogDensity = atmo.FogDensity;
            _env.VolumetricFogDensity = atmo.VolumetricFogDensity;
            _env.FogLightColor = atmo.FogColor;
            _env.FogSkyAffect = atmo.FogSkyAffect;
            _env.FogAerialPerspective = atmo.FogAerialPerspective;
            _env.VolumetricFogAlbedo = atmo.FogColor.Lerp(Colors.White, (1f - atmo.NightFactor) * 0.25f);

            var wetness = weather == WeatherPreset.Storm ? 0.92f : weather == WeatherPreset.Overcast ? 0.25f : 0.0f;
            _terrainMat?.SetShaderParameter("wetness", wetness);
            if (_roadMat != null)
            {
                _roadMat.Roughness = Mathf.Lerp(0.84f, 0.22f, wetness);
                _roadMat.Metallic = Mathf.Lerp(0.02f, 0.14f, wetness);
            }
            if (_rainParticles != null)
                _rainParticles.Emitting = weather == WeatherPreset.Storm;
        }

        public MeshInstance3D BuildTerrainMesh(Node3D parent, WorldTerrainSampler terrain, Vector2 focus, float halfExtent = 520f, float step = 4f)
        {
            var grid = (int)(halfExtent * 2f / step) + 1;
            var vertCount = grid * grid;
            var verts = new Vector3[vertCount];
            var normals = new Vector3[vertCount];
            var uvs = new Vector2[vertCount];

            var startX = focus.X - halfExtent;
            var startZ = focus.Y - halfExtent;
            for (var gz = 0; gz < grid; gz++)
            {
                var wz = startZ + gz * step;
                for (var gx = 0; gx < grid; gx++)
                {
                    var wx = startX + gx * step;
                    var idx = gz * grid + gx;
                    var y = terrain.Sample(wx, wz);
                    verts[idx] = new Vector3(wx, y, wz);
                    uvs[idx] = new Vector2(gx / (float)(grid - 1), gz / (float)(grid - 1));
                }
            }

            ComputeGridNormals(verts, normals, grid);

            var indices = new int[(grid - 1) * (grid - 1) * 6];
            var ptr = 0;
            for (var gz = 0; gz < grid - 1; gz++)
            {
                for (var gx = 0; gx < grid - 1; gx++)
                {
                    var i0 = gz * grid + gx;
                    var i1 = i0 + 1;
                    var i2 = i0 + grid;
                    var i3 = i2 + 1;
                    indices[ptr++] = i0; indices[ptr++] = i1; indices[ptr++] = i2;
                    indices[ptr++] = i1; indices[ptr++] = i3; indices[ptr++] = i2;
                }
            }

            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts;
            arrays[(int)Mesh.ArrayType.Normal] = normals;
            arrays[(int)Mesh.ArrayType.TexUV] = uvs;
            arrays[(int)Mesh.ArrayType.Index] = indices;

            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);

            var shader = ResourceLoader.Load<Shader>("res://shaders/terrain_splat.gdshader");
            _terrainMat = new ShaderMaterial { Shader = shader };

            var node = new MeshInstance3D
            {
                Name = "ZomberaTerrain",
                Mesh = mesh,
                MaterialOverride = _terrainMat
            };
            parent.AddChild(node);
            return node;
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
                wallMm.SetInstanceColor(i, PickWallColor(b, i).SrgbToLinear());

                var roofBasis = rot * Basis.FromScale(new Vector3(w + 0.5f, 0.55f, d + 0.5f));
                roofMm.SetInstanceTransform(i, new Transform3D(roofBasis, new Vector3(b.X, baseY + h + 0.25f, b.Z)));
                roofMm.SetInstanceColor(i, PickRoofColor(b, i).SrgbToLinear());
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

        private static void ComputeGridNormals(Vector3[] verts, Vector3[] normals, int grid)
        {
            for (var gz = 0; gz < grid; gz++)
            {
                var zm = Math.Max(0, gz - 1);
                var zp = Math.Min(grid - 1, gz + 1);
                for (var gx = 0; gx < grid; gx++)
                {
                    var xm = Math.Max(0, gx - 1);
                    var xp = Math.Min(grid - 1, gx + 1);
                    var dx = verts[gz * grid + xp] - verts[gz * grid + xm];
                    var dz = verts[zp * grid + gx] - verts[zm * grid + gx];
                    normals[gz * grid + gx] = dz.Cross(dx).Normalized();
                }
            }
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
