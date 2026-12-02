// GodotWeatherAndBoatsSystem.Render.cs — Zero-allocation MultiMesh rendering, 70m + camera frustum
// culling, idle draw-call hiding, and FrameBudgetGovernor pool-cap scaling for G40 WeatherWater.
using System;
using Godot;

namespace Zombera.GodotSpike.WeatherWater
{
    public sealed partial class GodotWeatherAndBoatsSystem
    {
        void Render(Vector2 focus, WeatherPreset weather, float dt)
        {
            SyncPoolCullRanges();
            RenderRipples(focus);
            RenderBoats(focus);
            RenderTrim(focus);
            RenderWake(focus, dt);
            RenderBreath(focus, dt);
            RenderRain(focus, weather, dt);
            RenderSnow(focus, dt);
        }

        void SyncPoolCullRanges()
        {
            var vfxDist = _governor != null ? MathF.Min(FallbackVfxCullM, _governor.VfxCullDistanceM) : FallbackVfxCullM;
            if (MathF.Abs(vfxDist - _lastVfxCullM) >= 1.0f)
            {
                _lastVfxCullM = vfxDist;
                SetRange(_rippleNode, vfxDist);
                SetRange(_rainNode, vfxDist);
                SetRange(_snowNode, vfxDist);
                SetRange(_wakeNode, vfxDist);
                SetRange(_breathNode, vfxDist);
            }

            var farDist = _governor != null ? _governor.FarCullDistanceM : 520f;
            if (MathF.Abs(farDist - _lastFarCullM) >= 4.0f)
            {
                _lastFarCullM = farDist;
                SetRange(_hullNode, farDist);
                SetRange(_cabinNode, farDist);
                SetRange(_trimNode, farDist);
            }
        }

        bool IsVfxVisible(Vector3 pos, float radius, Vector2 focus)
        {
            if (_governor != null) return _governor.IsPointVisible(pos, radius);
            float dx = pos.X - focus.X, dz = pos.Z - focus.Y;
            var limit = FallbackVfxCullM + radius;
            return dx * dx + dz * dz <= limit * limit;
        }

        bool IsBoatVisible(Vector3 pos, Vector2 focus)
        {
            if (_terrain != null && _terrain.Sample(pos.X, pos.Z) > WeatherWaterMath.SeaLevel + 2.0f) return false;
            var farDist = _governor != null ? _governor.FarCullDistanceM : 520f;
            if (_governor != null && _governor.HasCamera)
            {
                var snap = _governor.CullSnapshot;
                float dx = pos.X - snap.CamPos.X, dy = pos.Y - snap.CamPos.Y, dz = pos.Z - snap.CamPos.Z;
                if (dx * dx + dy * dy + dz * dz > farDist * farDist) return false;
                return dx * snap.CamForward.X + dy * snap.CamForward.Y + dz * snap.CamForward.Z >= -6f;
            }
            float fx = pos.X - focus.X, fz = pos.Z - focus.Y;
            return fx * fx + fz * fz <= farDist * farDist;
        }

        void RenderTrim(Vector2 focus)
        {
            var n = 0;
            for (var i = 0; i < BoatCount; i++)
            {
                var b = _boats[i];
                if (!IsBoatVisible(b.Position, focus)) continue;
                var basis = new Basis(Vector3.Up, b.Yaw);
                SetTrim(n, basis, b.Position + basis * new Vector3(-1.9f, 0.4f, 0f), new Vector3(0.5f, 0.6f, 0.5f), new Color(0.1f, 0.1f, 0.12f));
                SetTrim(n + 1, basis, b.Position + basis * new Vector3(0.2f, 0.45f, 0f), new Vector3(3.4f, 0.12f, 1.5f), new Color(0.35f, 0.26f, 0.2f));
                SetTrim(n + 2, basis, b.Position + basis * new Vector3(1.7f, 0.9f, 0f), new Vector3(0.18f, 0.22f, 0.18f), new Color(1f, 0.74f, 0.36f));
                n += 3;
            }
            CommitPool(_trimNode, _trimMm, n);
        }

