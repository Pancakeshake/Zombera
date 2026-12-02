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
                _rippleMm.SetInstanceColor(n, new Color(0.72f, 0.86f, 0.96f, 1f - t).SrgbToLinear());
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
    }
}
