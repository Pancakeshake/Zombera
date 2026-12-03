// Routes each simulation shot to the ballistic tracer pool and keeps transient melee and defense feedback local.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestWorldRenderer
    {
        private void SyncRecentFx(List<PlaytestFxEventDto> events)
        {
            if (events is not { Count: > 0 } || events[^1].Id == _lastFxId) return;
            if (events[^1].Id < _lastFxId) _lastFxId = 0;
            var ballistics = _host?.Ballistics;
            var previousId = _lastFxId;
            for (var i = 0; i < events.Count; i++)
            {
                var ev = events[i];
                if (ev.Id <= _lastFxId) continue;
                _lastFxId = ev.Id;
                var start = new Vector3(ev.X1, ev.Y1, ev.Z1);
                var end = new Vector3(ev.X2, ev.Y2, ev.Z2);
                if (ev.Kind is "tracer" or "tracer_hit")
                {
                    // Simulated pellets that share one contact should not additively overexpose it.
                    if (ballistics != null && !AlreadyDrewPath(events, i, previousId))
                        ballistics.Vfx.SpawnTracer(start, end, ballistics.CurrentProfile.IsSuppressed);
                }
                else if (_root.Visible) ShowCombatFeedback(ev, start, end);
            }
        }

        private static bool AlreadyDrewPath(List<PlaytestFxEventDto> events, int index, long previousId)
        {
            var shot = events[index];
            for (var j = index - 1; j >= 0; j--)
            {
                var other = events[j];
                if (other.Id <= previousId || other.Tick != shot.Tick) break;
                if (other.Kind is not ("tracer" or "tracer_hit")) continue;
                if (other.X1 == shot.X1 && other.Y1 == shot.Y1 && other.Z1 == shot.Z1 &&
                    other.X2 == shot.X2 && other.Y2 == shot.Y2 && other.Z2 == shot.Z2) return true;
            }
            return false;
        }

        private void ShowCombatFeedback(PlaytestFxEventDto ev, Vector3 p1, Vector3 p2)
        {
            var slot = _fxPool[_fxCursor];
            _fxCursor = (_fxCursor + 1) % FxPoolSize;

            var diff = p2 - p1;
            var len = MathF.Max(0.18f, diff.Length());
            var dir = diff.LengthSquared() > 1e-5f ? diff.Normalized() : Vector3.Forward;
            var up = MathF.Abs(dir.Y) > 0.95f ? Vector3.Right : Vector3.Up;
            var right = up.Cross(dir).Normalized();
            var orthoUp = dir.Cross(right).Normalized();

            var isMelee = ev.Kind != null && (ev.Kind.Contains("melee", StringComparison.OrdinalIgnoreCase) || ev.Kind.Contains("slash", StringComparison.OrdinalIgnoreCase));
            var thick = isMelee ? 0.11f : 0.02f;
            slot.BaseColor = isMelee ? new Color(0.90f, 0.16f, 0.22f) : new Color(1.0f, 0.92f, 0.35f);
            slot.Mat.AlbedoColor = new Color(slot.BaseColor.R, slot.BaseColor.G, slot.BaseColor.B, 0.95f);
            slot.Mesh.Transform = new Transform3D(new Basis(right * thick, orthoUp * thick, dir * len), (p1 + p2) * 0.5f);
            slot.Mesh.Visible = true;
            slot.Remaining = FxLifetimeSec;
        }
    }
}
