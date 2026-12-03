// Runs spectator battles in the loaded world and samples the combat simulation at its fixed timestep.
using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Zombera.Combat.Melee.Actions;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatDojoAndLanceSystem
    {
        internal const ulong NpcDuelSeed = 42;
        private const int DuelTimeLimitTicks = 2700;
        private const double DuelFrameSeconds = 1.0 / 30.0;
        private static readonly string[] DuelPhaseNames = Enum.GetNames<MeleePhase>();
        private static readonly (string Id, string Title)[] BattleRounds =
        {
            ("1v1_human_duel", "Spear vs shield"),
            (CombatArenaSim.ShowcaseMeleeTeams, "Melee squads"),
            (CombatArenaSim.ShowcaseRiflesVsMelee, "Rifles vs melee"),
            (CombatArenaSim.ShowcaseMeleeVsZombies, "Melee vs zombies"),
            (CombatArenaSim.ShowcaseMixedVsZombies, "Rifles and melee vs zombies")
        };
        private GodotNpcDuelFighter[] _duelViews = Array.Empty<GodotNpcDuelFighter>();
        private Transform3D[] _previousPose, _currentPose;
        private MeleePhase?[] _shownPhase;
        private readonly List<WorldSimBuildingMeta> _duelBuildings = new();
        private string[] _previousClip;
        private float[] _previousTime;
        private ulong _battleSeed;
        private int _battleIndex, _roundNumber, _shotCount;
        private double _resultTime;
        private const double ResultHoldSeconds = 2.5;
        private CombatArenaSim _duel;
        private SwingTraceSet _duelTraces;
        private Node3D _duelArena;
        private LoadedWorldSimScene _duelScene;
        private GodotWalkableSurfaceSampler _duelSurface;
        private double _duelRemainder;
        private bool _duelFinished;

        internal bool HasNpcDuel => _duelArena != null;

        internal bool StartNpcDuel(ulong seed = NpcDuelSeed, string scenario = "1v1_human_duel")
        {
            int index = Array.FindIndex(BattleRounds, r => r.Id == scenario);
            return index >= 0 && StartBattleRound(seed, index, 1);
        }

        internal bool NextNpcBattle()
        {
            if (!HasNpcDuel) return false;
            int next = (_battleIndex + 1) % BattleRounds.Length;
            return StartBattleRound(next == 0 ? unchecked(_battleSeed + 1) : _battleSeed, next, _roundNumber + 1);
        }

        private bool StartBattleRound(ulong seed, int index, int number)
        {
            if (_dojoRoot == null || _host?.WorldScene?.Terrain == null ||
                _host.Subsystems.ActorSystem is not GodotRealActorSystem actors) return false;
            StopNpcDuel();
            _duelScene = _host.WorldScene;
            _duelSurface = actors.WalkableSurface;
            _duelSurface.SyncFromRoot(_host);
            if (_duelTraces == null)
                _duelTraces = SwingTraceJsonLoader.LoadOrFallback(Path.Combine(_host.AssetPaths.CombatAssetsDir ?? "", "swing-traces.json"));
            _battleSeed = seed;
            _battleIndex = index;
            _roundNumber = number;
            _duel = new CombatArenaSim(BattleRounds[index].Id, seed, _duelTraces);
            if (!TryFindDuelStage(out var center))
            {
                StopNpcDuel();
                _bannerText = "Move to open ground to watch the battle";
                _bannerTimerSec = 3f;
                return false;
            }
            _duelArena = new Node3D { Name = "NpcDuel" };
            _dojoRoot.AddChild(_duelArena);
            _duelArena.GlobalPosition = center;
            var right = _host.CameraController.RightXZ;
            _duelArena.Rotation = new Vector3(0f, Mathf.Atan2(right.X, right.Y), 0f);
            if (!SpawnBattleFighters(actors)) { StopNpcDuel(); return false; }
            InitializeBattleMetadata();
            PresentDuel(1f, 0.0);
            OpenDuelCamera();
            _bannerText = $"Round {number}   ·   {BattleRounds[index].Title}   ·   Ctrl+Alt+N next   ·   Ctrl+Alt+L exit";
            _bannerTimerSec = 4f;
            return true;
        }

        private bool SpawnBattleFighters(GodotRealActorSystem actors)
        {
            int count = _duel.Fighters.Count;
            _duelViews = new GodotNpcDuelFighter[count];
            _spearStrokes = new SpearStroke[count];
            _swordStrokes = new SwordStroke[count];
            _bodyCuts = new SwordBodyCut[count];
            _swordGuards = new SwordGuardState[count];
            _previousPose = new Transform3D[count];
            _currentPose = new Transform3D[count];
            _previousClip = new string[count];
            _previousTime = new float[count];
            _shownPhase = new MeleePhase?[count];
            for (var i = 0; i < _duelViews.Length; i++)
            {
                var state = _duel.Fighters[i];
                _duelViews[i] = GodotNpcDuelFighter.Create(_duelArena, actors, _host.AssetPaths, state, DuelGround);
                if (_duelViews[i] == null) return false;
                _previousPose[i] = _currentPose[i] = DuelTransform(state);
                _previousClip[i] = state.ActiveClip;
                _previousTime[i] = state.ClipNormTime;
            }
            return true;
        }

        private void InitializeBattleMetadata()
        {
            _duelArena.SetMeta("scenario", BattleRounds[_battleIndex].Id);
            _duelArena.SetMeta("round", _roundNumber);
            _duelArena.SetMeta("fighter_count", _duelViews.Length);
            _duelArena.SetMeta("shots", 0);
            _duelArena.SetMeta("friendly_fire_hits", 0);
            _duelArena.SetMeta("last_attacker", -1);
            _duelArena.SetMeta("last_defender", -1);
            _duelArena.SetMeta("finished", false);
            _duelArena.SetMeta("winner", "");
            _duelArena.SetMeta("tick", 0L);
            _duelArena.SetMeta("last_contact_tick", -1L);
            _duelArena.SetMeta("last_contact", "");
        }

        internal void StopNpcDuel()
        {
            CloseDuelCamera();
            ClearShieldClashes();
            ClearBattleProjectiles();
            if (_duelArena != null)
            {
                _duelArena.GetParent()?.RemoveChild(_duelArena);
                _duelArena.QueueFree();
                _bannerTimerSec = 0f;
            }
            _duelArena = null;
            _duel = null;
            _duelScene = null;
            _duelSurface = null;
            _duelRemainder = 0;
            _duelFinished = false;
            _duelViews = Array.Empty<GodotNpcDuelFighter>();
            _spearStrokes = Array.Empty<SpearStroke>();
            _swordStrokes = Array.Empty<SwordStroke>();
            _bodyCuts = Array.Empty<SwordBodyCut>();
            _swordGuards = Array.Empty<SwordGuardState>();
            _resultTime = 0.0;
            _shotCount = 0;
            _duelBuildings.Clear();
        }

        private void TickNpcDuel(double dt)
        {
            if (_duelArena == null) return;
            if (_host.WorldScene != _duelScene) { StopNpcDuel(); return; }
            var player = _host.Subsystems.GameplaySystem as GodotPlaytestController;
            _duelArena.Visible = player?.IsMenuActive != true;
            if (_duelArena.Visible && !_host.IsSimulationPaused && player?.IsTacticalPaused != true) AdvanceNpcDuel(dt);
        }

        internal void AdvanceNpcDuel(double dt)
        {
            if (_duel == null || !double.IsFinite(dt) || dt <= 0.0) return;
            dt = Math.Min(dt, 0.25);
            if (_duelFinished && (_resultTime += dt) >= ResultHoldSeconds)
            {
                NextNpcBattle();
                return;
            }
            if (!_duelFinished)
            {
                _duelRemainder += dt;
                while (_duelRemainder + 1e-10 >= DuelFrameSeconds && !_duelFinished)
                {
                    _duelRemainder = Math.Max(0.0, _duelRemainder - DuelFrameSeconds);
                    StepNpcDuel();
                }
                _duelArena.SetMeta("tick", _duel.Tick);
            }
            PresentDuel(_duelFinished ? 1f : (float)(_duelRemainder / DuelFrameSeconds), dt);
            FrameDuelCamera(dt);
        }

        private void StepNpcDuel()
        {
            var firstEvent = _duel.Events.Count;
            for (var i = 0; i < _duelViews.Length; i++)
            {
                _previousClip[i] = _duel.Fighters[i].ActiveClip;
                _previousTime[i] = _duel.Fighters[i].ClipNormTime;
                SavePreviousCut(i);
            }
            _duel.Step();
            for (var i = 0; i < _duelViews.Length; i++)
            {
                _previousPose[i] = _currentPose[i];
                _currentPose[i] = DuelTransform(_duel.Fighters[i]);
            }
            PresentBattleEvents(firstEvent);
            if (_duel.IsFinished || _duel.Tick >= DuelTimeLimitTicks) FinishNpcDuel();
        }

        private void PresentDuel(float alpha, double dt)
        {
            var renderTime = (_duel.Tick + (double)alpha) * DuelFrameSeconds;
            for (var i = 0; i < _duelViews.Length; i++)
            {
                var state = _duel.Fighters[i];
                var view = _duelViews[i];
                PresentBattlePhase(i, state, renderTime);
                var desired = _previousPose[i].InterpolateWith(_currentPose[i], alpha);
                if (state.Faction == CombatFaction.Zombie)
                    desired = LimitFacing(i, desired, renderTime, dt, ref view.StaggerTurnUntil);
                if (_swordGuards[i] is { } guard)
                    desired = LimitFacing(i, desired, renderTime, dt, ref guard.TurnUntil);
                view.Root.Transform = LimitSpearRetarget(i, desired, renderTime, dt);
                SampleFighter(i, state, alpha, dt, renderTime);
                view.PresentRecoveryStep(state, _duelFinished, dt, renderTime);
            }
            ApplyShieldClashes(alpha, dt);
            if (!_duelFinished) PresentPolearmKicks();
            PresentSwordParries(alpha, renderTime + (_duelFinished ? _resultTime : 0.0), dt);
            PresentSwordCuts(_duelFinished ? _duel.Tick * DuelFrameSeconds + _resultTime : renderTime);
            PresentSpearContacts(alpha, dt);
            ApplyShieldBashes(dt);
            PresentProjectileImpacts();
        }

        private void SampleFighter(int index, ArenaFighterState state, float alpha, double dt, double time)
        {
            if (IsShieldBash(state))
                PresentShieldBashPose(index, state, dt, _duelFinished ? _duel.Tick * DuelFrameSeconds + _resultTime : time);
            else if (_duelFinished) _duelViews[index].PresentFinish(state, dt);
            else _duelViews[index].Present(state, dt, RenderClipTime(state, index, alpha), time);
        }

        private void PresentPolearmKicks()
        {
            for (int i = 0; i < _duelViews.Length; i++)
            {
                var pole = _duel.Fighters[i];
                if (!IsPolearmKick(pole)) continue;
                var view = _duelViews[i];
                var aim = view.KickAim;
                if (aim == null || aim.Swing != pole.SwingSerial || aim.Target < 0) continue;
                aim.Apply(view.ClipProgress, view.Root.GlobalBasis, _duelViews[aim.Target].HeadPosition);
            }
        }

        private static bool IsPolearmKick(ArenaFighterState state) =>
            state.Weapon == CombatWeaponKind.Polearm && state.IsShove && state.ActiveClip == "UAL_Kick";

        private void PresentBattlePhase(int index, ArenaFighterState state, double time)
        {
            var previous = _shownPhase[index];
            if (previous == state.Phase) return;
            var view = _duelViews[index];
            if (state.Faction == CombatFaction.Zombie && state.Phase is MeleePhase.Ready or MeleePhase.Windup)
            {
                // The stagger can end only one stride sample before the next attack.
                if (previous is MeleePhase.StaggerLight or MeleePhase.StaggerHeavy ||
                    (previous == MeleePhase.Ready && view.CarryingImpactPose))
                {
                    view.CarryPoseIntoImpact(time, restart: true);
                    view.StaggerTurnUntil = time + GodotNpcImpactTransition.Duration;
                }
            }
            _shownPhase[index] = state.Phase;
            view.Root.SetMeta("phase", DuelPhaseNames[(int)state.Phase]);
        }

        private float RenderClipTime(ArenaFighterState state, int index, float alpha)
        {
            // Firing starts on the projectile event. Sample forward from that tick so recoil follows the flash.
            if (state.Phase == MeleePhase.Firing)
                return Mathf.Clamp((state.PhaseTimer + alpha * (float)DuelFrameSeconds) / Mathf.Max(0.05f, state.PhaseDuration), 0f, 1f);
            if (TryShieldLungeTime(state, alpha, out var lungeTime)) return lungeTime;
            // A checked slash recoils into its ready pose instead of sweeping through the shield.
            if (_swordStrokes[index] is { OneHandBlock: true } stroke && state.SwingSerial == stroke.Swing &&
                state.Phase is MeleePhase.Release or MeleePhase.Recovery)
            {
                var age = (float)((_duel.Tick - stroke.Tick + alpha) * DuelFrameSeconds);
                return stroke.ContactPhase * (1f - Mathf.SmoothStep(0.025f, 0.30f, age));
            }
            var time = state.ClipNormTime;
            var previous = _previousTime[index];
            if (_previousClip[index] != state.ActiveClip) return time;
            if (time >= previous)
            {
                var phase = Mathf.Lerp(previous, time, alpha);
                var aim = _duelViews[index].KickAim;
                if (!IsPolearmKick(state) || aim?.Swing != state.SwingSerial || aim.RangeWeight <= 0f) return phase;
                var lead = aim.RangeWeight * Mathf.SmoothStep(state.ReleaseStartNorm, state.ReleaseStartNorm + 0.08f, time);
                return Mathf.Lerp(phase, SampleAttackClock(state, alpha), lead);
            }
            return state.Phase == MeleePhase.Ready ? Mathf.PosMod(Mathf.Lerp(previous, time + 1f, alpha), 1f) : time;
        }

        private bool TryShieldLungeTime(ArenaFighterState state, float alpha, out float sample)
        {
            sample = state.ClipNormTime;
            if (state.Weapon != CombatWeaponKind.ZombieLunge ||
                state.Phase is not (MeleePhase.Windup or MeleePhase.Release or MeleePhase.Recovery)) return false;
            var recoiling = state.RecoveryEndNorm == 0f;
            if (!recoiling)
            {
                if (state.Phase == MeleePhase.Recovery) return false;
                var target = BattleFighterIndex(MeleeDuelBrain.CurrentMeleeTargetId(state, _duel.Fighters));
                if (target < 0 || _duel.Fighters[target].Weapon != CombatWeaponKind.SwordAndShield ||
                    !_duel.Fighters[target].IsBlocking) return false;
            }
            // The guard starts reacting on the simulated hit tick. Sample the attack on that same clock.
            if (!recoiling || state.Phase != MeleePhase.Release) sample = SampleAttackClock(state, alpha);
            if (state.ActiveClip == "ZF_Attack_Fwd_1") sample += ForwardLungeContactLead(state, sample, alpha);
            return true;
        }

        private static float SampleAttackClock(ArenaFighterState state, float alpha)
        {
            var progress = Mathf.Clamp((state.PhaseTimer + alpha * (float)DuelFrameSeconds) /
                Mathf.Max(0.001f, state.PhaseDuration), 0f, 1f);
            return state.Phase switch
            {
                MeleePhase.Windup => progress * state.ReleaseStartNorm,
                MeleePhase.Release => Mathf.Lerp(state.ReleaseStartNorm, state.ReleaseEndNorm, progress),
                _ => Mathf.Lerp(state.RecoveryStartNorm, state.RecoveryEndNorm, progress)
            };
        }

        private static float ForwardLungeContactLead(ArenaFighterState state, float sample, float alpha)
        {
            // On this source the outside of the descending forearm reaches the guard just after the baked hand trace.
            var lead = 0.01517f * Mathf.SmoothStep(0.10f, 0.23f, sample) * (1f - Mathf.SmoothStep(0.34f, 0.49f, sample));
            if (state.RecoveryEndNorm != 0f) return lead;
            var age = alpha * (float)DuelFrameSeconds;
            if (state.Phase == MeleePhase.Recovery) age += state.PhaseTimer + (float)DuelFrameSeconds;
            return lead * (1f - Mathf.SmoothStep(0f, 0.16f, age));
        }

        private Transform3D DuelTransform(ArenaFighterState state)
        {
            var local = new Vector3(state.Pos.x, 0f, state.Pos.z);
            var world = _duelArena.ToGlobal(local);
            local.Y = DuelGround(world.X, world.Z) - _duelArena.GlobalPosition.Y + state.Pos.y;
            return new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(state.YawDeg)), local);
        }

        private void FinishNpcDuel()
        {
            _duelFinished = true;
            var report = _duel.BuildReport();
            var winner = _duel.IsFinished ? report.Winner : "Draw";
            _duelArena.SetMeta("finished", true);
            _duelArena.SetMeta("winner", winner);
            _duelArena.SetMeta("hits", report.TotalHits);
            _duelArena.SetMeta("blocks", report.TotalBlocks);
            _duelArena.SetMeta("parries", report.TotalParries);
            _bannerText = winner switch
            {
                "Survivor" => _battleIndex == 0 ? "Shield duelist wins" : "Survivors win",
                "HostileHuman" => _battleIndex == 0 ? "Polearm raider wins" : "Raiders win",
                "Zombie" => "Zombies win",
                _ => "Round drawn"
            };
            _bannerText += "   ·   Next battle shortly";
            _bannerTimerSec = 6f;
        }

        private float DuelGround(float x, float z) => _duelSurface.SampleActorGroundY(_duelScene.Terrain, x, z);

        private bool TryFindDuelStage(out Vector3 center)
        {
            var camera = _host.CameraController;
            var focus = camera.TargetXZ;
            GodotTier1CrowdPool.CollectNearbyBuildings(_duelScene.Buildings, focus.X, focus.Y, 65f, _duelBuildings);
            var origin = focus + camera.ForwardXZ * 4.5f;
            float best = float.PositiveInfinity;
            center = default;
            foreach (float offset in new[] { 0f, 4.5f, -4.5f, 8f, -8f })
            {
                var p = origin + camera.RightXZ * offset;
                if (GodotTier1CrowdPool.IsInsideAnyBuilding(_duelBuildings, p.X, p.Y, 3.2f)) continue;
                var end = camera.RightXZ * 2.8f;
                var y = DuelGround(p.X, p.Y);
                var slope = Mathf.Max(Mathf.Abs(DuelGround(p.X - end.X, p.Y - end.Y) - y),
                    Mathf.Abs(DuelGround(p.X + end.X, p.Y + end.Y) - y));
                var score = slope + 0.035f * Mathf.Abs(offset);
                if (slope > 0.85f || score >= best || !RosterFits(p, y, camera.RightXZ)) continue;
                best = score;
                center = new Vector3(p.X, y, p.Y);
            }
            return float.IsFinite(best);
        }

        private bool RosterFits(Vector2 center, float height, Vector2 right)
        {
            var basis = new Basis(Vector3.Up, Mathf.Atan2(right.X, right.Y));
            foreach (var fighter in _duel.Fighters)
            {
                var offset = basis * new Vector3(fighter.Pos.x, 0f, fighter.Pos.z);
                var x = center.X + offset.X;
                var z = center.Y + offset.Z;
                if (GodotTier1CrowdPool.IsInsideAnyBuilding(_duelBuildings, x, z, 0.65f)) return false;
                if (Mathf.Abs(DuelGround(x, z) - height) > 0.85f + 0.22f * offset.Length()) return false;
            }
            return true;
        }
    }
}
