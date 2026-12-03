// Checks the final seed-42 shield block, bash and release into the result hold.
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatDojoAndLanceSystem
    {
        private sealed class DuelBashSmoke
        {
            private const long GuardTick = 1879, ImpactTick = 1891;
            private bool _sawBlock, _sawPreviousWrist, _sawImpact;
            private Vector3 _previousWrist, _strikeWrist;
            private float _impactStep, _faceGap, _deathPhase;

            internal void Observe(GodotCombatDojoAndLanceSystem dojo)
            {
                long tick = dojo._duel.Tick;
                if (tick == GuardTick)
                {
                    _sawBlock |= HasContact(dojo._duelArena, GuardTick, "Blocked", 2, 1);
                    return;
                }
                if (tick == ImpactTick - 1)
                {
                    _previousWrist = dojo._duelViews[0].ShieldHandPosition;
                    _sawPreviousWrist = true;
                    return;
                }
                if (tick != ImpactTick || !dojo._duelFinished) return;
                if (!_sawImpact) ObserveImpact(dojo);
            }

            private void ObserveImpact(GodotCombatDojoAndLanceSystem dojo)
            {
                var attacker = dojo._duelViews[0];
                var recipient = dojo._duelViews[1];
                var source = dojo._duel.Fighters[0];
                var target = dojo._duel.Fighters[1];
                CheckDuel(_sawPreviousWrist && source.ActiveClip == "KI_Shield_Bash_1" && source.IsAlive &&
                          target.ActiveClip == "KI_Death_1" && !target.IsAlive &&
                          HasContact(dojo._duelArena, ImpactTick, "TraceGraze", source.Id, target.Id),
                    "missing finishing shield bash against the polearm fighter");
                _impactStep = _previousWrist.DistanceTo(attacker.ShieldHandPosition);
                var rig = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(attacker.Root);
                var plate = GodotNpcShieldClash.Mount.Bind(rig, true);
                CheckDuel(plate != null, "missing mounted shield for finishing bash");
                _faceGap = TorsoGap(plate, recipient);
                _strikeWrist = attacker.ShieldHandPosition;
                _deathPhase = recipient.ClipProgress;
                _sawImpact = true;
            }

            private static bool HasContact(Node arena, long tick, string kind, int source, int target) =>
                arena.GetMeta("last_contact_tick").AsInt64() == tick && arena.GetMeta("last_contact").AsString() == kind &&
                arena.GetMeta("last_attacker").AsInt32() == source && arena.GetMeta("last_defender").AsInt32() == target;

            private static float TorsoGap(GodotNpcShieldClash.Mount plate, GodotNpcDuelFighter recipient)
            {
                var transform = plate.World;
                var ray = transform.Basis.Z.Normalized() * 0.50f;
                float minimum = float.PositiveInfinity;
                for (int x = -2; x <= 2; x++)
                {
                    for (int y = -2; y <= 2; y++)
                    {
                        var probe = new Vector3(x * 0.12f, y * 0.14f, -1f);
                        if (!plate.Surface.TryLimitTip(probe, 1f, out var surface)) continue;
                        var world = transform * surface;
                        if (recipient.TryResolveTorsoContact(world - ray, world + ray, out var torso))
                            minimum = Mathf.Min(minimum, world.DistanceTo(torso));
                    }
                }
                return minimum;
            }

            internal void CheckResult(GodotCombatDojoAndLanceSystem dojo)
            {
                CheckDuel(_sawBlock && _sawImpact, "final shield block or finishing bash was lost");
                for (int frame = 0; frame < 11; frame++) dojo.AdvanceNpcDuel(1d / 60d);
                var attacker = dojo._duelViews[0];
                var recipient = dojo._duelViews[1];
                float releaseDistance = _strikeWrist.DistanceTo(attacker.ShieldHandPosition);
                CheckDuel(dojo._duelFinished && recipient.ClipProgress > _deathPhase && releaseDistance > 0.06f,
                    $"finishing shield failed to release during the death pose, wrist travel {releaseDistance:F3} m");
                CheckDuel(_impactStep < 0.18f, $"finishing shield wrist jumped {_impactStep:F3} m in one 60 Hz draw");
                CheckDuel(_faceGap < 0.06f, $"shield face remained {_faceGap:F3} m from the posed torso");
                GD.Print($"[NpcShieldBash] SelfTest=PASS BlockTick={GuardTick} HitTick={ImpactTick} WristStepM={_impactStep:F4} FaceToTorsoM={_faceGap:F4} ReleaseTravelM={releaseDistance:F4} ResultHold=True");
            }
        }
    }
}
