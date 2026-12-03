// Checks the native NPC rigs, Godot playback clock and match result against the baked-trace simulation.
using System;
using System.IO;
using Godot;
using Zombera.Combat.Melee.Actions;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatDojoAndLanceSystem
    {
        internal bool RunNpcDuelSmoke()
        {
            const ulong seed = 42;
            const int sampleTick = 60;
            try
            {
                var path = Path.Combine(_host.AssetPaths.CombatAssetsDir ?? "", "swing-traces.json");
                var traces = SwingTraceJsonLoader.LoadOrFallback(path);
                var reference = new CombatArenaSim("1v1_human_duel", seed, traces);
                for (var i = 0; i < sampleTick; i++) reference.Step();
                var shieldClip = reference.Fighters[0].ActiveClip;
                var poleClip = reference.Fighters[1].ActiveClip;
                var result = reference.RunToCompletion();
                CheckDuel(reference.IsFinished, "reference duel timed out");
                CheckDuelDecisions(traces);
                CheckDuelPlayback(seed, sampleTick, shieldClip, poleClip, result, 30, 15);
                CheckDuelPlayback(seed, sampleTick, shieldClip, poleClip, result, 120, 24);
                CheckDuelPlayback(seed, sampleTick, shieldClip, poleClip, result, 60, 60);
                GD.Print($"[NpcDuel] SelfTest=PASS Rigs=2 Seed={seed} Ticks={result.TicksSimulated} Winner={result.Winner} Hits={result.TotalHits} Blocks={result.TotalBlocks} Parries={result.TotalParries}");
                return true;
            }
            catch (Exception error)
            {
                GD.Print($"[NpcDuel] SelfTest=FAIL {error.Message}");
                return false;
            }
            finally { StopNpcDuel(); }
        }

        private void CheckDuelPlayback(ulong seed, int sampleTick, string shieldClip, string poleClip,
            CombatOracleReport expected, int initialHz, int finishHz)
        {
            var previousCamera = _host.GetViewport().GetCamera3D();
            CheckDuel(StartNpcDuel(seed), "could not start match");
            const string arenaPath = "G56CombatDojoVisuals/NpcDuel";
            var arena = _host.GetNodeOrNull<Node3D>(arenaPath);
            CheckDuel(arena != null, "missing arena");
            CheckDuel(arena.GetNodeOrNull<Camera3D>("DuelCamera")?.Current == true, "spectator camera did not activate");
            CheckDuel(arena.GetMeta("tick").AsInt64() == 0 && !arena.GetMeta("finished").AsBool(), "match did not start fresh");
            var shield = new DuelRigSample(arena, "Duelist_Shield", "LeftForeArm");
            var pole = new DuelRigSample(arena, "Raider_Polearm", "RightForeArm");
            for (var frame = 0; frame < sampleTick * initialHz / 30; frame++)
            {
                AdvanceNpcDuel(1.0 / initialHz);
                shield.ObserveMotion();
                pole.ObserveMotion();
            }
            var tick = arena.GetMeta("tick").AsInt64();
            CheckDuel(tick == sampleTick, $"at {initialHz} Hz expected tick {sampleTick}, got {tick}");
            shield.CheckClip(shieldClip);
            pole.CheckClip(poleClip);

            CheckDuelContacts(sampleTick, expected, finishHz, arena, shield, pole);
            CheckDuel(arena.GetMeta("finished").AsBool(), $"match unfinished at {finishHz} Hz");
            CheckDuel(arena.GetMeta("winner").AsString() == expected.Winner, $"wrong winning faction at {finishHz} Hz");
            CheckDuelCount(arena, "tick", expected.TicksSimulated);
            CheckDuelCount(arena, "hits", expected.TotalHits);
            CheckDuelCount(arena, "blocks", expected.TotalBlocks);
            CheckDuelCount(arena, "parries", expected.TotalParries);
            if (finishHz == 24) CheckBattleRotation(seed);
            StopNpcDuel();
            CheckDuel(_host.GetViewport().GetCamera3D() == previousCamera, "previous camera was not restored");
            CheckDuel(_host.GetNodeOrNull<Node3D>(arenaPath) == null, "arena remained in scene after stop");
        }

        private void CheckDuelContacts(int sampleTick, CombatOracleReport expected, int finishHz, Node3D arena,
            DuelRigSample shield, DuelRigSample pole)
        {
            var remainingFrames = (int)Math.Ceiling((expected.TicksSimulated - sampleTick) * finishHz / 30d);
            float firstGap = float.PositiveInfinity, peakRecoil = 0f;
            var contactSamples = new DuelShieldContactSamples();
            var bashSample = finishHz == 60 ? new DuelBashSmoke() : null;
            for (var frame = 0; frame <= remainingFrames; frame++)
            {
                AdvanceNpcDuel(1.0 / finishHz);
                bashSample?.Observe(this);
                if (finishHz == 60) CheckDrawnKick(shield, pole);
                if (_clashPairs.Count == 0 || _clashPairs[0].Clash is not { Active: true } clash) continue;
                if (float.IsPositiveInfinity(firstGap)) firstGap = clash.LastContactGapMeters;
                peakRecoil = Mathf.Max(peakRecoil, clash.ReactionRadians);
                if (finishHz == 60) contactSamples.Observe(arena, clash);
            }
            CheckDuel(firstGap <= 0.02f, $"first spear block missed by {firstGap:F3} m at {finishHz} Hz");
            CheckDuel(peakRecoil > Mathf.DegToRad(3f), $"missing clash recoil at {finishHz} Hz");
            if (finishHz == 60) contactSamples.Check(expected.TotalBlocks);
            bashSample?.CheckResult(this);
        }

        private void CheckDrawnKick(DuelRigSample shield, DuelRigSample pole)
        {
            if (_duelRemainder >= 1e-8 || _duel.Tick is not (114 or 200)) return;
            var source = _duel.Fighters[1];
            var target = _duel.Fighters[0];
            CheckDuel(IsPolearmKick(source) && target.Phase == MeleePhase.StaggerHeavy &&
                target.LastReactionEnteredTick == _duel.Tick, $"missing confirmed kick at tick {_duel.Tick}");
            var foot = pole.Position("RightFoot");
            var head = shield.Position("Head");
            var axis = pole.Position("RightToeBase") - foot;
            float along = Mathf.Clamp((head - foot).Dot(axis) / Mathf.Max(0.000001f, axis.LengthSquared()), 0f, 1f);
            float gap = head.DistanceTo(foot + along * axis);
            float expectedPhase = _duel.Tick == 114 ? _previousTime[1] : source.ClipNormTime;
            CheckDuel(Mathf.Abs(_duelViews[1].ClipProgress - expectedPhase) < 0.002f && gap < 0.32f,
                $"kick at tick {_duel.Tick} phase {_duelViews[1].ClipProgress:F3}/{source.ClipNormTime:F3}, boot axis to head joint {gap:F3} m");
            GD.Print($"[NpcDuelKick] Seed={NpcDuelSeed} Tick={_duel.Tick} SourcePhase={source.ClipNormTime:F4} FootAxisToHeadJointM={gap:F3}");
        }

        private sealed class DuelRigSample
        {
            private readonly Skeleton3D _skeleton;
            private readonly AnimationPlayer _animator;
            private readonly int _arm;
            private readonly Quaternion _start;
            private float _maxArmAngle;

            internal DuelRigSample(Node arena, string fighter, string arm)
            {
                var root = arena.GetNodeOrNull<Node3D>(fighter);
                CheckDuel(root != null, $"missing fighter {fighter}");
                _skeleton = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(root);
                _animator = GodotGlbMeshExtractor.FindFirst<AnimationPlayer>(root);
                CheckDuel(_skeleton != null && _animator != null, $"{fighter} missing skeleton or animator");
                _arm = _skeleton.FindBone(arm);
                CheckDuel(_arm >= 0, $"{fighter} missing {arm}");
                _start = _skeleton.GetBonePoseRotation(_arm);
            }

            internal void ObserveMotion() =>
                _maxArmAngle = Mathf.Max(_maxArmAngle, _start.AngleTo(_skeleton.GetBonePoseRotation(_arm)));

            internal Vector3 Position(string bone) =>
                _skeleton.ToGlobal(_skeleton.GetBoneGlobalPose(_skeleton.FindBone(bone)).Origin);

            internal void CheckClip(string simClip)
            {
                var clip = _animator.HasAnimation(simClip) ? simClip : "combat/" + simClip;
                var assigned = _animator.AssignedAnimation;
                CheckDuel(_animator.HasAnimation(clip) && assigned == clip, $"expected {clip}, got {assigned}");
                CheckDuel(_maxArmAngle > Mathf.DegToRad(3f), $"{_skeleton.GetPath()} never moved its forearm");
            }
        }

        private static void CheckDuelCount(Node arena, string name, int expected)
        {
            var actual = arena.GetMeta(name).AsInt64();
            CheckDuel(actual == expected, $"expected {name}={expected}, got {actual}");
        }

        private static void CheckDuel(bool passed, string detail)
        {
            if (!passed) throw new InvalidOperationException(detail);
        }
    }
}
