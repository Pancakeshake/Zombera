// GodotCombatVisualBridge.Showcase.cs — Deterministic QA combat showcase scenarios
// ("melee", "mounted", "elevation") for Godot 4.7.2 Shot 05 & visual parity verification,
// driven directly by Zombera.Sim BodyZoneContact, MountedCombatRules, and ElevationCombatRules.

using System.Collections.Generic;
using System.IO;
using Godot;
using Zombera.Combat.Melee.Actions;
using Zombera.Sim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatVisualBridge
    {
        public void SetShowcaseScenario(string scenarioName, Vector3 anchorPos)
        {
            _activeShowcase = (scenarioName ?? "").Trim().ToLowerInvariant();
            _showcaseAnchor = anchorPos;
            _showcaseClock = 0f;
            _arcCount = 0;
            _arcHead = 0;
            _hasPrevLive = false;
            ClearChildren(_showcaseRoot);
            _showcaseMountedWeapon = null;
            _showcasePolearmWeapon = null;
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
            _showcaseRoot.GlobalPosition = anchorPos;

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

        private void BuildMeleeShowcase()
        {
            // Well-separated tactical clash on open flank (clear of player spawn) so every silhouette reads cleanly.
            var offset = new Vector3(-3.6f, 0f, 1.8f);
            AddShowcaseActor("PlayerKatana", offset + new Vector3(-2.0f, 0f, -0.5f), new Color(0.24f, 0.34f, 0.44f), false, "katana");
            AddShowcaseActor("FrontShieldAlly", offset + new Vector3(-0.3f, 0f, -1.6f), new Color(0.26f, 0.32f, 0.38f), false, "shield");
            _showcasePolearmWeapon = AddShowcaseActor("SecondRankPolearm", offset + new Vector3(-1.4f, 0f, -2.9f), new Color(0.28f, 0.36f, 0.28f), false, "polearm");
            AddShowcaseActor("StandingZombieA", offset + new Vector3(0.7f, 0f, 0.4f), new Color(0.38f, 0.44f, 0.34f), false, null);
            AddShowcaseActor("StandingZombieB", offset + new Vector3(2.2f, 0f, -1.0f), new Color(0.36f, 0.42f, 0.32f), false, null);
            AddShowcaseActor("SupineKnockdownZombie", offset + new Vector3(-0.8f, 0f, 2.2f), new Color(0.46f, 0.34f, 0.32f), true, null);
            TickShowcaseScenario(0.55f);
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

            AddShowcaseActor("RoadsideZombie", new Vector3(1.85f, 0f, 0.35f), new Color(0.44f, 0.52f, 0.38f), false, null);
            TickShowcaseScenario(0.50f);
        }

        private void BuildElevationShowcase()
        {
            // +5.5 m rooftop deck + 0.92 m parapet lip + prone marksman (0.28 m muzzle) + rooftop overwatch.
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

            AddShowcaseActor("ProneMarksman", new Vector3(-2.4f, 0f, -0.6f), new Color(0.24f, 0.68f, 0.86f), true, "rifle");
            _showcasePolearmWeapon = AddShowcaseActor("RooftopOverwatch", new Vector3(0.8f, 5.5f, -2.75f), new Color(0.22f, 0.78f, 0.62f), false, "polearm");
            AddShowcaseActor("StreetZombieBelow", new Vector3(0.5f, 0f, 0.35f), new Color(0.46f, 0.54f, 0.38f), false, null);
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
            var origin = _showcaseAnchor + new Vector3(-5.6f, 1.18f, 1.3f);
            var sweep = Mathf.Lerp(-1.15f, 1.05f, phase01);
            var dir = new Vector3(
                Mathf.Cos(sweep) * 0.95f,
                -0.08f * Mathf.Sin(phase01 * Mathf.Pi),
                Mathf.Sin(sweep) * 0.95f).Normalized();
            var b = origin + dir * 0.24f;
            var t = b + dir * 1.45f;
            PushArcSample(b, t);
            RebuildSwingRibbon();

            // Validate supine knockdown capsule contact via Zombera.Sim BodyZoneContact.
            var supineRoot = ToSim(_showcaseAnchor + new Vector3(-4.4f, 0f, 4.0f));
            var contact = BodyZoneContact.TestSweptWeaponAgainstDefender(
                ToSim(b), ToSim(t), ToSim(b), ToSim(t), false, supineRoot, true, 0f, 1f);
            if (contact.Hit && _vfxCooldown <= 0f)
            {
                _vfxCooldown = 0.45f;
                _world?.TriggerVfxEvent("hit_spark", FromSim(contact.ContactPoint), 1.1f);
            }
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

            // Couched lance + passenger drive-by trajectory arc clear of cabin.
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

            // Downward rooftop polearm thrust (-65 deg) clear of parapet lip.
            ElevationCombatRules.ComputeDownwardPolearmSegment(
                _showcaseShooter, in plat, new SimVec3(0.5f, 1.15f, 0.35f), phase01, out var baseW, out var tipW, out _);
            var wb = _showcaseAnchor + FromSim(baseW);
            var wt = _showcaseAnchor + FromSim(tipW);
            PushArcSample(wb, wt);
            RebuildSwingRibbon();
            OrientNodeAlongSegment(_showcasePolearmWeapon, wb, wt);
        }

        private Mesh _showcaseHumanMesh;
        private Mesh _showcaseZombieMesh;

        private Node3D AddShowcaseActor(string name, Vector3 localPos, Color col, bool supine, string weaponKey)
        {
            var isZombie = name.IndexOf("Zombie", System.StringComparison.OrdinalIgnoreCase) >= 0;
            if (_showcaseHumanMesh == null)
            {
                _showcaseHumanMesh = GodotGlbMeshExtractor.ExtractStaticHumanoidMesh(_paths?.PlayerGlbPath, 0, out _, out _, out _);
                _showcaseZombieMesh = GodotGlbMeshExtractor.ExtractStaticHumanoidMesh(_paths?.PlayerGlbPath, 1, out _, out _, out _);
            }
            var mesh = (isZombie ? _showcaseZombieMesh : _showcaseHumanMesh)
                ?? (Mesh)new CapsuleMesh { Radius = 0.28f, Height = 1.65f };
            var isRealGlb = _showcaseHumanMesh != null;

            var groundRelY = localPos.Y;
            if (localPos.Y <= 0.1f && _terrain != null)
                groundRelY = _terrain.Sample(_showcaseAnchor.X + localPos.X, _showcaseAnchor.Z + localPos.Z) - _showcaseAnchor.Y;
            var root = new Node3D { Name = name, Position = new Vector3(localPos.X, groundRelY, localPos.Z) };
            root.AddChild(new MeshInstance3D
            {
                Mesh = mesh,
                Position = supine ? new Vector3(0f, 0.12f, 0f) : (isRealGlb ? Vector3.Zero : new Vector3(0f, 0.85f, 0f)),
                Rotation = supine ? new Vector3(Mathf.Pi * 0.5f, 0f, 0f) : Vector3.Zero,
                MaterialOverride = new StandardMaterial3D { AlbedoColor = col, Roughness = 0.68f }
            });
            _showcaseRoot.AddChild(root);

            if (string.IsNullOrEmpty(weaponKey)) return null;
            _weaponPaths.TryGetValue(weaponKey, out var path);
            var weaponNode = LoadOptionalGlb(path, new Vector3(0.06f, 0.95f, 0.06f), new Color(0.84f, 0.86f, 0.90f));
            weaponNode.Position = supine ? new Vector3(0.22f, 0.28f, 0.45f) : new Vector3(0.32f, 1.05f, 0.35f);
            root.AddChild(weaponNode);
            return weaponNode;
        }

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
            if (node == null) return;
            var seg = tipW - baseW;
            if (seg.LengthSquared() < 1e-5f) return;
            var up = seg.Normalized();
            var refVec = Mathf.Abs(up.Y) < 0.95f ? Vector3.Up : Vector3.Right;
            var right = refVec.Cross(up).Normalized();
            node.GlobalTransform = new Transform3D(new Basis(right, up, up.Cross(right).Normalized()), baseW);
        }
    }
}
