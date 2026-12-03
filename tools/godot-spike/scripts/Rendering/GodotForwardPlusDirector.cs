// GodotForwardPlusDirector.cs — G4 Forward+ look: physical sky, SDFGI bounce light, 4-split CSM sun (moon at night),
// depth + volumetric fog with sun god-rays, storm rain with ground splashes and lightning flashes.
// Pooled night street-lamp and headlight lights: GodotForwardPlusDirector.Lights.cs.

using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotForwardPlusDirector
    {
        private const double FlashS = 0.22;
        private static readonly Color DayFog = new(0.66f, 0.75f, 0.86f);
        private static readonly Color LowSunFog = new(0.93f, 0.70f, 0.48f);
        private static readonly Color NightFog = new(0.06f, 0.08f, 0.13f);
        private static readonly Color StormFog = new(0.36f, 0.40f, 0.45f);
        private static readonly Color DayAmbient = new(0.30f, 0.36f, 0.46f);
        private static readonly Color GoldenAmbient = new(0.72f, 0.78f, 0.90f);
        private static readonly Color NightAmbient = new(0.25f, 0.31f, 0.44f);
        private static readonly Color DaySkyGround = new(0.20f, 0.21f, 0.18f);
        private static readonly Color GoldenSkyGround = new(0.38f, 0.31f, 0.24f);

        private readonly Node3D _sceneRoot;
        private readonly Godot.Environment _env;
        private readonly PhysicalSkyMaterial _sky;
        private readonly ShaderMaterial _stormSky;
        private readonly DirectionalLight3D _sun;
        private readonly DirectionalLight3D _skyFill;
        private readonly GpuParticles3D _rain;
        private readonly GpuParticles3D _splash;
        private readonly RandomNumberGenerator _rng = new();
        private WorldTerrainSampler _ground;
        private WeatherPreset _weather;
        private float _sunEnergy;
        private float _sunYaw;
        private double _flash;
        private double _nextStrike = 5;
        private float _lastFocusGroundY;
        private float _fogHeightTarget = 105f;

        public bool IsDay { get; private set; } = true;

        public GodotForwardPlusDirector(Node3D parent)
        {
            _sceneRoot = parent;
            _sky = new PhysicalSkyMaterial
            {
                RayleighCoefficient = 2f, MieCoefficient = 0.004f, Turbidity = 5f, SunDiskScale = 1.2f,
                GroundColor = new Color(0.16f, 0.17f, 0.14f),
            };
            _stormSky = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/sky_storm_clouds.gdshader") };
            _env = BuildEnvironment(new Sky { SkyMaterial = _sky });
            parent.AddChild(new WorldEnvironment { Name = "WorldEnvironment", Environment = _env });
            _sun = BuildSun();
            parent.AddChild(_sun);
            _skyFill = new DirectionalLight3D
            {
                Name = "SkyFillLight", ShadowEnabled = false,
                LightColor = new Color(0.64f, 0.74f, 0.94f), LightEnergy = 0f, Visible = false,
            };
            parent.AddChild(_skyFill);
            RenderingServer.DirectionalShadowAtlasSetSize(4096, true);
            _rain = GodotForwardPlusRain.BuildRain(parent);
            _splash = GodotForwardPlusRain.BuildSplash(parent);
            InitLightPools(parent);
        }

        public void SetGround(WorldTerrainSampler ground) => _ground = ground;
        internal void BindRainShelter(GodotTerrainAndWaterBuilder terrain)
        {
            terrain.BindRainShelter((ShaderMaterial)((BoxMesh)_rain.DrawPass1).Material);
            terrain.BindRainShelter((ShaderMaterial)((QuadMesh)_splash.DrawPass1).Material);
        }

        private static Godot.Environment BuildEnvironment(Sky sky) => new()
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = sky,
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightColor = new Color(0.16f, 0.19f, 0.27f),
            AmbientLightSkyContribution = 0.85f,
            TonemapMode = Godot.Environment.ToneMapper.Aces,
            TonemapExposure = 1.05f,
            SsaoEnabled = true, SsaoRadius = 0.8f, SsaoIntensity = 0.85f,
            SdfgiEnabled = true, SdfgiUseOcclusion = true, SdfgiReadSkyLight = true, SdfgiBounceFeedback = 0.5f,
            SdfgiCascades = 4, SdfgiMinCellSize = 0.4f, SdfgiEnergy = 1.0f,
            GlowEnabled = true, GlowIntensity = 0.35f, GlowBloom = 0.04f, GlowHdrThreshold = 1.2f,
            FogEnabled = true, FogLightColor = DayFog, FogDensity = 0.00045f,
            FogAerialPerspective = 0.3f, FogSkyAffect = 0.35f, FogSunScatter = 0.25f,
            VolumetricFogEnabled = true, VolumetricFogDensity = 0.004f, VolumetricFogAlbedo = new Color(0.8f, 0.84f, 0.9f),
            VolumetricFogLength = 96f, VolumetricFogAnisotropy = 0.4f, VolumetricFogGIInject = 0.5f,
            VolumetricFogTemporalReprojectionEnabled = true,
        };

        // 4 splits packed near the camera; small constant bias + normal bias keeps CSM free of acne without peter-panning.
        private static DirectionalLight3D BuildSun() => new()
        {
            Name = "SunLight",
            ShadowEnabled = true,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits,
            DirectionalShadowSplit1 = 0.055f, DirectionalShadowSplit2 = 0.15f, DirectionalShadowSplit3 = 0.4f,
            DirectionalShadowBlendSplits = true,
            DirectionalShadowMaxDistance = 300f,
            DirectionalShadowPancakeSize = 20f,
            ShadowBias = 0.05f, ShadowNormalBias = 0.8f, ShadowBlur = 1.5f,
            LightVolumetricFogEnergy = 1.6f,
        };

        public void ApplyGraphicsPreset(bool highQuality)
        {
            _env.SsaoEnabled = highQuality;
            _env.SdfgiEnabled = highQuality;
            _env.VolumetricFogEnabled = highQuality;
            _env.GlowEnabled = highQuality;
            _sun.DirectionalShadowMode = highQuality
                ? DirectionalLight3D.ShadowMode.Parallel4Splits
                : DirectionalLight3D.ShadowMode.Parallel2Splits;
            _sun.DirectionalShadowMaxDistance = highQuality ? 300f : 180f;
        }

        public void ApplyAtmosphere(float simHours, WeatherPreset weather)
        {
            _weather = weather;
            var h = ((simHours % 24f) + 24f) % 24f;
            var elev = Mathf.Sin((h - 6f) / 12f * Mathf.Pi);
            IsDay = elev > -0.05f;
            var dim = weather == WeatherPreset.Storm ? 0.36f : weather == WeatherPreset.Overcast ? 0.80f : 1f;
            var sunset = 1f - Mathf.Clamp(Mathf.Abs(elev) * 2.5f, 0f, 1f);
            if (IsDay) AimSun(h, elev, sunset, dim);
            else AimMoon(dim);
            // Anti-solar cool sky-bounce fill: SDFGI overrides AmbientLightColor on shaded opaque walls, so a
            // zero-shadow directional from the opposite hemisphere is what actually lights the golden-hour house
            // fronts and inner boundary wall without washing the sunlit golden roofs or softening the sun shadows.
            // Day (Defect #5): anti-solar cool sky-bounce fill lifts MARKET's shaded awning, stair risers & rack legs.
            // Night (Defect #14): oblique cool blue-slate moon/sky bounce separates right-hand upper facades from shadow.
            var dayFill = IsDay && weather != WeatherPreset.Storm;
            _skyFill.Visible = dayFill || !IsDay;
            if (dayFill)
            {
                _skyFill.LightColor = new Color(0.64f, 0.74f, 0.94f);
                _skyFill.LightEnergy = 0.36f + 0.08f * sunset;
                _skyFill.RotationDegrees = new Vector3(-31f, _sunYaw + 180f, 0f);
                _sun.LightEnergy *= 0.96f; // trim direct sun so the added fill keeps sunlit road exposure fixed
            }
            else if (!IsDay)
            {
                _skyFill.LightColor = new Color(0.56f, 0.68f, 0.88f);
                _skyFill.LightEnergy = 0.30f;
                // Travel from camera-left/street sky toward the upper-right building face + its front corner at ~40 deg incidence.
                _skyFill.RotationDegrees = new Vector3(-40f, 212f, 0f);
            }
            ApplyFog(h, sunset, weather);
            _env.Sky.SkyMaterial = SkyForWeather(weather, h);
            _sky.GroundColor = weather == WeatherPreset.Storm
                ? StormFog * 0.85f
                : (IsDay ? DaySkyGround.Lerp(GoldenSkyGround, sunset) : new Color(0.08f, 0.09f, 0.12f));
            _env.AmbientLightColor = IsDay ? DayAmbient.Lerp(GoldenAmbient, sunset) : NightAmbient;
            // Golden hour drops the anti-solar sky override to 0 and lifts cool sky bounce so shaded vertical house
            // walls separate from yards and the boundary wall while sunlit roofs stay golden (not blown out).
            _env.AmbientLightSkyContribution = IsDay ? Mathf.Lerp(0.84f, 0.0f, sunset) : 0.05f;
            _env.AmbientLightEnergy = IsDay ? Mathf.Lerp(1.05f, 2.45f, sunset) : 1.32f;
            // Golden sunlight bouncing off the sunlit street lifts shadowed foreground facades off the dark yards.
            _env.SdfgiBounceFeedback = 0.82f;
            _env.SdfgiEnergy = IsDay ? Mathf.Lerp(1.0f, 1.35f, sunset) : 1.05f;
            // Overcast melee: crisp close-range directional shadows with a touch less ambient fill so fighters stay grounded.
            if (IsDay && weather == WeatherPreset.Overcast)
            {
                _sun.ShadowOpacity = 0.92f;
                _sun.ShadowBlur = 1.15f;
                _env.AmbientLightEnergy *= 0.88f;
            }
            _rain.Emitting = _splash.Emitting = weather == WeatherPreset.Storm;
            ApplyRoadWetness(weather == WeatherPreset.Storm ? 1f : 0f);
        }

        private Material SkyForWeather(WeatherPreset weather, float hours)
        {
            if (weather != WeatherPreset.Storm) return _sky;
            var direction = _sun.GlobalBasis.Z.Normalized();
            _stormSky.SetShaderParameter("sky_light", new Vector4(direction.X, direction.Y, direction.Z,
                WeatherWater.WeatherAtmosphereCurve.ComputeNightFactor(hours)));
            return _stormSky;
        }

        // CarparkDriveway builds its own road_asphalt ShaderMaterial and never gets rain_wetness from the scene
        // builder (only ZomberaRoads' shared _roadMat does), so it stayed dry in Storm. Walk the live tree and
        // soak both. FindChild runs only when weather/time actually change (ApplyAtmosphere is gated upstream).
        private void ApplyRoadWetness(float wetness)
        {
            SetRoadWetness("ZomberaRoads", wetness);
            SetRoadWetness("CarparkDriveway", wetness);
            SetApronWetness(wetness);
        }

        private void SetRoadWetness(string nodeName, float wetness)
        {
            if (_sceneRoot.FindChild(nodeName, true, false) is MeshInstance3D mi
                && mi.GetActiveMaterial(0) is ShaderMaterial mat
                && (mat.Shader?.ResourcePath.EndsWith("road_asphalt.gdshader") ?? false))
                mat.SetShaderParameter("rain_wetness", wetness);
        }

        private readonly System.Collections.Generic.Dictionary<string, ShaderMaterial> _apronWet = new();

        // Exposed foreground storefront aprons/sidewalks + plinths (StandardMaterial3D on MultiMesh) get a lightweight
        // apron_wet.gdshader so Storm pools broken sky-reflecting puddles on paving (07 #13); dry is bit-identical.
        private void SetApronWetness(float wetness)
        {
            foreach (var name in new[] { "ShopSidewalk", "ShopPlinth", "RoadCurbsAndGutters", "Plinths" })
                GetApronWetShader(name)?.SetShaderParameter("rain_wetness", wetness);
        }

        // Swap the apron's StandardMaterial3D for apron_wet.gdshader once (albedo/roughness/metallic carried as
        // uniforms so dry is bit-identical); zero extra draw calls. Replaces whichever material carried the colour.
        private ShaderMaterial GetApronWetShader(string name)
        {
            if (_apronWet.TryGetValue(name, out var cached))
                return cached;
            if (_sceneRoot.FindChild(name, true, false) is not MultiMeshInstance3D mi)
                return null;
            var surf = (mi.Multimesh?.Mesh as PrimitiveMesh)?.Material as StandardMaterial3D;
            var src = surf ?? mi.MaterialOverride as StandardMaterial3D;
            if (src == null)
                return null;
            var sm = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/apron_wet.gdshader") };
            sm.SetShaderParameter("albedo_tint", src.AlbedoColor);
            sm.SetShaderParameter("base_roughness", src.Roughness);
            sm.SetShaderParameter("base_metallic", src.Metallic);
            sm.SetShaderParameter("use_vertex_color", src.VertexColorUseAsAlbedo ? 1.0f : 0.0f);
            if (surf != null)
                ((PrimitiveMesh)mi.Multimesh.Mesh).Material = sm;
            else
                mi.MaterialOverride = sm;
            _apronWet[name] = sm;
            return sm;
        }

        private void AimSun(float h, float elev, float sunset, float dim)
        {
            var pitch = Mathf.Lerp(-8f, -68f, Mathf.Clamp(elev, 0f, 1f));
            var yaw = Mathf.Lerp(-120f, 120f, Mathf.Clamp((h - 6f) / 12f, 0f, 1f));
            _sunYaw = yaw;
            _sun.RotationDegrees = new Vector3(pitch, yaw, 0f);
            _sun.LightColor = new Color(1f, 0.96f, 0.88f).Lerp(new Color(1f, 0.56f, 0.26f), sunset * 0.82f);
            // Restore crisp day shadow defaults (AimMoon / overcast tuning mutate these and must not carry into clear day).
            _sun.ShadowBlur = 1.5f;
            _sun.ShadowOpacity = 1f;
            // Richer golden key so sun-facing ridge slopes model warm against cool slate shadows instead of flat fill.
            _sunEnergy = Mathf.Lerp(1.15f, 2.05f, Mathf.Clamp(elev, 0f, 1f)) * (1f + 0.3f * sunset) * dim;
            _sun.LightEnergy = _sunEnergy;
        }

        // Moonlight: cool, low, angled across street facades so night horde shoulders & far-side silhouettes separate cleanly.
        private void AimMoon(float dim)
        {
            _sun.RotationDegrees = new Vector3(-32f, -52f, 0f);
            _sun.LightColor = new Color(0.62f, 0.72f, 0.96f);
            _sunEnergy = 0.54f * dim;
            // Night moon shadows: 2 splits / 160m is plenty for the horde and far cheaper than the day 4-split 300m cascade.
            _sun.DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel2Splits;
            _sun.DirectionalShadowMaxDistance = 160f;
            _sun.ShadowBlur = 4.2f;
            _sun.ShadowOpacity = 0.55f;
            _sun.LightEnergy = _sunEnergy;
        }

        private void ApplyFog(float h, float sunset, WeatherPreset weather)
        {
            var storm = weather == WeatherPreset.Storm;
            var overcast = weather == WeatherPreset.Overcast;
            // Thin base fog so distant ridges stay crisp; warm valley haze is carried by the height layer below.
            var clearDayFog = Mathf.Lerp(0.00014f, 0.00010f, sunset);
            // R45-C3 #11: ease distant ridge/sky wash-out across evening golden hour (16.5..18.5h), peak ~17.5h
            var goldenClarity = 1f - 0.30f * Mathf.Clamp(IsDay ? 1f - Mathf.Abs(h - 17.5f) : 0f, 0f, 1f);
            _env.FogDensity = storm ? 0.00066f : overcast ? 0.0018f : (IsDay ? clearDayFog : 0.0018f);
            _env.VolumetricFogDensity = storm ? 0.0025f : overcast ? 0.005f : (IsDay ? Mathf.Lerp(0.0006f, 0.00032f, sunset) : 0.0022f);
            var col = IsDay ? DayFog.Lerp(LowSunFog, sunset * 0.72f) : NightFog;
            _env.FogLightColor = storm ? StormFog : col;
            _env.FogSkyAffect = storm ? 0.12f : overcast ? 0.70f : 0.35f * goldenClarity;
            // Height-stratified mist: luscious warm amber on the valley floor, upper ridges (y>140m) stand clear above it.
            // Golden hour drops the mist base to the foothills (~88m) and concentrates it below FogHeight (positive density) so haze stays rich
            // at the valley floor & mountain base yet thins above ~110m, keeping sunlit-gold vs shadowed-slate slope contrast.
            // #06: anchor the height-fog base BELOW the player's local ground so coastal towns (Y~13m) never sink
            // into exp() height-fog soup (which only read right at the inland Y~120m valley); mountain valleys keep haze.
            _fogHeightTarget = storm ? 130f : Mathf.Lerp(105f, 88f, sunset);
            _env.FogHeight = Mathf.Min(_fogHeightTarget, _lastFocusGroundY - 14f);
            _env.FogHeightDensity = Mathf.Min(0.0045f, storm ? 0.0030f : (IsDay ? Mathf.Lerp(0.0010f, 0.013f, sunset) : 0.0015f));
            // Night froxel pass is the 08-horde cost: keep volumetric fog only by day or for storm god-rays.
            _env.VolumetricFogEnabled = IsDay || storm;
            if (!storm && !overcast)
            {
                _env.FogAerialPerspective = IsDay ? Mathf.Lerp(0.28f, 0.24f, sunset) * goldenClarity : 0.22f;
                _env.FogSunScatter = IsDay ? Mathf.Lerp(0.25f, 0.32f, sunset) : 0.10f;
            }
        }

        public void Tick(double dt, Vector2 focus)
        {
            // Keep the height-fog base tracking the player between (rare) ApplyAtmosphere calls, so moving from the
            // inland valley to a coastal town never leaves the camera buried in stale blinding height fog (#06).
            _lastFocusGroundY = _ground?.Sample(focus.X, focus.Y) ?? _lastFocusGroundY;
            _env.FogHeight = Mathf.Min(_fogHeightTarget, _lastFocusGroundY - 14f);
            FollowFocus(focus);
            TickLightning(dt);
            TickLights(dt, focus);
            TickLampMoths((float)dt, focus);
        }

        private void FollowFocus(Vector2 focus)
        {
            if (!_rain.Emitting) return;
            var y = _lastFocusGroundY;
            _rain.GlobalPosition = new Vector3(focus.X, y + 32f, focus.Y);
            _splash.GlobalPosition = new Vector3(focus.X, y + 0.05f, focus.Y);
        }

        private void TickLightning(double dt)
        {
            if (_weather == WeatherPreset.Storm && (_nextStrike -= dt) <= 0) Strike();
            if (_flash <= 0) return;
            _flash -= dt;
            var k = (float)Math.Max(0.0, _flash / FlashS);
            _env.BackgroundEnergyMultiplier = 1f + k * 4f;
            _sun.LightEnergy = _sunEnergy + k * 5f;
            _stormSky.SetShaderParameter("flash_boost", k);
        }

        public void Strike()
        {
            _flash = FlashS;
            _nextStrike = _rng.RandfRange(6f, 14f);
        }
    }
}
