#nullable enable
// UnityEnvironmentCatalog.cs — Read-only parser for Zombera's live Unity WorldEnvironmentProfile.asset
// (Enviro 3 weather states, fog visibility/density curves, clouds, night floor) and MicroSplat
// TerrainLayer assets (diffuse PNG/JPG paths + tile sizes) without ever modifying Assets/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace ZomberaOrchHub.WorldSim.Playtest
{
    public sealed class UnityWeatherFogDto
    {
        public float VisibilityMeters { get; set; } = 300f;
        public float ColorBlend { get; set; } = 1f;
        public float Layer1Fraction { get; set; } = 0.7f;
        public float FogHeight { get; set; }
        public float FogHeightFalloff { get; set; } = 0.012f;
        public float NightColorR { get; set; } = 0.1f;
        public float NightColorG { get; set; } = 0.12f;
        public float NightColorB { get; set; } = 0.16f;
        public List<float> DensityCurveHours { get; set; } = new();
        public List<float> DensityCurveValues { get; set; } = new();
    }

    public sealed class UnityWeatherPresetDto
    {
        public string WeatherId { get; set; } = "";
        public string EnviroTypeName { get; set; } = "";
        public float Rain01 { get; set; }
        public float LightDim01 { get; set; }
        public float TransitionGameMinutes { get; set; } = 30f;
        public UnityWeatherFogDto Fog { get; set; } = new();
    }

    public sealed class UnityMicroSplatLayerDto
    {
        public string Key { get; set; } = "";
        public string SemanticName { get; set; } = "";
        public int LayerIndex { get; set; }
        public float TileSize { get; set; } = 22.22f;
        public string DiffusePath { get; set; } = "";
        public bool IsInfrastructure { get; set; }
    }

    public sealed class UnityEnvironmentManifest
    {
        public string LoadedUtc { get; set; } = "";
        public string StartingWeatherId { get; set; } = "Clear";
        public float DefaultTimeOfDayHours { get; set; } = 10f;
        public float CycleLengthMinutes { get; set; } = 40f;
        public float VolumetricCloudCoverage { get; set; } = 0.45f;
        public float CirrusCloudAlpha { get; set; } = 0.35f;
        public float CirrusCloudCoverage { get; set; } = 0.30f;
        public float BaseFogDensity { get; set; } = 0.034f;
        public float BaseFogHeightFalloff { get; set; } = 0.012f;
        public List<UnityWeatherPresetDto> WeatherPresets { get; set; } = new();
        public List<UnityMicroSplatLayerDto> MicroSplatLayers { get; set; } = new();
        public Dictionary<string, string> EnviroTextures { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> BuildingTextures { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public static class UnityEnvironmentCatalog
    {
        private static readonly Regex TileRx = new(@"m_TileSize:\s*\{x:\s*([0-9.]+)", RegexOptions.Compiled);

        private static readonly string[] AllowedEnvPrefixes =
        {
            "Assets/02_Shared/Textures/Generic/",
            "Assets/01_Game/02_World/Terrain/Textures/",
            "Assets/03_ThirdParty/Enviro 3 - Sky and Weather/Textures/"
        };

        private static readonly (string Key, string Semantic, int Idx, float Tile, bool Infra, string RelPath, string LayerHint)[] LayerSpecs =
        {
            ("grassGreen", "GrassGreen", 0, 22.22f, false, "Assets/02_Shared/Textures/Generic/Grass/Grass-Green/grass_ground_68_22_basecolor_diffuse.png", "microsplat_layer_grass_ground_68_22_basecolor_diffuse_0.terrainlayer"),
            ("grassYellow", "GrassYellow", 1, 22.22f, false, "Assets/02_Shared/Textures/Generic/Grass/Grass_2/grass_ground_68_26_basecolor_diffuse.png", "microsplat_layer_grass_ground_68_26_basecolor_diffuse_1.terrainlayer"),
            ("forestFloor", "ForestFloor", 24, 22.22f, false, "Assets/02_Shared/Textures/Generic/Forest/Forrest/dry_forest_ground_60_59_basecolor_diffuse.png", "microsplat_layer_dry_forest_ground_60_59_basecolor_diffuse_24.terrainlayer"),
            ("dirt", "Dirt", 12, 22.22f, false, "Assets/01_Game/02_World/Terrain/Textures/dirt_albedo.png", "microsplat_layer_dirt_albedo_12.terrainlayer"),
            ("mud", "Mud", 5, 22.22f, false, "Assets/02_Shared/Textures/Generic/Mud/Mud/mud_66_66_basecolor_diffuse.png", "microsplat_layer_mud_66_66_basecolor_diffuse_5.terrainlayer"),
            ("sand", "Sand", 2, 22.22f, false, "Assets/02_Shared/Textures/Generic/Sand/Beach_sand/beach_sand_59_52_basecolor_diffuse.png", "microsplat_layer_beach_sand_59_52_basecolor_diffuse_15.terrainlayer"),
            ("cliffBright", "CliffBright", 6, 22.22f, false, "Assets/02_Shared/Textures/Generic/Rock/Grey rocky cliff/grey_rocky_cliff_66_74_basecolor_diffuse.png", "microsplat_layer_grey_rocky_cliff_66_74_basecolor_diffuse_6.terrainlayer"),
            ("cliffDark", "CliffDark", 7, 22.22f, false, "Assets/02_Shared/Textures/Generic/Rock/Dark_grey_cliff/dark_rock_68_28_basecolor_diffuse.png", "microsplat_layer_dark_rock_68_28_basecolor_diffuse_7.terrainlayer"),
            ("snow", "Snow", 10, 22.22f, false, "Assets/02_Shared/Textures/Generic/Snow/snow-1/snow_66_31_basecolor_diffuse.png", "microsplat_layer_snow_66_31_basecolor_diffuse_4.terrainlayer"),
            ("asphalt", "Asphalt", 13, 4f, true, "Assets/01_Game/02_World/Terrain/Textures/clean_asphalt_diff_2k.jpg", "microsplat_layer_Asphalt_13.terrainlayer"),
            ("roughConcrete", "RoughConcrete", 14, 3f, true, "Assets/02_Shared/Textures/Generic/Concrete/rough_concrete_diff_2k.jpg", "microsplat_layer_RoughConcrete_14.terrainlayer"),
            ("concreteTiles", "ConcreteTiles", 15, 2f, true, "Assets/02_Shared/Textures/Generic/Concrete/concrete_tiles_02_diff_2k.jpg", "microsplat_layer_ConcreteTiles_15.terrainlayer")
        };

        private static readonly (string Key, string RelPath)[] EnviroTexSpecs =
        {
            ("cirrus", "Assets/03_ThirdParty/Enviro 3 - Sky and Weather/Textures/tex_enviro_cirrus.png"),
            ("flatClouds", "Assets/03_ThirdParty/Enviro 3 - Sky and Weather/Textures/tex_enviro_flat_base.png"),
            ("flatDetail", "Assets/03_ThirdParty/Enviro 3 - Sky and Weather/Textures/tex_enviro_flat_detail.png"),
            ("stars", "Assets/03_ThirdParty/Enviro 3 - Sky and Weather/Textures/cube_enviro_stars.png"),
            ("sun", "Assets/03_ThirdParty/Enviro 3 - Sky and Weather/Textures/Enviro_Sun_Tex.png"),
            ("rainParticle", "Assets/03_ThirdParty/Enviro 3 - Sky and Weather/Textures/enviro_rain_particles.png"),
            ("snowParticle", "Assets/03_ThirdParty/Enviro 3 - Sky and Weather/Textures/enviro_snow_particles.png")
        };

        private static readonly (string Key, string RelPath)[] BuildingTexSpecs =
        {
            ("woodFloor", "Assets/02_Shared/Textures/Generic/Wood/brown_planks_08_diff_2k.jpg"),
            ("darkWood", "Assets/02_Shared/Textures/Generic/Wood/dark_wood_diff_2k.jpg"),
            ("tileFloor", "Assets/02_Shared/Textures/Generic/Tile/granite_tile_04_diff_2k.jpg"),
            ("carpetFloor", "Assets/02_Shared/Textures/Generic/Fabric/dirty_carpet_diff_2k.jpg"),
            ("plasterWall", "Assets/02_Shared/Textures/Generic/Plaster/painted_plaster_wall_diff_2k.jpg"),
            ("redBrick", "Assets/02_Shared/Textures/Generic/Brick/red_brick_diff_2k.jpg"),
            ("corrugatedRoof", "Assets/02_Shared/Textures/Generic/Metal/corrugated_iron_02_diff_2k.jpg"),
            ("concreteFloor", "Assets/02_Shared/Textures/Generic/Concrete/Fresh_Concrete/fresh_concrete_67_46_basecolor_diffuse.png")
        };

        public static UnityEnvironmentManifest Load(string repoRoot)
        {
            var root = string.IsNullOrWhiteSpace(repoRoot) ? @"A:\Zombera" : repoRoot;
            var manifest = new UnityEnvironmentManifest { LoadedUtc = DateTime.UtcNow.ToString("o") };

            ParseWorldEnvironmentProfile(root, manifest);
            PopulateMicroSplatLayers(root, manifest);
            PopulateEnviroTextures(root, manifest);
            PopulateBuildingTextures(root, manifest);

            if (manifest.WeatherPresets.Count == 0) SeedFallbackPresets(manifest);
            return manifest;
        }

        public static bool TryResolveSafeEnvAssetPath(
            string repoRoot, string? relPath, out string fullPath, out string mime)
        {
            fullPath = "";
            mime = "";
            if (string.IsNullOrWhiteSpace(relPath)) return false;

            var clean = relPath.Replace('\\', '/').TrimStart('/');
            if (clean.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(clean)) return false;
            if (!IsAllowedPrefix(clean)) return false;

            var ext = Path.GetExtension(clean).ToLowerInvariant();
            mime = ext switch
            {
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                _ => ""
            };
            if (string.IsNullOrEmpty(mime)) return false;

            var rootFull = Path.GetFullPath(string.IsNullOrWhiteSpace(repoRoot) ? @"A:\Zombera" : repoRoot);
            var candidate = Path.GetFullPath(Path.Combine(rootFull, clean.Replace('/', Path.DirectorySeparatorChar)));
            if (!candidate.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) return false;
            if (!File.Exists(candidate)) return false;

            fullPath = candidate;
            return true;
        }

        private static bool IsAllowedPrefix(string relPath)
        {
            foreach (var p in AllowedEnvPrefixes)
                if (relPath.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static void PopulateMicroSplatLayers(string root, UnityEnvironmentManifest manifest)
        {
            var layerDir = Path.Combine(root, @"Assets\01_Game\02_World\Terrain\Materials\Microsplat");
            foreach (var (key, sem, idx, defTile, infra, rel, layerHint) in LayerSpecs)
            {
                var fullTex = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(fullTex)) continue;
                var tile = ReadLayerTileSize(Path.Combine(layerDir, layerHint), defTile);
                manifest.MicroSplatLayers.Add(new UnityMicroSplatLayerDto
                {
                    Key = key,
                    SemanticName = sem,
                    LayerIndex = idx,
                    TileSize = tile,
                    DiffusePath = rel,
                    IsInfrastructure = infra
                });
            }
        }

        private static float ReadLayerTileSize(string layerPath, float fallback)
        {
            if (!File.Exists(layerPath)) return fallback;
            try
            {
                var m = TileRx.Match(File.ReadAllText(layerPath));
                if (m.Success && float.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var val) && val > 0.1f)
                    return val;
            }
            catch { }
            return fallback;
        }

        private static void PopulateEnviroTextures(string root, UnityEnvironmentManifest manifest)
        {
            foreach (var (key, rel) in EnviroTexSpecs)
            {
                var full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(full)) manifest.EnviroTextures[key] = rel;
            }
        }

        private static void PopulateBuildingTextures(string root, UnityEnvironmentManifest manifest)
        {
            foreach (var (key, rel) in BuildingTexSpecs)
            {
                var full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(full)) manifest.BuildingTextures[key] = rel;
            }
        }

        private static void ParseWorldEnvironmentProfile(string root, UnityEnvironmentManifest manifest)
        {
            var path = Path.Combine(root, @"Assets\02_Shared\ScriptableObjects\World\Profiles\WorldEnvironmentProfile.asset");
            if (!File.Exists(path)) return;

            var lines = File.ReadAllLines(path);
            UnityWeatherPresetDto? cur = null;
            var inTuning = false;
            var curveMode = 0; // 1 = hours, 2 = values

            foreach (var raw in lines)
            {
                var t = raw.Trim();
                if (TryParseTopScalar(t, manifest, ref inTuning, ref cur, ref curveMode)) continue;
                if (!inTuning) continue;

                if (t.StartsWith("- WeatherId:", StringComparison.Ordinal))
                {
                    cur = new UnityWeatherPresetDto { WeatherId = ValAfter(t, "- WeatherId:") };
                    manifest.WeatherPresets.Add(cur);
                    curveMode = 0;
                    continue;
                }
                if (cur == null) continue;
                ParseWeatherLine(t, cur, ref curveMode);
            }
        }

        private static bool TryParseTopScalar(
            string t, UnityEnvironmentManifest m, ref bool inTuning, ref UnityWeatherPresetDto? cur, ref int curveMode)
        {
            if (t == "weatherTuning:") { inTuning = true; cur = null; curveMode = 0; return true; }
            if (t.StartsWith("startingWeatherId:", StringComparison.Ordinal)) { m.StartingWeatherId = ValAfter(t, "startingWeatherId:"); return true; }
            if (t.StartsWith("simulateTime:", StringComparison.Ordinal)) { inTuning = false; cur = null; curveMode = 0; return true; }
            if (t.StartsWith("timeOfDayHours:", StringComparison.Ordinal)) { m.DefaultTimeOfDayHours = ParseFloat(ValAfter(t, "timeOfDayHours:"), 10f); return true; }
            if (t.StartsWith("cycleLengthInMinutes:", StringComparison.Ordinal)) { m.CycleLengthMinutes = ParseFloat(ValAfter(t, "cycleLengthInMinutes:"), 40f); return true; }
            if (t.StartsWith("fogDensity:", StringComparison.Ordinal)) { m.BaseFogDensity = ParseFloat(ValAfter(t, "fogDensity:"), 0.034f); return true; }
            if (t.StartsWith("fogHeightFalloff:", StringComparison.Ordinal)) { m.BaseFogHeightFalloff = ParseFloat(ValAfter(t, "fogHeightFalloff:"), 0.012f); return true; }
            if (t.StartsWith("volumetricCloudCoverage:", StringComparison.Ordinal)) { m.VolumetricCloudCoverage = ParseFloat(ValAfter(t, "volumetricCloudCoverage:"), 0.45f); return true; }
            if (t.StartsWith("cirrusCloudAlpha:", StringComparison.Ordinal)) { m.CirrusCloudAlpha = ParseFloat(ValAfter(t, "cirrusCloudAlpha:"), 0.35f); return true; }
            if (t.StartsWith("cirrusCloudCoverage:", StringComparison.Ordinal)) { m.CirrusCloudCoverage = ParseFloat(ValAfter(t, "cirrusCloudCoverage:"), 0.3f); return true; }
            return false;
        }

        private static void ParseWeatherLine(string t, UnityWeatherPresetDto cur, ref int curveMode)
        {
            if (t == "DensityCurveHours:") { curveMode = 1; return; }
            if (t == "DensityCurveValues:") { curveMode = 2; return; }
            if (curveMode > 0 && t.StartsWith("- ", StringComparison.Ordinal))
            {
                var num = ParseFloat(t[2..], 0f);
                if (curveMode == 1) cur.Fog.DensityCurveHours.Add(num);
                else cur.Fog.DensityCurveValues.Add(num);
                return;
            }
            curveMode = 0;
            if (t.StartsWith("EnviroTypeName:", StringComparison.Ordinal)) cur.EnviroTypeName = ValAfter(t, "EnviroTypeName:");
            else if (t.StartsWith("Rain01:", StringComparison.Ordinal)) cur.Rain01 = ParseFloat(ValAfter(t, "Rain01:"), 0f);
            else if (t.StartsWith("LightDim01:", StringComparison.Ordinal)) cur.LightDim01 = ParseFloat(ValAfter(t, "LightDim01:"), 0f);
            else if (t.StartsWith("TransitionGameMinutes:", StringComparison.Ordinal)) cur.TransitionGameMinutes = ParseFloat(ValAfter(t, "TransitionGameMinutes:"), 30f);
            else if (t.StartsWith("VisibilityMeters:", StringComparison.Ordinal)) cur.Fog.VisibilityMeters = ParseFloat(ValAfter(t, "VisibilityMeters:"), 300f);
            else if (t.StartsWith("ColorBlend:", StringComparison.Ordinal)) cur.Fog.ColorBlend = ParseFloat(ValAfter(t, "ColorBlend:"), 1f);
            else if (t.StartsWith("Layer1Fraction:", StringComparison.Ordinal)) cur.Fog.Layer1Fraction = ParseFloat(ValAfter(t, "Layer1Fraction:"), 0.7f);
            else if (t.StartsWith("NightColorR:", StringComparison.Ordinal)) cur.Fog.NightColorR = ParseFloat(ValAfter(t, "NightColorR:"), 0.1f);
            else if (t.StartsWith("NightColorG:", StringComparison.Ordinal)) cur.Fog.NightColorG = ParseFloat(ValAfter(t, "NightColorG:"), 0.12f);
            else if (t.StartsWith("NightColorB:", StringComparison.Ordinal)) cur.Fog.NightColorB = ParseFloat(ValAfter(t, "NightColorB:"), 0.16f);
        }

        private static void SeedFallbackPresets(UnityEnvironmentManifest m)
        {
            m.WeatherPresets.Add(new UnityWeatherPresetDto { WeatherId = "Clear", EnviroTypeName = "Clear Sky", Rain01 = 0f, LightDim01 = 0f, Fog = new() { VisibilityMeters = 300f } });
            m.WeatherPresets.Add(new UnityWeatherPresetDto { WeatherId = "Cloudy", EnviroTypeName = "Cloudy 1", Rain01 = 0f, LightDim01 = 0.25f, Fog = new() { VisibilityMeters = 250f } });
            m.WeatherPresets.Add(new UnityWeatherPresetDto { WeatherId = "Rain", EnviroTypeName = "Rain", Rain01 = 0.7f, LightDim01 = 0.45f, Fog = new() { VisibilityMeters = 180f } });
            m.WeatherPresets.Add(new UnityWeatherPresetDto { WeatherId = "Storm", EnviroTypeName = "Storm", Rain01 = 1f, LightDim01 = 0.65f, Fog = new() { VisibilityMeters = 120f } });
            m.WeatherPresets.Add(new UnityWeatherPresetDto { WeatherId = "Foggy", EnviroTypeName = "Foggy", Rain01 = 0f, LightDim01 = 0.35f, Fog = new() { VisibilityMeters = 60f } });
            m.WeatherPresets.Add(new UnityWeatherPresetDto { WeatherId = "Snow", EnviroTypeName = "Snow", Rain01 = 0f, LightDim01 = 0.3f, Fog = new() { VisibilityMeters = 200f } });
        }

        private static string ValAfter(string line, string prefix) => line[prefix.Length..].Trim();

        private static float ParseFloat(string raw, float def) =>
            float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : def;
    }
}