        void SetTrim(int n, Basis basis, Vector3 pos, Vector3 scale, Color col)
        {
            _trimMm.SetInstanceTransform(n, new Transform3D(basis.Scaled(scale), pos));
            _trimMm.SetInstanceColor(n, col.SrgbToLinear());
        }

        void RenderWake(Vector2 focus, float dt)
        {
            var cap = _governor != null ? _governor.ScalePoolCap(WakeCap, 4, isWeather: false) : WakeCap;
            var n = 0;
            for (var i = 0; i < WakeCap; i++)
            {
                if (!_wake[i].Active) continue;
                _wake[i].Age += dt;
                if (_wake[i].Age >= _wake[i].Life) { _wake[i].Active = false; continue; }
                if (n >= cap || !IsVfxVisible(_wake[i].Center, 1.5f, focus)) continue;
                var t = _wake[i].Age / _wake[i].Life;
                _wakeMm.SetInstanceTransform(n, new Transform3D(Basis.Identity.Scaled(new Vector3(1f + t * 2f, 1f, 1f + t)), _wake[i].Center));
                _wakeMm.SetInstanceColor(n, new Color(0.95f, 0.97f, 1f, 0.7f * (1f - t)).SrgbToLinear());
                n++;
            }
            CommitPool(_wakeNode, _wakeMm, n);
        }

        void RenderBreath(Vector2 focus, float dt)
        {
            var cap = _governor != null ? _governor.ScalePoolCap(BreathCap, 4, isWeather: false) : BreathCap;
            var n = 0;
            for (var i = 0; i < BreathCap; i++)
            {
                if (!_breath[i].Active) continue;
                _breath[i].Age += dt;
                if (_breath[i].Age >= _breath[i].Life) { _breath[i].Active = false; continue; }
                if (n >= cap || !IsVfxVisible(_breath[i].Center, 0.5f, focus)) continue;
                var t = _breath[i].Age / _breath[i].Life;
                var c = _breath[i].Center;
                c.Y += t * 0.6f;
                _breathMm.SetInstanceTransform(n, new Transform3D(Basis.Identity.Scaled(new Vector3(1f + t, 1f + t, 1f + t)), c));
                _breathMm.SetInstanceColor(n, new Color(0.9f, 0.93f, 0.96f, 0.5f * (1f - t)).SrgbToLinear());
                n++;
            }
            CommitPool(_breathNode, _breathMm, n);
        }

        void RenderRipples(Vector2 focus)
        {
            var cap = _governor != null ? _governor.ScalePoolCap(RippleCap, 8, isWeather: false) : RippleCap;
            var n = 0;
            var nearestIdx = -1;
            var nearestDistSq = float.MaxValue;
            for (var i = 0; i < RippleCap; i++)
            {
                if (!_ripples[i].Active || n >= cap) continue;
                var c = _ripples[i].Center;
                if (!IsVfxVisible(c, 3.8f, focus)) continue;
                var t = _ripples[i].Age / _ripples[i].Life;
                var r = 0.45f + t * 2.8f;
                var pos = new Vector3(c.X, c.Y + 0.02f, c.Z);
                _rippleMm.SetInstanceTransform(n, new Transform3D(Basis.Identity.Scaled(new Vector3(r, 0.06f, r)), pos));
                var ripCol = new Color(0.76f, 0.88f, 0.95f).Lerp(new Color(0.32f, 0.46f, 0.68f), _cachedNightFactor);
                var fade = MathF.Sin(t * MathF.PI) * (1f - t);
                ripCol.A = fade * Mathf.Lerp(0.42f, 0.24f, _cachedNightFactor);
                _rippleMm.SetInstanceColor(n, ripCol.SrgbToLinear());
                n++;

                float dx = c.X - focus.X, dz = c.Z - focus.Y;
                var dSq = dx * dx + dz * dz;
                if (dSq < nearestDistSq) { nearestDistSq = dSq; nearestIdx = i; }
            }
            CommitPool(_rippleNode, _rippleMm, n);
            if (nearestIdx >= 0) _shadersVfx?.PushWaterRipple(_ripples[nearestIdx].Center, _ripples[nearestIdx].Age);
        }

