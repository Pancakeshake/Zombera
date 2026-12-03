// GodotShaderVfxSuite.cs — G48 MicroSplat-grade native Godot 4.7.2 Forward+ shader suite & Vefects/WarFX VFX hub.
// Zero GPU-lock: loads/compiles all 5 .gdshader resources, catalogs real licensed Vefects/KriptoFX/WarFX/MicroSplat
// textures via GodotVfxAssetCatalog, syncs live uniforms from CurrentWeather + G40 WeatherWater, and exposes material factories.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Godot;
using Zombera.GodotSpike.WeatherWater;

namespace Zombera.GodotSpike.ShadersVfx
{
    public enum ProShaderSlot { TerrainPro, RoadPro, BuildingPro, WaterPro, VefectsFlipbook }

    public sealed record ShaderVfxSelfTestResult(
        bool Pass, int ShadersLoaded, bool AllLoadedOk, int VefectsTextures, int WarFxTextureCount,
        int KriptoFxTextures, int TerrainTextures, bool UniformSyncOk, bool BulletHolesOk,
        int ProShadersReady, int WarFxBulletHolesReady, int VefectsFlipbooksReady)
    {
        public string FormatSmokeLine() =>
            $"[ShadersVfx] SelfTest={(Pass ? "PASS" : "FAIL")} Shaders={ShadersLoaded} AllLoadedOk={AllLoadedOk} " +
            $"VefectsTextures={VefectsTextures} WarFxTextureCount={WarFxTextureCount} UniformSyncOk={UniformSyncOk} " +
            $"ProShadersReady={ProShadersReady} WarFxBulletHolesReady={WarFxBulletHolesReady} VefectsFlipbooksReady={VefectsFlipbooksReady}";
    }

    public sealed class GodotShaderVfxSuite : IDisposable
    {
        private static readonly (ProShaderSlot Slot, string ResPath)[] ShaderPaths =
        {
            (ProShaderSlot.TerrainPro, "res://shaders/microsplat_terrain_pro.gdshader"),
            (ProShaderSlot.RoadPro, "res://shaders/road_surface_pro.gdshader"),
            (ProShaderSlot.BuildingPro, "res://shaders/building_weathering_pro.gdshader"),
            (ProShaderSlot.WaterPro, "res://shaders/zombera_water_pro.gdshader"),
            (ProShaderSlot.VefectsFlipbook, "res://shaders/vefects_flipbook_vfx.gdshader"),
        };

        private static readonly StringName ParamWetness = new("wetness");
        private static readonly StringName ParamNightIntensity = new("night_intensity");
        private static readonly StringName ParamSimTime = new("sim_time");
        private static readonly StringName ParamSnowAmount = new("snow_amount");
        private static readonly StringName ParamWindDir = new("wind_dir");
        private static readonly StringName ParamRippleCenter = new("ripple_center");
        private static readonly StringName ParamRippleAge = new("ripple_age");
        private static readonly StringName ParamCols = new("cols");
        private static readonly StringName ParamRows = new("rows");
        private static readonly StringName ParamFps = new("fps");
        private static readonly StringName ParamTintColor = new("tint_color");
        private static readonly StringName ParamEmissionBoost = new("emission_boost");
        private static readonly StringName ParamSoftFadeDist = new("soft_fade_dist");
        private static readonly StringName ParamAlbedoTex = new("albedo_tex");
        private static readonly StringName ParamUseAlbedoTex = new("use_albedo_tex");
        private static readonly StringName ParamFlipbookTex = new("flipbook_tex");
        private static readonly StringName ParamHasSourceTexture = new("has_source_texture");

        private readonly GodotVfxAssetCatalog _catalog = new();
        private readonly Dictionary<ProShaderSlot, Shader> _shaders = new();
        private readonly List<(ProShaderSlot Slot, WeakReference<ShaderMaterial> Ref)> _tracked = new();
        private readonly List<ShaderMaterial> _ownedMaterials = new();
        private readonly GodotVfxDecalAndFlipbookPool _decalPool = new();

        private GodotFrameBudgetGovernor _governor;
        private bool _initialized;
        private float _simTime;
        private float _lastPushedWetness = float.NaN;
        private float _lastPushedSnow = float.NaN;
        private float _lastPushedNight = float.NaN;
        private Vector2 _lastPushedWind = new(float.NaN, float.NaN);
        private int _proShadersReady;

