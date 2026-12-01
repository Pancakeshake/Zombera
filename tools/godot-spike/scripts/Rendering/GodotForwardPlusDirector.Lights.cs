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
        private const int SpillPoolSize = 1;
        private OmniLight3D[] _spill = Array.Empty<OmniLight3D>();
        private OmniLight3D _rearPool;
        private OmniLight3D _frontPool;
        private Vector2 _spillFocus = new Vector2(float.MaxValue, float.MaxValue);
        private double[] _spillD2 = Array.Empty<double>();
        private int[] _spillIdx = Array.Empty<int>();
        private ZomberaMain _host;
        private double _lampTimer;
        private bool _lightsOn;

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
                    OmniRange = 18f, LightEnergy = 2.4f, LightColor = new Color(1f, 0.78f, 0.52f),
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
                _spill[i] = new OmniLight3D { OmniRange = 15f, LightEnergy = 2.2f, LightColor = new Color(1f, 0.74f, 0.45f), LightVolumetricFogEnergy = 0f, ShadowEnabled = false, Visible = false };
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
            var n = _lightsOn ? Math.Min(NearestLamps(focus), 3) : 0;
            for (var i = 0; i < _lamps.Length; i++)
            {
                _lamps[i].Visible = i < n;
                if (i < n) _lamps[i].Position = _lampSources[_lampIdx[i]];
            }
            PlaceWindowSpill(focus, !IsDay);
            if (_rearPool == null && _lamps.Length > 0 && _lamps[0] != null) {
            	_rearPool = new OmniLight3D { OmniRange = 18f, LightEnergy = 1.5f, LightColor = new Color(0.95f, 0.80f, 0.62f), LightVolumetricFogEnergy = 0f, ShadowEnabled = false, Visible = false };
            	_lamps[0].GetParent().AddChild(_rearPool);
                _frontPool = new OmniLight3D { OmniRange = 18f, LightEnergy = 1.8f, LightColor = new Color(0.98f, 0.86f, 0.66f), LightVolumetricFogEnergy = 0f, ShadowEnabled = false, Visible = false };
                _lamps[0].GetParent().AddChild(_frontPool);
            }
            if (_rearPool != null) {
            	_rearPool.Visible = _lightsOn && n > 0;
            if (_frontPool != null) _frontPool.Visible = _lightsOn && n > 0;
            	if (_lightsOn && n > 0) {
            		var far = new Vector2(_lampSources[_lampIdx[n - 1]].X, _lampSources[_lampIdx[n - 1]].Z);
            		var rdir = far - focus;
            		rdir = rdir.LengthSquared() > 0.01f ? rdir.Normalized() : new Vector2(0f, 1f);
            		var rp = focus + rdir * 24f;
            		var ry = (_ground?.Sample(rp.X, rp.Y) ?? 0f) + 3.2f;
            		_rearPool.Position = new Vector3(rp.X, ry, rp.Y);
                // one shadowless low pool on the near-camera roadway so foreground zombie limbs separate from the asphalt
                var camV = _host?.CameraController?.Camera?.GlobalPosition ?? Vector3.Zero;
                var toCam = new Vector2(camV.X, camV.Z) - focus;
                toCam = toCam.LengthSquared() > 0.01f ? toCam.Normalized() : new Vector2(0f, -1f);
                var fp = focus + toCam * 16f; var fy = (_ground?.Sample(fp.X, fp.Y) ?? 0f) + 4.0f;
                if (_frontPool != null) _frontPool.Position = new Vector3(fp.X, fy, fp.Y);
            	}
            }
        }

        // Lit windows alone read flat at night; drop a few warm shadowless pools at the
        // nearest building facades so ground and figures below occupied shopfronts separate.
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
            var n = Math.Min(SpillPoolSize, buildings.Count);
            for (var i = 0; i < _spill.Length; i++)
            {
                _spill[i].Visible = i < n;
                if (i >= n) continue;
                var b = buildings[_spillIdx[i]];
                var gy = _ground?.Sample(b.X, b.Z) ?? 0f;
                // Nudge the warm pool outward toward the street so it washes the sidewalk/crowd, not the wall interior.
                var toStreet = focus - new Vector2(b.X, b.Z);
                if (toStreet.LengthSquared() > 0.01f) toStreet = toStreet.Normalized() * (Mathf.Max(b.Width, b.Depth) * 0.5f + 3.2f);
                _spill[i].Position = new Vector3(b.X + toStreet.X, gy + 4.8f, b.Z + toStreet.Y);
            }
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