        void RenderBoats(Vector2 focus)
        {
            var n = 0;
            for (var i = 0; i < BoatCount; i++)
            {
                var b = _boats[i];
                if (!IsBoatVisible(b.Position, focus)) continue;
                var basis = new Basis(Vector3.Up, b.Yaw);
                _hullMm.SetInstanceTransform(n, new Transform3D(basis, b.Position));
                _hullMm.SetInstanceColor(n, new Color(0.26f, 0.21f, 0.18f).SrgbToLinear());
                var cabin = b.Position + basis * new Vector3(-0.4f, 0.75f, 0f);
                _cabinMm.SetInstanceTransform(n, new Transform3D(basis, cabin));
                _cabinMm.SetInstanceColor(n, new Color(0.82f, 0.82f, 0.85f).SrgbToLinear());
                n++;
            }
            CommitPool(_hullNode, _hullMm, n);
            CommitPool(_cabinNode, _cabinMm, n);
        }

        void RenderRain(Vector2 focus, WeatherPreset weather, float dt)
        {
            if (weather != WeatherPreset.Storm) { CommitPool(_rainNode, _rainMm, 0); return; }
            var cap = _governor != null ? _governor.ScalePoolCap(RainCap, 16, isWeather: true) : RainCap;
            var n = 0;
            var dropStep = dt * 24f;
            var windDrift = dt * 2.4f;
            for (var i = 0; i < cap; i++)
            {
                var p = _rain[i];
                if (p == Vector3.Zero || p.Y < WeatherWaterMath.SeaLevel || MathF.Abs(p.X - focus.X) > 42f || MathF.Abs(p.Z - focus.Y) > 42f)
                    p = new Vector3(focus.X + ((float)_rng.NextDouble() - 0.5f) * 64f, 4f + (float)_rng.NextDouble() * 22f, focus.Y + ((float)_rng.NextDouble() - 0.5f) * 64f);
                p.Y -= dropStep;
                p.X += windDrift;
                _rain[i] = p;
                if (!IsVfxVisible(p, 0.6f, focus)) continue;
                _rainMm.SetInstanceTransform(n, new Transform3D(Basis.Identity, p));
                _rainMm.SetInstanceColor(n, new Color(0.76f, 0.84f, 0.94f, 0.44f).SrgbToLinear());
                n++;
            }
            CommitPool(_rainNode, _rainMm, n);
        }

        void RenderSnow(Vector2 focus, float dt)
        {
            if (Season.Snow <= 0.01f) { CommitPool(_snowNode, _snowMm, 0); return; }
            var maxCap = _governor != null ? _governor.ScalePoolCap(SnowCap, 8, isWeather: true) : SnowCap;
            var target = Math.Min(maxCap, (int)(Season.Snow * maxCap));
            var n = 0;
            var fallStep = dt * 1.8f;
            for (var i = 0; i < target; i++)
            {
                var p = _snow[i];
                if (p == Vector3.Zero || p.Y < 0f || MathF.Abs(p.X - focus.X) > 45f || MathF.Abs(p.Z - focus.Y) > 45f)
                    p = new Vector3(focus.X + ((float)_rng.NextDouble() - 0.5f) * 70f, (float)_rng.NextDouble() * 20f, focus.Y + ((float)_rng.NextDouble() - 0.5f) * 70f);
                p.Y -= fallStep;
                if (p.Y < 0f) p.Y = 20f;
                _snow[i] = p;
                if (!IsVfxVisible(p, 0.3f, focus)) continue;
                _snowMm.SetInstanceTransform(n, new Transform3D(Basis.Identity, p));
                _snowMm.SetInstanceColor(n, new Color(0.95f, 0.97f, 1f, 0.9f).SrgbToLinear());
                n++;
            }
            CommitPool(_snowNode, _snowMm, n);
        }