        public float Wetness { get; private set; }
        public float SnowAmount { get; private set; }
        public float NightIntensity { get; private set; }
        public Vector2 WindDir { get; private set; } = new(0.8f, 0.6f);
        public int LoadedShaderCount => _shaders.Count;
        public int ProShadersReady => _proShadersReady;
        public bool AllProShadersReady => _proShadersReady == ShaderPaths.Length;
        public int WarFxTextureCount => _catalog.WarFxTextures.Count;
        public int WarFxBulletHolesReady => _catalog.VerifiedBulletHoleSurfaceCount;
        public bool AllWarFxBulletHolesReady => _catalog.VerifiedBulletHoleSurfaceCount >= GodotVfxAssetCatalog.RequiredBulletHoleSurfaces.Length;
        public int VefectsFlipbooksReady => _catalog.VerifiedFlipbookCategoryCount;
        public GodotVfxAssetCatalog AssetCatalog => _catalog;
        public IReadOnlyList<string> VefectsTextures => _catalog.VefectsTextures;
        public IReadOnlyList<string> KriptoFxTextures => _catalog.KriptoFxTextures;
        public IReadOnlyList<string> WarFxTextures => _catalog.WarFxTextures;
        public IReadOnlyList<string> TerrainTextures => _catalog.TerrainTextures;

        public ShaderMaterial TerrainMaterial { get; private set; }
        public ShaderMaterial RoadMaterial { get; private set; }
        public ShaderMaterial BuildingMaterial { get; private set; }
        public ShaderMaterial WaterMaterial { get; private set; }
        public ShaderMaterial FireFlipbookMaterial { get; private set; }
        public GodotVfxDecalAndFlipbookPool DecalPool => _decalPool;

        public void BindFrameGovernor(GodotFrameBudgetGovernor governor) => _governor = governor;

        public void AttachDecalPool(Node3D parent)
        {
            if (parent == null || _decalPool.IsAttached) return;
            _decalPool.Initialize(parent, CreateBulletHoleMaterial("generic"), FireFlipbookMaterial);
        }

        public bool SpawnBulletHoleDecal(Vector3 pos, Vector3 normal, float scale, Color tint, bool isBurstSpike = false) =>
            _decalPool.SpawnBulletHole(pos, normal, scale, tint, _governor, isBurstSpike);

        public bool SpawnFlipbookDecal(Vector3 pos, float scale, float lifeSec, Color tint, bool isBurstSpike = false) =>
            _decalPool.SpawnFlipbook(pos, scale, lifeSec, tint, _governor, isBurstSpike);

        public void Initialize(ZomberaAssetPaths assetPaths)
        {
            if (_initialized) return;
            _initialized = true;
            var isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);
            LoadAllShaders();
            _catalog.Discover(assetPaths, isHeadless);
            TerrainMaterial = CreateTerrainProMaterial();
            RoadMaterial = CreateRoadProMaterial();
            BuildingMaterial = CreateBuildingProMaterial();
            WaterMaterial = CreateWaterProMaterial();
            FireFlipbookMaterial = CreateVefectsFlipbookMaterial("fire");
            _ownedMaterials.Add(TerrainMaterial);
            _ownedMaterials.Add(RoadMaterial);
            _ownedMaterials.Add(BuildingMaterial);
            _ownedMaterials.Add(WaterMaterial);
            _ownedMaterials.Add(FireFlipbookMaterial);
        }

        public Shader GetShader(ProShaderSlot slot) => _shaders.TryGetValue(slot, out var s) ? s : null;

        public ShaderMaterial CreateTerrainProMaterial()
        {
            var mat = BuildMaterial(ProShaderSlot.TerrainPro);
            if (_catalog.TerrainTextures.Count == 0) return mat;
            var texPath = _catalog.TerrainTextures[0];
            mat.SetMeta("source_texture", texPath);
            var tex = _catalog.TryLoadTexture(texPath);
            if (tex == null) return mat;
            mat.SetShaderParameter(ParamAlbedoTex, tex);
            mat.SetShaderParameter(ParamUseAlbedoTex, true);
            return mat;
        }

        public ShaderMaterial CreateRoadProMaterial() => BuildMaterial(ProShaderSlot.RoadPro);
        public ShaderMaterial CreateBuildingProMaterial() => BuildMaterial(ProShaderSlot.BuildingPro);

