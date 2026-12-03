// Exercises the spectator's result hold, roster changes, friendly interception, and next-seed wrap.
using Godot;
using Zombera.Combat.Melee.Actions;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatDojoAndLanceSystem
    {
        private sealed class DuelShieldContactSamples
        {
            private long _tick = -1;
            private int _count;
            private float _maxGap;

            internal void Observe(Node arena, GodotNpcShieldClash clash)
            {
                if (arena.GetMeta("last_defender").AsInt32() != 1 ||
                    arena.GetMeta("last_contact").AsString() != "Blocked") return;
                var tick = arena.GetMeta("last_contact_tick").AsInt64();
                if (tick == _tick) return;
                _tick = tick;
                _count++;
                _maxGap = Mathf.Max(_maxGap, clash.LastContactGapMeters);
                CheckDuel(clash.LastContactGapMeters <= 0.02f,
                    $"spear block at tick {tick} missed by {clash.LastContactGapMeters:F3} m");
            }

            internal void Check(int expected)
            {
                CheckDuel(_count == expected, $"sampled {_count} of {expected} seed-42 shield blocks");
                GD.Print($"[NpcShieldContact] SelfTest=PASS Samples={_count} MaxLandmarkGapM={_maxGap:F4}");
            }
        }

        private void CheckBattleRotation(ulong seed)
        {
            var previous = _duelArena;
            for (var frame = 0; frame < 11 && _duelArena == previous; frame++) AdvanceNpcDuel(0.25);
            CheckDuel(_duelArena != previous, "completed duel never advanced");
            previous.Free(); // This synchronous smoke runs several rounds before the scene tree drains queued frees.
            for (var i = 1; i < BattleRounds.Length; i++)
            {
                CheckDuel(_duelArena != null && _duelArena.GetMeta("scenario").AsString() == BattleRounds[i].Id,
                    $"wrong scenario on round {i + 1}");
                CheckDuelCount(_duelArena, "round", i + 1);
                CheckDuelCount(_duelArena, "fighter_count", i == 4 ? 8 : 6);
                foreach (var view in _duelViews)
                    CheckDuel(view.Root.IsInsideTree(), "battle fighter never entered the scene");

                CheckShowcaseRound(BattleRounds[i].Id);
                previous = _duelArena;
                CheckDuel(NextNpcBattle(), $"could not leave round {i + 1}");
                previous.Free();
            }
            CheckDuel(_battleIndex == 0 && _battleSeed == seed + 1 && _roundNumber == 6,
                "battle rotation did not wrap to the next duel seed");
            GD.Print("[NpcBattleLoop] SelfTest=PASS Rounds=5 WrappedRound=6 FriendlyInterceptions=2");
        }

        private void CheckShowcaseRound(string scenario)
        {
            switch (scenario)
            {
                case CombatArenaSim.ShowcaseMeleeTeams: CheckGroupSwordParry(); break;
                case CombatArenaSim.ShowcaseRiflesVsMelee: CheckRifleInterceptions(); break;
                case CombatArenaSim.ShowcaseMeleeVsZombies: CheckZombieShieldBlock(); break;
                case CombatArenaSim.ShowcaseMixedVsZombies: CheckMixedSpearContact(); break;
            }
        }

        private void CheckGroupSwordParry()
        {
            var shield = _duelViews[BattleFighterIndex(4)];
            var sword = _duelViews[BattleFighterIndex(3)].SwordReach;
            var guard = shield.SwordGuard;
            while (_duel.Tick < 31 && !_duelFinished) AdvanceNpcDuel(DuelFrameSeconds * 0.5);
            float maxTurn = 0f;
            var incomingFace = guard.FacePointWorld;
            while (_duel.Tick < 33 && !_duelFinished)
            {
                var forward = shield.Root.Basis.Z;
                incomingFace = guard.FacePointWorld;
                AdvanceNpcDuel(DuelFrameSeconds * 0.5);
                maxTurn = Mathf.Max(maxTurn, Mathf.RadToDeg(forward.AngleTo(shield.Root.Basis.Z)));
            }
            CheckDuelCount(_duelArena, "sword_parry_tick", 33);
            CheckGroupCameraFraming();
            CheckDuelCount(_duelArena, "sword_parry_attacker", 3);
            CheckDuelCount(_duelArena, "sword_parry_defender", 4);
            var gap = _duelArena.GetMeta("sword_parry_gap").AsSingle();
            var firstFace = guard.FacePointWorld;
            var contactStep = incomingFace.DistanceTo(firstFace);
            float maxGripStep = 0f;
            for (int i = 0; i < 4; i++)
            {
                var previousGrip = sword.GripWorld;
                AdvanceNpcDuel(DuelFrameSeconds * 0.5);
                maxGripStep = Mathf.Max(maxGripStep, previousGrip.DistanceTo(sword.GripWorld));
            }
            var recoil = firstFace.DistanceTo(guard.FacePointWorld);
            var clear = sword.EdgeWorld.DistanceTo(guard.FacePointWorld);
            CheckDuel(gap < 0.025f && maxTurn < 5f, $"group parry gap {gap:F3} m, frame yaw {maxTurn:F1} degrees");
            CheckDuel(contactStep < 0.09f, $"shield face snapped {contactStep:F3} m on the parry frame");
            CheckDuel(recoil > 0.01f && recoil < 0.20f && clear > gap + 0.01f,
                $"group shield traveled {recoil:F3} m, katana separated by {clear:F3} m in 67 ms");
            CheckDuel(maxGripStep < 0.16f, $"katana wrist snapped {maxGripStep:F3} m in one recoil frame");
            GD.Print($"[NpcGroupParry] SelfTest=PASS Tick=33 GapM={gap:F4} MaxTurnDeg={maxTurn:F2} ShieldTravelM={recoil:F3} BladeSeparationM={clear:F3} MaxGripStepM={maxGripStep:F3}");
            CheckGroupSecondBlock();
        }

        private void CheckGroupSecondBlock()
        {
            int attacker = BattleFighterIndex(1), defender = BattleFighterIndex(4);
            var blade = _duelViews[attacker].SwordReach;
            var guard = _duelViews[defender].SwordGuard;
            var firstSword = _duelViews[BattleFighterIndex(3)].SwordReach;
            Vector3 faceBefore = guard.FacePointWorld, previousTip = firstSword.EdgeWorld;
            while (_duel.Tick < 37 && !_duelFinished)
            {
                faceBefore = guard.FacePointWorld;
                previousTip = firstSword.EdgeWorld;
                AdvanceNpcDuel(DuelFrameSeconds * 0.5);
            }
            CheckDuelCount(_duelArena, "sword_parry_tick", 37);
            CheckGroupCameraFraming();
            CheckDuelCount(_duelArena, "sword_parry_attacker", 1);
            CheckDuelCount(_duelArena, "sword_parry_defender", 4);
            var firstFace = guard.FacePointWorld;
            var gap = _duelArena.GetMeta("sword_parry_gap").AsSingle();
            CheckDuel(_swordGuards[defender].Owner == attacker && guard.BlockActive && gap < 0.025f,
                $"second sword missed its shield by {gap:F3} m");
            var faceStep = faceBefore.DistanceTo(firstFace);
            var oldTipStep = previousTip.DistanceTo(firstSword.EdgeWorld);
            CheckDuel(faceStep < 0.10f && oldTipStep < 0.30f,
                $"on second contact shield jumped {faceStep:F3} m, previous blade jumped {oldTipStep:F3} m");
            for (int i = 0; i < 4; i++) AdvanceNpcDuel(DuelFrameSeconds * 0.5);
            var give = guard.FacePointWorld.DistanceTo(firstFace);
            var clear = blade.EdgeWorld.DistanceTo(guard.FacePointWorld);
            CheckDuel(guard.BlockActive && _duel.Fighters[defender].Phase == MeleePhase.Windup &&
                give > 0.012f && give < 0.18f && clear > gap + 0.015f,
                $"counter lost its block reaction: face travel {give:F3} m, blade clearance {clear:F3} m");
            GD.Print($"[NpcGroupSecondBlock] SelfTest=PASS Tick=37 GapM={gap:F4} FaceStepM={faceStep:F3} OldTipStepM={oldTipStep:F3} GiveM={give:F3} SeparationM={clear:F3}");
            CheckSecondSwordWithdrawal(blade);
        }

        private void CheckSecondSwordWithdrawal(GodotNpcSwordReach blade)
        {
            float maxTip = 0f, maxWrist = 0f;
            TrackSwordWithdrawal(blade, 43, ref maxTip, ref maxWrist);
            CheckGroupBodyCut(43, 6, MeleePhase.StaggerLight);
            TrackSwordWithdrawal(blade, 44, ref maxTip, ref maxWrist);
            CheckDuel(maxTip < 0.27f && maxWrist < 0.18f,
                $"blocked sword snapped during withdrawal: tip {maxTip:F3} m, wrist {maxWrist:F3} m per frame");
            CheckDuelCount(_duelArena, "last_contact_tick", 43);
            CheckDuelCount(_duelArena, "last_defender", 1);
            var beforeCounter = blade.EdgeWorld;
            while (_duel.Tick < 45 && !_duelFinished)
            {
                beforeCounter = blade.EdgeWorld;
                AdvanceNpcDuel(DuelFrameSeconds * 0.5);
            }
            CheckDuelCount(_duelArena, "last_attacker", 4);
            CheckDuelCount(_duelArena, "last_defender", 1);
            CheckGroupCameraFraming();
            CheckGroupBodyCut(45, 4, MeleePhase.StaggerHeavy);
            var counterStep = beforeCounter.DistanceTo(blade.EdgeWorld);
            CheckDuel(_duel.Fighters[BattleFighterIndex(1)].Phase == MeleePhase.StaggerHeavy && counterStep < 0.14f,
                $"counter to the recovering swordsman moved his tip {counterStep:F3} m on the hit frame");
            GD.Print($"[NpcSwordWithdrawal] SelfTest=PASS MaxTipStepM={maxTip:F3} MaxWristStepM={maxWrist:F3} CounterTipStepM={counterStep:F3}");
        }

        private void CheckGroupCameraFraming()
        {
            var viewport = _duelCamera.GetViewport().GetVisibleRect();
            var safe = viewport.Grow(-0.03f * Mathf.Min(viewport.Size.X, viewport.Size.Y));
            foreach (var view in _duelViews)
            {
                var head = view.HeadPosition;
                CheckDuel(!_duelCamera.IsPositionBehind(head) && safe.HasPoint(_duelCamera.UnprojectPosition(head)),
                    $"group fighter {view.Root.Name} left the camera at tick {_duel.Tick}");
            }
            CheckDuel(_duelCamera.Current, "battle spectator lost the active camera");
            GD.Print($"[NpcGroupCamera] Tick={_duel.Tick} Framed={_duelViews.Length}");
        }

        private void CheckRifleInterceptions()
        {
            var target = _duelViews[BattleFighterIndex(1)].Root;
            var rig = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(target);
            int head = rig.FindBone("Head"), hips = rig.FindBone("Hips");
            foreach (var (shooterId, launchTick, tick) in new[] { (2, 33, 35), (3, 99, 102) })
            {
                var shooter = CheckRifleLaunch(shooterId, launchTick);
                while (_duel.Tick < tick && !_duelFinished) AdvanceNpcDuel(DuelFrameSeconds * 0.5);
                CheckDuelCount(_duelArena, "friendly_fire_hits", tick == 35 ? 1 : 2);
                CheckDuelCount(_duelArena, "last_defender", 1);
                CheckDuelCount(_duelArena, "projectile_contact_tick", tick);
                CheckDuelCount(_duelArena, "projectile_recipient", 1);
                var correction = _duelArena.GetMeta("projectile_hit_point").AsVector3()
                    .DistanceTo(_duelArena.GetMeta("projectile_sim_point").AsVector3());
                CheckDuel(_duelArena.GetMeta("projectile_surface_resolved").AsBool() &&
                    correction > 0.01f && correction < 1.0f, $"rifle hit {tick} torso correction {correction:F3} m");
                var direction = (target.GlobalPosition - shooter.GlobalPosition).Slide(Vector3.Up).Normalized();
                var start = HeadFromHips();
                for (var i = 0; i < 3; i++) AdvanceNpcDuel(DuelFrameSeconds * 0.5);
                var give = (HeadFromHips() - start).Dot(direction);
                CheckDuel(give > 0.01f && give < 0.18f, $"rear hit {tick} moved head {give:F3} m along shot travel in 50 ms");
                GD.Print($"[NpcRifleImpact] Tick={tick} HeadTravelAt50ms={give:F3}m ContactCorrection={correction:F3}m");
            }
            CheckDuel(_duelArena.GetMeta("shots").AsInt32() > 0, "rifle squad never fired");
            Vector3 HeadFromHips() => rig.GlobalBasis * (rig.GetBoneGlobalPose(head).Origin - rig.GetBoneGlobalPose(hips).Origin);
        }

        private Node3D CheckRifleLaunch(int shooterId, int launchTick)
        {
            const double frame = DuelFrameSeconds * 0.5;
            while (_duel.Tick < launchTick && !_duelFinished) AdvanceNpcDuel(frame);
            var index = BattleFighterIndex(shooterId);
            CheckDuel(index >= 0, $"rifle shooter {shooterId} missing from arena");
            var state = _duel.Fighters[index];
            var root = _duelViews[index].Root;
            var player = GodotGlbMeshExtractor.FindFirst<AnimationPlayer>(root);
            CheckDuel(_duel.Tick == launchTick && state.Phase == MeleePhase.Firing && state.PhaseTimer == 0f && state.PhaseDuration > 0f,
                $"rifle {shooterId} did not fire at tick {launchTick}");
            var step = frame / state.PhaseDuration;
            for (var i = 0; i <= 3; i++)
            {
                if (i > 0) AdvanceNpcDuel(frame);
                CheckDuel(player?.CurrentAnimation == "combat/KI_Rifle_Shoot" && player.CurrentAnimationLength > 0.0,
                    $"rifle {shooterId} missing Shoot at tick {launchTick} + {i} frames");
                var actual = player.CurrentAnimationPosition / player.CurrentAnimationLength;
                CheckDuel(System.Math.Abs(actual - i * step) < 0.01,
                    $"rifle {shooterId} tick {launchTick} + {i} frames sampled {actual:F3}, expected {i * step:F3}");
            }
            GD.Print($"[NpcRifleLaunch] SelfTest=PASS Shooter={shooterId} Tick={launchTick} PhaseStep={step:F4}");
            return root;
        }

        private void CheckZombieShieldBlock()
        {
            var attacker = _duelViews[BattleFighterIndex(4)].Root;
            var defender = _duelViews[BattleFighterIndex(1)].Root;
            var player = GodotGlbMeshExtractor.FindFirst<AnimationPlayer>(attacker);
            var rig = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(defender);
            var hand = rig.FindBone("LeftHand");
            var hips = rig.FindBone("Hips");
            CheckZombieLungeTransition(attacker, player);
            while (_duel.Tick < 96 && !_duelFinished) AdvanceNpcDuel(DuelFrameSeconds * 0.5);
            CheckDuelCount(_duelArena, "last_contact_tick", 96);
            CheckDuelCount(_duelArena, "last_attacker", 4);
            CheckDuelCount(_duelArena, "last_defender", 1);
            CheckDuel(_duelArena.GetMeta("last_contact").AsString() == "Blocked", "zombie lunge bypassed the guard");
            var contact = player.CurrentAnimationPosition / player.CurrentAnimationLength;
            var wrist = WristFromHips();
            for (int i = 0; i < 4; i++) AdvanceNpcDuel(DuelFrameSeconds * 0.5);
            var withdrawal = contact - player.CurrentAnimationPosition / player.CurrentAnimationLength;
            var travel = wrist.DistanceTo(WristFromHips());
            CheckDuel(contact > 0.26 && contact < 0.31 && withdrawal > 0.005 && withdrawal < 0.06,
                $"zombie block sampled {contact:F3} and withdrew {withdrawal:F3} of the lunge");
            CheckDuel(travel > 0.02f && travel < 0.16f, $"shield wrist moved {travel:F3} m after the lunge");
            GD.Print($"[NpcZombieBlock] SelfTest=PASS Tick=96 ContactPhase={contact:F3} RetreatAt67ms={withdrawal:F3} WristTravelM={travel:F3}");
            Vector3 WristFromHips() => rig.GlobalBasis * (rig.GetBoneGlobalPose(hand).Origin - rig.GetBoneGlobalPose(hips).Origin);
        }

        private void CheckZombieLungeTransition(Node3D attacker, AnimationPlayer player)
        {
            const double frame = DuelFrameSeconds * 0.5;
            while (_duel.Tick < 69 && !_duelFinished) AdvanceNpcDuel(frame);
            CheckDuel(player.CurrentAnimation == "combat/UAL_Hit_Chest", "zombie did not enter the transition from its stagger");
            var rig = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(attacker);
            int head = rig.FindBone("Head"), left = rig.FindBone("LeftFoot"), right = rig.FindBone("RightFoot");
            CheckDuel(head >= 0 && left >= 0 && right >= 0, "zombie rig lacks head or ankle landmarks");
            var pivot = new ZombieStepSamples(rig, true, DuelGround);
            var rightShoe = new ZombieStepSamples(rig, false, DuelGround);
            float minimumSole = rightShoe.ReadSwingClearance();
            var startHead = Local(head);
            var oldHead = startHead;
            var oldLeft = Local(left);
            var oldRight = Local(right);
            float maxHead = 0f, maxAnkle = 0f, maxWorldAnkle = 0f;
            while (_duel.Tick < 80 && !_duelFinished)
            {
                minimumSole = Mathf.Min(minimumSole, rightShoe.ReadSwingClearance());
                var previousTransform = attacker.GlobalTransform;
                AdvanceNpcDuel(frame);
                if (_duel.Tick is >= 73 and <= 76) pivot.Observe();
                var newHead = Local(head); var newLeft = Local(left); var newRight = Local(right);
                maxHead = Mathf.Max(maxHead, oldHead.DistanceTo(newHead));
                maxAnkle = Mathf.Max(maxAnkle, Mathf.Max(oldLeft.DistanceTo(newLeft), oldRight.DistanceTo(newRight)));
                var leftTravel = (previousTransform * oldLeft).DistanceTo(attacker.ToGlobal(newLeft));
                var rightTravel = (previousTransform * oldRight).DistanceTo(attacker.ToGlobal(newRight));
                maxWorldAnkle = Mathf.Max(maxWorldAnkle, Mathf.Max(leftTravel, rightTravel));
                oldHead = newHead; oldLeft = newLeft; oldRight = newRight;
            }
            CheckDuel(maxHead < 0.15f && maxAnkle < 0.15f,
                $"zombie stagger-to-lunge moved head {maxHead:F3} m or ankle {maxAnkle:F3} m in one 60 Hz frame");
            var state = _duel.Fighters[BattleFighterIndex(4)];
            CheckDuel(_duel.Tick == 80 && state.Phase == MeleePhase.Windup && player.CurrentAnimation == "zcombat/ZF_Attack_Fwd_1",
                "zombie did not reach its authored lunge windup by tick 80");
            var phase = player.CurrentAnimationPosition / player.CurrentAnimationLength;
            CheckDuel(System.Math.Abs(phase - state.ClipNormTime) < 0.015 && startHead.DistanceTo(oldHead) > 0.02f,
                $"zombie lunge sampled {phase:F3} at tick 80, expected windup {state.ClipNormTime:F3} with a moving head");
            CheckDuel(maxWorldAnkle < 0.09f, $"recovering zombie turned its ankle {maxWorldAnkle:F3} m in a frame");
            pivot.Check("NpcZombiePivot", 8);
            GD.Print($"[NpcZombieTransition] SelfTest=PASS Tick=80 MaxHeadStepM={maxHead:F3} MaxAnkleStepM={maxAnkle:F3} MaxWorldAnkleM={maxWorldAnkle:F3} Phase={phase:F3}");
            CheckLungeGrounding(pivot, rightShoe, minimumSole);
            Vector3 Local(int bone) => attacker.ToLocal(rig.ToGlobal(rig.GetBoneGlobalPose(bone).Origin));
        }

        private void CheckLungeGrounding(ZombieStepSamples leftShoe, ZombieStepSamples rightShoe, float minimum)
        {
            while (_duel.Tick < 91 && !_duelFinished)
            {
                minimum = Mathf.Min(minimum, Mathf.Min(leftShoe.ReadSwingClearance(), rightShoe.ReadSwingClearance()));
                AdvanceNpcDuel(DuelFrameSeconds * 0.5);
            }
            CheckDuel(minimum >= -0.01f, $"zombie lunge outsole landmark fell {-minimum:F3} m below the surface");
            GD.Print($"[NpcZombieLungeGround] SelfTest=PASS ThroughTick=90 MinSoleM={minimum:F4}");
        }

        private sealed class ZombieStepSamples
        {
            private const string Shoe = "G_Feet_Black_Canvas_Shoes";
            private readonly GodotSurvivorSole _swing, _support;
            private readonly Skeleton3D _rig;
            private readonly int _swingFoot, _swingToe, _supportToe;
            private readonly System.Func<float, float, float> _ground;
            private readonly string _supportSide;
            private Vector2 _start;
            private float _maxExcursion, _peakClearance = float.NegativeInfinity;
            private int _count;

            internal bool ShowsStep => _maxExcursion < 0.03f && _peakClearance > 0.02f && float.IsFinite(_peakClearance);

            internal ZombieStepSamples(Skeleton3D rig, bool rightSupport, System.Func<float, float, float> ground)
            {
                _rig = rig; _ground = ground;
                _supportSide = rightSupport ? "Right" : "Left";
                string swingSide = rightSupport ? "Left" : "Right";
                _supportToe = rig.FindBone(_supportSide + "ToeBase");
                _swingToe = rig.FindBone(swingSide + "ToeBase");
                _swingFoot = rig.FindBone(swingSide + "Foot");
                _support = GodotSurvivorSole.Resolve(false, !rightSupport, Shoe);
                _swing = GodotSurvivorSole.Resolve(false, rightSupport, Shoe);
                CheckDuel(_swingFoot >= 0 && _swingToe >= 0 && _supportToe >= 0, "zombie step is missing shoe landmarks");
            }

            internal void Observe()
            {
                var rigWorld = _rig.GlobalTransform;
                var support = (rigWorld * _rig.GetBoneGlobalPose(_supportToe)) * _support.Ball;
                var point = new Vector2(support.X, support.Z);
                if (_count++ == 0) _start = point;
                _maxExcursion = Mathf.Max(_maxExcursion, _start.DistanceTo(point));
                _peakClearance = Mathf.Max(_peakClearance, ReadSwingClearance());
            }

            internal float ReadSwingClearance()
            {
                var toe = _rig.GlobalTransform * _rig.GetBoneGlobalPose(_swingToe);
                var heel = (_rig.GlobalTransform * _rig.GetBoneGlobalPose(_swingFoot)) * _swing.Heel;
                return Mathf.Min(Clearance(heel), Mathf.Min(Clearance(toe * _swing.Ball), Clearance(toe * _swing.Tip)));
            }

            private float Clearance(Vector3 point) => point.Y - _ground(point.X, point.Z);

            internal void Check(string name, int expectedCount)
            {
                CheckDuel(_count == expectedCount, $"{name} sampled {_count} of {expectedCount} half-tick poses");
                CheckDuel(ShowsStep, $"{name} {_supportSide} forefoot traveled {_maxExcursion:F3} m, opposite sole cleared terrain by {_peakClearance:F3} m");
                GD.Print($"[{name}] SelfTest=PASS Support={_supportSide} SupportExcursionM={_maxExcursion:F4} SwingClearanceM={_peakClearance:F4}");
            }
        }

        private void CheckMixedRifleStance(Node3D zombie, Skeleton3D rig, int hips)
        {
            int left = rig.FindBone("LeftFoot"), right = rig.FindBone("RightFoot");
            int chest = rig.FindBone("Spine1"), head = rig.FindBone("Head");
            CheckDuel(left >= 0 && right >= 0 && chest >= 0 && head >= 0 && hips >= 0, "mixed rifle recipient lacks ankle or torso landmarks");
            const double frame = DuelFrameSeconds * 0.5;
            while (_duel.Tick < 80 && !_duelFinished) AdvanceNpcDuel(frame);
            CheckDuelCount(_duelArena, "projectile_contact_tick", 80);
            CheckDuelCount(_duelArena, "projectile_recipient", 7);
            CheckDuelCount(_duelArena, "last_attacker", 3);
            var state = _duel.Fighters[BattleFighterIndex(7)];
            CheckDuel(state.Phase == MeleePhase.StaggerLight && state.ActiveClip == "UAL_Hit_Chest",
                "mixed rifle hit did not enter the recipient's chest stagger");
            var startSpan = AnkleSpan();
            var startChest = zombie.GlobalBasis.Inverse() * FromHips(chest);
            var startHead = FromHips(head);
            var shooter = _duelViews[BattleFighterIndex(3)].Root;
            var incoming = (zombie.GlobalPosition - shooter.GlobalPosition).Slide(Vector3.Up).Normalized();
            var rightSupport = new ZombieStepSamples(rig, true, DuelGround);
            var leftSupport = new ZombieStepSamples(rig, false, DuelGround);
            rightSupport.Observe();
            leftSupport.Observe();
            float maxGrowth = 0f;
            for (int i = 0; i < 3; i++)
            {
                SampleStep();
                maxGrowth = Mathf.Max(maxGrowth, AnkleSpan() - startSpan);
            }
            var chestTravel = startChest.DistanceTo(zombie.GlobalBasis.Inverse() * FromHips(chest));
            var give50 = HeadGive();
            CheckDuel(maxGrowth < 0.15f, $"mixed rifle hit widened the recipient's stance by {maxGrowth:F3} m within 50 ms");
            CheckDuel(chestTravel > 0.035f, $"mixed rifle hit moved the recipient's chest only {chestTravel:F3} m relative to the hips in 50 ms");
            for (int i = 0; i < 3; i++) SampleStep();
            var give100 = HeadGive();
            CheckDuel(give50 > 0.02f && give100 > 0.02f,
                $"mixed rifle hit gave {give50:F3} m away from shooter at 50 ms and {give100:F3} m at 100 ms");
            (rightSupport.ShowsStep ? rightSupport : leftSupport).Check("NpcMixedRifleStep", 7);
            GD.Print($"[NpcMixedRifleStance] SelfTest=PASS Tick=80 InitialSpanM={startSpan:F3} MaxGrowth50msM={maxGrowth:F3} ChestTravel50msM={chestTravel:F3} HeadGive50msM={give50:F3} HeadGive100msM={give100:F3}");

            void SampleStep()
            {
                AdvanceNpcDuel(frame);
                rightSupport.Observe();
                leftSupport.Observe();
            }

            float AnkleSpan()
            {
                var span = rig.GlobalBasis * (rig.GetBoneGlobalPose(left).Origin - rig.GetBoneGlobalPose(right).Origin);
                return new Vector2(span.X, span.Z).Length();
            }
            Vector3 FromHips(int bone) => rig.GlobalBasis * (rig.GetBoneGlobalPose(bone).Origin - rig.GetBoneGlobalPose(hips).Origin);
            float HeadGive() => (FromHips(head) - startHead).Dot(incoming);
        }

        private void CheckMixedSpearContact()
        {
            var zombie = _duelViews[BattleFighterIndex(7)].Root;
            var rig = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(zombie);
            var hip = rig.FindBone("Hips");
            var wrist = rig.FindBone("LeftHand");
            CheckMixedRifleStance(zombie, rig, hip);
            while (_duel.Tick < 85 && !_duelFinished) AdvanceNpcDuel(DuelFrameSeconds * 0.5);
            CheckDuelCount(_duelArena, "spear_body_tick", 85);
            CheckDuelCount(_duelArena, "spear_body_defender", 7);
            CheckDuelCount(_duelArena, "last_attacker", 2);
            var gap = _duelArena.GetMeta("spear_body_gap").AsSingle();
            var start = WristFromHip();
            for (int i = 0; i < 3; i++) AdvanceNpcDuel(DuelFrameSeconds * 0.5);
            var motion = start.DistanceTo(WristFromHip());
            CheckDuel(_duel.Fighters[BattleFighterIndex(7)].Phase == MeleePhase.Dead && gap < 0.035f,
                $"mixed-squad lethal thrust stopped {gap:F3} m from the struck torso");
            CheckDuel(motion < 0.12f, $"rifle stagger to death moved the wrist {motion:F3} m in 50 ms");
            var fighter = _duelViews[BattleFighterIndex(2)];
            var pole = fighter.Root;
            float maxTurn = 0f, maxTipStep = 0f;
            while (_duel.Tick < 96 && !_duelFinished)
            {
                var forward = pole.Basis.Z;
                var tip = fighter.SpearReach.TipWorld;
                AdvanceNpcDuel(DuelFrameSeconds * 0.5);
                maxTurn = Mathf.Max(maxTurn, Mathf.RadToDeg(forward.AngleTo(pole.Basis.Z)));
                maxTipStep = Mathf.Max(maxTipStep, tip.DistanceTo(fighter.SpearReach.TipWorld));
            }
            CheckDuel(maxTurn < 5f, $"polearm retarget turned {maxTurn:F1} degrees in one exposure");
            CheckDuel(maxTipStep < 0.30f, $"polearm retarget moved the metal tip {maxTipStep:F3} m in one exposure");
            GD.Print($"[NpcMixedSpear] SelfTest=PASS Tick=85 TipToContactM={gap:F3} DeathWristAt50msM={motion:F3} MaxTurnDeg={maxTurn:F1} MaxTipStepM={maxTipStep:F3}");
            CheckMixedFallGround(_duelViews[BattleFighterIndex(7)], rig);
            Vector3 WristFromHip() => rig.GlobalBasis * (rig.GetBoneGlobalPose(wrist).Origin - rig.GetBoneGlobalPose(hip).Origin);
        }
    }
}