        static void CommitPool(MultiMeshInstance3D node, MultiMesh mm, int visibleCount)
        {
            if (mm != null && mm.VisibleInstanceCount != visibleCount) mm.VisibleInstanceCount = visibleCount;
            var shouldShow = visibleCount > 0;
            if (node != null && GodotObject.IsInstanceValid(node) && node.Visible != shouldShow) node.Visible = shouldShow;
        }

        static void SetRange(MultiMeshInstance3D node, float distM)
        {
            if (node != null && GodotObject.IsInstanceValid(node)) node.VisibilityRangeEnd = distM;
        }

        // ---- W3-A4 + W4-A1: Zero-stall cached coastal ocean, midnight-navy night, 18:00 dusk-storm slate,
        //      and same-frame post-ApplyAtmosphere Overcast haze clamp (0 per-frame CallDeferred / Sky re-bakes). ----
        static readonly StringName ParamWaterSkyColor = new("sky_color");
        static readonly StringName ParamStormTop = new("top_color");
        static readonly StringName ParamStormHorizon = new("horizon_color");
        static readonly StringName ParamStormBase = new("cloud_base");
        static readonly StringName ParamStormMid = new("cloud_mid");
        static readonly StringName ParamStormEdge = new("cloud_edge");

        AtmosphereLightingState _lastAtmoState;
        bool _hasAtmoState;
        Color _lastWaterSkySent = new(-1f, -1f, -1f);
        float _lastStormSkyTint = -1f;

        void SyncLiveAtmosphereAndOcean(Vector2 focus, WeatherPreset weather)
        {
            if (_sceneRoot == null || !GodotObject.IsInstanceValid(_sceneRoot)) return;
            var groundY = _terrain != null ? Ground(focus.X, focus.Y) : 99f;
            var overWater = _overWaterActive ? groundY <= WeatherWaterMath.SeaLevel + 3.2f : groundY <= WeatherWaterMath.SeaLevel + 2.0f;
            var simHours = ResolveCurrentSimHours();

            // Strict state-change gate: ZERO Environment/Sky/Water shader writes or CallDeferred on steady frames!
            var changed = !_hasAtmoState || weather != _lastAtmoWeather || overWater != _lastAtmoOverWater
                || float.IsNaN(_lastAtmoHour) || MathF.Abs(simHours - _lastAtmoHour) >= 0.04f;
            if (!changed) return;

            _lastAtmoWeather = weather;
            _lastAtmoOverWater = overWater;
            _lastAtmoHour = simHours;
            _lastAtmoState = WeatherAtmosphereCurve.Evaluate(simHours, weather, overWater);
            _hasAtmoState = true;
            _cachedNightFactor = _lastAtmoState.NightFactor;

            ApplyLiveAtmosphereContinuity(weather, overWater, in _lastAtmoState);
        }

        // Kept for Callable compatibility in GodotWeatherAndBoatsSystem.cs; never called per-frame.
        void ReapplyCachedAtmosphere() => EnsurePostAtmosphereClamps();

        // Invoked by FrameBudgetGovernor._Process (child node -> runs AFTER WorldBuilder.ApplyAtmosphere on the
        // exact same render frame). Strictly read-before-write so steady frames do 0 Environment/Sky/SDFGI mutations!
        internal void EnsurePostAtmosphereClamps()
        {
            if (!_hasAtmoState || _root == null || !GodotObject.IsInstanceValid(_root) || _sceneRoot == null || !GodotObject.IsInstanceValid(_sceneRoot)) return;
            EnsureSceneAtmosphereNodes();
            var env = _cachedWorldEnv?.Environment;
            if (env == null) return;

            ApplyConstantOvercastHaze(env, _lastAtmoWeather, in _lastAtmoState);
            if (_overWaterActive)
            {
                if (env.SdfgiEnabled) env.SdfgiEnabled = false;
                if (env.SdfgiUseOcclusion) env.SdfgiUseOcclusion = false;
                if (env.VolumetricFogLength < 255f) env.VolumetricFogLength = 256f;
            }
            ApplyNightAndStormDuskClamps(env, _cachedSunLight, _cachedSkyFill, _lastAtmoWeather, in _lastAtmoState);
        }

