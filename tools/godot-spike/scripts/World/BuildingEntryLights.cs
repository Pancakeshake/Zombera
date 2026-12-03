// Local light projected by the nearest authored lamp lenses in the streamed district.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class BuildingEntryLights
    {
        private const int Budget = 4;
        private const float MaxDistance = 26f;
        private readonly record struct Emitter(int Building, Vector3 Position, Vector3 Normal);
        private readonly List<Emitter> _emitters = new(256);
        private readonly SpotLight3D[] _lights = new SpotLight3D[Budget];
        private readonly int[] _nearest = new int[Budget];
        private readonly float[] _distance = new float[Budget];
        private readonly Node3D _parent;
        private Vector3 _lastFocus = Vector3.Inf;

        internal BuildingEntryLights(Node3D parent) => _parent = parent;

        internal int VisibleCount
        {
            get
            {
                int count = 0;
                foreach (var light in _lights) if (light?.Visible == true) count++;
                return count;
            }
        }

        internal void Clear() => _emitters.Clear();

        internal void Add(int building, KitEntryLight[] fixtures, Transform3D transform)
        {
            foreach (var fixture in fixtures)
            {
                var normal = new Vector3(fixture.Nx, fixture.Ny, fixture.Nz);
                var position = new Vector3(fixture.X, fixture.Y, fixture.Z) + normal * fixture.Push;
                _emitters.Add(new Emitter(building, transform * position, (transform.Basis * normal).Normalized()));
            }
        }

        internal void Hide()
        {
            foreach (var light in _lights)
                if (light != null) light.Visible = false;
            _lastFocus = Vector3.Inf;
        }

        internal void Update(Vector3 focus, int excludedBuilding = -1, bool force = false)
        {
            if (!force && focus.DistanceSquaredTo(_lastFocus) < 4f) return;
            _lastFocus = focus;
            Array.Fill(_nearest, -1);
            Array.Fill(_distance, MaxDistance * MaxDistance);
            for (int i = 0; i < _emitters.Count; i++)
            {
                var emitter = _emitters[i];
                if (emitter.Building == excludedBuilding) continue;
                var squared = focus.DistanceSquaredTo(emitter.Position);
                if (squared < _distance[Budget - 1]) Insert(i, squared);
            }
            for (int slot = 0; slot < Budget; slot++) Apply(slot);
        }

        private void Insert(int emitter, float squared)
        {
            int slot = Budget - 1;
            while (slot > 0 && squared < _distance[slot - 1])
            {
                _distance[slot] = _distance[slot - 1];
                _nearest[slot] = _nearest[slot - 1];
                slot--;
            }
            _distance[slot] = squared;
            _nearest[slot] = emitter;
        }

        private void Apply(int slot)
        {
            var light = _lights[slot];
            if (_nearest[slot] < 0)
            {
                if (light != null) light.Visible = false;
                return;
            }
            if (light == null)
            {
                light = new SpotLight3D
                {
                    Name = $"EntryLight{slot}", LightColor = new Color(1f, 0.80f, 0.59f),
                    SpotRange = 3.8f, SpotAngleAttenuation = 0.9f,
                    SpotAttenuation = 1.15f, LightSpecular = 0.3f, ShadowEnabled = false,
                };
                _parent.AddChild(light);
                _lights[slot] = light;
            }
            var emitter = _emitters[_nearest[slot]];
            var normal = emitter.Normal;
            // Graze the threshold from outside. Only the dim edge can reach the mounting wall.
            var direction = (Vector3.Down + new Vector3(normal.X, 0, normal.Z) * 1.05f).Normalized();
            light.SpotAngle = normal.Y < -0.9f ? 58f : 50f;
            var up = Mathf.Abs(direction.Y) > 0.99f ? Vector3.Forward : Vector3.Up;
            light.Transform = new Transform3D(Basis.LookingAt(direction, up), emitter.Position);
            light.LightEnergy = 1.7f * (1f - Mathf.SmoothStep(16f, MaxDistance, Mathf.Sqrt(_distance[slot])));
            light.Visible = true;
        }
    }
}
