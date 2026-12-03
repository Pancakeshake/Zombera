// Aligns the simulation's shot events with the animated barrel and the contact shown in the world.
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController
    {
        private void AlignCombatRecentFxToLiveShot(List<PlaytestFxEventDto> events)
        {
            if (events is not { Count: > 0 } || events[^1].Id == _lastAlignedFxId) return;
            if (events[^1].Id < _lastAlignedFxId) _lastAlignedFxId = 0;
            if (!_hasLiveShotResult)
            {
                _lastAlignedFxId = events[^1].Id;
                return;
            }
            var ballistics = _main?.Ballistics;
            var reference = FindNewTracerReference(events);
            var hasBarrel = reference != null && ballistics != null && ballistics.LastTracerStart != Vector3.Zero;
            var muzzle = hasBarrel ? ballistics.LastTracerStart : _liveShotMuzzlePos;
            var impact = hasBarrel ? ballistics.LastTracerEnd : _liveShotImpactPos;
            // A confirmed hitscan can reach the body just beyond the barrel cast's range.
            if (reference?.Kind == "tracer_hit" && _liveShotHitEnemy && _actors is GodotRealActorSystem actors &&
                actors.Characters.TryGetRenderedZombieTorso(_liveShotHitEnemyId, out var torso))
                impact = torso;
            var referenceEnd = reference == null ? Vector3.Zero : new Vector3(reference.X2, reference.Y2, reference.Z2);
            var referenceStart = reference == null ? Vector3.Zero : new Vector3(reference.X1, reference.Y1, reference.Z1);
            var shotAxis = (referenceEnd - referenceStart).Normalized();
            var distanceScale = muzzle.DistanceTo(impact) / Mathf.Max(0.01f, referenceEnd.DistanceTo(referenceStart));

            foreach (var ev in events)
            {
                if (ev.Id <= _lastAlignedFxId) continue;
                _lastAlignedFxId = ev.Id;
                var end = impact;
                if (ev.Kind == "tracer" && ev != reference)
                {
                    // Preserve lateral pellet spread while respecting the resolved distance of this shot.
                    var offset = new Vector3(ev.X2, ev.Y2, ev.Z2) - referenceEnd;
                    end += (offset - shotAxis * offset.Dot(shotAxis)) * distanceScale;
                }
                ev.X1 = muzzle.X; ev.Y1 = muzzle.Y; ev.Z1 = muzzle.Z;
                ev.X2 = end.X; ev.Y2 = end.Y; ev.Z2 = end.Z;
            }
        }

        private PlaytestFxEventDto FindNewTracerReference(List<PlaytestFxEventDto> events)
        {
            PlaytestFxEventDto firstMiss = null;
            foreach (var ev in events)
            {
                if (ev.Id <= _lastAlignedFxId) continue;
                if (ev.Kind == "tracer_hit") return ev;
                if (ev.Kind == "tracer") firstMiss ??= ev;
            }
            return firstMiss;
        }
    }
}
