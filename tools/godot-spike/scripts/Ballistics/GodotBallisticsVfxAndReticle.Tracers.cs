// Draws snapshot shots and stepped projectiles in one depth-tested, camera-facing batch.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotBallisticsVfxAndReticle
    {
        private const float SteppedTracerLifetime = 0.038f;

        private MultiMesh BuildTracerPool()
        {
            // The shader stretches the quad along local Z. Include that extent in the CPU culling bounds.
            var quad = new QuadMesh { CustomAabb = new Aabb(-0.5f, -0.5f, -0.5f, 1f, 1f, 1f) };
            var pool = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseCustomData = true, Mesh = quad, InstanceCount = _tracers.Length, VisibleInstanceCount = 0
            };
            _vfxRoot.AddChild(new MultiMeshInstance3D
            {
                Name = "BallisticsTracers", Multimesh = pool,
                MaterialOverride = GD.Load<ShaderMaterial>("res://assets/vfx/bullet_tracer.tres"),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off
            });
            return pool;
        }

        public void SpawnTracer(Vector3 start, Vector3 end, bool suppressed)
        {
            var length = start.DistanceTo(end);
            if (length < 0.025f) return;
            _tracers[_tracerCursor] = NewTracer(start, end, suppressed, TracerLifetime(length));
            _tracerCursor = (_tracerCursor + 1) % PoolCapacity;
        }

        private static float TracerLifetime(float length) => Math.Clamp(0.047f + length * 0.0017f, 0.05f, 0.108f);
        private static float InitialTracerHead(float length) => MathF.Min(length * 0.19f, 1.3f);
        private static float TracerTailLength(float length) => MathF.Min(length * 0.39f, 4.4f);

        internal static float TracerContactTime(float distance)
        {
            if (distance < 0.025f) return 0f;
            var remaining = distance - InitialTracerHead(distance);
            return TracerLifetime(distance) * remaining / (remaining + TracerTailLength(distance));
        }

        internal void ShowProjectileTracer(int projectileIndex, Vector3 start, Vector3 end, bool suppressed)
        {
            // Each flying pellet replaces its own last segment, including the terminal contact.
            _tracers[PoolCapacity + projectileIndex] = NewTracer(start, end, suppressed, SteppedTracerLifetime);
        }

        internal void ShowBattleTracer(int projectileId, Vector3 start, Vector3 end)
        {
            int slot = -1;
            for (int i = 0; i < _battleTracerIds.Length; i++)
            {
                ref var tracer = ref _tracers[FirstBattleTracer + i];
                if (!tracer.Active)
                {
                    if (slot < 0) slot = i;
                    continue;
                }
                if (_battleTracerIds[i] != projectileId) continue;
                // A contact immediately beyond the preceding step still needs a visible trailing edge.
                if (start.DistanceSquaredTo(end) < 0.025f * 0.025f) start = tracer.Start;
                slot = i;
                break;
            }
            if (slot < 0) return;
            _battleTracerIds[slot] = projectileId;
            _tracers[FirstBattleTracer + slot] = NewTracer(start, end, false, SteppedTracerLifetime);
        }

        internal void ClearBattleTracers()
        {
            Array.Clear(_tracers, FirstBattleTracer, BattleTracerCapacity);
            // TickTracers packs the battle effects after the other shots in the same draw call.
            ActiveTracerCount = _visibleNonBattleTracers;
            if (_tracerMm != null) _tracerMm.VisibleInstanceCount = ActiveTracerCount;
        }

        private static TracerSegment NewTracer(Vector3 start, Vector3 end, bool suppressed, float lifetime) =>
            new() { Active = true, Start = start, End = end, MaxAgeSec = lifetime,
                Color = suppressed ? new Color(1f, 1f, 1f, 0.52f) : Colors.White };

        private void TickTracers(float dt)
        {
            var visible = 0;
            for (var i = 0; i < _tracers.Length; i++)
            {
                if (i == FirstBattleTracer) _visibleNonBattleTracers = visible;
                ref var tracer = ref _tracers[i];
                if (!tracer.Active) continue;
                if (WriteTracer(visible, tracer, i >= PoolCapacity)) visible++;
                // Submit the first exposure even when the frame takes longer than the entire effect.
                tracer.AgeSec += dt;
                tracer.Active = tracer.AgeSec < tracer.MaxAgeSec;
            }
            ActiveTracerCount = visible;
            _tracerMm.VisibleInstanceCount = visible;
        }

        private bool WriteTracer(int index, in TracerSegment tracer, bool stepped)
        {
            var axis = tracer.End - tracer.Start;
            var length = axis.Length();
            if (length < 0.025f) return false;
            var progress = tracer.AgeSec / tracer.MaxAgeSec;
            var trail = stepped ? MathF.Min(length, 4.4f) : TracerTailLength(length);
            var leading = stepped ? length : Mathf.Lerp(InitialTracerHead(length), length + trail, progress);
            var head = MathF.Min(leading, length);
            var tail = MathF.Max(0f, leading - trail);
            var span = head - tail;
            if (span < 0.008f) return false;
            var direction = axis / length;
            var basis = AlignZBasis(direction) * Basis.FromScale(new Vector3(1f, 1f, span));
            var middle = tracer.Start + direction * ((tail + head) * 0.5f);
            var energy = tracer.Color.A * (1f - Mathf.SmoothStep(stepped ? 0.0f : 0.70f, 1f, progress));
            _tracerMm.SetInstanceTransform(index, new Transform3D(basis, middle));
            _tracerMm.SetInstanceCustomData(index, new Color(energy, 0f, 0f, 1f));
            return true;
        }
    }
}
