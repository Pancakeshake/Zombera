// GodotShaderVfxSuite.cs — G48 MicroSplat-grade native Godot 4.7.2 Forward+ shader suite & Vefects/WarFX VFX hub.
// Zero GPU-lock: loads/compiles all 5 .gdshader resources, catalogs real licensed Vefects/KriptoFX/WarFX/MicroSplat
// textures via GodotVfxAssetCatalog, syncs live uniforms from CurrentWeather + G40 WeatherWater, and exposes material factories.

using System;
using System.Collections.Generic;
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

        private readonly GodotVfxAssetCatalog _catalog = new();
        private readonly Dictionary<ProShaderSlot, Shader> _shaders = new();
        private readonly List<(ProShaderSlot Slot, WeakReference<ShaderMaterial> Ref)> _tracked = new();
        private readonly List<ShaderMaterial> _ownedMaterials = new();

        private bool _initialized;
        private float _simTime;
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
            _ownedMaterials.AddRange(new[] { TerrainMaterial, RoadMaterial, BuildingMaterial, WaterMaterial, FireFlipbookMaterial });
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
            mat.SetShaderParameter("albedo_tex", tex);
            mat.SetShaderParameter("use_albedo_tex", true);
            return mat;
        }

        public ShaderMaterial CreateRoadProMaterial() => BuildMaterial(ProShaderSlot.RoadPro);
        public ShaderMaterial CreateBuildingProMaterial() => BuildMaterial(ProShaderSlot.BuildingPro);

        public ShaderMaterial CreateWaterProMaterial()
        {
            var mat = BuildMaterial(ProShaderSlot.WaterPro);
            mat.SetShaderParameter("ripple_center", Vector3.Zero);
            mat.SetShaderParameter("ripple_age", 99.0f);
            return mat;
        }

        public ShaderMaterial CreateVefectsFlipbookMaterial(string effectKind)
        {
            var preset = GodotVfxAssetCatalog.ResolveFlipbookPreset(effectKind);
            var mat = BuildMaterial(ProShaderSlot.VefectsFlipbook);
            mat.SetShaderParameter("cols", preset.Cols);
            mat.SetShaderParameter("rows", preset.Rows);
            mat.SetShaderParameter("fps", preset.Fps);
            mat.SetShaderParameter("tint_color", preset.Tint);
            mat.SetShaderParameter("emission_boost", preset.EmissionBoost);
            mat.SetShaderParameter("soft_fade_dist", preset.SoftFade);

            var texPath = _catalog.PickEffectTexture(preset.Category);
            if (!string.IsNullOrEmpty(texPath))
            {
                mat.SetMeta("source_texture", texPath);
                var tex = _catalog.TryLoadTexture(texPath);
                if (tex != null) mat.SetShaderParameter("flipbook_tex", tex);
            }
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
            _simTime += Math.Clamp(dt, 0f, 0.25f);
            var season = weatherWater?.Season;
            var wetness = Math.Clamp(MathF.Max(ComputeWeatherWetness(weather), season?.Wetness ?? 0f), 0f, 1f);
            var snow = ComputeSnowAmount(season);
            var night = ComputeNightIntensity(simHours);
            var windMag = weather == WeatherPreset.Storm ? 1.35f : (weather == WeatherPreset.Overcast ? 0.95f : 0.70f);
            var windAngle = 0.62f + MathF.Sin(_simTime * 0.08f) * 0.25f;
            var wind = new Vector2(MathF.Cos(windAngle), MathF.Sin(windAngle)) * windMag;

            ApplyEnvironmentState(wetness, snow, night, wind, _simTime);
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

        public void PushWaterRipple(Vector3 center, float ageSec)
        {
            for (int i = _tracked.Count - 1; i >= 0; i--)
            {
                if (_tracked[i].Slot != ProShaderSlot.WaterPro) continue;
                if (!_tracked[i].Ref.TryGetTarget(out var mat) || !GodotObject.IsInstanceValid(mat))
                {
                    _tracked.RemoveAt(i);
                    continue;
                }
                mat.SetShaderParameter("ripple_center", center);
                mat.SetShaderParameter("ripple_age", MathF.Max(0f, ageSec));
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
            var bulletHolesOk = VerifyBulletHoleMaterials();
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
            _ownedMaterials.Clear();
            _tracked.Clear();
            _catalog.Dispose();
            _shaders.Clear();
            _proShadersReady = 0;
            _initialized = false;
        }

        private bool VerifyUniformSync(
            ShaderMaterial terrainMat, ShaderMaterial roadMat, ShaderMaterial buildingMat,
            ShaderMaterial waterMat, ShaderMaterial fireMat, ShaderMaterial muzzleMat)
        {
            var (prevWet, prevSnow, prevNight, prevWind, prevTime) = (Wetness, SnowAmount, NightIntensity, WindDir, _simTime);

            ApplyEnvironmentState(0.90f, 0.0f, 0.0f, new Vector2(1.1f, 0.5f), 12.5f);
            var stormOk = Approx(terrainMat, "wetness", 0.90f) && Approx(roadMat, "wetness", 0.90f);

            ApplyEnvironmentState(0.15f, 0.85f, 0.0f, new Vector2(0.6f, 0.8f), 18.0f);
            var winterOk = Approx(terrainMat, "snow_amount", 0.85f) && Approx(buildingMat, "snow_amount", 0.85f);

            ApplyEnvironmentState(0.10f, 0.20f, 1.0f, new Vector2(0.7f, 0.7f), 24.0f);
            var nightOk = Approx(buildingMat, "night_intensity", 1.0f) && Approx(waterMat, "night_intensity", 1.0f);

            PushWaterRipple(new Vector3(42f, 0f, -18f), 0.35f);
            var rippleOk = Approx(waterMat, "ripple_age", 0.35f);
            var vfxOk = fireMat.GetShaderParameter("fps").AsSingle() > 0f && muzzleMat.GetShaderParameter("emission_boost").AsSingle() > 0f;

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
                if (mat.Shader == null || mat.GetShaderParameter("fps").AsSingle() <= 0f) return false;
                var path = mat.HasMeta("source_texture") ? mat.GetMeta("source_texture").AsString() : "";
                if (!string.IsNullOrEmpty(path) && File.Exists(path)) validCount++;
            }
            return validCount >= 4;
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

        private ShaderMaterial BuildMaterial(ProShaderSlot slot)
        {
            var mat = new ShaderMaterial();
            if (_shaders.TryGetValue(slot, out var shader)) mat.Shader = shader;
            SyncMaterialUniforms(mat, slot);
            _tracked.Add((slot, new WeakReference<ShaderMaterial>(mat)));
            return mat;
        }

        private void PushEnvironmentUniforms()
        {
            for (int i = _tracked.Count - 1; i >= 0; i--)
            {
                if (!_tracked[i].Ref.TryGetTarget(out var mat) || !GodotObject.IsInstanceValid(mat))
                {
                    _tracked.RemoveAt(i);
                    continue;
                }
                SyncMaterialUniforms(mat, _tracked[i].Slot);
            }
        }

        private void SyncMaterialUniforms(ShaderMaterial mat, ProShaderSlot slot)
        {
            mat.SetShaderParameter("wetness", Wetness);
            mat.SetShaderParameter("night_intensity", NightIntensity);
            mat.SetShaderParameter("sim_time", _simTime);
            if (slot != ProShaderSlot.VefectsFlipbook)
            {
                mat.SetShaderParameter("snow_amount", SnowAmount);
                mat.SetShaderParameter("wind_dir", WindDir);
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

        private static bool Approx(ShaderMaterial mat, string param, float expected) =>
            MathF.Abs(mat.GetShaderParameter(param).AsSingle() - expected) < 0.01f;
    }
}
