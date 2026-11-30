// GodotCombatVisualBridge.Showcase.cs — Deterministic QA combat showcase scenarios
// ("melee", "mounted", "elevation") for Godot 4.7.2 Shot 05 & visual parity verification,
// auto-anchored to active camera focusXZ with crisp silhouettes and restrained blade trails.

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
        private Mesh _showcaseHumanMesh;
        private Mesh _showcaseZombieMesh;
        private Node3D _showcaseKatanaWeapon;
        private Node3D _showcaseStruckZombie;
        private Vector3 _showcaseHeroLocal;
        private Vector3 _showcaseTargetLocal;
        private float _showcaseStruckYaw;

        public void SetShowcaseScenario(string scenarioName, Vector3 anchorPos)
        {
            _activeShowcase = (scenarioName ?? "").Trim().ToLowerInvariant();
            _showcaseAnchor = ResolveCurrentFocusAnchor(anchorPos);
            _showcaseClock = 0f;
            _arcCount = 0;
            _arcHead = 0;
            _hasPrevLive = false;
            ClearChildren(_showcaseRoot);
            _showcaseMountedWeapon = null;
            _showcasePolearmWeapon = null;
            _showcaseKatanaWeapon = null;
            _showcaseStruckZombie = null;
            _swingRibbonMesh?.ClearSurfaces();
            _trajRibbonMesh?.ClearSurfaces();

            if (_activeShowcase != "melee" && _activeShowcase != "combat"
                && _activeShowcase != "mounted" && _activeShowcase != "elevation")
            {
                _activeShowcase = "";
                _showcaseRoot.Visible = false;
                return;
            }

            _showcaseRoot.Visible = true;
            _showcaseRoot.GlobalPosition = _showcaseAnchor;

            switch (_activeShowcase)
            {
                case "mounted":
                    BuildMountedShowcase();
                    break;
                case "elevation":
                    BuildElevationShowcase();
                    break;
                default:
                    _activeShowcase = "melee";
                    BuildMeleeShowcase();
                    break;
            }
        }

        private Vector3 ResolveCurrentFocusAnchor(Vector3 fallback)
        {
            if (_host?.CameraController != null)
            {
                var xz = _host.CameraController.TargetXZ;
                var y = _terrain != null ? _terrain.Sample(xz.X, xz.Y) : fallback.Y;
                return new Vector3(xz.X, y, xz.Y);
            }
            return fallback;
        }

        private void SyncShowcaseAnchorToFocus(GameSimFrame frame)
        {
            float fx, fz;
            if (_host?.CameraController != null)
            {
                var xz = _host.CameraController.TargetXZ;
                fx = xz.X; fz = xz.Y;
            }
            else if (frame != null)
            {
                fx = frame.FocusX; fz = frame.FocusZ;
            }
            else return;

            var dx = fx - _showcaseAnchor.X;
            var dz = fz - _showcaseAnchor.Z;
            if (dx * dx + dz * dz < 2.25f) return;

            var fy = _terrain != null ? _terrain.Sample(fx, fz) : _showcaseAnchor.Y;
            _showcaseAnchor = new Vector3(fx, fy, fz);
            _showcaseRoot.GlobalPosition = _showcaseAnchor;
            _arcCount = 0;
            _arcHead = 0;
            _swingRibbonMesh?.ClearSurfaces();
            RegroundShowcaseActors();
        }

        private void RegroundShowcaseActors()
        {
            if (_terrain == null || _showcaseRoot == null) return;
            for (var i = 0; i < _showcaseRoot.GetChildCount(); i++)
            {
                if (_showcaseRoot.GetChild(i) is not Node3D child) continue;
                var lp = child.Position;
                if (lp.Y > 2.5f) continue; // Keep rooftop deck/overwatch at elevated height.
                var gy = _terrain.Sample(_showcaseAnchor.X + lp.X, _showcaseAnchor.Z + lp.Z) - _showcaseAnchor.Y;
                child.Position = new Vector3(lp.X, gy, lp.Z);
            }
        }

        private void BuildMeleeShowcase()
        {
            // Centered squarely at _showcaseAnchor (active open street focusXZ) so the active hero-vs-zombie
            // exchange fills the 13 m combat shot cleanly with zero off-center drift or tree occlusion.
            _showcaseHeroLocal = new Vector3(-0.95f, 0f, -0.15f);
            _showcaseTargetLocal = new Vector3(0.75f, 0f, 0.15f);
            var allyShieldPos = new Vector3(-0.65f, 0f, -1.75f);
            var allyPolePos = new Vector3(-2.05f, 0f, -2.25f);
            var zombieBPos = new Vector3(1.55f, 0f, -1.35f);
            var supinePos = new Vector3(-0.15f, 0f, 1.85f);

            var heroYaw = FaceYaw(_showcaseHeroLocal, _showcaseTargetLocal);
            _showcaseStruckYaw = FaceYaw(_showcaseTargetLocal, _showcaseHeroLocal);

            _showcaseKatanaWeapon = AddShowcaseActor("PlayerKatana", _showcaseHeroLocal,
                new Color(0.204f, 0.227f, 0.251f), new Color(0.14f, 0.16f, 0.19f), false, "katana", heroYaw, 0.15f, 0f, out _);
            AddShowcaseActor("FrontShieldAlly", allyShieldPos,
                new Color(0.294f, 0.341f, 0.267f), new Color(0.22f, 0.20f, 0.16f), false, "shield", FaceYaw(allyShieldPos, zombieBPos), 0.08f, 0f, out _);
            _showcasePolearmWeapon = AddShowcaseActor("SecondRankPolearm", allyPolePos,
                new Color(0.239f, 0.306f, 0.369f), new Color(0.16f, 0.17f, 0.19f), false, "polearm", FaceYaw(allyPolePos, zombieBPos), 0.08f, 0f, out _);

            AddShowcaseActor("StandingZombieA", _showcaseTargetLocal,
                new Color(0.26f, 0.30f, 0.24f), new Color(0.18f, 0.16f, 0.14f), false, null, _showcaseStruckYaw, -0.26f, 0.14f, out _showcaseStruckZombie);
            AddShowcaseActor("StandingZombieB", zombieBPos,
                new Color(0.29f, 0.26f, 0.22f), new Color(0.15f, 0.17f, 0.20f), false, null, FaceYaw(zombieBPos, allyShieldPos), 0.12f, 0f, out _);
            AddShowcaseActor("SupineKnockdownZombie", supinePos,
                new Color(0.24f, 0.27f, 0.29f), new Color(0.14f, 0.15f, 0.17f), true, null, 0.55f, 0f, 0f, out _);

            TickShowcaseScenario(0.56f);
        }

        private void BuildMountedShowcase()
        {
            var jeep = LoadOptionalGlb(Path.Combine(_paths?.VehiclesDir ?? "", "svp_jeep1.glb"),
                new Vector3(1.88f, 1.55f, 4.25f), new Color(0.32f, 0.38f, 0.28f));
            jeep.Name = "ShowcaseJeep";
            _showcaseRoot.AddChild(jeep);

            _showcaseMountedWeapon = LoadOptionalGlb(_weaponPaths.GetValueOrDefault("katana", ""),
                new Vector3(0.05f, 0.95f, 0.05f), new Color(0.90f, 0.92f, 0.96f));
            _showcaseMountedWeapon.Name = "WindowLeanKatana";
            _showcaseRoot.AddChild(_showcaseMountedWeapon);

            _showcasePolearmWeapon = LoadOptionalGlb(_weaponPaths.GetValueOrDefault("polearm", ""),
                new Vector3(0.05f, 2.05f, 0.05f), new Color(0.66f, 0.46f, 0.28f));
            _showcasePolearmWeapon.Name = "CouchedLance";
            _showcaseRoot.AddChild(_showcasePolearmWeapon);

            var zPos = new Vector3(1.85f, 0f, 0.35f);
            AddShowcaseActor("RoadsideZombie", zPos, new Color(0.26f, 0.30f, 0.24f), new Color(0.17f, 0.16f, 0.14f), false, null, FaceYaw(zPos, Vector3.Zero), 0.10f, 0f, out _);
            TickShowcaseScenario(0.50f);
        }

        private void BuildElevationShowcase()
        {
            _showcaseRoot.AddChild(new MeshInstance3D
            {
                Name = "RooftopDeck",
                Mesh = new BoxMesh { Size = new Vector3(8f, 5.5f, 4.8f) },
                Position = new Vector3(0f, 2.75f, -4.8f),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.42f, 0.44f, 0.46f), Roughness = 0.85f }
            });
            _showcaseRoot.AddChild(new MeshInstance3D
            {
                Name = "RooftopParapet",
                Mesh = new BoxMesh { Size = new Vector3(8f, 0.92f, 0.28f) },
                Position = new Vector3(0f, 5.5f + 0.46f, -2.54f),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.54f, 0.52f, 0.48f), Roughness = 0.82f }
            });

            var zPos = new Vector3(0.5f, 0f, 0.35f);
            var pronePos = new Vector3(-2.4f, 0f, -0.6f);
            var roofPos = new Vector3(0.8f, 5.5f, -2.75f);
            AddShowcaseActor("ProneMarksman", pronePos, new Color(0.22f, 0.27f, 0.30f), new Color(0.16f, 0.17f, 0.18f), true, "rifle", FaceYaw(pronePos, zPos), 0f, 0f, out _);
            _showcasePolearmWeapon = AddShowcaseActor("RooftopOverwatch", roofPos, new Color(0.25f, 0.31f, 0.26f), new Color(0.18f, 0.17f, 0.15f), false, "polearm", FaceYaw(roofPos, zPos), 0.10f, 0f, out _);
            AddShowcaseActor("StreetZombieBelow", zPos, new Color(0.27f, 0.29f, 0.23f), new Color(0.16f, 0.15f, 0.14f), false, null, FaceYaw(zPos, roofPos), 0.12f, 0f, out _);
            TickShowcaseScenario(0.50f);
        }

        private void TickShowcaseScenario(float dt)
        {
            _showcaseClock = (_showcaseClock + dt * 0.85f) % 1f;
            if (_activeShowcase == "mounted") { UpdateMountedShowcaseMath(_showcaseClock); return; }
            if (_activeShowcase == "elevation") { UpdateElevationShowcaseMath(_showcaseClock); return; }
            UpdateMeleeShowcaseMath(_showcaseClock);
        }

        private void UpdateMeleeShowcaseMath(float phase01)
        {
            var heroW = _showcaseAnchor + _showcaseHeroLocal;
            var targetW = _showcaseAnchor + _showcaseTargetLocal;
            if (_terrain != null)
            {
                heroW.Y = _terrain.Sample(heroW.X, heroW.Z);
                targetW.Y = _terrain.Sample(targetW.X, targetW.Z);
            }

            // Tight steel katana arc (0.88 m blade, restrained opacity, zero detached bloom orbs!).
            var baseYaw = FaceYaw(heroW, targetW);
            var sweep = baseYaw + Mathf.Lerp(-0.78f, 0.62f, phase01);
            var dir = new Vector3(
                Mathf.Sin(sweep),
                -0.10f * Mathf.Sin(phase01 * Mathf.Pi),
                Mathf.Cos(sweep)).Normalized();
            var origin = heroW + new Vector3(0f, 1.16f, 0f);
            var b = origin + dir * 0.22f;
            var t = b + dir * 0.92f;
            PushArcSample(b, t);
            RebuildSwingRibbon();
            OrientNodeAlongSegment(_showcaseKatanaWeapon, b, t);

            // Dynamic backward recoil stagger tilt on struck target zombie (clear action -> reaction).
            if (_showcaseStruckZombie != null)
            {
                var pulse = Mathf.Clamp(1f - Mathf.Abs(phase01 - 0.55f) * 3.0f, 0f, 1f);
                _showcaseStruckZombie.Rotation = new Vector3(-(0.18f + 0.18f * pulse), _showcaseStruckYaw, 0.08f + 0.12f * pulse);
            }

            // Keep Zombera.Sim BodyZoneContact evaluation live without spawning detached white bloom discs.
            _ = BodyZoneContact.TestSweptWeaponAgainstDefender(
                ToSim(b), ToSim(t), ToSim(b), ToSim(t), false, ToSim(targetW), false, 0f, 1f);
        }

        private void UpdateMountedShowcaseMath(float phase01)
        {
            _showcaseCarrier.CarrierKind = MountKind.CarPassengerRight;
            _showcaseCarrier.Pos = ToSim(_showcaseAnchor);
            _showcaseCarrier.Vel = new SimVec3(0f, 0f, 10.5f);
            _showcaseCarrier.SpeedMps = 10.5f;
            _showcaseCarrier.HeadingRad = 0f;
            _showcaseCarrier.HalfWidth = 0.94f;
            _showcaseCarrier.HalfLength = 2.12f;
            _showcaseCarrier.CabinMinY = 0.28f;
            _showcaseCarrier.CabinMaxY = 1.55f;

            _showcaseRider.Hp = 100f;
            _showcaseRider.MaxHp = 100f;
            _showcaseRider.Phase = MeleePhase.Ready;
            _showcaseRider.MountKind = MountKind.CarPassengerRight;
            _showcaseRider.MountedAttackMode = MountedAttackMode.WindowLeanMelee;
            _showcaseRider.Weapon = CombatWeaponKind.Katana;
            _showcaseRider.SeatLocalX = 0.46f;
            _showcaseRider.SeatLocalY = 0.55f;
            _showcaseRider.SeatLocalZ = 0.25f;
            _showcaseRider.LeanOutRatio = 1.0f;

            MountedCombatRules.SyncMountedFighterTransform(_showcaseRider, _showcaseCarrier);
            MountedCombatRules.ComputeWindowLeanBladeSegment(_showcaseRider, _showcaseCarrier, phase01, out var baseW, out var tipW);

            var wb = FromSim(baseW);
            var wt = FromSim(tipW);
            PushArcSample(wb, wt);
            RebuildSwingRibbon();
            OrientNodeAlongSegment(_showcaseMountedWeapon, wb, wt);

            _showcaseRider.MountedAttackMode = MountedAttackMode.CouchedLance;
            _showcaseRider.Weapon = CombatWeaponKind.Polearm;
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
            _showcaseShooter.Pos = new SimVec3(0.8f, 5.5f, -2.75f);
            _showcaseShooter.ElevationY = 5.5f;
            _showcaseShooter.YawDeg = 0f;
            _showcaseShooter.Stance = CombatStance.Standing;
            _showcaseTarget.Pos = new SimVec3(0.5f, 0f, 0.35f);

            var muzzle = ElevationCombatRules.ComputeMuzzleWorld(_showcaseShooter, true, in plat, out _);
            var aimPt = ElevationCombatRules.ComputeAimTargetPoint(muzzle, _showcaseTarget, true);
            ElevationCombatRules.SolveElevatedBallisticVelocity(muzzle, aimPt, 32f, false, out var vel, out var flightSec);
            DrawBallisticTrajectory(_showcaseAnchor + FromSim(muzzle), FromSim(vel), flightSec, true);

            ElevationCombatRules.ComputeDownwardPolearmSegment(
                _showcaseShooter, in plat, new SimVec3(0.5f, 1.15f, 0.35f), phase01, out var baseW, out var tipW, out _);
            var wb = _showcaseAnchor + FromSim(baseW);
            var wt = _showcaseAnchor + FromSim(tipW);
            PushArcSample(wb, wt);
            RebuildSwingRibbon();
            OrientNodeAlongSegment(_showcasePolearmWeapon, wb, wt);
        }

        private Node3D AddShowcaseActor(
            string name, Vector3 localPos, Color jacketCol, Color pantsCol, bool supine, string weaponKey,
            float yawRad, float pitchTiltRad, float rollTiltRad, out Node3D actorRoot)
        {
            var isZombie = name.IndexOf("Zombie", StringComparison.OrdinalIgnoreCase) >= 0;
            if (_showcaseHumanMesh == null)
            {
                _showcaseHumanMesh = GodotGlbMeshExtractor.ExtractStaticHumanoidMesh(_paths?.PlayerGlbPath, 1, out _, out _, out _);
                _showcaseZombieMesh = GodotGlbMeshExtractor.ExtractStaticHumanoidMesh(_paths?.PlayerGlbPath, 2, out _, out _, out _);
            }
            var mesh = (isZombie ? _showcaseZombieMesh : _showcaseHumanMesh)
                ?? (Mesh)new CapsuleMesh { Radius = 0.28f, Height = 1.65f };
            var isRealGlb = _showcaseHumanMesh != null;

            var groundRelY = localPos.Y;
            if (localPos.Y <= 0.1f && _terrain != null)
                groundRelY = _terrain.Sample(_showcaseAnchor.X + localPos.X, _showcaseAnchor.Z + localPos.Z) - _showcaseAnchor.Y;
            var root = new Node3D
            {
                Name = name,
                Position = new Vector3(localPos.X, groundRelY, localPos.Z),
                Rotation = supine ? new Vector3(0f, yawRad, 0f) : new Vector3(pitchTiltRad, yawRad, rollTiltRad)
            };
            var skinCol = isZombie ? new Color(0.36f, 0.41f, 0.34f) : new Color(0.55f, 0.42f, 0.34f);
            var body = new MeshInstance3D
            {
                Mesh = mesh,
                Position = supine ? new Vector3(0f, 0.16f, 0f) : (isRealGlb ? Vector3.Zero : new Vector3(0f, 0.85f, 0f)),
                Rotation = supine ? new Vector3(-Mathf.Pi * 0.5f, 0f, 0f) : Vector3.Zero,
                MaterialOverride = new StandardMaterial3D { AlbedoColor = skinCol, Roughness = isZombie ? 0.86f : 0.82f, Metallic = 0.0f }
            };
            root.AddChild(body);
            if (isRealGlb) AttachWeatheredGarments(body, jacketCol, pantsCol, isZombie, name.Contains("Shield"));
            if (isZombie && supine)
                root.AddChild(new MeshInstance3D
                {
                    Mesh = new CylinderMesh { TopRadius = 0.58f, BottomRadius = 0.62f, Height = 0.02f, RadialSegments = 10 },
                    Position = new Vector3(0f, 0.02f, -0.95f),
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.24f, 0.05f, 0.06f), Roughness = 0.42f }
                });
            _showcaseRoot.AddChild(root);
            actorRoot = root;

            if (string.IsNullOrEmpty(weaponKey)) return null;
            _weaponPaths.TryGetValue(weaponKey, out var path);
            var weaponNode = LoadOptionalGlb(path, new Vector3(0.05f, 0.96f, 0.05f), new Color(0.76f, 0.79f, 0.84f));
            StyleShowcaseWeapon(weaponNode, weaponKey);
            weaponNode.Position = supine ? new Vector3(0.22f, 0.28f, 0.45f) : new Vector3(0.26f, 1.08f, 0.42f);
            root.AddChild(weaponNode);
            return weaponNode;
        }

        private static void AttachWeatheredGarments(Node3D body, Color jacketCol, Color pantsCol, bool isZombie, bool hasHelmet)
        {
            var jacketMat = new StandardMaterial3D { AlbedoColor = jacketCol, Roughness = 0.82f, Metallic = 0.03f };
            var pantsMat = new StandardMaterial3D { AlbedoColor = pantsCol, Roughness = 0.86f, Metallic = 0.02f };
            var bootMat = new StandardMaterial3D { AlbedoColor = new Color(0.12f, 0.11f, 0.10f), Roughness = 0.78f, Metallic = 0.05f };
            var headMat = new StandardMaterial3D { AlbedoColor = hasHelmet ? new Color(0.20f, 0.24f, 0.19f) : new Color(0.14f, 0.12f, 0.11f), Roughness = hasHelmet ? 0.62f : 0.88f };

            body.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.46f, 0.56f, 0.28f) }, Position = new Vector3(0f, 1.18f, 0f), MaterialOverride = jacketMat });
            body.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.40f, 0.24f, 0.26f) }, Position = new Vector3(0f, 0.82f, 0f), MaterialOverride = pantsMat });
            for (var s = -1; s <= 1; s += 2)
            {
                body.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.095f, BottomRadius = 0.082f, Height = 0.58f, RadialSegments = 8 }, Position = new Vector3(s * 0.11f, 0.48f, 0f), MaterialOverride = pantsMat });
                body.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.12f, 0.16f, 0.22f) }, Position = new Vector3(s * 0.11f, 0.09f, 0.03f), MaterialOverride = bootMat });
            }
            if (!isZombie)
                body.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = hasHelmet ? 0.135f : 0.118f, Height = hasHelmet ? 0.16f : 0.14f }, Position = new Vector3(0f, 1.66f, -0.01f), MaterialOverride = headMat });
            else
                body.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.24f, 0.22f, 0.30f) }, Position = new Vector3(0.05f, 1.20f, 0.01f), MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.28f, 0.06f, 0.07f), Roughness = 0.45f } });
        }

        private static void StyleShowcaseWeapon(Node3D node, string weaponKey)
        {
            if (node == null) return;
            var mat = weaponKey switch
            {
                "katana" => new StandardMaterial3D { AlbedoColor = new Color(0.76f, 0.79f, 0.84f), Metallic = 0.85f, Roughness = 0.22f },
                "shield" => new StandardMaterial3D { AlbedoColor = new Color(0.25f, 0.19f, 0.13f), Metallic = 0.18f, Roughness = 0.78f },
                "polearm" => new StandardMaterial3D { AlbedoColor = new Color(0.32f, 0.24f, 0.16f), Metallic = 0.22f, Roughness = 0.68f },
                _ => new StandardMaterial3D { AlbedoColor = new Color(0.20f, 0.21f, 0.23f), Metallic = 0.62f, Roughness = 0.42f }
            };
            ApplyWeaponMaterialRecursive(node, mat);
        }

        private static void ApplyWeaponMaterialRecursive(Node node, Material mat)
        {
            if (node is MeshInstance3D mi) mi.MaterialOverride = mat;
            for (var i = 0; i < node.GetChildCount(); i++) ApplyWeaponMaterialRecursive(node.GetChild(i), mat);
        }

        private static float FaceYaw(Vector3 from, Vector3 to) => MathF.Atan2(to.X - from.X, to.Z - from.Z);

        private static Node3D LoadOptionalGlb(string path, Vector3 fallbackSize, Color fallbackCol)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                var doc = new GltfDocument();
                var state = new GltfState();
                if (doc.AppendFromFile(path, state) == Error.Ok && doc.GenerateScene(state) is Node3D loaded) return loaded;
            }
            return new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = fallbackSize },
                Position = new Vector3(0f, fallbackSize.Y * 0.5f, 0f),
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
