// GodotVfxPool.cs — backend for IGodotWorldBuilder.TriggerVfxEvent: round-robin pools of one-shot GpuParticles3D
// bursts (muzzle_flash, hit_spark, blood, fire, rain_splash, scorch/explosion), a ring buffer of Decals (blood pools,
// scorch marks) and short-lived flash lights. Everything is allocated up front; an event only moves and restarts nodes.
// Emitter/decal assets: GodotVfxPool.Assets.cs.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotVfxPool
    {
        private const int PerKind = 8;
        private const int DecalCount = 16;
        private const int FlashCount = 8;
        private const int FireCount = 4;
        private const float FireBurnS = 8f;

        private readonly Node3D _root;
        private readonly ZomberaMain _host;
        private readonly GpuParticles3D[][] _pools = new GpuParticles3D[(int)Fx.Count][];
        private readonly int[] _next = new int[(int)Fx.Count];
        private readonly Decal[] _decals = new Decal[DecalCount];
        private readonly float[] _bloodDryTimeLeft = new float[DecalCount];
        private static readonly Color FreshBloodModulate = new(0.72f, 0.51f, 0.51f, 0.92f);
        private static readonly Color DryBloodModulate = new(0.47f, 0.50f, 0.32f, 0.80f);
        private readonly OmniLight3D[] _flashes = new OmniLight3D[FlashCount];
        private readonly float[] _flashLife = new float[FlashCount];
        private readonly float[] _flashMax = new float[FlashCount];
        private readonly float[] _flashEnergy = new float[FlashCount];
        private readonly float[] _fireLife = new float[FireCount];
        private int _nextDecal;
        private int _nextFlash;

        private enum Fx { Muzzle, Spark, Blood, Fire, Splash, Smoke, Count }

        // Invoked for "lightning" events (the Forward+ director strike).
        public Action Lightning { get; set; }
        public int EventCount { get; private set; }

        public GodotVfxPool(Node3D parent)
        {
            _host = parent as ZomberaMain;
            _root = new Node3D { Name = "VfxPool" };
            parent.AddChild(_root);
            BuildPools();
            BuildDecals();
            for (var i = 0; i < FlashCount; i++)
            {
                _flashes[i] = new OmniLight3D { OmniRange = 3.2f, ShadowEnabled = false, Visible = false };
                _root.AddChild(_flashes[i]);
            }
        }

        public bool Trigger(string kind, Vector3 pos, float scale)
        {
            scale = Mathf.Clamp(scale, 0.2f, 5f);
            EventCount++;
            switch (kind)
            {
                case "muzzle_flash": Burst(Fx.Muzzle, pos, scale); Flash(pos, new Color(1f, 0.72f, 0.38f), 2.2f * scale, 0.07f); return true;
                case "hit_spark": Burst(Fx.Spark, pos, scale); return true;
                case "blood": Burst(Fx.Blood, pos, scale); StampBlood(pos, scale); return true;
                case "fire": Ignite(pos, scale); return true;
                case "scorch":
                case "explosion": Burst(Fx.Smoke, pos, scale); Stamp(_scorchTex, pos, 2.4f * scale); Flash(pos, new Color(1f, 0.6f, 0.3f), 10f * scale, 0.25f); return true;
                case "rain_splash": Burst(Fx.Splash, pos, scale); return true;
                case "lightning": Lightning?.Invoke(); return true;
                default: EventCount--; return false;
            }
        }

        private int Burst(Fx fx, Vector3 pos, float scale)
        {
            var i = _next[(int)fx];
            _next[(int)fx] = (i + 1) % _pools[(int)fx].Length;
            var p = _pools[(int)fx][i];
            p.GlobalTransform = new Transform3D(Basis.FromScale(Vector3.One * scale), pos);
            p.Emitting = true;
            p.Restart();
            return i;
        }

        private void Ignite(Vector3 pos, float scale)
        {
            var slot = Burst(Fx.Fire, pos, scale);
            _fireLife[slot] = FireBurnS;
            Stamp(_scorchTex, pos, 2f * scale);
            Flash(pos + Vector3.Up, new Color(1f, 0.55f, 0.22f), 4f * scale, FireBurnS);
        }

        private void StampBlood(Vector3 hit, float scale)
        {
            var terrain = _host?.WorldScene?.Terrain;
            var walkable = (_host?.Subsystems?.ActorSystem as GodotRealActorSystem)?.WalkableSurface;
            hit.Y = walkable?.SampleGroundY(terrain, hit.X, hit.Z) ?? terrain?.Sample(hit.X, hit.Z) ?? hit.Y;
            Stamp(_bloodTex, hit, 1.65f * scale, _bloodNormal);
        }

        private void Stamp(Texture2D tex, Vector3 pos, float size, Texture2D normal = null)
        {
            var d = _decals[_nextDecal];
            bool blood = normal != null;
            _bloodDryTimeLeft[_nextDecal] = blood ? GodotBloodSplatter.DryAfterSeconds : 0f;
            d.Modulate = blood ? FreshBloodModulate : Colors.White;
            _nextDecal = (_nextDecal + 1) % _decals.Length;
            d.TextureAlbedo = tex;
            d.TextureNormal = normal;
            d.NormalFade = normal == null ? 0f : 0.68f;
            d.Size = new Vector3(size, 0.8f, size);
            var yaw = (pos.X * 12.9898f + pos.Z * 78.233f) % Mathf.Tau;
            var lift = normal == null ? 0.5f : 0.05f;
            d.GlobalTransform = new Transform3D(new Basis(Vector3.Up, yaw), pos + Vector3.Up * lift);
            d.Visible = true;
        }

        private void Flash(Vector3 pos, Color color, float energy, float seconds)
        {
            var i = _nextFlash;
            _nextFlash = (i + 1) % FlashCount;
            var l = _flashes[i];
            l.GlobalPosition = pos + new Vector3(0f, 0.4f, 0f);
            l.LightColor = color;
            l.LightEnergy = energy;
            l.Visible = true;
            _flashLife[i] = _flashMax[i] = seconds;
            _flashEnergy[i] = energy;
        }

        public void Tick(double dt)
        {
            var step = (float)dt;
            if (step > 0f && _host?.StainTimersPaused != true) DryBloodDecals(step);
            for (var i = 0; i < FlashCount; i++)
            {
                if (_flashLife[i] <= 0f) continue;
                _flashLife[i] -= step;
                var k = Math.Max(0f, _flashLife[i] / _flashMax[i]);
                _flashes[i].LightEnergy = _flashEnergy[i] * k * (0.85f + 0.15f * MathF.Sin(_flashLife[i] * 37f));
                _flashes[i].Visible = k > 0f;
            }
            for (var i = 0; i < FireCount; i++)
            {
                if (_fireLife[i] <= 0f) continue;
                _fireLife[i] -= step;
                if (_fireLife[i] <= 0f) _pools[(int)Fx.Fire][i].Emitting = false;
            }
        }

        private void DryBloodDecals(float dt)
        {
            for (int i = 0; i < _bloodDryTimeLeft.Length; i++)
            {
                if (_bloodDryTimeLeft[i] <= 0f) continue;
                _bloodDryTimeLeft[i] = MathF.Max(0f, _bloodDryTimeLeft[i] - dt);
                float wet = _bloodDryTimeLeft[i] / GodotBloodSplatter.DryAfterSeconds;
                _decals[i].Modulate = DryBloodModulate.Lerp(FreshBloodModulate, wet);
            }
        }
    }
}
