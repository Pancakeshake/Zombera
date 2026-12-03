// GodotForwardPlusDirector.Lights.cs — pooled night lights: a fixed set of OmniLight3D moved onto the street lamps
// nearest the camera target (re-picked every 0.4 s), and SpotLight3D headlights on moving sim cars (every frame).
// Pools are allocated once; nothing allocates per frame.

using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotForwardPlusDirector
    {
        private const int LampPoolSize = 28;
        private const int HeadlightPoolSize = 12;
        private const double LampRefreshS = 0.4;
        private const float HeadlightRangeSq = 160f * 160f;

        private OmniLight3D[] _lamps;
        private SpotLight3D[] _heads;
        private Vector3[] _lampSources = Array.Empty<Vector3>();
        private float[] _lampD2 = Array.Empty<float>();
        private int[] _lampIdx = Array.Empty<int>();
        private const int SpillPoolSize = 2;
        private OmniLight3D[] _spill = Array.Empty<OmniLight3D>();
        private OmniLight3D _rearPool;
        private OmniLight3D _frontPool;
        private Vector2 _spillFocus = new Vector2(float.MaxValue, float.MaxValue);
        private double[] _spillD2 = Array.Empty<double>();
        private int[] _spillIdx = Array.Empty<int>();
        private ZomberaMain _host;
        private double _lampTimer;
        private bool _lightsOn;
        private GodotLampMoths _moths;

        private void TickLampMoths(float dt, Vector2 focus)
        {
            var player = _host?.Subsystems?.GameplaySystem as GodotPlaytestController;
            bool active = !IsDay && _weather != WeatherPreset.Storm && _lampSources.Length > 0
                && _host?.WeatherWater?.Season.TempC >= 11f && player?.IsMenuActive == false;
            if (active) _moths ??= new GodotLampMoths(_sceneRoot);
            bool paused = _host?.IsSimulationPaused == true || player?.IsTacticalPaused == true;
            _moths?.Tick(paused ? 0f : dt, _lamps, focus, active);
        }

        private void InitLightPools(Node3D parent)
        {
            _host = parent as ZomberaMain;
            var root = new Node3D { Name = "NightLights" };
            parent.AddChild(root);
            _lamps = new OmniLight3D[LampPoolSize];
            for (var i = 0; i < _lamps.Length; i++)
            {
                _lamps[i] = new OmniLight3D
                {
                    OmniRange = 22f, LightEnergy = 2.7f, LightColor = new Color(1f, 0.78f, 0.52f),
                    LightVolumetricFogEnergy = 0f, ShadowEnabled = false, Visible = false,
                };
                root.AddChild(_lamps[i]);
            }
            _heads = new SpotLight3D[HeadlightPoolSize];
            for (var i = 0; i < _heads.Length; i++)
            {
                _heads[i] = new SpotLight3D
                {
                    SpotRange = 30f, SpotAngle = 26f, LightEnergy = 3.5f, LightColor = new Color(1f, 0.95f, 0.85f),
                    LightVolumetricFogEnergy = 0f, ShadowEnabled = false, Visible = false,
                };
                root.AddChild(_heads[i]);
            }
            _spill = new OmniLight3D[SpillPoolSize];
            for (var i = 0; i < _spill.Length; i++)
            {
                _spill[i] = new OmniLight3D { OmniRange = 23f, LightEnergy = 2.65f, LightColor = new Color(1f, 0.76f, 0.48f), LightVolumetricFogEnergy = 0f, ShadowEnabled = false, Visible = false };
                root.AddChild(_spill[i]);
            }
        }

        // Lamp head positions from the streetscape dresser.
        public void SetLampSources(Vector3[] heads)
        {
            _lampSources = heads ?? Array.Empty<Vector3>();
            _lampD2 = new float[_lampSources.Length];
            _lampIdx = new int[_lampSources.Length];
            _lampTimer = 0;
        }

        private void TickLights(double dt, Vector2 focus)
        {
            _lightsOn = !IsDay || _weather == WeatherPreset.Storm;
            PlaceHeadlights(focus);
            if ((_lampTimer -= dt) > 0) return;
            _lampTimer = LampRefreshS;
            // Strictly <= 6 active night OmniLights: 2 lamps + 2 cross-street shop-window spills + rear/front rim pools.
            var n = _lightsOn ? Math.Min(NearestLamps(focus), 2) : 0;
            var secondIdx = n > 1 ? PickSpacedLampIndex(n) : 1;
            for (var i = 0; i < _lamps.Length; i++)
            {
                _lamps[i].Visible = i < n;
                if (i == 0 && n > 0) _lamps[i].Position = _lampSources[_lampIdx[0]];
                else if (i == 1 && n > 1) _lamps[i].Position = _lampSources[_lampIdx[secondIdx]];
            }
            PlaceWindowSpill(focus, !IsDay);
            if (_rearPool == null && _lamps.Length > 0 && _lamps[0] != null) {
                _rearPool = new OmniLight3D { OmniRange = 38f, OmniAttenuation = 1.45f, LightEnergy = 4.6f, LightColor = new Color(1.0f, 0.80f, 0.52f), LightVolumetricFogEnergy = 0f, ShadowEnabled = false, Visible = false };
                _lamps[0].GetParent().AddChild(_rearPool);
                _frontPool = new OmniLight3D { OmniRange = 24f, OmniAttenuation = 1.45f, LightEnergy = 3.2f, LightColor = new Color(1.0f, 0.72f, 0.42f), LightVolumetricFogEnergy = 0f, ShadowEnabled = false, Visible = false };
                _lamps[0].GetParent().AddChild(_frontPool);
            }
            if (_rearPool != null) {
                _rearPool.Visible = _lightsOn && n > 0;
                if (_frontPool != null) _frontPool.Visible = _lightsOn && n > 0;
                if (_lightsOn && n > 0) {
                    var camV = _host?.CameraController?.Camera?.GlobalPosition ?? Vector3.Zero;
                    var toCam = new Vector2(camV.X, camV.Z) - focus;
                    toCam = toCam.LengthSquared() > 0.01f ? toCam.Normalized() : new Vector2(0f, -1f);
                    var rp = focus - toCam * 16f;
                    var ry = (_ground?.Sample(rp.X, rp.Y) ?? 0f) + 4.4f;
                    _rearPool.Position = new Vector3(rp.X, ry, rp.Y);
                    // R46-C3 #14: right-hand upper storefront curb (~32 m up-avenue, offset to the right lane edge)
                    // warmly side-rims the nearest right-lane zombie rows so they separate from the darker rows behind.
                    var fwd = -toCam;
                    var fp = focus + fwd * 32f + new Vector2(-fwd.Y, fwd.X) * 7f;
                    var fy = (_ground?.Sample(fp.X, fp.Y) ?? 0f) + 3.6f;
                    if (_frontPool != null) _frontPool.Position = new Vector3(fp.X, fy, fp.Y);
                }
            }
        }

        private int PickSpacedLampIndex(int activeCount)
        {
            if (activeCount < 2 || _lampSources.Length < 2) return 0;
            var p0 = _lampSources[_lampIdx[0]];
            var limit = Math.Min(_lampSources.Length, 10);
            for (var i = 1; i < limit; i++)
            {
                if (_lampSources[_lampIdx[i]].DistanceSquaredTo(p0) >= 16f * 16f) return i;
            }
            return 1;
        }

        // Lit windows alone read flat at night; drop two warm shadowless bounce pools on opposite
        // sides of the street so both right and left commercial shopfronts & far-side zombies separate.
        private void PlaceWindowSpill(Vector2 focus, bool lightsOn)
        {
            var buildings = _host?.WorldScene?.Buildings;
            if (!lightsOn || buildings == null || buildings.Count == 0)
            {
                foreach (var s in _spill) s.Visible = false;
                return;
            }
            // Only re-pick the nearest shopfronts when the camera moves; a static night shot otherwise
            // re-sorts all ~20k buildings every 0.4s (~17ms CPU spike driving p99 frame time up).
            if ((focus - _spillFocus).LengthSquared() <= 8f * 8f) return;
            _spillFocus = focus;
            if (_spillD2.Length != buildings.Count) { _spillD2 = new double[buildings.Count]; _spillIdx = new int[buildings.Count]; }
            for (var i = 0; i < buildings.Count; i++)
            {
                var dx = buildings[i].X - focus.X;
                var dz = buildings[i].Z - focus.Y;
                _spillD2[i] = dx * dx + dz * dz;
                _spillIdx[i] = i;
            }
            Array.Sort(_spillD2, _spillIdx, 0, buildings.Count);
            var picked0 = _spillIdx[0];
            var picked1 = PickOppositeStreetBuilding(buildings, focus, picked0);
            PlaceSpillAtBuilding(_spill[0], buildings[picked0], focus);
            if (_spill.Length > 1)
            {
                if (picked1 >= 0) PlaceSpillAtBuilding(_spill[1], buildings[picked1], focus, 8.4f);
                else _spill[1].Visible = false;
            }
        }

        private int PickOppositeStreetBuilding(System.Collections.Generic.IReadOnlyList<WorldSimBuildingMeta> buildings, Vector2 focus, int firstIdx)
        {
            if (buildings.Count < 2) return -1;
            var b0 = buildings[firstIdx];
            var dir0 = new Vector2(b0.X - focus.X, b0.Z - focus.Y);
            dir0 = dir0.LengthSquared() > 0.01f ? dir0.Normalized() : Vector2.Right;
            var searchMax = Math.Min(buildings.Count, 24);
            var fallback = _spillIdx[1];
            for (var k = 1; k < searchMax; k++)
            {
                var idx = _spillIdx[k];
                var b = buildings[idx];
                var d = new Vector2(b.X - focus.X, b.Z - focus.Y);
                if (d.LengthSquared() < 9f) continue;
                var nd = d.Normalized();
                if (nd.Dot(dir0) < -0.25f) return idx;
                if (fallback == _spillIdx[1] && (new Vector2(b.X - b0.X, b.Z - b0.Z)).LengthSquared() >= 18f * 18f)
                    fallback = idx;
            }
            return fallback;
        }

        private void PlaceSpillAtBuilding(OmniLight3D light, WorldSimBuildingMeta b, Vector2 focus, float yOff = 3.6f)
        {
            var gy = _ground?.Sample(b.X, b.Z) ?? 0f;
            var toStreet = focus - new Vector2(b.X, b.Z);
            if (toStreet.LengthSquared() > 0.01f)
                toStreet = toStreet.Normalized() * (Mathf.Max(b.Width, b.Depth) * 0.5f + 3.6f);
            if (yOff > 3.6f)
            {
                // Elevated warm-amber awning spill: lifts the right-hand boulevard facade so upper storefront bays
                // separate; range reaches the upper-row windows while attenuation keeps the roof edge dark.
                light.OmniRange = 60f; light.OmniAttenuation = 1.55f; toStreet *= 0.55f;
                light.LightEnergy = 2.6f; light.LightColor = new Color(0.95f, 0.78f, 0.54f);
            }
            // Pool sits low near the road so the pavement under the horde catches the warm amber spill the zombies reflect.
            light.Position = new Vector3(b.X + toStreet.X, gy + yOff, b.Z + toStreet.Y);
            light.Visible = true;
        }

        private int NearestLamps(Vector2 focus)
        {
            var n = _lampSources.Length;
            for (var i = 0; i < n; i++)
            {
                float dx = _lampSources[i].X - focus.X, dz = _lampSources[i].Z - focus.Y;
                _lampD2[i] = dx * dx + dz * dz;
                _lampIdx[i] = i;
            }
            Array.Sort(_lampD2, _lampIdx, 0, n);
            return Math.Min(n, LampPoolSize);
        }

        private void PlaceHeadlights(Vector2 focus)
        {
            var used = 0;
            var cars = _lightsOn ? _host?.LastFrame?.Cars : null;
            if (cars != null)
            {
                foreach (var car in cars)
                {
                    if (used >= _heads.Length) break;
                    if (!HeadlightsOn(car, focus)) continue;
                    AimHeadlight(_heads[used++], car);
                }
            }
            for (var i = used; i < _heads.Length; i++) _heads[i].Visible = false;
        }

        private static bool HeadlightsOn(WorldSimCarDto car, Vector2 focus)
        {
            float dx = car.X - focus.X, dz = car.Z - focus.Y;
            return car.Speed > 0.5f && dx * dx + dz * dz < HeadlightRangeSq;
        }

        // Sim yaw = atan2(dx, dz), so forward is (sin yaw, 0, cos yaw); a SpotLight3D shines down its local -Z.
        private static void AimHeadlight(SpotLight3D light, WorldSimCarDto car)
        {
            var fwd = new Vector3(MathF.Sin(car.Yaw), 0f, MathF.Cos(car.Yaw));
            var origin = new Vector3(car.X, car.Y + 0.8f, car.Z) + fwd * 2.2f;
            light.Visible = true;
            light.GlobalTransform = new Transform3D(Basis.LookingAt(fwd + new Vector3(0f, -0.12f, 0f), Vector3.Up), origin);
        }
    }
}
