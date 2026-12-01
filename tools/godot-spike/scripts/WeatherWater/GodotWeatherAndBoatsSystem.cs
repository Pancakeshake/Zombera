// GodotWeatherAndBoatsSystem.cs — G40: water immersion/ripples, 5 playable coastal boats,
// storm lightning+thunder, wet-surface darkening and a 4-season progression. ZERO GPU: all
// pooled MultiMesh visuals build fine headless; core logic lives in WeatherWaterMath (pure).
using Godot;
using System;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike.WeatherWater
{
    public sealed class GodotWeatherAndBoatsSystem
    {
        const int RippleCap = 48;
        const int SnowCap = 64;
        const int WakeCap = 24;
        const int BreathCap = 16;
        const int BoatCount = 5;
        const float BoardRange = 6f;

        Node3D _root;
        WorldTerrainSampler _terrain;
        readonly Random _rng = new(40);

        MultiMesh _rippleMm, _hullMm, _cabinMm, _snowMm, _trimMm, _wakeMm, _breathMm;
        DirectionalLight3D _lightning;
        readonly WaterRipple[] _ripples = new WaterRipple[RippleCap];
        readonly Vector3[] _snow = new Vector3[SnowCap];
        readonly WaterRipple[] _wake = new WaterRipple[WakeCap];
        readonly WaterRipple[] _breath = new WaterRipple[BreathCap];
        readonly PlayableBoat[] _boats = new PlayableBoat[BoatCount];

        bool _spawned;
        float _rippleTimer, _strikeTimer, _elapsedDays;
        int _boarded = -1;

        public ImmersionState Immersion { get; private set; } = ImmersionState.Dry;
        public float Depth { get; private set; }
        public float SwimStamina { get; private set; } = 1f;
        public SeasonState Season { get; } = new();
        public LightningStrike Strike;
        public int Boats => BoatCount;
        public bool AnyBoarded => _boarded >= 0;

        public void Initialize(Node3D parent, WorldTerrainSampler terrain)
        {
            _terrain = terrain;
            _root = new Node3D { Name = "G40WeatherWater" };
            parent.AddChild(_root);
            _rippleMm = BuildPool("Ripples", RippleCap, new TorusMesh { InnerRadius = 0.8f, OuterRadius = 1.0f, Rings = 6, RingSegments = 16 }, alpha: true);
            _hullMm = BuildPool("BoatHulls", BoatCount, new BoxMesh { Size = new Vector3(3.6f, 0.7f, 1.5f) }, alpha: false);
            _cabinMm = BuildPool("BoatCabins", BoatCount, new BoxMesh { Size = new Vector3(1.1f, 0.9f, 1.1f) }, alpha: false);
            _snowMm = BuildPool("Snow", SnowCap, new BoxMesh { Size = new Vector3(0.1f, 0.1f, 0.1f) }, alpha: true);
            _trimMm = BuildPool("BoatTrim", BoatCount * 3, new BoxMesh { Size = new Vector3(1f, 1f, 1f) }, alpha: false);
            _wakeMm = BuildPool("Wake", WakeCap, new BoxMesh { Size = new Vector3(1.2f, 0.05f, 0.6f) }, alpha: true);
            _breathMm = BuildPool("Breath", BreathCap, new BoxMesh { Size = new Vector3(0.18f, 0.18f, 0.18f) }, alpha: true);
            _lightning = new DirectionalLight3D { Name = "StormFlash", LightEnergy = 0f, RotationDegrees = new Vector3(-55f, 25f, 0f), ShadowEnabled = false, Visible = false };
            _root.AddChild(_lightning);
        }

        MultiMesh BuildPool(string name, int cap, Mesh mesh, bool alpha)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = cap, VisibleInstanceCount = 0, Mesh = mesh };
            var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = alpha ? 0.3f : 0.6f, Metallic = 0f };
            if (alpha) mat.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            return mm;
        }

        float Ground(float x, float z) => _terrain?.Sample(x, z) ?? 0f;

        public void Tick(Vector2 focus, WeatherPreset weather, float dt)
        {
            if (!_spawned) SpawnBoats(focus);
            UpdateImmersion(focus, dt);
            UpdateBoats(dt);
            UpdateRipples(dt);
            UpdateLightning(weather, focus, dt);
            UpdateSeasons(weather, dt);
            UpdateWeatherFx(focus, weather, dt);
            Render();
        }

        void SpawnBoats(Vector2 focus)
        {
            _spawned = true;
            for (var i = 0; i < BoatCount; i++)
            {
                var a = Mathf.Tau * i / BoatCount;                 // moored in an arc along the coastal sea lanes
                var moor = focus + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 60f;
                _boats[i] = new PlayableBoat { BoatId = i, Name = $"Skiff-{i + 1}", Moor = moor, Yaw = a, Position = new Vector3(moor.X, WeatherWaterMath.SeaLevel, moor.Y) };
            }
        }

        void UpdateImmersion(Vector2 focus, float dt)
        {
            if (_boarded >= 0) { Immersion = ImmersionState.Dry; Depth = 0f; SwimStamina = Mathf.Min(1f, SwimStamina + dt * 0.1f); return; }
            Depth = WeatherWaterMath.DepthAt(Ground(focus.X, focus.Y));
            Immersion = WeatherWaterMath.Classify(Depth);
            SwimStamina = Immersion == ImmersionState.Swimming
                ? Mathf.Max(0f, SwimStamina - dt * 0.08f)
                : Mathf.Min(1f, SwimStamina + dt * 0.15f);
            if (Immersion != ImmersionState.Dry)
            {
                _rippleTimer -= dt;
                if (_rippleTimer <= 0f) { EmitRipple(new Vector3(focus.X, WeatherWaterMath.SeaLevel, focus.Y)); _rippleTimer = 0.35f; }
            }
        }

        public void EmitRipple(Vector3 center)
        {
            for (var i = 0; i < RippleCap; i++)
                if (!_ripples[i].Active) { _ripples[i] = new WaterRipple { Center = center, Age = 0f, Life = 1.6f, Active = true }; return; }
        }

        void UpdateRipples(float dt)
        {
            for (var i = 0; i < RippleCap; i++)
            {
                if (!_ripples[i].Active) continue;
                _ripples[i].Age += dt;
                if (_ripples[i].Age >= _ripples[i].Life) _ripples[i].Active = false;
            }
        }

        void UpdateBoats(float dt)
        {
            for (var i = 0; i < BoatCount; i++)
            {
                var b = _boats[i];
                b.IsBoarded = i == _boarded;
                if (b.IsBoarded && b.Fuel > 0f)
                {
                    var (pos, speed, stopped) = WeatherWaterMath.StepBoat(b.Position, b.Yaw, b.Throttle, b.SpeedMps, dt, Ground);
                    b.Position = pos; b.SpeedMps = speed;
                    if (stopped) b.Throttle = 0f;
                    b.Fuel = Mathf.Max(0f, b.Fuel - Mathf.Abs(b.Throttle) * dt * 1.5f);
                    EmitWake(b);
                }
                b.Position = new Vector3(b.Position.X, WeatherWaterMath.SeaLevel + Mathf.Sin((_elapsedDays + i) * 6f) * 0.08f, b.Position.Z); // buoyancy bob
            }
        }

        float _wakeTimer;
        void EmitWake(PlayableBoat b)
        {
            if (Mathf.Abs(b.SpeedMps) < 0.5f) return;
            _wakeTimer -= 0.016f;
            if (_wakeTimer > 0f) return;
            _wakeTimer = 0.2f;
            var fwd = new Vector3(Mathf.Sin(b.Yaw), 0f, Mathf.Cos(b.Yaw));
            EmitInto(_wake, b.Position - fwd * 2.2f, 1.4f); // wake foam ribbon
            EmitInto(_wake, b.Position + fwd * 2.0f, 0.5f); // bow splash pips
        }

        void UpdateLightning(WeatherPreset weather, Vector2 focus, float dt)
        {
            if (weather == WeatherPreset.Storm)
            {
                _strikeTimer -= dt;
                if (_strikeTimer <= 0f)
                {
                    var off = new Vector2((float)(_rng.NextDouble() - 0.5), (float)(_rng.NextDouble() - 0.5)) * 400f;
                    var pos = new Vector3(focus.X + off.X, 40f, focus.Y + off.Y);
                    Strike = new LightningStrike { WorldPos = pos, FlashIntensity = 1f, ThunderDelaySec = WeatherWaterMath.ThunderDelay(off.Length()), Age = 0f, Active = true };
                    _strikeTimer = 4f + (float)_rng.NextDouble() * 6f;
                }
            }
            if (Strike.Active)
            {
                Strike.FlashIntensity = Mathf.Max(0f, Strike.FlashIntensity - dt * 6f);
                Strike.Age += dt;
                if (Strike.FlashIntensity <= 0f && Strike.Age > Strike.ThunderDelaySec) Strike.Active = false;
            }
            if (_lightning != null) { _lightning.LightEnergy = Strike.FlashIntensity * 3f; _lightning.Visible = Strike.FlashIntensity > 0.01f; }
        }

        void UpdateSeasons(WeatherPreset weather, float dt)
        {
            _elapsedDays += dt / 60f;                              // 60 real s = 1 world day
            Season.Current = WeatherWaterMath.SeasonForDay(_elapsedDays);
            Season.TempC = WeatherWaterMath.SeasonTempC(Season.Current);
            var wet = weather == WeatherPreset.Clear ? 0f : 1f;    // rain/storm wet the ground, clear sun dries it
            Season.Wetness = Mathf.MoveToward(Season.Wetness, wet, dt * 0.25f);
            var snowing = Season.Current == WeatherWater.Season.Winter && weather != WeatherPreset.Clear;
            Season.Snow = Mathf.Clamp(Season.Snow + (snowing ? dt * 0.1f : -dt * 0.05f), 0f, 1f);
            Season.Frost = Season.Current == WeatherWater.Season.Winter ? Mathf.Clamp(Season.Frost + dt * 0.05f, 0f, 1f) : Mathf.MoveToward(Season.Frost, 0f, dt * 0.1f);
        }

        static void EmitInto(WaterRipple[] pool, Vector3 center, float life)
        {
            for (var i = 0; i < pool.Length; i++)
                if (!pool[i].Active) { pool[i] = new WaterRipple { Center = center, Age = 0f, Life = life, Active = true }; return; }
        }

        float _breathTimer, _rainTimer;
        void UpdateWeatherFx(Vector2 focus, WeatherPreset weather, float dt)
        {
            if (_boarded < 0 && Season.TempC < 2f) // cold-weather breath vapor
            {
                _breathTimer -= dt;
                if (_breathTimer <= 0f) { _breathTimer = 0.6f; EmitInto(_breath, new Vector3(focus.X, WeatherWaterMath.SeaLevel + 1.6f, focus.Y), 1f); }
            }
            if (weather != WeatherPreset.Clear) // rain-on-water ripple rings
            {
                _rainTimer -= dt;
                if (_rainTimer <= 0f)
                {
                    _rainTimer = 0.15f;
                    var o = new Vector3(((float)_rng.NextDouble() - 0.5f) * 30f, 0f, ((float)_rng.NextDouble() - 0.5f) * 30f);
                    EmitRipple(new Vector3(focus.X, WeatherWaterMath.SeaLevel, focus.Y) + o);
                }
            }
        }

        void Render()
        {
            RenderRipples();
            RenderBoats();
            RenderTrim();
            RenderWake();
            RenderBreath();
            RenderSnow();
        }

        void RenderTrim()
        {
            for (var i = 0; i < BoatCount; i++)
            {
                var b = _boats[i];
                var basis = new Basis(Vector3.Up, b.Yaw);
                var n = i * 3;
                SetTrim(n, basis, b.Position + basis * new Vector3(-1.9f, 0.4f, 0f), new Vector3(0.5f, 0.6f, 0.5f), new Color(0.1f, 0.1f, 0.12f)); // outboard motor
                SetTrim(n + 1, basis, b.Position + basis * new Vector3(0.2f, 0.45f, 0f), new Vector3(3.4f, 0.12f, 1.5f), new Color(0.35f, 0.26f, 0.2f)); // gunwale rail
                SetTrim(n + 2, basis, b.Position + basis * new Vector3(1.7f, 0.9f, 0f), new Vector3(0.18f, 0.22f, 0.18f), new Color(1f, 0.74f, 0.36f)); // warm nav lantern
            }
            _trimMm.VisibleInstanceCount = BoatCount * 3;
        }

        void SetTrim(int n, Basis basis, Vector3 pos, Vector3 scale, Color col)
        {
            _trimMm.SetInstanceTransform(n, new Transform3D(basis.Scaled(scale), pos));
            _trimMm.SetInstanceColor(n, col.SrgbToLinear());
        }

        void RenderWake()
        {
            var n = 0;
            for (var i = 0; i < WakeCap; i++)
            {
                if (!_wake[i].Active) continue;
                _wake[i].Age += 0.016f;
                if (_wake[i].Age >= _wake[i].Life) { _wake[i].Active = false; continue; }
                var t = _wake[i].Age / _wake[i].Life;
                _wakeMm.SetInstanceTransform(n, new Transform3D(Basis.Identity.Scaled(new Vector3(1f + t * 2f, 1f, 1f + t)), _wake[i].Center));
                _wakeMm.SetInstanceColor(n, new Color(0.95f, 0.97f, 1f, 0.7f * (1f - t)).SrgbToLinear());
                n++;
            }
            _wakeMm.VisibleInstanceCount = n;
        }

        void RenderBreath()
        {
            var n = 0;
            for (var i = 0; i < BreathCap; i++)
            {
                if (!_breath[i].Active) continue;
                _breath[i].Age += 0.016f;
                if (_breath[i].Age >= _breath[i].Life) { _breath[i].Active = false; continue; }
                var t = _breath[i].Age / _breath[i].Life;
                var c = _breath[i].Center; c.Y += t * 0.6f; // puff drifts up
                _breathMm.SetInstanceTransform(n, new Transform3D(Basis.Identity.Scaled(new Vector3(1f + t, 1f + t, 1f + t)), c));
                _breathMm.SetInstanceColor(n, new Color(0.9f, 0.93f, 0.96f, 0.5f * (1f - t)).SrgbToLinear());
                n++;
            }
            _breathMm.VisibleInstanceCount = n;
        }

        void RenderRipples()
        {
            var n = 0;
            for (var i = 0; i < RippleCap; i++)
            {
                if (!_ripples[i].Active) continue;
                var t = _ripples[i].Age / _ripples[i].Life;
                var r = 0.4f + t * 3.5f;
                var basis = Basis.Identity.Scaled(new Vector3(r, 1f, r));
                _rippleMm.SetInstanceTransform(n, new Transform3D(basis, _ripples[i].Center));
                _rippleMm.SetInstanceColor(n, new Color(0.72f, 0.86f, 0.96f, 1f - t).SrgbToLinear());
                n++;
            }
            _rippleMm.VisibleInstanceCount = n;
        }

        void RenderBoats()
        {
            for (var i = 0; i < BoatCount; i++)
            {
                var b = _boats[i];
                var basis = new Basis(Vector3.Up, b.Yaw);
                _hullMm.SetInstanceTransform(i, new Transform3D(basis, b.Position));
                _hullMm.SetInstanceColor(i, new Color(0.26f, 0.21f, 0.18f).SrgbToLinear());
                var cabin = b.Position + basis * new Vector3(-0.4f, 0.75f, 0f);
                _cabinMm.SetInstanceTransform(i, new Transform3D(basis, cabin));
                _cabinMm.SetInstanceColor(i, new Color(0.82f, 0.82f, 0.85f).SrgbToLinear());
            }
            _hullMm.VisibleInstanceCount = BoatCount;
            _cabinMm.VisibleInstanceCount = BoatCount;
        }

        void RenderSnow()
        {
            if (Season.Snow <= 0.01f) { _snowMm.VisibleInstanceCount = 0; return; }
            var n = (int)(Season.Snow * SnowCap);
            for (var i = 0; i < n; i++)
            {
                if (_snow[i] == Vector3.Zero) _snow[i] = new Vector3((float)(_rng.NextDouble() - 0.5) * 80f, (float)_rng.NextDouble() * 20f, (float)(_rng.NextDouble() - 0.5) * 80f);
                var p = _snow[i]; p.Y -= 0.03f; if (p.Y < 0f) p.Y = 20f; _snow[i] = p;
                _snowMm.SetInstanceTransform(i, new Transform3D(Basis.Identity, p));
                _snowMm.SetInstanceColor(i, new Color(0.95f, 0.97f, 1f, 0.9f).SrgbToLinear());
            }
            _snowMm.VisibleInstanceCount = n;
        }

        /// <summary>[U]: board the nearest moored boat, or step off the one being steered.</summary>
        public bool ToggleBoard(Vector2 focus)
        {
            if (_boarded >= 0) { _boats[_boarded].Throttle = 0f; _boats[_boarded].SpeedMps = 0f; _boarded = -1; return true; }
            for (var i = 0; i < BoatCount; i++)
                if (new Vector2(_boats[i].Position.X, _boats[i].Position.Z).DistanceTo(focus) <= BoardRange) { _boarded = i; return true; }
            return false;
        }

        public void Steer(float throttleDelta, float yawDelta)
        {
            if (_boarded < 0) return;
            _boats[_boarded].Throttle = Mathf.Clamp(_boats[_boarded].Throttle + throttleDelta, -1f, 1f);
            _boats[_boarded].Yaw += yawDelta;
        }

        public void Dispose() { _root?.QueueFree(); _root = null; }

        /// <summary>Headless self-test of the pure logic + pooled structures (zero GPU, synthetic terrain).</summary>
        public SelfTestResult RunHeadlessSelfTest()
        {
            var r = new SelfTestResult();
            r.SwimOk = WeatherWaterMath.Classify(0.0f) == ImmersionState.Dry
                       && WeatherWaterMath.Classify(0.6f) == ImmersionState.Wading
                       && WeatherWaterMath.Classify(2.0f) == ImmersionState.Swimming;

            for (var i = 0; i < RippleCap; i++) _ripples[i].Active = false;
            EmitRipple(Vector3.Zero);
            r.RipplesOk = _ripples[0].Active;
            UpdateRipples(2.0f);
            r.RipplesOk &= !_ripples[0].Active;                   // expires back to the pool

            // water everywhere, but land where x > 50: the boat must advance then stop at the shoreline.
            float Sample(float x, float z) => x > 50f ? 1f : -2f;
            var (p1, s1, stop1) = WeatherWaterMath.StepBoat(new Vector3(45f, 0f, 0f), Mathf.Pi / 2f, 1f, 0f, 0.5f, Sample);
            var moved = p1.X > 45f && !stop1 && s1 > 0f;
            var (_, _, stop2) = WeatherWaterMath.StepBoat(new Vector3(49.9f, 0f, 0f), Mathf.Pi / 2f, 1f, 9f, 0.5f, Sample);
            r.BoatNavOk = moved && stop2 && Boats == 5;

            var delay = WeatherWaterMath.ThunderDelay(686f);
            r.LightningOk = Mathf.Abs(delay - 2f) < 0.01f;

            r.Seasons = WeatherWaterMath.SeasonForDay(3f) == WeatherWater.Season.Spring
                        && WeatherWaterMath.SeasonForDay(8f) == WeatherWater.Season.Summer
                        && WeatherWaterMath.SeasonForDay(16f) == WeatherWater.Season.Autumn
                        && WeatherWaterMath.SeasonForDay(24f) == WeatherWater.Season.Winter ? 4 : 0;
            for (var i = 0; i < WakeCap; i++) _wake[i].Active = false;
            _wakeTimer = 0f;
            EmitWake(new PlayableBoat { SpeedMps = 2f, Position = Vector3.Zero, Yaw = 0f });
            r.WakeOk = _wake[0].Active;
            for (var i = 0; i < BreathCap; i++) _breath[i].Active = false;
            EmitInto(_breath, Vector3.Zero, 1f);
            r.BreathOk = _breath[0].Active;
            r.Pass = r.SwimOk && r.RipplesOk && r.BoatNavOk && r.LightningOk && r.Seasons == 4 && r.WakeOk && r.BreathOk;
            return r;
        }

        public struct SelfTestResult
        {
            public bool Pass, SwimOk, RipplesOk, BoatNavOk, LightningOk, WakeOk, BreathOk;
            public int Seasons;
        }
    }
}