        float ResolveCurrentSimHours()
        {
            var frame = _host?.LastFrame;
            if (frame != null) return (float)frame.SimHours;
            return _host != null ? (float)_host.GetPerfSnapshot().SimHours : 12.0f;
        }

        void EnsureSceneAtmosphereNodes()
        {
            if (_cachedWorldEnv == null || !GodotObject.IsInstanceValid(_cachedWorldEnv))
                _cachedWorldEnv = _sceneRoot.GetNodeOrNull<WorldEnvironment>("WorldEnvironment");
            if (_cachedSunLight == null || !GodotObject.IsInstanceValid(_cachedSunLight))
                _cachedSunLight = _sceneRoot.GetNodeOrNull<DirectionalLight3D>("SunLight");
            if (_cachedSkyFill == null || !GodotObject.IsInstanceValid(_cachedSkyFill))
                _cachedSkyFill = _sceneRoot.GetNodeOrNull<DirectionalLight3D>("SkyFillLight");
            if (_cachedTerrainAndWater == null || !GodotObject.IsInstanceValid(_cachedTerrainAndWater))
                _cachedTerrainAndWater = _sceneRoot.GetNodeOrNull<Node3D>("TerrainAndWater");
        }

        void ApplyLiveAtmosphereContinuity(WeatherPreset weather, bool overWater, in AtmosphereLightingState atmo)
        {
            EnsureSceneAtmosphereNodes();
            var env = _cachedWorldEnv?.Environment;
            if (env == null) return;

            ApplyCoastalOceanContinuity(env, _cachedSunLight, overWater, in atmo);
            ApplyConstantOvercastHaze(env, weather, in atmo);
            ApplyNightAndStormDuskClamps(env, _cachedSunLight, _cachedSkyFill, weather, in atmo);
        }

        void ApplyCoastalOceanContinuity(Godot.Environment env, DirectionalLight3D sun, bool overWater, in AtmosphereLightingState atmo)
        {
            if (overWater)
            {
                if (!_overWaterActive)
                {
                    if (!_savedSdfgiCaptured)
                    {
                        _savedSdfgiEnabled = env.SdfgiEnabled;
                        _savedSdfgiOcclusion = env.SdfgiUseOcclusion;
                        _savedSdfgiCaptured = true;
                    }
                    _overWaterActive = true;
                }
                if (env.SdfgiEnabled) env.SdfgiEnabled = false;
                if (env.SdfgiUseOcclusion) env.SdfgiUseOcclusion = false;
                if (env.VolumetricFogLength < 255f) env.VolumetricFogLength = 256f;
            }
            else if (_overWaterActive)
            {
                RestoreSdfgiIfOverridden();
            }

            if (sun != null)
            {
                if (!sun.DirectionalShadowBlendSplits) sun.DirectionalShadowBlendSplits = true;
                if (sun.DirectionalShadowFadeStart < 0.84f) sun.DirectionalShadowFadeStart = 0.85f;
            }
            SyncWaterMaterialsSkyColor(atmo.WaterSkyColor);
        }

        void RestoreSdfgiIfOverridden()
        {
            _overWaterActive = false;
            if (!_savedSdfgiCaptured) return;
            var env = _cachedWorldEnv != null && GodotObject.IsInstanceValid(_cachedWorldEnv) ? _cachedWorldEnv.Environment : null;
            if (env == null) return;
            if (env.SdfgiEnabled != _savedSdfgiEnabled) env.SdfgiEnabled = _savedSdfgiEnabled;
            if (env.SdfgiUseOcclusion != _savedSdfgiOcclusion) env.SdfgiUseOcclusion = _savedSdfgiOcclusion;
        }

