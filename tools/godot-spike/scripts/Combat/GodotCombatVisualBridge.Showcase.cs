// GodotCombatVisualBridge.Showcase.cs — Deterministic QA combat showcase scenarios
// ("melee", "mounted", "elevation") built from REAL dressed uma_male_animated.glb +
// GodotGarmentLibrary sculpted rigs posed via AnimationPlayer clips (zero BoxMesh clothes,
// zero detached bloom discs), auto-anchored to active camera focusXZ.

using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Zombera.Combat.Melee.Actions;
using Zombera.Sim;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatVisualBridge
    {
        private static readonly string[] HeroOutfit =
            { "G_Chest_Brown_Leather_Jacket", "G_Legs_Camo_Pants", "G_Feet_Swat_Boots", "G_Hands_Black_Tactical_Gloves", "G_Cape_Backpack" };
        private static readonly string[] ShieldAllyOutfit =
            { "G_Chest_Swat_Armour", "G_Legs_Swat_Pants", "G_Feet_Swat_Boots", "G_Hands_Swat_Gloves", "G_Helmet_Swat_Helmet" };
        private static readonly string[] PolearmAllyOutfit =
            { "G_Chest_Denim_Jacket", "G_Legs_Police_Pants", "G_Feet_Camo_boots", "G_Helmet_Camo_Hat" };
        private static readonly string[] ZombieAOutfit =
            { "G_Chest_Button_Up_Shirt", "G_Legs_Denim_Shorts", "G_Feet_Black_Canvas_Shoes" };
        private static readonly string[] ZombieBOutfit =
            { "G_Chest_Plaid_Jacket", "G_Legs_Police_Pants", "G_Feet_Black_Dress_Shoes" };
        private static readonly string[] ZombieDownOutfit =
            { "G_Chest_Long_shirt", "G_Legs_Leather_Pants", "G_Feet_Black_Canvas_Shoes" };

        private static readonly string[] HeroSlashClips = { "Sword", "Slash", "Katana", "Attack", "Jog", "Idle" };
        private static readonly string[] ShieldGuardClips = { "Block", "Shield", "Guard", "Combat", "Idle" };
        private static readonly string[] PolearmClips = { "UAL_Sword_Block", "Block", "UAL_Sword_Light_B", "Sword", "Idle" };
        private static readonly string[] ZombieHitClips = { "Hit", "Stagger", "React", "ZombieRun", "ZombieWalk" };
        private static readonly string[] ZombieAttackClips = { "Attack", "Bite", "Swipe", "ZombieRun", "ZombieWalk" };
        private static readonly string[] ZombieDeathClips = { "Death", "Die", "Knock", "Fall" };

        private Mesh _fallbackHumanMesh;
        private Mesh _fallbackZombieMesh;
        private Node3D _showcaseKatanaWeapon, _showcaseStruckZombie, _showcaseStruckZombieB;
        private Skeleton3D _showcasePoleSkeleton;
        private Vector3 _showcaseHeroLocal, _showcaseTargetLocal, _showcasePoleLocal, _showcaseZombieBLocal, _showcaseSupineLocal;
        private float _showcaseStruckYaw, _showcaseZombieBYaw, _showcaseBurstCooldown;
        private int _lastIndexedRoadTris = -1;

        public void SetShowcaseScenario(string scenarioName, Vector3 anchorPos)
        {
            _activeShowcase = (scenarioName ?? "").Trim().ToLowerInvariant();
            _surface ??= (_actors as GodotRealActorSystem)?.WalkableSurface;
            _surface?.SyncFromRoot(_host);
            _lastIndexedRoadTris = _surface?.IndexedTriangleCount ?? 0;
            _showcaseAnchor = ResolveCurrentFocusAnchor(anchorPos);
            _showcaseClock = 0f; _showcaseBurstCooldown = 0f; _arcCount = 0; _arcHead = 0; _hasPrevLive = false;
            ClearChildren(_showcaseRoot);
            ClearMeleeImpactJuice();
            _showcaseMountedWeapon = null; _showcasePolearmWeapon = null; _showcaseKatanaWeapon = null;
            _showcaseStruckZombie = null; _showcaseStruckZombieB = null; _showcasePoleSkeleton = null;
            _swingRibbonMesh?.ClearSurfaces(); _trajRibbonMesh?.ClearSurfaces();

            var rigPool = (_actors as GodotRealActorSystem)?.Characters;
            if (_activeShowcase != "melee" && _activeShowcase != "combat" && _activeShowcase != "mounted" && _activeShowcase != "elevation")
            {
                _activeShowcase = "";
                _showcaseRoot.Visible = false;
                if (rigPool != null) rigPool.SuppressTier0ForShowcase = false;
                return;
            }

            if (rigPool != null) rigPool.SuppressTier0ForShowcase = true;
            _showcaseRoot.Visible = true; _showcaseRoot.GlobalPosition = _showcaseAnchor;
            switch (_activeShowcase)
            {
                case "mounted": BuildMountedShowcase(); break;
                case "elevation": BuildElevationShowcase(); break;
                default: _activeShowcase = "melee"; BuildMeleeShowcase(); break;
            }
        }

        private float SampleWalkableY(float x, float z, float fallbackY = 0f) =>
            _surface != null ? _surface.SampleGroundY(_terrain, x, z) : (_terrain != null ? _terrain.Sample(x, z) : fallbackY);

        private Vector3 ResolveCurrentFocusAnchor(Vector3 fallback)
        {
            if (_host?.CameraController != null)
            {
                var xz = _host.CameraController.TargetXZ;
                return new Vector3(xz.X, SampleWalkableY(xz.X, xz.Y, fallback.Y), xz.Y);
            }
            return new Vector3(fallback.X, SampleWalkableY(fallback.X, fallback.Z, fallback.Y), fallback.Z);
        }

        private void SyncShowcaseAnchorToFocus(GameSimFrame frame)
        {
            _surface ??= (_actors as GodotRealActorSystem)?.WalkableSurface;
            _surface?.SyncFromRoot(_host);
            var roadTris = _surface?.IndexedTriangleCount ?? 0;
            var roadChanged = roadTris != _lastIndexedRoadTris;

            float fx, fz;
            if (_host?.CameraController != null) { var xz = _host.CameraController.TargetXZ; fx = xz.X; fz = xz.Y; }
            else if (frame != null) { fx = frame.FocusX; fz = frame.FocusZ; }
            else return;

            var dx = fx - _showcaseAnchor.X;
            var dz = fz - _showcaseAnchor.Z;
            if (!roadChanged && dx * dx + dz * dz < 2.25f) return;

            _lastIndexedRoadTris = roadTris;
            var fy = SampleWalkableY(fx, fz, _showcaseAnchor.Y);
            _showcaseAnchor = new Vector3(fx, fy, fz);
            _showcaseRoot.GlobalPosition = _showcaseAnchor;
            _arcCount = 0;
            _arcHead = 0;
            _swingRibbonMesh?.ClearSurfaces();
            ClearMeleeImpactJuice();
            RegroundShowcaseActors();
            if (_activeShowcase == "melee")
                UploadBatchedShowcaseBlood(_showcaseAnchor + _showcaseTargetLocal, _showcaseAnchor + _showcaseZombieBLocal, _showcaseAnchor + _showcaseSupineLocal);
        }

        private void RegroundShowcaseActors()
        {
            if (_showcaseRoot == null) return;
            for (var i = 0; i < _showcaseRoot.GetChildCount(); i++)
            {
                if (_showcaseRoot.GetChild(i) is not Node3D child) continue;
                var lp = child.Position;
                if (lp.Y > 2.5f) continue;
                var gy = SampleWalkableY(_showcaseAnchor.X + lp.X, _showcaseAnchor.Z + lp.Z, _showcaseAnchor.Y) - _showcaseAnchor.Y;
                child.Position = new Vector3(lp.X, gy, lp.Z);
            }
        }

        private void BuildMeleeShowcase()
        {
            // Camera-perpendicular (yaw=118 deg) silhouette separation with flush steel-into-chest contact:
            // Center: Hero katana duel (1.07 m strike distance — blade cuts directly into StandingZombieA's upper chest, zero air gap!).
            // Left-rear flank: FrontShieldAlly (2.5+ m off-axis, zero overlap with either strike!).
            // Right flank: clean 1v1 polearm lunge (2.01 m pure horizontal profile, zero third silhouette!).
            _showcaseHeroLocal = new Vector3(-0.08f, 0f, -0.62f);
            _showcaseTargetLocal = new Vector3(0.68f, 0f, 0.14f);
            var allyShieldPos = new Vector3(-1.65f, 0f, 2.70f);
            _showcasePoleLocal = new Vector3(-0.35f, 0f, -4.55f);
            _showcaseZombieBLocal = new Vector3(0.35f, 0f, -3.15f);
            _showcaseSupineLocal = new Vector3(0.85f, 0f, 3.25f);

            var heroYaw = FaceYaw(_showcaseHeroLocal, _showcaseTargetLocal);
            _showcaseStruckYaw = FaceYaw(_showcaseTargetLocal, _showcaseHeroLocal);
            _showcaseZombieBYaw = FaceYaw(_showcaseZombieBLocal, _showcasePoleLocal);

            _showcaseKatanaWeapon = AddDressedShowcaseActor("PlayerKatana", _showcaseHeroLocal,
                HeroOutfit, null, false, false, "katana", HeroSlashClips, 0.45f, heroYaw, 0.10f, 0f, out _);
            AddDressedShowcaseActor("FrontShieldAlly", allyShieldPos,
                ShieldAllyOutfit, null, false, false, "shield", ShieldGuardClips, 0.35f, FaceYaw(allyShieldPos, _showcaseTargetLocal), 0.06f, 0f, out _);
            _showcasePolearmWeapon = AddDressedShowcaseActor("SecondRankPolearm", _showcasePoleLocal,
                PolearmAllyOutfit, null, false, false, "polearm", PolearmClips, 0.36f, FaceYaw(_showcasePoleLocal, _showcaseZombieBLocal), 0.10f, 0f, out var poleRoot);
            _showcasePoleSkeleton = FindFirstSkeleton(poleRoot);

            AddDressedShowcaseActor("StandingZombieA", _showcaseTargetLocal,
                ZombieAOutfit, new Color(0.24f, 0.36f, 0.35f), true, false, null, ZombieHitClips, 0.38f, _showcaseStruckYaw, -0.15f, 0.08f, out _showcaseStruckZombie, isFemale: true);
            AddDressedShowcaseActor("StandingZombieB", _showcaseZombieBLocal,
                ZombieBOutfit, new Color(0.32f, 0.26f, 0.21f), true, false, null, ZombieHitClips, 0.42f, _showcaseZombieBYaw, -0.22f, 0.09f, out _showcaseStruckZombieB);
            AddDressedShowcaseActor("SupineKnockdownZombie", _showcaseSupineLocal,
                ZombieDownOutfit, new Color(0.25f, 0.28f, 0.30f), true, true, null, ZombieDeathClips, 0.85f, 0.55f, 0f, 0f, out _);

            UploadBatchedShowcaseBlood(_showcaseAnchor + _showcaseTargetLocal, _showcaseAnchor + _showcaseZombieBLocal, _showcaseAnchor + _showcaseSupineLocal);
            TickShowcaseScenario(0.56f);
            StepMeleeImpactJuice(0.05f);
            StepMeleeImpactJuice(0.04f);
        }

        private void BuildMountedShowcase()
        {
            var jeep = LoadOptionalGlb(Path.Combine(_paths?.VehiclesDir ?? "", "svp_jeep1.glb"),
                new Vector3(1.88f, 1.55f, 4.25f), new Color(0.32f, 0.38f, 0.28f), out _);
            jeep.Name = "ShowcaseJeep";
            _showcaseRoot.AddChild(jeep);

            _showcaseMountedWeapon = CreateShowcaseWeapon("katana");
            _showcaseMountedWeapon.Name = "WindowLeanKatana";
            _showcaseRoot.AddChild(_showcaseMountedWeapon);

            _showcasePolearmWeapon = CreateShowcaseWeapon("polearm");
            _showcasePolearmWeapon.Name = "CouchedLance";
            _showcaseRoot.AddChild(_showcasePolearmWeapon);

            var zPos = new Vector3(1.85f, 0f, 0.35f);
            AddDressedShowcaseActor("RoadsideZombie", zPos, ZombieAOutfit, new Color(0.36f, 0.40f, 0.32f),
                true, false, null, ZombieAttackClips, 0.45f, FaceYaw(zPos, Vector3.Zero), 0.08f, 0f, out _);
            TickShowcaseScenario(0.50f);
        }

        private void BuildElevationShowcase()
        {
            _showcaseRoot.AddChild(new MeshInstance3D
            {
                Name = "RooftopDeck", Mesh = new BoxMesh { Size = new Vector3(8f, 5.5f, 4.8f) },
                Position = new Vector3(0f, 2.75f, -4.8f),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.42f, 0.44f, 0.46f), Roughness = 0.85f }
            });
            _showcaseRoot.AddChild(new MeshInstance3D
            {
                Name = "RooftopParapet", Mesh = new BoxMesh { Size = new Vector3(8f, 0.92f, 0.28f) },
                Position = new Vector3(0f, 5.5f + 0.46f, -2.54f),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.54f, 0.52f, 0.48f), Roughness = 0.82f }
            });

            var zPos = new Vector3(0.5f, 0f, 0.35f);
            var pronePos = new Vector3(-2.4f, 0f, -0.6f);
            var roofPos = new Vector3(0.8f, 5.5f, -2.75f);
            AddDressedShowcaseActor("ProneMarksman", pronePos, ShieldAllyOutfit, null, false, true, "rifle", ShieldGuardClips, 0.25f, FaceYaw(pronePos, zPos), 0f, 0f, out _);
            _showcasePolearmWeapon = AddDressedShowcaseActor("RooftopOverwatch", roofPos, PolearmAllyOutfit, null, false, false, "polearm", PolearmClips, 0.40f, FaceYaw(roofPos, zPos), 0.06f, 0f, out _);
            AddDressedShowcaseActor("StreetZombieBelow", zPos, ZombieBOutfit, new Color(0.36f, 0.34f, 0.28f), true, false, null, ZombieAttackClips, 0.50f, FaceYaw(zPos, roofPos), 0.08f, 0f, out _);
            TickShowcaseScenario(0.50f);
        }

        private void TickShowcaseScenario(float dt)
        {
            _showcaseClock = (_showcaseClock + dt * 0.85f) % 1f;
            if (_showcaseBurstCooldown > 0f) _showcaseBurstCooldown -= dt;
            if (_activeShowcase == "mounted") { UpdateMountedShowcaseMath(_showcaseClock); return; }
            if (_activeShowcase == "elevation") { UpdateElevationShowcaseMath(_showcaseClock); return; }
            UpdateMeleeShowcaseMath(_showcaseClock);
        }

        private void UpdateMeleeShowcaseMath(float phase01)
        {
            var heroW = _showcaseAnchor + _showcaseHeroLocal;
            var targetW = _showcaseAnchor + _showcaseTargetLocal;
            heroW.Y = SampleWalkableY(heroW.X, heroW.Z, heroW.Y);
            targetW.Y = SampleWalkableY(targetW.X, targetW.Z, targetW.Y);

            var strikeDir = new Vector3(targetW.X - heroW.X, 0f, targetW.Z - heroW.Z).Normalized();
            var right = new Vector3(-strikeDir.Z, 0f, strikeDir.X);
            var slashWave = Mathf.Sin(phase01 * Mathf.Tau);
            // Anchor katana hilt directly in hero's extended right hand so the ~0.83 m blade cuts cleanly INTO StandingZombieA's chest!
            var targetContact = new Vector3(targetW.X + strikeDir.X * 0.08f, targetW.Y + 1.19f, targetW.Z + strikeDir.Z * 0.08f);
            var b = heroW + new Vector3(0f, 1.05f, 0f) + strikeDir * 0.36f - right * (0.12f + 0.04f * slashWave);
            var cutTip = targetContact + right * (0.04f * slashWave) + new Vector3(0f, 0.03f * slashWave, 0f);
            var bladeDir = (cutTip - b).Normalized();
            var t = b + bladeDir * 0.96f;
            OrientNodeAlongSegment(_showcaseKatanaWeapon, b, t);
            RebuildKatanaShowcaseArc(b, bladeDir, targetContact, phase01);

            var slashTangent = (right * 0.88f + new Vector3(0f, 0.22f, 0f) + strikeDir * 0.36f).Normalized();
            if (_showcaseBurstCooldown <= 0f)
            {
                _showcaseBurstCooldown = 0.13f;
                TriggerShowcaseSlashImpact(targetContact, slashTangent, strikeDir);
            }

            var pTipOut = targetContact;
            var pDirOut = strikeDir;
            if (_showcasePolearmWeapon != null)
            {
                var poleW = _showcaseAnchor + _showcasePoleLocal; var zBW = _showcaseAnchor + _showcaseZombieBLocal;
                poleW.Y = SampleWalkableY(poleW.X, poleW.Z, poleW.Y); zBW.Y = SampleWalkableY(zBW.X, zBW.Z, zBW.Y);
                var pDir = new Vector3(zBW.X - poleW.X, 0f, zBW.Z - poleW.Z).Normalized();
                var pulse = Mathf.Clamp(1f - Mathf.Abs(phase01 - 0.55f) * 3.0f, 0f, 1f);
                // Anchor polearm physically through SecondRankPolearm's braced grip straight into StandingZombieB's upper sternum
                // (polearm.glb measured bounds: butt Y=-0.40 m, grip origin Y=0.00 m, spearhead tip Y=+1.51 m).
                var handW = ResolvePolearmHandWorldPos(_showcasePoleSkeleton, poleW + new Vector3(0f, 1.09f, 0f) + pDir * 0.22f);
                var chestEntry = new Vector3(zBW.X + pDir.X * (0.14f + 0.03f * pulse), zBW.Y + 1.23f, zBW.Z + pDir.Z * (0.14f + 0.03f * pulse));
                var spearAxis = (chestEntry - handW).Normalized();
                var poleOrigin = chestEntry - spearAxis * 1.47f;
                OrientNodeAlongSegment(_showcasePolearmWeapon, poleOrigin, chestEntry);
                if (_showcaseStruckZombieB != null)
                    _showcaseStruckZombieB.Rotation = new Vector3(-(0.22f + 0.12f * pulse), _showcaseZombieBYaw, 0.06f + 0.08f * pulse);
                pTipOut = chestEntry;
                pDirOut = spearAxis;
            }
            UploadBatchedShowcaseImpactFlecks(targetContact, slashTangent, pTipOut, pDirOut);

            if (_showcaseStruckZombie != null)
            {
                var pulse = Mathf.Clamp(1f - Mathf.Abs(phase01 - 0.55f) * 3.0f, 0f, 1f);
                _showcaseStruckZombie.Rotation = new Vector3(-(0.13f + 0.06f * pulse), _showcaseStruckYaw, 0.05f + 0.06f * pulse);
            }

            _ = BodyZoneContact.TestSweptWeaponAgainstDefender(
                ToSim(b), ToSim(t), ToSim(b), ToSim(t), false, ToSim(targetW), false, 0f, 1f);
        }

        private void UpdateMountedShowcaseMath(float phase01)
        {
            _showcaseCarrier.CarrierKind = MountKind.CarPassengerRight;
            _showcaseCarrier.Pos = ToSim(_showcaseAnchor); _showcaseCarrier.Vel = new SimVec3(0f, 0f, 10.5f);
            _showcaseCarrier.SpeedMps = 10.5f; _showcaseCarrier.HeadingRad = 0f;
            _showcaseCarrier.HalfWidth = 0.94f; _showcaseCarrier.HalfLength = 2.12f;
            _showcaseCarrier.CabinMinY = 0.28f; _showcaseCarrier.CabinMaxY = 1.55f;

            _showcaseRider.Hp = 100f; _showcaseRider.MaxHp = 100f; _showcaseRider.Phase = MeleePhase.Ready;
            _showcaseRider.MountKind = MountKind.CarPassengerRight; _showcaseRider.MountedAttackMode = MountedAttackMode.WindowLeanMelee;
            _showcaseRider.Weapon = CombatWeaponKind.Katana;
            _showcaseRider.SeatLocalX = 0.46f; _showcaseRider.SeatLocalY = 0.55f; _showcaseRider.SeatLocalZ = 0.25f;
            _showcaseRider.LeanOutRatio = 1.0f;

            MountedCombatRules.SyncMountedFighterTransform(_showcaseRider, _showcaseCarrier);
            MountedCombatRules.ComputeWindowLeanBladeSegment(_showcaseRider, _showcaseCarrier, phase01, out var baseW, out var tipW);
            var wb = FromSim(baseW); var wt = FromSim(tipW);
            PushArcSample(wb, wt); RebuildSwingRibbon(); OrientNodeAlongSegment(_showcaseMountedWeapon, wb, wt);

            _showcaseRider.MountedAttackMode = MountedAttackMode.CouchedLance; _showcaseRider.Weapon = CombatWeaponKind.Polearm;
            MountedCombatRules.ComputeCouchedLanceSegment(_showcaseRider, _showcaseCarrier, out var lanceB, out var lanceT);
            OrientNodeAlongSegment(_showcasePolearmWeapon, FromSim(lanceB), FromSim(lanceT));

            var muzzle = MountedCombatRules.ComputePassengerMuzzleWorld(_showcaseRider, _showcaseCarrier);
            var targetAim = ToSim(_showcaseAnchor + new Vector3(6.5f, 1.25f, 1.5f));
            MountedCombatRules.SolveDriveByProjectileVelocity(muzzle, targetAim, _showcaseCarrier.Vel, 28f, true, out var vel, out _);
            DrawBallisticTrajectory(FromSim(muzzle), FromSim(vel), 0.35f, true);
        }

        private void UpdateElevationShowcaseMath(float phase01)
        {
            var plat = new ArenaPlatform(1, -4f, 4f, -7.2f, -2.4f, 5.5f, 0.92f, -2.4f, 0.28f);
            _showcaseShooter.Pos = new SimVec3(0.8f, 5.5f, -2.75f); _showcaseShooter.ElevationY = 5.5f;
            _showcaseShooter.YawDeg = 0f; _showcaseShooter.Stance = CombatStance.Standing;
            _showcaseTarget.Pos = new SimVec3(0.5f, 0f, 0.35f);

            var muzzle = ElevationCombatRules.ComputeMuzzleWorld(_showcaseShooter, true, in plat, out _);
            var aimPt = ElevationCombatRules.ComputeAimTargetPoint(muzzle, _showcaseTarget, true);
            ElevationCombatRules.SolveElevatedBallisticVelocity(muzzle, aimPt, 32f, false, out var vel, out var flightSec);
            DrawBallisticTrajectory(_showcaseAnchor + FromSim(muzzle), FromSim(vel), flightSec, true);

            ElevationCombatRules.ComputeDownwardPolearmSegment(
                _showcaseShooter, in plat, new SimVec3(0.5f, 1.15f, 0.35f), phase01, out var baseW, out var tipW, out _);
            var wb = _showcaseAnchor + FromSim(baseW); var wt = _showcaseAnchor + FromSim(tipW);
            PushArcSample(wb, wt); RebuildSwingRibbon(); OrientNodeAlongSegment(_showcasePolearmWeapon, wb, wt);
        }

        private Node3D AddDressedShowcaseActor(
            string name, Vector3 localPos, string[] garmentNames, Color? chestTint, bool isZombie, bool supine,
            string weaponKey, string[] preferredClips, float clipSeekRatio,
            float yawRad, float pitchTiltRad, float rollTiltRad, out Node3D actorRoot, bool isFemale = false)
        {
            var groundRelY = localPos.Y;
            if (localPos.Y <= 0.1f)
                groundRelY = SampleWalkableY(_showcaseAnchor.X + localPos.X, _showcaseAnchor.Z + localPos.Z, _showcaseAnchor.Y) - _showcaseAnchor.Y;
            var root = new Node3D
            {
                Name = name,
                Position = new Vector3(localPos.X, groundRelY, localPos.Z),
                Rotation = supine ? new Vector3(0f, yawRad, 0f) : new Vector3(pitchTiltRad, yawRad, rollTiltRad)
            };

            var rigPool = (_actors as GodotRealActorSystem)?.Characters;
            AnimationPlayer anim = null;
            var dressedRig = rigPool != null
                ? rigPool.InstantiateDressedShowcaseRig(garmentNames, isZombie, chestTint, out anim, isFemale)
                : null;
            if (dressedRig != null) root.AddChild(dressedRig);
            else AddStaticFallbackBody(root, isZombie, supine);

            _showcaseRoot.AddChild(root);
            actorRoot = root;

            var playedDeathClip = false;
            if (dressedRig != null)
            {
                playedDeathClip = supine && TryPoseShowcaseAnimation(anim, preferredClips, clipSeekRatio);
                if (!supine) TryPoseShowcaseAnimation(anim, preferredClips, clipSeekRatio);
                if (supine && !playedDeathClip)
                {
                    dressedRig.Position = new Vector3(0f, 0.16f, 0f);
                    dressedRig.Rotation = new Vector3(-Mathf.Pi * 0.5f, 0f, 0f);
                }
            }

            if (dressedRig != null && supine) DisableShadowCastingRecursive(dressedRig);

            if (string.IsNullOrEmpty(weaponKey)) return null;
            var weaponNode = CreateShowcaseWeapon(weaponKey);
            DisableShadowCastingRecursive(weaponNode);
            weaponNode.Position = supine ? new Vector3(0.22f, 0.28f, 0.45f)
                : (weaponKey == "shield" ? new Vector3(-0.30f, 0.94f, 0.34f) : new Vector3(0.26f, 1.08f, 0.42f));
            if (weaponKey == "shield")
            {
                weaponNode.Position = new Vector3(-0.30f, 0.94f, 0.34f);
                weaponNode.Rotation = new Vector3(0.10f, 0.28f, 0f);
            }
            root.AddChild(weaponNode);
            return weaponNode;
        }

        private void AddStaticFallbackBody(Node3D root, bool isZombie, bool supine)
        {
            if (_fallbackHumanMesh == null)
            {
                _fallbackHumanMesh = GodotGlbMeshExtractor.ExtractStaticHumanoidMesh(_paths?.PlayerGlbPath, 1, out _, out _, out _);
                _fallbackZombieMesh = GodotGlbMeshExtractor.ExtractStaticHumanoidMesh(_paths?.PlayerGlbPath, 2, out _, out _, out _);
            }
            var mesh = (isZombie ? _fallbackZombieMesh : _fallbackHumanMesh) ?? (Mesh)new CapsuleMesh { Radius = 0.26f, Height = 1.65f };
            root.AddChild(new MeshInstance3D
            {
                Mesh = mesh,
                Position = supine ? new Vector3(0f, 0.16f, 0f) : Vector3.Zero,
                Rotation = supine ? new Vector3(-Mathf.Pi * 0.5f, 0f, 0f) : Vector3.Zero,
                MaterialOverride = new StandardMaterial3D { AlbedoColor = isZombie ? new Color(0.32f, 0.36f, 0.30f) : new Color(0.26f, 0.30f, 0.34f), Roughness = 0.80f }
            });
        }

        private static bool TryPoseShowcaseAnimation(AnimationPlayer anim, string[] keywords, float seekRatio)
        {
            if (anim == null || keywords == null) return false;
            var allClips = anim.GetAnimationList();
            if (allClips == null || allClips.Length == 0) return false;

            string best = null;
            for (var k = 0; k < keywords.Length && best == null; k++)
                for (var i = 0; i < allClips.Length; i++)
                    if (allClips[i].Contains(keywords[k], StringComparison.OrdinalIgnoreCase)) { best = allClips[i]; break; }
            if (best == null) return false;

            var clip = anim.GetAnimation(best);
            anim.Play(best);
            if (clip != null && clip.Length > 0.05f) anim.Seek(clip.Length * Math.Clamp(seekRatio, 0f, 0.95f), true);
            anim.Pause();
            return true;
        }

        private Node3D CreateShowcaseWeapon(string weaponKey)
        {
            _weaponPaths.TryGetValue(weaponKey, out var path);
            var loaded = LoadOptionalGlb(path, new Vector3(0.05f, 0.96f, 0.05f), new Color(0.76f, 0.79f, 0.84f), out var fromGlb);
            if (fromGlb) { StripWeaponEmission(loaded); return loaded; }
            loaded.Free();

            if (weaponKey == "shield")
            {
                var sh = new Node3D { Name = "SculptedShield" };
                var wood = new StandardMaterial3D { AlbedoColor = new Color(0.26f, 0.19f, 0.13f), Roughness = 0.82f, Metallic = 0.06f };
                var iron = new StandardMaterial3D { AlbedoColor = new Color(0.28f, 0.30f, 0.34f), Roughness = 0.34f, Metallic = 0.82f };
                sh.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.38f, BottomRadius = 0.38f, Height = 0.05f, RadialSegments = 16 }, Rotation = new Vector3(Mathf.Pi * 0.5f, 0f, 0f), MaterialOverride = wood });
                sh.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.10f, Height = 0.12f }, Position = new Vector3(0f, 0f, 0.04f), MaterialOverride = iron });
                return sh;
            }
            var mat = weaponKey == "katana"
                ? new StandardMaterial3D { AlbedoColor = new Color(0.78f, 0.81f, 0.86f), Metallic = 0.86f, Roughness = 0.22f }
                : new StandardMaterial3D { AlbedoColor = new Color(0.38f, 0.28f, 0.18f), Metallic = 0.18f, Roughness = 0.64f };
            if (weaponKey == "polearm")
            {
                var spear = new Node3D { Name = "SculptedPolearm" };
                spear.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.024f, BottomRadius = 0.026f, Height = 1.75f, RadialSegments = 8 }, MaterialOverride = mat });
                var tipMat = new StandardMaterial3D { AlbedoColor = new Color(0.80f, 0.83f, 0.88f), Metallic = 0.86f, Roughness = 0.24f };
                spear.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.004f, BottomRadius = 0.042f, Height = 0.34f, RadialSegments = 6 }, Position = new Vector3(0f, 1.02f, 0f), MaterialOverride = tipMat });
                return spear;
            }
            var cyl = new CylinderMesh { TopRadius = 0.018f, BottomRadius = 0.024f, Height = 0.96f, RadialSegments = 8 };
            return new MeshInstance3D { Mesh = cyl, Position = new Vector3(0f, cyl.Height * 0.5f, 0f), MaterialOverride = mat };
        }

        private static void StripWeaponEmission(Node node)
        {
            if (node is MeshInstance3D mi && mi.Mesh != null)
                for (var s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
                    if (mi.GetActiveMaterial(s) is StandardMaterial3D sm && sm.EmissionEnabled)
                    { var clone = (StandardMaterial3D)sm.Duplicate(); clone.EmissionEnabled = false; mi.SetSurfaceOverrideMaterial(s, clone); }
            for (var i = 0; i < node.GetChildCount(); i++) StripWeaponEmission(node.GetChild(i));
        }

        private static void DisableShadowCastingRecursive(Node node)
        {
            if (node is GeometryInstance3D gi) gi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            for (var i = 0; i < node.GetChildCount(); i++) DisableShadowCastingRecursive(node.GetChild(i));
        }

        private static float FaceYaw(Vector3 from, Vector3 to) => MathF.Atan2(to.X - from.X, to.Z - from.Z);

        private static Node3D LoadOptionalGlb(string path, Vector3 fallbackSize, Color fallbackCol, out bool loadedFromGlb)
        {
            loadedFromGlb = false;
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                var doc = new GltfDocument();
                var state = new GltfState();
                if (doc.AppendFromFile(path, state) == Error.Ok && doc.GenerateScene(state) is Node3D loaded)
                { loadedFromGlb = true; return loaded; }
            }
            return new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = fallbackSize }, Position = new Vector3(0f, fallbackSize.Y * 0.5f, 0f),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = fallbackCol, Roughness = 0.55f }
            };
        }

        private static void OrientNodeAlongSegment(Node3D node, Vector3 baseW, Vector3 tipW)
        {
            if (node == null || !node.IsInsideTree()) return;
            var seg = tipW - baseW;
            if (seg.LengthSquared() < 1e-5f) return;
            var up = seg.Normalized();
            var refVec = Mathf.Abs(up.Y) < 0.95f ? Vector3.Up : Vector3.Right;
            var right = refVec.Cross(up).Normalized();
            node.GlobalTransform = new Transform3D(new Basis(right, up, up.Cross(right).Normalized()), baseW);
        }
    }
}