        public ShaderMaterial CreateWaterProMaterial()
        {
            var mat = BuildMaterial(ProShaderSlot.WaterPro);
            mat.SetShaderParameter(ParamRippleCenter, Vector3.Zero);
            mat.SetShaderParameter(ParamRippleAge, 99.0f);
            return mat;
        }

        public ShaderMaterial CreateVefectsFlipbookMaterial(string effectKind)
        {
            var preset = GodotVfxAssetCatalog.ResolveFlipbookPreset(effectKind);
            var shaderPath = preset.Category switch
            {
                "fire" => "res://shaders/fire_flame.gdshader",
                "smoke" => "res://shaders/fire_smoke.gdshader",
                "muzzleflash" => "res://shaders/muzzle_flash.gdshader",
                _ => null,
            };
            var mat = BuildMaterial(ProShaderSlot.VefectsFlipbook, shaderPath);
            mat.SetShaderParameter(ParamCols, preset.Cols);
            mat.SetShaderParameter(ParamRows, preset.Rows);
            mat.SetShaderParameter(ParamFps, preset.Fps);
            mat.SetShaderParameter(ParamTintColor, preset.Tint);
            mat.SetShaderParameter(ParamEmissionBoost, preset.EmissionBoost);
            mat.SetShaderParameter(ParamSoftFadeDist, preset.SoftFade);

            var texPath = _catalog.PickEffectTexture(preset.Category);
            if (!string.IsNullOrEmpty(texPath)) mat.SetMeta("source_texture", texPath);
            var tex = _catalog.TryLoadTexture(texPath);
            if (tex != null) mat.SetShaderParameter(ParamFlipbookTex, tex);
            if (shaderPath != null) mat.SetShaderParameter(ParamHasSourceTexture, tex != null);
            return mat;
        }

        public StandardMaterial3D CreateBulletHoleMaterial(string surfaceKind)
        {
            var normalized = GodotVfxAssetCatalog.NormalizeSurfaceKind(surfaceKind);
            var isMetal = normalized == "metal";
            var mat = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                Roughness = isMetal ? 0.38f : 0.86f,
                Metallic = isMetal ? 0.65f : 0.0f,
                AlbedoColor = normalized switch
                {
                    "concrete" => new Color(0.86f, 0.85f, 0.82f, 0.94f),
                    "metal" => new Color(0.74f, 0.78f, 0.82f, 0.96f),
                    "wood" => new Color(0.72f, 0.58f, 0.44f, 0.94f),
                    _ => new Color(0.82f, 0.82f, 0.82f, 0.94f),
                },
            };