        void SyncWaterMaterialsSkyColor(Color skyColor)
        {
            if (_cachedTerrainAndWater == null || !GodotObject.IsInstanceValid(_cachedTerrainAndWater)) return;
            var count = _cachedTerrainAndWater.GetChildCount();
            var childrenChanged = count != _lastTerrainWaterChildren;
            if (childrenChanged)
            {
                _lastTerrainWaterChildren = count;
                _cachedWaterMats.Clear();
                _cachedWaterMatIds.Clear();
                CollectWaterMaterials(_cachedTerrainAndWater);
            }
            if (!childrenChanged && ColorApprox(skyColor, _lastWaterSkySent, 0.005f)) return;
            _lastWaterSkySent = skyColor;
            // Probe 14: deepen pale flat storm/overcast water into a moody maritime teal-slate, and give
            // near-black night-storm water a faint cool floor so wave crests keep moonlit contrast.
            var waterSky = skyColor;
            if (waterSky.S < 0.18f && waterSky.Luminance > 0.30f) waterSky = waterSky.Darkened(0.42f).Lerp(new Color(0.10f, 0.18f, 0.21f), 0.55f);
            else if (waterSky.Luminance < 0.14f) waterSky = waterSky.Lerp(new Color(0.07f, 0.10f, 0.14f), 0.40f);
            for (var i = 0; i < _cachedWaterMats.Count; i++)
            {
                var mat = _cachedWaterMats[i];
                if (mat != null && GodotObject.IsInstanceValid(mat))
                    mat.SetShaderParameter(ParamWaterSkyColor, waterSky);
            }
        }

        void CollectWaterMaterials(Node node)
        {
            for (var i = 0; i < node.GetChildCount(); i++)
            {
                var ch = node.GetChild(i);
                if (ch is MeshInstance3D mi && (mi.Name == "Water" || mi.Name == "FarWater"))
                {
                    if (mi.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off)
                        mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                    if (mi.MaterialOverride is ShaderMaterial sm && _cachedWaterMatIds.Add(sm.GetInstanceId()))
                        _cachedWaterMats.Add(sm);
                    continue;
                }
                if (ch.GetChildCount() > 0) CollectWaterMaterials(ch);
            }
        }

        static void ApplyConstantOvercastHaze(Godot.Environment env, WeatherPreset weather, in AtmosphereLightingState atmo)
        {
            if (weather != WeatherPreset.Overcast) return;
            if (env.FogDensity > atmo.FogDensity + 1e-5f) env.FogDensity = atmo.FogDensity;
            if (env.VolumetricFogDensity > atmo.VolumetricFogDensity + 1e-5f) env.VolumetricFogDensity = atmo.VolumetricFogDensity;
            if (env.FogSkyAffect > atmo.FogSkyAffect + 0.005f) env.FogSkyAffect = atmo.FogSkyAffect;
            if (env.FogHeightDensity > atmo.FogHeightDensity + 1e-5f) env.FogHeightDensity = atmo.FogHeightDensity;
        }

