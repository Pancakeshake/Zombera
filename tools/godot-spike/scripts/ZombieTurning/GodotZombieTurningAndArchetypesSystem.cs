// GodotZombieTurningAndArchetypesSystem.cs — G50/L13 8-district + 8-role owned Modular-Rig
// zombie archetype catalog + Tier-1 Zombera.AI.Turning lifecycle + live civilian turning tracker
// (Healthy -> Bitten -> Feverish -> Collapse -> Reanimate) + animated corpse reanimation.
// Strictly uses owned Base_Male/Base_Female + ModularCharacters/Garments/* — NEVER Retopo/ FBXs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Zombera.AI.Turning;
using Zombera.Characters;
using Zombera.Sim;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike.ZombieTurning
{
    public readonly record struct ZombieTurningSelfTestResult(
        bool Pass, int ModularBases, int ModularGarments, int DistrictPresets,
        bool TurningReanimOk, bool ArmorBypassOk, bool AnimatedTurnOk = true, bool GroanTriggeredOk = true)
    {
        public string FormatSmokeLine() =>
            $"[ZombieTurning] SelfTest={(Pass ? "PASS" : "FAIL")} ModularBases={ModularBases} " +
            $"ModularGarments={ModularGarments} DistrictPresets={DistrictPresets} " +
            $"TurningReanimOk={TurningReanimOk} ArmorBypassOk={ArmorBypassOk} " +
            $"AnimatedTurnOk={AnimatedTurnOk} GroanTriggeredOk={GroanTriggeredOk}";
    }

    public readonly record struct GoreTurningSelfTestResult(
        bool Ok, int Archetypes, bool FiveZoneSeverOk, bool TurningStagesOk,
        bool GroanOk = true, bool HeadshotAbortOk = true)
    {
        public string FormatSmokeLine() =>
            $"[GoreTurning] SelfTest={(Ok ? "PASS" : "FAIL")} Archetypes={Archetypes} " +
            $"FiveZoneSeverOk={FiveZoneSeverOk} TurningStagesOk={TurningStagesOk}";
    }

    public sealed class GodotZombieTurningAndArchetypesSystem : IDisposable
    {
        private readonly TurnScheduler _scheduler = new();
        private readonly List<PendingTurn> _dueBuffer = new();
        private readonly List<string> _garmentIds = new();
        private readonly GodotTurningCorpseAnimator _corpseAnimator = new();
        private readonly GodotLiveTurningTracker _liveTurning = new();
        private DistrictZombieArchetype[] _presets = Array.Empty<DistrictZombieArchetype>();
        private ZombieArchetypePreset[] _archetypeCatalog = Array.Empty<ZombieArchetypePreset>();

        public string ModelsRoot { get; private set; } = "";
        public bool HasBaseMale { get; private set; }
        public bool HasBaseFemale { get; private set; }
        public int ModularBases => (HasBaseMale ? 1 : 0) + (HasBaseFemale ? 1 : 0);
        public int ModularGarmentCount => _garmentIds.Count;
        public IReadOnlyList<DistrictZombieArchetype> Presets => _presets;
        public IReadOnlyList<ZombieArchetypePreset> ArchetypeCatalog => _archetypeCatalog;
        public GodotTurningCorpseAnimator CorpseAnimator => _corpseAnimator;
        public GodotLiveTurningTracker LiveTurning => _liveTurning;

        public void Initialize(ZomberaAssetPaths paths)
        {
            ModelsRoot = ResolveModelsRoot(paths);
            DiscoverManifest(ModelsRoot);
            _presets = GodotZombieTurningModels.BuildDistrictPresets(_garmentIds);
            _archetypeCatalog = GodotZombieArchetypeCatalog.BuildArchetypeCatalog(_garmentIds);
        }

        public void Initialize(Node3D host, ZomberaAssetPaths paths, LoadedWorldSimScene scene)
        {
            Initialize(paths);
            _corpseAnimator.AttachRenderer(host, (x, z) => scene?.Terrain != null ? scene.Terrain.Sample(x, z) : 0f);
        }

        public void Tick(float dt) => Tick(dt, goreSystem: null);

        public void Tick(float dt, GodotGoreAndRagdollSystem goreSystem)
        {
            _corpseAnimator.Step(dt);
            _liveTurning.Step(dt, goreSystem);
        }

        private static string ResolveModelsRoot(ZomberaAssetPaths paths)
        {
            var candidates = new[]
            {
                paths != null ? Path.Combine(paths.RepoRoot ?? "", "Assets", "02_Shared", "Models", "ModularCharacters") : null,
                @"A:\Zombera\Assets\02_Shared\Models\ModularCharacters",
            };
            return candidates.FirstOrDefault(c => !string.IsNullOrEmpty(c) && Directory.Exists(c)) ?? "";
        }

        private void DiscoverManifest(string modelsRoot)
        {
            _garmentIds.Clear();
            HasBaseMale = HasBaseFemale = false;
            if (string.IsNullOrEmpty(modelsRoot) || !Directory.Exists(modelsRoot)) return;

            HasBaseMale = File.Exists(Path.Combine(modelsRoot, GodotZombieTurningModels.BaseMale + ".fbx"));
            HasBaseFemale = File.Exists(Path.Combine(modelsRoot, GodotZombieTurningModels.BaseFemale + ".fbx"));

            var garmentsDir = Path.Combine(modelsRoot, "Garments");
            if (!Directory.Exists(garmentsDir)) return;
            foreach (var fbx in Directory.EnumerateFiles(garmentsDir, "*.fbx"))
                _garmentIds.Add(Path.GetFileNameWithoutExtension(fbx));
            _garmentIds.Sort(StringComparer.OrdinalIgnoreCase);
        }

        public DistrictZombieArchetype PickArchetypeByDistrict(ZombieDistrictKind district) =>
            _presets.FirstOrDefault(p => p.District == district);

        public ZombieArchetypePreset PickArchetypeByRole(ZombieArchetypeRole role) =>
            _archetypeCatalog.FirstOrDefault(p => p.Role == role);

        public DistrictZombieArchetype PickModularArchetypeForDistrict(string buildingUse, uint seed)
        {
            var checkpoint = GodotZombieTurningModels.IsCheckpointUse(buildingUse);
            var eligible = _presets.Where(p =>
                (checkpoint || !IsCheckpointPreset(p)) && UseMatches(p, buildingUse)).ToArray();
            if (eligible.Length == 0)
                eligible = _presets.Where(p => !IsCheckpointPreset(p)).ToArray();
            return eligible.Length == 0 ? null : eligible[(int)(seed % (uint)eligible.Length)];
        }

        public ZombieArchetypePreset PickArchetypePresetForDistrict(string buildingUse, uint seed)
        {
            var checkpoint = GodotZombieTurningModels.IsCheckpointUse(buildingUse);
            var eligible = _archetypeCatalog.Where(p =>
                (checkpoint || p.Role != ZombieArchetypeRole.Police) && RoleUseMatches(p, buildingUse)).ToArray();
            if (eligible.Length == 0)
                eligible = _archetypeCatalog.Where(p => p.Role != ZombieArchetypeRole.Police).ToArray();
            return eligible.Length == 0 ? null : eligible[(int)(seed % (uint)eligible.Length)];
        }

        public ResolvedZombieWardrobe ResolveWardrobe(string buildingUse, uint seed)
        {
            var arch = PickModularArchetypeForDistrict(buildingUse, seed) ?? _presets[0];
            return GodotZombieTurningModels.ResolveWardrobeForSeed(arch, _garmentIds, seed);
        }

        public ResolvedZombieWardrobe ResolveArchetypeWardrobe(ZombieArchetypeRole role, uint seed)
        {
            var preset = PickArchetypeByRole(role) ?? _archetypeCatalog[0];
            return GodotZombieArchetypeCatalog.ResolveWardrobeForRole(preset, _garmentIds, seed);
        }

        private static bool IsCheckpointPreset(DistrictZombieArchetype p) =>
            p.District == ZombieDistrictKind.Military || p.DistrictUses.All(GodotZombieTurningModels.IsCheckpointUse);

        private static bool UseMatches(DistrictZombieArchetype p, string buildingUse) =>
            !string.IsNullOrEmpty(buildingUse) && p.DistrictUses.Any(u =>
                buildingUse.Contains(u, StringComparison.OrdinalIgnoreCase) ||
                u.Contains(buildingUse, StringComparison.OrdinalIgnoreCase));

        private static bool RoleUseMatches(ZombieArchetypePreset p, string buildingUse) =>
            !string.IsNullOrEmpty(buildingUse) && p.DistrictUses.Any(u =>
                buildingUse.Contains(u, StringComparison.OrdinalIgnoreCase) ||
                u.Contains(buildingUse, StringComparison.OrdinalIgnoreCase));

        public static float EffectiveDamage(DistrictZombieArchetype a, float damage, bool headshot) =>
            headshot && a.HeadshotBypassesArmor ? damage : damage * (1f - a.ArmorMitigation);

        public static float EffectiveDamage(ZombieArchetypePreset a, float damage, bool headshot) =>
            headshot && a.HeadshotBypassesArmor ? damage : damage * (1f - a.ArmorMitigation);

        public double ScheduleTurn(string unitId, int personId, RigGender gender, string hair,
            string[] garments, SimVec3 position, float yaw, double now, int sessionSeed,
            out ReanimationRecord corpse)
        {
            corpse = new ReanimationRecord(unitId, gender, hair, garments ?? Array.Empty<string>(), personId);
            var due = now + TurnRules.DelaySeconds(unitId, sessionSeed, 8f, 20f);
            _scheduler.Schedule(new PendingTurn(unitId, due, position, yaw, BodyHint(gender)));
            _corpseAnimator.BeginCorpse(corpse, position, yaw, now, due);
            return due;
        }

        public List<ReanimationRecord> CollectReanimated(double now, IReadOnlyDictionary<string, ReanimationRecord> corpses)
        {
            _dueBuffer.Clear();
            _scheduler.CollectDue(now, _dueBuffer);
            var risen = new List<ReanimationRecord>(_dueBuffer.Count);
            foreach (var turn in _dueBuffer)
                if (corpses.TryGetValue(turn.UnitId, out var c))
                    risen.Add(c);
            return risen;
        }

        private static string BodyHint(RigGender g) => g == RigGender.Female ? "female" : "male";

        public ZombieTurningSelfTestResult RunHeadlessSelfTest()
        {
            var manifestOk = ModularBases == 2 && ModularGarmentCount >= 80 &&
                ModelsRoot.IndexOf("ModularCharacters", StringComparison.OrdinalIgnoreCase) >= 0 &&
                ModelsRoot.IndexOf("Retopo", StringComparison.OrdinalIgnoreCase) < 0 &&
                _presets.Length == 8;

            var districtOk = CheckAllEightDistrictWardrobes();
            var armorOk = CheckArmorBypass();
            var (turningOk, animatedOk, groanOk) = CheckTurningAndAnimatedReanimation();
            _corpseAnimator.Clear();

            var pass = manifestOk && districtOk && armorOk && turningOk && animatedOk && groanOk;
            return new ZombieTurningSelfTestResult(
                pass, ModularBases, ModularGarmentCount, _presets.Length, turningOk, armorOk, animatedOk, groanOk);
        }

        public GoreTurningSelfTestResult RunGoreTurningSelfTest(GodotGoreAndRagdollSystem goreSystem)
        {
            var archetypesOk = GodotZombieArchetypeCatalog.ValidateCatalogDistinctness(_archetypeCatalog, _garmentIds);
            var fiveZoneSeverOk = CheckFiveZoneGoreAndSacredHead(goreSystem);
            var (turningStagesOk, groanOk, headshotAbortOk) = CheckLiveTurningStages(goreSystem);

            _liveTurning.Clear();
            goreSystem?.ClearAll();

            var ok = archetypesOk && fiveZoneSeverOk && turningStagesOk && groanOk && headshotAbortOk;
            return new GoreTurningSelfTestResult(
                ok, _archetypeCatalog.Length, fiveZoneSeverOk, turningStagesOk, groanOk, headshotAbortOk);
        }

        private static bool CheckFiveZoneGoreAndSacredHead(GodotGoreAndRagdollSystem gore)
        {
            if (gore == null) return false;
            gore.ClearAll();
            if (!gore.ValidateShaderContract()) return false;

            const int actorId = 9513;
            var pos = new Vector3(4f, 1.35f, -2f);
            gore.ApplyHitGore(actorId, pos, Vector3.Right, 65f, GoreZone.LeftArm, heavyOrExplosive: true, lethal: false);
            gore.ApplyHitGore(actorId, pos, Vector3.Left, 65f, GoreZone.RightArm, heavyOrExplosive: true, lethal: false);
            gore.ApplyHitGore(actorId, pos, Vector3.Forward, 70f, GoreZone.LeftLeg, heavyOrExplosive: true, lethal: false);
            gore.ApplyHitGore(actorId, pos, Vector3.Back, 70f, GoreZone.RightLeg, heavyOrExplosive: true, lethal: false);

            var mid = gore.GetOrCreateActorState(actorId);
            var headStillSacred = !mid.IsZoneSevered(GoreZone.Head) && mid.SeveredCount == 4;
            var headHit = gore.ApplyHitGore(actorId, pos, Vector3.Up, 120f, GoreZone.Head, heavyOrExplosive: true, lethal: true);
            var allFiveOk = mid.SeveredZones == GoreZone.All && mid.SeveredCount == GodotGoreAndRagdollSystem.GoreZoneCount
                && headHit.SeveredNow == GoreZone.Head && gore.ActiveStumpCount >= GodotGoreAndRagdollSystem.GoreZoneCount;
            return headStillSacred && allFiveOk;
        }

        private (bool StagesOk, bool GroanOk, bool HeadshotAbortOk) CheckLiveTurningStages(GodotGoreAndRagdollSystem gore)
        {
            _liveTurning.Clear();
            var civ = PickArchetypeByRole(ZombieArchetypeRole.Civilian);
            var garments = civ?.ResolvedGarments ?? Array.Empty<string>();
            var timing = new LiveTurningTiming(2.0f, 3.0f, 1.5f, 1.0f);
            const string unitId = "civ_live_13";
            const int personId = 1301;

            string groanKey = "";
            void CaptureGroan(string id, Vector3 _, string key) { if (id == unitId) groanKey = key; }
            _liveTurning.OnLiveTurningGroan += CaptureGroan;

            _liveTurning.RegisterHealthy(unitId, personId, RigGender.Male, "Hair_Short_M", garments, new SimVec3(2f, 0f, 2f), 0f, timing);
            var s0Ok = _liveTurning.TryGetSnapshot(unitId, out var s0)
                && s0.Stage == LiveTurningStage.Healthy && s0.InfectedProgress == 0f && s0.BloodAmount == 0f;

            var bitOk = _liveTurning.InflictBite(unitId, severity: 0.7f);
            _liveTurning.Step(1.0f, gore);
            var s1Ok = _liveTurning.TryGetSnapshot(unitId, out var s1)
                && s1.Stage == LiveTurningStage.Bitten && s1.InfectedProgress > 0.10f && s1.BloodAmount > 0.15f;

            _liveTurning.Step(2.5f, gore);
            var s2Ok = _liveTurning.TryGetSnapshot(unitId, out var s2)
                && s2.Stage == LiveTurningStage.Feverish && s2.InfectedProgress > s1.InfectedProgress && s2.BloodAmount > s1.BloodAmount;

            _liveTurning.Step(2.2f, gore);
            var s3Ok = _liveTurning.TryGetSnapshot(unitId, out var s3)
                && s3.Stage == LiveTurningStage.Collapse && s3.InfectedProgress > s2.InfectedProgress
                && s3.BloodAmount > s2.BloodAmount && s3.TorsoPitchRad > s2.TorsoPitchRad;

            var risen = new List<ReanimationRecord>(2);
            _liveTurning.Step(1.2f, gore, risen);
            var s4Ok = _liveTurning.TryGetSnapshot(unitId, out var s4)
                && s4.Stage == LiveTurningStage.Reanimate && s4.InfectedProgress >= 0.90f && s4.GroanTriggered;

            _liveTurning.Step(1.2f, gore, risen);
            _liveTurning.OnLiveTurningGroan -= CaptureGroan;
            var doneOk = _liveTurning.TryGetSnapshot(unitId, out var sDone) && sDone.Completed && risen.Count == 1;
            var goreSyncOk = gore == null || gore.GetOrCreateActorState(personId).InfectedProgress >= 0.99f;

            // Headshot-destroyed civilian must abort turning cleanly via TurnRules.CanTurn.
            const string abortedId = "civ_headshot_13";
            _liveTurning.RegisterHealthy(abortedId, 1302, RigGender.Female, "Hair_Long_F", garments, new SimVec3(4f, 0f, 1f), 0f, timing);
            _liveTurning.InflictBite(abortedId);
            _liveTurning.Step(1.0f, gore);
            _liveTurning.NotifyHeadDestroyed(abortedId);
            var abortRisen = new List<ReanimationRecord>(1);
            _liveTurning.Step(10.0f, gore, abortRisen);
            var headshotAbortOk = _liveTurning.TryGetSnapshot(abortedId, out var sAb)
                && sAb.AbortedByHeadshot && !sAb.Completed && abortRisen.Count == 0;

            var stagesOk = s0Ok && bitOk && s1Ok && s2Ok && s3Ok && s4Ok && doneOk && goreSyncOk;
            return (stagesOk, groanKey == GodotZombieTurningModels.RiseAudioKey, headshotAbortOk);
        }

        private bool CheckAllEightDistrictWardrobes()
        {
            var distinctSets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var d = 0; d < 8; d++)
            {
                var kind = (ZombieDistrictKind)d;
                var arch = PickArchetypeByDistrict(kind);
                if (arch == null || arch.ResolvedGarments.Length < 4) return false;
                if (arch.ResolvedGarments.Any(g => g.Contains("Retopo", StringComparison.OrdinalIgnoreCase))) return false;
                if (GodotZombieTurningModels.IsCivilianDistrict(kind) &&
                    GodotZombieTurningModels.HasForbiddenCivilianGarment(arch.ResolvedGarments)) return false;

                var w0 = GodotZombieTurningModels.ResolveWardrobeForSeed(arch, _garmentIds, (uint)(100 + d));
                var w1 = GodotZombieTurningModels.ResolveWardrobeForSeed(arch, _garmentIds, (uint)(200 + d));
                if (w0.Garments.Length < 4 || MathF.Abs(w0.BloodAmount - w1.BloodAmount) < 1e-4f) return false;
                distinctSets.Add(string.Join("|", arch.ResolvedGarments));
            }
            if (distinctSets.Count < 8) return false;

            var mil = PickModularArchetypeForDistrict("military_checkpoint", 2u);
            if (mil == null || mil.District != ZombieDistrictKind.Military) return false;
            for (uint s = 0; s < 16; s++)
                if (IsCheckpointPreset(PickModularArchetypeForDistrict("suburb_residential", s))) return false;
            return true;
        }

        private bool CheckArmorBypass()
        {
            var armored = PickArchetypeByDistrict(ZombieDistrictKind.Military);
            if (armored == null || armored.ArmorMitigation < 0.4f) return false;
            var body = EffectiveDamage(armored, 100f, headshot: false);
            var head = EffectiveDamage(armored, 100f, headshot: true);
            return body < 100f && head > body && Math.Abs(head - 100f) < 0.001f;
        }

        private (bool TurningOk, bool AnimatedOk, bool GroanOk) CheckTurningAndAnimatedReanimation()
        {
            if (!TurnRules.RoleTurns(UnitRole.Survivor, turnPlayer: false)) return (false, false, false);
            if (TurnRules.RoleTurns(UnitRole.Zombie, turnPlayer: false)) return (false, false, false);
            if (!TurnRules.CanTurn(headDestroyed: false, alreadyTurned: false)) return (false, false, false);
            if (TurnRules.CanTurn(headDestroyed: true, alreadyTurned: false)) return (false, false, false);

            var hospGarments = PickArchetypeByDistrict(ZombieDistrictKind.Hospital).ResolvedGarments;
            const string unitId = "surv_42";
            const double now = 100.0;
            var due = ScheduleTurn(unitId, 42, RigGender.Female, "Hair_LongScrunchi_F",
                hospGarments, new SimVec3(5f, 0f, -3f), 1.57f, now, 777, out var corpse);
            if (due <= now) return (false, false, false);

            var delay = (float)(due - now);
            var sawDormant = _corpseAnimator.TryGetSnapshot(unitId, out var s0) && s0.Phase == TurningPhase.Dormant;

            _corpseAnimator.Step(delay * 0.70f);
            var sawTwitch = _corpseAnimator.TryGetSnapshot(unitId, out var s1)
                && s1.Phase == TurningPhase.Twitching && s1.TwitchAmplitude > 0.25f && !s1.GroanTriggered;

            string groanedKey = "";
            void OnGroan(string id, Vector3 _, string key) { if (id == unitId) groanedKey = key; }
            _corpseAnimator.OnCorpseGroanTriggered += OnGroan;
            _corpseAnimator.Step(delay * 0.22f + 0.55f);
            var sawRising = _corpseAnimator.TryGetSnapshot(unitId, out var s2)
                && s2.Phase == TurningPhase.Rising && s2.RiseProgress01 > 0.15f && s2.RiseProgress01 < 0.95f
                && s2.InfectedProgress >= 0.85f && s2.GroanTriggered;

            var newlyRisen = new List<ReanimationRecord>(2);
            _corpseAnimator.Step(GodotTurningCorpseAnimator.RiseDurationSec + 0.25f, newlyRisen);
            _corpseAnimator.OnCorpseGroanTriggered -= OnGroan;

            var corpses = new Dictionary<string, ReanimationRecord> { [unitId] = corpse };
            var earlyZero = CollectReanimated(now, corpses).Count == 0;
            var dueList = CollectReanimated(due + 0.5, corpses);
            var schedOk = earlyZero && dueList.Count == 1 && newlyRisen.Count == 1
                && dueList[0].UnitId == unitId && dueList[0].Gender == RigGender.Female
                && dueList[0].Hair == "Hair_LongScrunchi_F" && dueList[0].PersonId == 42
                && dueList[0].Garments.SequenceEqual(hospGarments);

            var animatedOk = sawDormant && sawTwitch && sawRising && newlyRisen.Count == 1;
            var groanOk = groanedKey == GodotZombieTurningModels.RiseAudioKey;
            return (schedOk, animatedOk, groanOk);
        }

        public void Dispose()
        {
            _corpseAnimator.Dispose();
            _liveTurning.Clear();
            _garmentIds.Clear();
            _presets = Array.Empty<DistrictZombieArchetype>();
            _archetypeCatalog = Array.Empty<ZombieArchetypePreset>();
        }
    }
}
