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
                var r = 0.4f + t * 3.5f;
                _rippleMm.SetInstanceTransform(n, new Transform3D(Basis.Identity.Scaled(new Vector3(r, 1f, r)), c));
                var ripCol = new Color(0.72f, 0.86f, 0.96f).Lerp(new Color(0.42f, 0.56f, 0.78f), _cachedNightFactor);
                ripCol.A = (1f - t) * Mathf.Lerp(1f, 0.75f, _cachedNightFactor);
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

        // ---- W3-A4: Seamless coastal ocean (kills SDFGI Cascade-0 seam + syncs Water/FarWater sky_color),
        //      true dark midnight-navy 22:30 night (strictly darker than 18:00 dusk), and constant Probe 17 haze ----
        static readonly StringName ParamWaterSkyColor = new("sky_color");
        static readonly StringName ParamStormTop = new("top_color");
        static readonly StringName ParamStormHorizon = new("horizon_color");
        static readonly StringName ParamStormBase = new("cloud_base");
        static readonly StringName ParamStormMid = new("cloud_mid");
        static readonly StringName ParamStormEdge = new("cloud_edge");

        void SyncLiveAtmosphereAndOcean(Vector2 focus, WeatherPreset weather)
        {
            if (_sceneRoot == null || !GodotObject.IsInstanceValid(_sceneRoot)) return;
            var groundY = _terrain != null ? Ground(focus.X, focus.Y) : 99f;
            var overWater = _overWaterActive ? groundY <= WeatherWaterMath.SeaLevel + 3.2f : groundY <= WeatherWaterMath.SeaLevel + 2.0f;
            var simHours = ResolveCurrentSimHours();
            var atmo = WeatherAtmosphereCurve.Evaluate(simHours, weather, overWater);
            _cachedNightFactor = atmo.NightFactor;

            ApplyLiveAtmosphereContinuity(weather, overWater, in atmo);

            var changed = weather != _lastAtmoWeather || overWater != _lastAtmoOverWater
                || float.IsNaN(_lastAtmoHour) || MathF.Abs(simHours - _lastAtmoHour) >= 0.015f;
            if (!changed) return;
            _lastAtmoWeather = weather; _lastAtmoOverWater = overWater; _lastAtmoHour = simHours;
            // Re-enforce after WorldBuilder.ApplyAtmosphere runs later in the same _Process frame (zero 1-frame flash).
            _deferredAtmoApply.CallDeferred();
        }

        void ReapplyCachedAtmosphere()
        {
            if (_root == null || !GodotObject.IsInstanceValid(_root) || _sceneRoot == null || !GodotObject.IsInstanceValid(_sceneRoot)) return;
            var weather = _host?.CurrentWeather ?? _lastAtmoWeather;
            if ((int)weather < 0) return;
            var simHours = ResolveCurrentSimHours();
            var atmo = WeatherAtmosphereCurve.Evaluate(simHours, weather, _lastAtmoOverWater);
            _cachedNightFactor = atmo.NightFactor;
            ApplyLiveAtmosphereContinuity(weather, _lastAtmoOverWater, in atmo);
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
            ApplyMidnightNavyNightTuning(env, _cachedSunLight, _cachedSkyFill, weather, in atmo);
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
                // Kills the world-axis-aligned SDFGI Cascade-0 (+/-25.6m) specular occlusion seam across coastal water,
                // and extends volumetric fog range past the horizon so no mid-ocean fog band appears.
                if (env.SdfgiEnabled) env.SdfgiEnabled = false;
                if (env.SdfgiUseOcclusion) env.SdfgiUseOcclusion = false;
                if (env.VolumetricFogLength < 256f) env.VolumetricFogLength = 256f;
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
            if (env != null) { env.SdfgiEnabled = _savedSdfgiEnabled; env.SdfgiUseOcclusion = _savedSdfgiOcclusion; }
        }

        void SyncWaterMaterialsSkyColor(Color skyColor)
        {
            if (_cachedTerrainAndWater == null || !GodotObject.IsInstanceValid(_cachedTerrainAndWater)) return;
            var count = _cachedTerrainAndWater.GetChildCount();
            if (count != _lastTerrainWaterChildren)
            {
                _lastTerrainWaterChildren = count;
                _cachedWaterMats.Clear();
                _cachedWaterMatIds.Clear();
                CollectWaterMaterials(_cachedTerrainAndWater);
            }
            for (var i = 0; i < _cachedWaterMats.Count; i++)
            {
                var mat = _cachedWaterMats[i];
                if (mat != null && GodotObject.IsInstanceValid(mat))
                    mat.SetShaderParameter(ParamWaterSkyColor, skyColor);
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
            if (env.FogDensity > atmo.FogDensity) env.FogDensity = atmo.FogDensity;
            if (env.VolumetricFogDensity > atmo.VolumetricFogDensity) env.VolumetricFogDensity = atmo.VolumetricFogDensity;
            if (env.FogSkyAffect > atmo.FogSkyAffect) env.FogSkyAffect = atmo.FogSkyAffect;
            if (env.FogHeightDensity > atmo.FogHeightDensity) env.FogHeightDensity = atmo.FogHeightDensity;
        }

        void ApplyMidnightNavyNightTuning(
            Godot.Environment env, DirectionalLight3D sun, DirectionalLight3D skyFill,
            WeatherPreset weather, in AtmosphereLightingState atmo)
        {
            SyncStormSkyNightPalette(env.Sky?.SkyMaterial, atmo.NightFactor);
            if (atmo.NightFactor <= 0.30f) return;

            env.AmbientLightColor = atmo.AmbientColor;
            env.AmbientLightEnergy = atmo.AmbientEnergy;
            env.AmbientLightSkyContribution = atmo.AmbientSkyContribution;
            env.FogLightColor = atmo.FogColor;
            env.VolumetricFogAlbedo = atmo.FogColor.Lerp(new Color(0.14f, 0.22f, 0.38f), 0.35f);
            if (env.SdfgiEnabled && env.SdfgiEnergy > 0.65f) env.SdfgiEnergy = 0.62f;

            if (sun != null && Strike.FlashIntensity <= 0.01f)
            {
                sun.LightColor = atmo.SunColor;
                sun.LightEnergy = atmo.SunEnergy;
            }
            if (skyFill != null)
            {
                skyFill.LightColor = atmo.SkyFillColor;
                skyFill.LightEnergy = atmo.SkyFillEnergy;
                skyFill.Visible = atmo.SkyFillEnergy > 0.005f;
            }
        }

        void SyncStormSkyNightPalette(Material skyMat, float night)
        {
            if (skyMat is PhysicalSkyMaterial phys)
            {
                var target = Mathf.Lerp(1.0f, 0.18f, night);
                if (MathF.Abs(phys.EnergyMultiplier - target) > 0.01f) phys.EnergyMultiplier = target;
            }
            if (skyMat is ShaderMaterial liveSm) _cachedStormSkyMat = liveSm;
            if (_cachedStormSkyMat == null || !GodotObject.IsInstanceValid(_cachedStormSkyMat)) return;
            if (night <= 0.02f && !_stormSkyTintedNight) return;
            _stormSkyTintedNight = night > 0.02f;
            _cachedStormSkyMat.SetShaderParameter(ParamStormTop, WeatherAtmosphereCurve.StormDayTop.Lerp(WeatherAtmosphereCurve.StormNightTop, night));
            _cachedStormSkyMat.SetShaderParameter(ParamStormHorizon, WeatherAtmosphereCurve.StormDayHorizon.Lerp(WeatherAtmosphereCurve.StormNightHorizon, night));
            _cachedStormSkyMat.SetShaderParameter(ParamStormBase, WeatherAtmosphereCurve.StormDayBase.Lerp(WeatherAtmosphereCurve.StormNightBase, night));
            _cachedStormSkyMat.SetShaderParameter(ParamStormMid, WeatherAtmosphereCurve.StormDayMid.Lerp(WeatherAtmosphereCurve.StormNightMid, night));
            _cachedStormSkyMat.SetShaderParameter(ParamStormEdge, WeatherAtmosphereCurve.StormDayEdge.Lerp(WeatherAtmosphereCurve.StormNightEdge, night));
        }
    }
}