        void ApplyNightAndStormDuskClamps(
            Godot.Environment env, DirectionalLight3D sun, DirectionalLight3D skyFill,
            WeatherPreset weather, in AtmosphereLightingState atmo)
        {
            var stormTint = weather == WeatherPreset.Storm ? MathF.Max(atmo.NightFactor, atmo.DuskFactor * 0.55f) : atmo.NightFactor;
            SyncStormSkyNightPalette(env.Sky?.SkyMaterial, atmo.NightFactor, stormTint);
            var isDuskStorm = weather == WeatherPreset.Storm && atmo.DuskFactor > 0.25f;
            if (atmo.NightFactor <= 0.30f && !isDuskStorm) return;

            if (!ColorApprox(env.AmbientLightColor, atmo.AmbientColor, 0.01f)) env.AmbientLightColor = atmo.AmbientColor;
            if (MathF.Abs(env.AmbientLightEnergy - atmo.AmbientEnergy) > 0.01f) env.AmbientLightEnergy = atmo.AmbientEnergy;
            if (MathF.Abs(env.AmbientLightSkyContribution - atmo.AmbientSkyContribution) > 0.01f) env.AmbientLightSkyContribution = atmo.AmbientSkyContribution;
            if (!ColorApprox(env.FogLightColor, atmo.FogColor, 0.01f)) env.FogLightColor = atmo.FogColor;
            var targetVolAlbedo = atmo.FogColor.Lerp(new Color(0.14f, 0.22f, 0.38f), 0.35f);
            if (!ColorApprox(env.VolumetricFogAlbedo, targetVolAlbedo, 0.01f)) env.VolumetricFogAlbedo = targetVolAlbedo;
            if (env.SdfgiEnabled && env.SdfgiEnergy > 0.65f) env.SdfgiEnergy = 0.62f;

            if (sun != null && Strike.FlashIntensity <= 0.01f)
            {
                if (!ColorApprox(sun.LightColor, atmo.SunColor, 0.01f)) sun.LightColor = atmo.SunColor;
                if (MathF.Abs(sun.LightEnergy - atmo.SunEnergy) > 0.01f) sun.LightEnergy = atmo.SunEnergy;
            }
            if (skyFill != null)
            {
                if (!ColorApprox(skyFill.LightColor, atmo.SkyFillColor, 0.01f)) skyFill.LightColor = atmo.SkyFillColor;
                if (MathF.Abs(skyFill.LightEnergy - atmo.SkyFillEnergy) > 0.01f) skyFill.LightEnergy = atmo.SkyFillEnergy;
                var wantVis = atmo.SkyFillEnergy > 0.005f;
                if (skyFill.Visible != wantVis) skyFill.Visible = wantVis;
            }
        }

        void SyncStormSkyNightPalette(Material skyMat, float night, float stormTint)
        {
            if (skyMat is PhysicalSkyMaterial phys)
            {
                var target = Mathf.Lerp(1.0f, 0.18f, night);
                if (MathF.Abs(phys.EnergyMultiplier - target) > 0.02f) phys.EnergyMultiplier = target;
            }
            if (skyMat is ShaderMaterial liveSm) _cachedStormSkyMat = liveSm;
            if (_cachedStormSkyMat == null || !GodotObject.IsInstanceValid(_cachedStormSkyMat)) return;
            if (stormTint <= 0.02f && !_stormSkyTintedNight) return;
            if (_lastStormSkyTint >= 0f && MathF.Abs(stormTint - _lastStormSkyTint) < 0.02f) return;

            _lastStormSkyTint = stormTint;
            _stormSkyTintedNight = stormTint > 0.02f;
            _cachedStormSkyMat.SetShaderParameter(ParamStormTop, WeatherAtmosphereCurve.StormDayTop.Lerp(WeatherAtmosphereCurve.StormNightTop, stormTint));
            _cachedStormSkyMat.SetShaderParameter(ParamStormHorizon, WeatherAtmosphereCurve.StormDayHorizon.Lerp(WeatherAtmosphereCurve.StormNightHorizon, stormTint));
            _cachedStormSkyMat.SetShaderParameter(ParamStormBase, WeatherAtmosphereCurve.StormDayBase.Lerp(WeatherAtmosphereCurve.StormNightBase, stormTint));
            _cachedStormSkyMat.SetShaderParameter(ParamStormMid, WeatherAtmosphereCurve.StormDayMid.Lerp(WeatherAtmosphereCurve.StormNightMid, stormTint));
            _cachedStormSkyMat.SetShaderParameter(ParamStormEdge, WeatherAtmosphereCurve.StormDayEdge.Lerp(WeatherAtmosphereCurve.StormNightEdge, stormTint));
        }

        static bool ColorApprox(Color a, Color b, float eps) =>
            MathF.Abs(a.R - b.R) <= eps && MathF.Abs(a.G - b.G) <= eps && MathF.Abs(a.B - b.B) <= eps;
    }
}
