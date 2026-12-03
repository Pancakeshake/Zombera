// Presents the simulation's confirmed melee contact before the tracer renderer adjusts event coordinates.
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController
    {
        private void PresentConfirmedMeleeSplatter(PlaytestActionResult result, Dictionary<string, JsonElement> args)
        {
            if (result?.Ok != true || result.Action != "combat.melee") return;
            var state = result.State;
            if (state?.Combat == null || state.Combat.HitsLanded <= (_cachedPlaytest?.Combat?.HitsLanded ?? 0)) return;
            if (state.RecentFx is not { Count: > 0 } events) return;
            var hit = events[^1];
            if (hit.Kind != "melee" || hit.Value <= 0f) return;

            var targetId = ReadIntArg(args, "targetId", -1);
            var point = ResolveMeleeSplatterContact(targetId, hit);
            var attacker = _actors?.PlayerRoot?.GlobalPosition ?? new Vector3(hit.X1, hit.Y1, hit.Z1);
            var direction = new Vector3(point.X - attacker.X, 0f, point.Z - attacker.Z);
            _main?.GoreSystem?.EmitMeleeSplatter(point, direction, hit.Value);
        }

        private Vector3 ResolveMeleeSplatterContact(int targetId, PlaytestFxEventDto hit)
        {
            if (_hasLiveShotResult && _liveShotHitEnemy && (targetId < 0 || targetId == _liveShotHitEnemyId))
                return _liveShotImpactPos;
            TryResolveLiveEngagedZombiePos(targetId, hit.X2, hit.Z2, out var x, out var z);
            return new Vector3(x, SampleWalkableGroundY(x, z) + 1.1f, z);
        }
    }
}