            mat.SetMeta("surface_kind", normalized);
            var texPath = _catalog.PickBulletHoleTexture(normalized);
            if (!string.IsNullOrEmpty(texPath))
            {
                mat.SetMeta("source_texture", texPath);
                var tex = _catalog.TryLoadTexture(texPath);
                if (tex != null) mat.AlbedoTexture = tex;
            }
            return mat;
        }

        public void UpdateFromWorld(float dt, WeatherPreset weather, GodotWeatherAndBoatsSystem weatherWater, float simHours)
        {
            var t0 = Stopwatch.GetTimestamp();
            _simTime += Math.Clamp(dt, 0f, 0.25f);
            var season = weatherWater?.Season;
            var wetness = Math.Clamp(MathF.Max(ComputeWeatherWetness(weather), season?.Wetness ?? 0f), 0f, 1f);
            var snow = ComputeSnowAmount(season);
            var night = ComputeNightIntensity(simHours);
            var windMag = weather == WeatherPreset.Storm ? 1.35f : (weather == WeatherPreset.Overcast ? 0.95f : 0.70f);
            var windAngle = 0.62f + MathF.Sin(_simTime * 0.08f) * 0.25f;
            var wind = new Vector2(MathF.Cos(windAngle), MathF.Sin(windAngle)) * windMag;

            ApplyEnvironmentState(wetness, snow, night, wind, _simTime);
            _decalPool.Tick(dt, _governor);
            _governor?.RecordVfxWorkMs(GodotFrameBudgetGovernor.ElapsedMsSince(t0));
        }

        public void ApplyEnvironmentState(
            float wetness, float snowAmount, float nightIntensity, Vector2? windDir = null, float? simTime = null)
        {
            Wetness = Math.Clamp(wetness, 0f, 1f);
            SnowAmount = Math.Clamp(snowAmount, 0f, 1f);
            NightIntensity = Math.Clamp(nightIntensity, 0f, 1f);
            if (windDir.HasValue) WindDir = windDir.Value;
            if (simTime.HasValue) _simTime = simTime.Value;
            PushEnvironmentUniforms();
        }

        public void PushWaterRipple(Vector3 center, float ageSec, bool bypassCull = false)
        {
            if (!bypassCull && _governor != null && !_governor.IsPointVisible(center, 4f)) return;
            var clampedAge = MathF.Max(0f, ageSec);
            for (int i = _tracked.Count - 1; i >= 0; i--)
            {
                if (_tracked[i].Slot != ProShaderSlot.WaterPro) continue;
                if (!_tracked[i].Ref.TryGetTarget(out var mat) || !GodotObject.IsInstanceValid(mat))
                {
                    _tracked.RemoveAt(i);
                    continue;
                }
                mat.SetShaderParameter(ParamRippleCenter, center);
                mat.SetShaderParameter(ParamRippleAge, clampedAge);
            }
        }

        public ShaderVfxSelfTestResult RunHeadlessSelfTest()
        {
            var allLoaded = ValidateAllShadersLoaded();
            var terrainMat = CreateTerrainProMaterial();
            var roadMat = CreateRoadProMaterial();
            var buildingMat = CreateBuildingProMaterial();
            var waterMat = CreateWaterProMaterial();
            var fireMat = CreateVefectsFlipbookMaterial("fire");
            var muzzleMat = CreateVefectsFlipbookMaterial("muzzleflash");

            var uniformSyncOk = VerifyUniformSync(terrainMat, roadMat, buildingMat, waterMat, fireMat, muzzleMat);
            var bulletHolesOk = VerifyBulletHoleMaterials() && GodotVfxDecalAndFlipbookPool.RunPoolSelfTest();
            var flipbooksOk = VerifyFlipbookPresets();
            var texturesOk = _catalog.VefectsTextures.Count > 0 && _catalog.WarFxTextures.Count > 0;
            var proReady = ProShadersReady;
            var holesReady = WarFxBulletHolesReady;
            var flipsReady = VefectsFlipbooksReady;
            var pass = allLoaded && proReady == ShaderPaths.Length &&
                       holesReady == GodotVfxAssetCatalog.RequiredBulletHoleSurfaces.Length &&
                       flipsReady >= 4 && texturesOk && uniformSyncOk && bulletHolesOk && flipbooksOk;

            return new ShaderVfxSelfTestResult(
                pass, _shaders.Count, allLoaded, _catalog.VefectsTextures.Count, _catalog.WarFxTextures.Count,
                _catalog.KriptoFxTextures.Count, _catalog.TerrainTextures.Count, uniformSyncOk, bulletHolesOk,
                proReady, holesReady, flipsReady);
        }

        public void Dispose()
        {
            _decalPool.Dispose();
            _ownedMaterials.Clear();
            _tracked.Clear();
            _catalog.Dispose();
            _shaders.Clear();
            _proShadersReady = 0;
            _governor = null;
            _lastPushedWetness = float.NaN;
            _lastPushedSnow = float.NaN;
            _lastPushedNight = float.NaN;
            _lastPushedWind = new(float.NaN, float.NaN);
            _initialized = false;
        }

        private bool VerifyUniformSync(
            ShaderMaterial terrainMat, ShaderMaterial roadMat, ShaderMaterial buildingMat,
            ShaderMaterial waterMat, ShaderMaterial fireMat, ShaderMaterial muzzleMat)
        {
            var (prevWet, prevSnow, prevNight, prevWind, prevTime) = (Wetness, SnowAmount, NightIntensity, WindDir, _simTime);

            ApplyEnvironmentState(0.90f, 0.0f, 0.0f, new Vector2(1.1f, 0.5f), 12.5f);
            var stormOk = Approx(terrainMat, ParamWetness, 0.90f) && Approx(roadMat, ParamWetness, 0.90f);

            ApplyEnvironmentState(0.15f, 0.85f, 0.0f, new Vector2(0.6f, 0.8f), 18.0f);
            var winterOk = Approx(terrainMat, ParamSnowAmount, 0.85f) && Approx(buildingMat, ParamSnowAmount, 0.85f);

            ApplyEnvironmentState(0.10f, 0.20f, 1.0f, new Vector2(0.7f, 0.7f), 24.0f);
            var nightOk = Approx(buildingMat, ParamNightIntensity, 1.0f) && Approx(waterMat, ParamNightIntensity, 1.0f);

            PushWaterRipple(new Vector3(42f, 0f, -18f), 0.35f, bypassCull: true);
            var rippleOk = Approx(waterMat, ParamRippleAge, 0.35f);
            var vfxOk = fireMat.GetShaderParameter(ParamFps).AsSingle() > 0f && muzzleMat.GetShaderParameter(ParamEmissionBoost).AsSingle() > 0f;

            ApplyEnvironmentState(prevWet, prevSnow, prevNight, prevWind, prevTime);
            return stormOk && winterOk && nightOk && rippleOk && vfxOk;
        }

        private bool VerifyBulletHoleMaterials()
        {
            foreach (var surface in new[] { "Concrete", "Metal", "Wood", "Generic" })
            {
                var mat = CreateBulletHoleMaterial(surface);
                var path = mat.HasMeta("source_texture") ? mat.GetMeta("source_texture").AsString() : "";
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
                if (!Path.GetFileName(path).Contains(surface, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        private bool VerifyFlipbookPresets()
        {
            var validCount = 0;
            foreach (var category in GodotVfxAssetCatalog.CoreFlipbookCategories)
            {
                var mat = CreateVefectsFlipbookMaterial(category);
                if (mat.Shader == null || mat.GetShaderParameter(ParamFps).AsSingle() <= 0f) return false;
                var path = mat.HasMeta("source_texture") ? mat.GetMeta("source_texture").AsString() : "";
                if (!VerifySpriteSource(category, mat, path)) return false;
                if (!string.IsNullOrEmpty(path) && File.Exists(path)) validCount++;
            }
            return validCount >= 4 && GodotVfxAssetCatalog.RejectsUnrelatedFireAndSmokeSources();
        }

        private bool VerifySpriteSource(string category, ShaderMaterial mat, string path) => category switch
        {
            "fire" => MatchesSpriteSource(mat, path, _catalog.WarFxTextures, GodotVfxAssetCatalog.FireTextureName, 2),
            "smoke" => MatchesSpriteSource(mat, path, _catalog.VefectsTextures, GodotVfxAssetCatalog.SmokeTextureName, 1),
            "muzzleflash" => MatchesSpriteSource(mat, path, _catalog.WarFxTextures, GodotVfxAssetCatalog.MuzzleTextureName, 1),
            _ => true
        };

        private static bool MatchesSpriteSource(ShaderMaterial mat, string path, IReadOnlyList<string> files, string name, int tiles)
        {
            var expectedPath = "";
            foreach (var file in files)
            {
                if (!name.Equals(Path.GetFileName(file), StringComparison.OrdinalIgnoreCase)) continue;
                expectedPath = file;
                break;
            }
            return path == expectedPath && mat.GetShaderParameter(ParamCols).AsInt32() == tiles &&
                   mat.GetShaderParameter(ParamRows).AsInt32() == tiles;
        }

        private void LoadAllShaders()
        {
            _shaders.Clear();
            foreach (var (slot, resPath) in ShaderPaths)
            {
                Shader shader = ResourceLoader.Exists(resPath) ? ResourceLoader.Load<Shader>(resPath) : null;
                if (shader == null || string.IsNullOrWhiteSpace(shader.Code))
                {
                    var diskPath = ProjectSettings.GlobalizePath(resPath);
                    if (File.Exists(diskPath)) shader = new Shader { Code = File.ReadAllText(diskPath) };
                }
                if (shader != null) _shaders[slot] = shader;
            }
            _proShadersReady = CountValidProShaders();
        }

        private int CountValidProShaders()
        {
            var count = 0;
            foreach (var (slot, _) in ShaderPaths)
                if (_shaders.TryGetValue(slot, out var shader) && ValidateShaderCode(shader)) count++;
            return count;
        }

        private bool ValidateAllShadersLoaded()
        {
            _proShadersReady = CountValidProShaders();
            return _shaders.Count == ShaderPaths.Length && _proShadersReady == ShaderPaths.Length;
        }

        private static bool ValidateShaderCode(Shader shader)
        {
            if (shader == null || string.IsNullOrWhiteSpace(shader.Code)) return false;
            var code = shader.Code;
            if (!code.Contains("shader_type spatial;", StringComparison.Ordinal)) return false;
            if (code.Contains("global uniform", StringComparison.Ordinal)) return false;
            int depth = 0;
            foreach (char c in code)
            {
                if (c == '{') depth++;
                else if (c == '}') depth--;
                if (depth < 0) return false;
            }
            return depth == 0;
        }

        private ShaderMaterial BuildMaterial(ProShaderSlot slot, string shaderPath = null)
        {
            var shader = shaderPath == null ? GetShader(slot) : ResourceLoader.Load<Shader>(shaderPath);
            var mat = new ShaderMaterial { Shader = shader };
            SyncMaterialUniforms(mat, slot, true, true, true, true);
            _tracked.Add((slot, new WeakReference<ShaderMaterial>(mat)));
            return mat;
        }

        private void PushEnvironmentUniforms()
        {
            var wetDirty = float.IsNaN(_lastPushedWetness) || MathF.Abs(Wetness - _lastPushedWetness) > 1e-4f;
            var snowDirty = float.IsNaN(_lastPushedSnow) || MathF.Abs(SnowAmount - _lastPushedSnow) > 1e-4f;
            var nightDirty = float.IsNaN(_lastPushedNight) || MathF.Abs(NightIntensity - _lastPushedNight) > 1e-4f;
            var windDirty = float.IsNaN(_lastPushedWind.X) || WindDir.DistanceSquaredTo(_lastPushedWind) > 1e-6f;

            for (int i = _tracked.Count - 1; i >= 0; i--)
            {
                if (!_tracked[i].Ref.TryGetTarget(out var mat) || !GodotObject.IsInstanceValid(mat))
                {
                    _tracked.RemoveAt(i);
                    continue;
                }
                SyncMaterialUniforms(mat, _tracked[i].Slot, wetDirty, snowDirty, nightDirty, windDirty);
            }

            if (wetDirty) _lastPushedWetness = Wetness;
            if (snowDirty) _lastPushedSnow = SnowAmount;
            if (nightDirty) _lastPushedNight = NightIntensity;
            if (windDirty) _lastPushedWind = WindDir;
        }

        private void SyncMaterialUniforms(ShaderMaterial mat, ProShaderSlot slot, bool wetDirty, bool snowDirty, bool nightDirty, bool windDirty)
        {
            if (wetDirty) mat.SetShaderParameter(ParamWetness, Wetness);
            if (nightDirty) mat.SetShaderParameter(ParamNightIntensity, NightIntensity);
            mat.SetShaderParameter(ParamSimTime, _simTime);
            if (slot != ProShaderSlot.VefectsFlipbook)
            {
                if (snowDirty) mat.SetShaderParameter(ParamSnowAmount, SnowAmount);
                if (windDirty) mat.SetShaderParameter(ParamWindDir, WindDir);
            }
        }

        private static float ComputeWeatherWetness(WeatherPreset weather) => weather switch
        {
            WeatherPreset.Storm => 0.90f,
            WeatherPreset.Overcast => 0.35f,
            _ => 0.0f,
        };

        private static float ComputeSnowAmount(SeasonState season)
        {
            if (season == null) return 0f;
            return season.Current == Season.Winter ? MathF.Max(0.85f, season.Snow) : Math.Clamp(season.Snow, 0f, 1f);
        }

        private static float ComputeNightIntensity(float simHours)
        {
            var h = ((simHours % 24f) + 24f) % 24f;
            if (h >= 20.5f || h <= 5.0f) return 1.0f;
            if (h >= 7.5f && h <= 17.5f) return 0.0f;
            if (h > 17.5f) return Math.Clamp((h - 17.5f) / 3.0f, 0f, 1f);
            return Math.Clamp((7.5f - h) / 2.5f, 0f, 1f);
        }

        private static bool Approx(ShaderMaterial mat, StringName param, float expected) =>
            MathF.Abs(mat.GetShaderParameter(param).AsSingle() - expected) < 0.01f;
    }
}
