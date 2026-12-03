// GodotCombatVisualBridge.cs — Track B2 Orch Sim Combat parity bridge for Godot 4.7.2.
// Loads weapon GLBs + combat-anim-catalog.json, drives Zombera.Sim pure C# rules
// (BodyZoneContact, MeleeActionRules, MountedCombatRules, ElevationCombatRules),
// and renders zero-alloc pre-allocated ImmediateMesh swing-arc trails & VFX events.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;
using Zombera.Combat.Melee.Actions;
using Zombera.Sim;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatVisualBridge : IGodotCombatSystem
    {
        private const int MaxArcSamples = 8;
        private const int MaxTrailSegments = 16;
        public const float LivePlayerSwingDurationSec = 0.55f;
        private static readonly string[] LiveMeleeClips =
            { "UAL_Sword_Light_A", "UAL_Sword_Regular_A", "UAL_Sword_Heavy_A", "KI_1H_Slash_R1", "KI_2H_Swing_1" };
        private static readonly string[] PlayerMeleeArcClips =
            { "UAL_Sword_Heavy_A", "KI_2H_Swing_1", "UAL_Sword_Regular_A" };

        private readonly Dictionary<string, string> _weaponPaths = new(StringComparer.OrdinalIgnoreCase);
        private readonly Vector3[] _arcBases = new Vector3[MaxArcSamples];
        private readonly Vector3[] _arcTips = new Vector3[MaxArcSamples];
        private readonly Vector3[] _trajPts = new Vector3[MaxTrailSegments + 1];
        private readonly GodotSwingTraceLibrary _swingTraces = new();
        private readonly GodotWeaponSlashRibbon _slashRibbon = new();

        // Reusable showcase sim structs/state objects for strictly zero per-frame allocations.
        private readonly MountedCarrierState _showcaseCarrier = new();
        private readonly ArenaFighterState _showcaseRider = new();
        private readonly ArenaFighterState _showcaseShooter = new();
        private readonly ArenaFighterState _showcaseTarget = new();

        private Node3D _combatRoot;
        private Node3D _showcaseRoot;
        private ZomberaAssetPaths _paths;
        private IGodotActorSystem _actors;
        private IGodotWorldBuilder _world;
        private WorldTerrainSampler _terrain;
        private GodotWalkableSurfaceSampler _surface;
        private ZomberaMain _host;

        private ImmediateMesh _swingRibbonMesh;
        private ImmediateMesh _trajRibbonMesh;

        private Vector3 _gripOffset = new(0.0034f, 0.047f, 0.0017f);
        private Vector3 _gripDir = new Vector3(-0.78f, 0.60f, -0.18f).Normalized();

        private bool _playerWeaponMounted;
        private int _arcCount;
        private int _arcHead;
        private float _swingClock;
        private float _vfxCooldown;
        private Vector3 _prevLiveBase;
        private Vector3 _prevLiveTip;
        private bool _hasPrevLive;
        private int _liveClipIndex;
        private string _activeLiveClipId = "UAL_Sword_Light_A";
        private float _prevSwingNormT;
        private bool _externalSwingActive;
        private SwingTraceClip _externalSwingClip;
        private float _externalSwingElapsed;
        private string _externalActorClip;
        private Vector3 _externalSwingActorPos;
        private float _externalSwingYawRad;
        private bool _externalSwingHeavy;
        private int _externalSwingSeq;

        private string _activeShowcase = "";
        private Vector3 _showcaseAnchor;
        private float _showcaseClock;
        private Node3D _showcaseMountedWeapon;
        private Node3D _showcasePolearmWeapon;
        private ArenaFighterState _livePlayerFighter;

        public bool CombatAssetsLoaded { get; private set; }
        public int LoadedWeaponGlbCount => _weaponPaths.Count;
        public string ActiveShowcaseScenario => _activeShowcase;
        public GodotSwingTraceLibrary SwingTraces => _swingTraces;
        public GodotWeaponSlashRibbon SlashRibbon => _slashRibbon;

        public void Initialize(Node3D parent, ZomberaAssetPaths paths, IGodotActorSystem actors, IGodotWorldBuilder world)
        {
            _paths = paths;
            _actors = actors;
            _world = world;
            _host = parent as ZomberaMain;
            _terrain = _host?.WorldScene?.Terrain;
            _surface = (_actors as GodotRealActorSystem)?.WalkableSurface;

            _combatRoot = new Node3D { Name = "ZomberaCombatVisualBridge" };
            parent.AddChild(_combatRoot);

            _showcaseRoot = new Node3D { Name = "CombatShowcaseRoot", Visible = false };
            _combatRoot.AddChild(_showcaseRoot);

            _livePlayerFighter = MeleeActionRules.CreateFighter(
                1, "Player", CombatFaction.Survivor, "male", CombatWeaponKind.Katana, 45f, 30f, 30f, SimVec3.Zero, 0f);

            ScanWeaponGlbs(paths?.CombatAssetsDir);
            LoadCombatAnimCatalog(paths?.CombatAssetsDir);
            _swingTraces.Configure(paths?.CombatAssetsDir);
            BuildPreallocatedRibbonMeshes();
            _slashRibbon.Initialize(_combatRoot);
            InitializeMeleeImpactJuice();
            TryMountDefaultPlayerWeapon();
            if (IsSmokeOrHeadlessMode())
            {
                GD.Print(RunSwingTraceSelfTest().FormatSmokeLine());
                GD.Print(GodotWeaponGripVerifier.FormatSmokeLine());
            }
        }

        public void Update(GameSimFrame frame, float dt)
        {
            if (_combatRoot == null || dt <= 0f) return;

            if (!_playerWeaponMounted) TryMountDefaultPlayerWeapon();
            if (_vfxCooldown > 0f) _vfxCooldown -= dt;
            StepMeleeImpactJuice(Math.Clamp(dt, 0f, 0.1f));

            if (!string.IsNullOrEmpty(_activeShowcase))
            {
                _slashRibbon.Clear();
                SyncShowcaseAnchorToFocus(frame);
                TickShowcaseScenario(dt);
                return;
            }

            TickLiveSimCombat(frame, dt);
        }

        public string NextPlayerMeleeArcClipId(int comboSeq) =>
            PlayerMeleeArcClips[Math.Abs(comboSeq) % PlayerMeleeArcClips.Length];

        public void NotifyMeleeSwingStarted(string clipId, Vector3 actorWorldPos, float actorYawRad, bool isHeavyOrFinisher,
            bool followActor = false)
        {
            var chosenId = string.IsNullOrEmpty(clipId) ? NextPlayerMeleeArcClipId(_externalSwingSeq++) : clipId;
            _externalSwingActorPos = actorWorldPos;
            _externalSwingYawRad = actorYawRad;
            _externalSwingHeavy = isHeavyOrFinisher;
            _externalSwingElapsed = 0f;
            _externalActorClip = followActor ? clipId : null;
            _swingTraces.TryGetClip(chosenId, out _externalSwingClip);
            _externalSwingActive = _externalSwingClip != null;
            _slashRibbon.Clear();
        }

        public SweptHitResult EvaluateSweptHit(
            string clipId, float prevT, float curT, Vector3 attackerWorldPos, float attackerYawRad,
            Vector3 defenderWorldPos, float defenderRadiusM = 0.45f)
        {
            return _swingTraces.EvaluateSweptHit(clipId, prevT, curT, attackerWorldPos, attackerYawRad, defenderWorldPos, defenderRadiusM);
        }

        public SwingTraceSelfTestReport RunSwingTraceSelfTest()
        {
            _swingTraces.EnsureLoaded();
            var clips = _swingTraces.ClipCount;
            var releaseOk = VerifySwingTraceReleaseWindows();
            var allocFree = _slashRibbon.VerifyAllocFree(_swingTraces, "UAL_Sword_Light_A");
            var ok = clips >= 90 && releaseOk && allocFree;
            return new SwingTraceSelfTestReport(ok, clips, releaseOk, allocFree, _swingTraces.LastParseMs);
        }

        public bool TryAttachPlayerWeapon(string weaponKey, GripStyle style)
        {
            var skel = FindFirstSkeleton(_actors?.PlayerRoot);
            if (skel == null) return false;
            _weaponPaths.TryGetValue(weaponKey, out var path);
            var attach = GodotWeaponGripModifier.AttachWeaponToSkeleton(skel, path, style, _gripOffset, _gripDir);
            _playerWeaponMounted = attach != null;
            return _playerWeaponMounted;
        }

        private void ScanWeaponGlbs(string combatDir)
        {
            _weaponPaths.Clear();
            if (string.IsNullOrEmpty(combatDir)) return;
            var weaponsDir = Path.Combine(combatDir, "weapons");
            if (!Directory.Exists(weaponsDir)) return;

            var files = Directory.GetFiles(weaponsDir, "*.glb");
            for (var i = 0; i < files.Length; i++)
                _weaponPaths[Path.GetFileNameWithoutExtension(files[i])] = files[i];

            CombatAssetsLoaded = _weaponPaths.Count > 0;
        }

        private void LoadCombatAnimCatalog(string combatDir)
        {
            if (string.IsNullOrEmpty(combatDir)) return;
            var catPath = Path.Combine(combatDir, "combat-anim-catalog.json");
            if (!File.Exists(catPath)) return;

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(catPath));
                if (!doc.RootElement.TryGetProperty("handGripRight", out var grip)) return;
                if (grip.TryGetProperty("dir", out var dArr) && dArr.GetArrayLength() >= 3)
                {
                    var d = new Vector3(dArr[0].GetSingle(), dArr[1].GetSingle(), dArr[2].GetSingle());
                    if (d.LengthSquared() > 1e-4f) _gripDir = d.Normalized();
                }
                if (grip.TryGetProperty("offset", out var oArr) && oArr.GetArrayLength() >= 3)
                {
                    _gripOffset = new Vector3(
                        oArr[0].GetSingle() * 0.0085f,
                        oArr[1].GetSingle() * 0.0084f,
                        oArr[2].GetSingle() * 0.0085f);
                }
            }
            catch { /* Keep calibrated fallback offsets when catalog JSON is absent or malformed. */ }
        }

        private void BuildPreallocatedRibbonMeshes()
        {
            // Smooth vertex-colored curved metallic-white/crimson blade slash arc (tapered alpha, zero opaque wedge).
            _swingRibbonMesh = CreateRibbonNode("CombatSwingRibbon",
                Colors.White, new Color(0.95f, 0.90f, 0.85f), 0.35f, useVertexColors: true);
            _trajRibbonMesh = CreateRibbonNode("CombatTrajectoryArc",
                new Color(0.32f, 0.84f, 0.96f, 0.55f), new Color(0.28f, 0.78f, 0.94f), 0.55f, useVertexColors: false);
        }

        private ImmediateMesh CreateRibbonNode(string name, Color albedo, Color emission, float energy, bool useVertexColors)
        {
            var mesh = new ImmediateMesh();
            var node = new MeshInstance3D
            {
                Name = name,
                Mesh = mesh,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = albedo,
                    VertexColorUseAsAlbedo = useVertexColors,
                    EmissionEnabled = !useVertexColors && energy > 0.01f,
                    Emission = emission,
                    EmissionEnergyMultiplier = energy,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
                }
            };
            _combatRoot.AddChild(node);
            return mesh;
        }

        private void TryMountDefaultPlayerWeapon()
        {
            if (_actors?.PlayerRoot == null) return;
            if (_weaponPaths.ContainsKey("katana")) TryAttachPlayerWeapon("katana", GripStyle.OneHandBlade);
            else if (_weaponPaths.ContainsKey("pistol")) TryAttachPlayerWeapon("pistol", GripStyle.Pistol);
        }

        private void TickLiveSimCombat(GameSimFrame frame, float dt)
        {
            if (_externalSwingActive)
            {
                TickExternalSwing(dt);
                return;
            }
            if (_host?.Subsystems?.GameplaySystem is GodotPlaytestController { IsDirectControlActive: true }
                || frame?.Player == null || frame.Zombies == null || frame.Zombies.Count == 0)
            {
                ResetLiveSwingState();
                return;
            }

            var p = frame.Player;
            var nearest = FindNearestZombie(frame.Zombies, p.X, p.Z, 3.2f);
            if (nearest == null)
            {
                ResetLiveSwingState();
                return;
            }

            if (!_swingTraces.TryGetClip(_activeLiveClipId, out var clip))
            {
                ResetLiveSwingState();
                return;
            }

            var masteryRate = 1.0f + 0.45f * MeleeActionRules.LateMastery01(_livePlayerFighter.SkillLevel);
            var stepT = dt * masteryRate / MathF.Max(0.28f, clip.Duration);
            _prevSwingNormT = _swingClock;
            _swingClock += stepT;
            if (_swingClock >= 1f)
            {
                _swingClock -= 1f;
                _prevSwingNormT = 0f;
                _hasPrevLive = false;
                _liveClipIndex = (_liveClipIndex + 1) % LiveMeleeClips.Length;
                _activeLiveClipId = LiveMeleeClips[_liveClipIndex];
                _slashRibbon.Clear();
                if (!_swingTraces.TryGetClip(_activeLiveClipId, out clip)) return;
            }

            var playerPos = _actors?.PlayerRoot != null ? _actors.PlayerRoot.GlobalPosition : new Vector3(p.X, p.Y, p.Z);
            var aimYaw = Mathf.Atan2(nearest.X - p.X, nearest.Z - p.Z);
            var isHeavy = _liveClipIndex == 2 || _liveClipIndex == 4;
            _slashRibbon.StepFromClip(clip, _swingClock, playerPos, aimYaw, isHeavy, dt);

            clip.SampleAt(_swingClock, out var baseL, out var tipL);
            var sinY = MathF.Sin(aimYaw);
            var cosY = MathF.Cos(aimYaw);
            var curBase = GodotSwingTraceLibrary.LocalToWorld(baseL, playerPos, sinY, cosY);
            var curTip = GodotSwingTraceLibrary.LocalToWorld(tipL, playerPos, sinY, cosY);
            EvaluateAndTriggerLiveHit(playerPos, aimYaw, nearest, curBase, curTip);

            _prevLiveBase = curBase;
            _prevLiveTip = curTip;
            _hasPrevLive = true;
        }

        private void EvaluateAndTriggerLiveHit(
            Vector3 playerPos, float aimYaw, GameSimZombieDto nearest, Vector3 curBase, Vector3 curTip)
        {
            if (_vfxCooldown > 0f) return;
            var defenderPos = new Vector3(nearest.X, playerPos.Y, nearest.Z);
            var swept = _swingTraces.EvaluateSweptHit(_activeLiveClipId, _prevSwingNormT, _swingClock, playerPos, aimYaw, defenderPos, 0.48f);
            var contact = BodyZoneContact.TestSweptWeaponAgainstDefender(
                ToSim(_prevLiveBase), ToSim(_prevLiveTip), ToSim(curBase), ToSim(curTip), _hasPrevLive,
                ToSim(defenderPos), nearest.Health <= 15f, nearest.Yaw * Mathf.RadToDeg(1f));
            if (!swept.Hit && !(swept.InReleaseWindow && contact.Hit)) return;

            _vfxCooldown = 0.28f;
            var away = new Vector3(nearest.X - playerPos.X, 0f, nearest.Z - playerPos.Z);
            var awayDir = away.LengthSquared() > 1e-4f ? away.Normalized() : Vector3.Right;
            var hitPos = swept.Hit ? swept.ImpactWorldPos : new Vector3(nearest.X, playerPos.Y + 1.18f, nearest.Z) - awayDir * 0.12f;
            var metallic = contact.Zone == BodyZone.Head || nearest.Health > 75f;
            var combo = TriggerMeleeImpactJuice(hitPos, awayDir, metallic, swept.SlashDirWorld);
            _world?.TriggerVfxEvent("blood", hitPos, combo.IsFinisher ? 0.85f : 0.55f);
        }

        private void TickExternalSwing(float dt)
        {
            _externalSwingElapsed += dt;
            var cur01 = Math.Clamp(_externalSwingElapsed / LivePlayerSwingDurationSec, 0f, 1f);
            if (_externalActorClip != null && _actors is GodotRealActorSystem player)
                cur01 = player.ActiveMeleeAttackClip == _externalActorClip ? (float)player.MeleeAttackPhase : 1f;
            var livePos = _actors?.PlayerRoot != null ? _actors.PlayerRoot.GlobalPosition : _externalSwingActorPos;
            _slashRibbon.StepFromClip(_externalSwingClip, cur01, livePos, _externalSwingYawRad, _externalSwingHeavy, dt);
            if (cur01 >= 1f)
            {
                _externalSwingActive = false;
                _externalSwingClip = null;
                _slashRibbon.Clear();
            }
        }

        private void ResetLiveSwingState()
        {
            _hasPrevLive = false;
            _prevSwingNormT = 0f;
            _slashRibbon.Clear();
            ClearSwingArcIfAny();
        }

        private bool VerifySwingTraceReleaseWindows()
        {
            var ualOk = !_swingTraces.IsInReleaseWindow("UAL_Sword_Light_A", 0.10f)
                && _swingTraces.IsInReleaseWindow("UAL_Sword_Light_A", 0.55f)
                && !_swingTraces.IsInReleaseWindow("UAL_Sword_Light_A", 0.95f);
            var ki1hOk = !_swingTraces.IsInReleaseWindow("KI_1H_Slash_R1", 0.05f)
                && _swingTraces.IsInReleaseWindow("KI_1H_Slash_R1", 0.38f)
                && !_swingTraces.IsInReleaseWindow("KI_1H_Slash_R1", 0.85f);
            var ki2hOk = !_swingTraces.IsInReleaseWindow("KI_2H_Swing_1", 0.10f)
                && _swingTraces.IsInReleaseWindow("KI_2H_Swing_1", 0.45f)
                && !_swingTraces.IsInReleaseWindow("KI_2H_Swing_1", 0.88f);
            var fallbackOk = _swingTraces.TryGetClip("combat/UAL_Sword_Heavy_A", out var heavy) && heavy.ReachM > 1.0f
                && _swingTraces.IsInReleaseWindow("UAL_Sword_Regular_A", 0.52f)
                && _swingTraces.TryGetClip("custom_axe_swing", out var axe) && axe.WeaponKind == "FireAxe2H";
            var sampleOk = _swingTraces.SampleBladeSegment("UAL_Sword_Light_A", 0.55f, out var b, out var t)
                && (t - b).Length() > 0.35f;
            return ualOk && ki1hOk && ki2hOk && fallbackOk && sampleOk;
        }

        private static bool IsSmokeOrHeadlessMode()
        {
            if (string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase)) return true;
            var args = OS.GetCmdlineUserArgs();
            for (var i = 0; i < args.Length; i++)
                if (string.Equals(args[i], "--smoke-test", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static GameSimZombieDto FindNearestZombie(IReadOnlyList<GameSimZombieDto> zombies, float px, float pz, float maxDist)
        {
            GameSimZombieDto best = null;
            var bestSq = maxDist * maxDist;
            for (var i = 0; i < zombies.Count; i++)
            {
                var z = zombies[i];
                var dx = z.X - px;
                var dz = z.Z - pz;
                var dSq = dx * dx + dz * dz;
                if (dSq < bestSq) { bestSq = dSq; best = z; }
            }
            return best;
        }

        private void ClearSwingArcIfAny()
        {
            if (_arcCount == 0) return;
            _arcCount = 0;
            _swingRibbonMesh.ClearSurfaces();
        }

        private void PushArcSample(Vector3 basePt, Vector3 tipPt)
        {
            _arcBases[_arcHead] = basePt;
            _arcTips[_arcHead] = tipPt;
            _arcHead = (_arcHead + 1) % MaxArcSamples;
            if (_arcCount < MaxArcSamples) _arcCount++;
        }

        private void RebuildSwingRibbon()
        {
            _swingRibbonMesh.ClearSurfaces();
            if (_arcCount < 2) return;

            _swingRibbonMesh.SurfaceBegin(Mesh.PrimitiveType.TriangleStrip);
            var start = (_arcHead - _arcCount + MaxArcSamples) % MaxArcSamples;
            for (var i = 0; i < _arcCount; i++)
            {
                var u = i / MathF.Max(1f, _arcCount - 1);
                var idx = (start + i) % MaxArcSamples;
                var tip = _arcTips[idx];
                var inner = tip.Lerp(_arcBases[idx], 0.10f);
                _swingRibbonMesh.SurfaceSetColor(new Color(0.92f, 0.95f, 1.0f, 0.04f * u));
                _swingRibbonMesh.SurfaceAddVertex(inner);
                _swingRibbonMesh.SurfaceSetColor(new Color(0.96f, 0.98f, 1.0f, 0.48f * u));
                _swingRibbonMesh.SurfaceAddVertex(tip);
            }
            _swingRibbonMesh.SurfaceEnd();
        }

        private void DrawBallisticTrajectory(Vector3 origin, Vector3 vel, float durationSec, bool gravity)
        {
            _trajRibbonMesh.ClearSurfaces();
            var g = gravity ? 9.81f : 0f;
            var dur = Mathf.Clamp(durationSec, 0.12f, 1.5f);
            for (var i = 0; i <= MaxTrailSegments; i++)
            {
                var t = dur * (i / (float)MaxTrailSegments);
                _trajPts[i] = origin + new Vector3(vel.X * t, vel.Y * t - 0.5f * g * t * t, vel.Z * t);
            }

            _trajRibbonMesh.SurfaceBegin(Mesh.PrimitiveType.TriangleStrip);
            var halfW = new Vector3(0.03f, 0.03f, 0f);
            for (var i = 0; i <= MaxTrailSegments; i++)
            {
                _trajRibbonMesh.SurfaceAddVertex(_trajPts[i] - halfW);
                _trajRibbonMesh.SurfaceAddVertex(_trajPts[i] + halfW);
            }
            _trajRibbonMesh.SurfaceEnd();
        }

        private static Skeleton3D FindFirstSkeleton(Node root)
        {
            if (root == null) return null;
            if (root is Skeleton3D s) return s;
            for (var i = 0; i < root.GetChildCount(); i++)
            {
                var found = FindFirstSkeleton(root.GetChild(i));
                if (found != null) return found;
            }
            return null;
        }

        private static void ClearChildren(Node node)
        {
            for (var i = node.GetChildCount() - 1; i >= 0; i--)
            {
                var ch = node.GetChild(i);
                node.RemoveChild(ch);
                ch.QueueFree();
            }
        }

        private static SimVec3 ToSim(Vector3 v) => new(v.X, v.Y, v.Z);
        private static Vector3 FromSim(SimVec3 v) => new(v.x, v.y, v.z);
    }
}
