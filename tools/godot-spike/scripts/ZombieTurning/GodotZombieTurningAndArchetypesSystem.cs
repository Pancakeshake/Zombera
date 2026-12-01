// GodotZombieTurningAndArchetypesSystem.cs — G50/A11 8-district owned Modular-Rig zombie
// wardrobe selector + Tier-1 Zombera.AI.Turning lifecycle + animated Turning corpse reanimation.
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

    public sealed class GodotZombieTurningAndArchetypesSystem : IDisposable
    {
        private readonly TurnScheduler _scheduler = new();
        private readonly List<PendingTurn> _dueBuffer = new();
        private readonly List<string> _garmentIds = new();
        private readonly GodotTurningCorpseAnimator _corpseAnimator = new();
        private DistrictZombieArchetype[] _presets = Array.Empty<DistrictZombieArchetype>();

        public string ModelsRoot { get; private set; } = "";
        public bool HasBaseMale { get; private set; }
        public bool HasBaseFemale { get; private set; }
        public int ModularBases => (HasBaseMale ? 1 : 0) + (HasBaseFemale ? 1 : 0);
        public int ModularGarmentCount => _garmentIds.Count;
        public IReadOnlyList<DistrictZombieArchetype> Presets => _presets;
        public GodotTurningCorpseAnimator CorpseAnimator => _corpseAnimator;

        public void Initialize(ZomberaAssetPaths paths)
        {
            ModelsRoot = ResolveModelsRoot(paths);
            DiscoverManifest(ModelsRoot);
            _presets = GodotZombieTurningModels.BuildDistrictPresets(_garmentIds);
        }

        public void Initialize(Node3D host, ZomberaAssetPaths paths, LoadedWorldSimScene scene)
        {
            Initialize(paths);
            _corpseAnimator.AttachRenderer(host, (x, z) => scene?.Terrain != null ? scene.Terrain.Sample(x, z) : 0f);
        }

        public void Tick(float dt) => _corpseAnimator.Step(dt);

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

        public DistrictZombieArchetype PickModularArchetypeForDistrict(string buildingUse, uint seed)
        {
            var checkpoint = GodotZombieTurningModels.IsCheckpointUse(buildingUse);
            var eligible = _presets.Where(p =>
                (checkpoint || !IsCheckpointPreset(p)) && UseMatches(p, buildingUse)).ToArray();
            if (eligible.Length == 0)
                eligible = _presets.Where(p => !IsCheckpointPreset(p)).ToArray();
            return eligible.Length == 0 ? null : eligible[(int)(seed % (uint)eligible.Length)];
        }

        public ResolvedZombieWardrobe ResolveWardrobe(string buildingUse, uint seed)
        {
            var arch = PickModularArchetypeForDistrict(buildingUse, seed) ?? _presets[0];
            return GodotZombieTurningModels.ResolveWardrobeForSeed(arch, _garmentIds, seed);
        }

        private static bool IsCheckpointPreset(DistrictZombieArchetype p) =>
            p.District == ZombieDistrictKind.Military || p.DistrictUses.All(GodotZombieTurningModels.IsCheckpointUse);

        private static bool UseMatches(DistrictZombieArchetype p, string buildingUse)
        {
            if (string.IsNullOrEmpty(buildingUse)) return false;
            return p.DistrictUses.Any(u =>
                buildingUse.Contains(u, StringComparison.OrdinalIgnoreCase) ||
                u.Contains(buildingUse, StringComparison.OrdinalIgnoreCase));
        }

        public static float EffectiveDamage(DistrictZombieArchetype a, float damage, bool headshot) =>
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

            // Advance into Twitching phase (~70% of turn delay)
            _corpseAnimator.Step(delay * 0.70f);
            var sawTwitch = _corpseAnimator.TryGetSnapshot(unitId, out var s1)
                && s1.Phase == TurningPhase.Twitching && s1.TwitchAmplitude > 0.25f && !s1.GroanTriggered;

            // Advance into Rising phase (~90% + 0.55s) -> groan fires & necrotic skin shift completes
            string groanedKey = "";
            void OnGroan(string id, Vector3 _, string key) { if (id == unitId) groanedKey = key; }
            _corpseAnimator.OnCorpseGroanTriggered += OnGroan;
            _corpseAnimator.Step(delay * 0.22f + 0.55f);
            var sawRising = _corpseAnimator.TryGetSnapshot(unitId, out var s2)
                && s2.Phase == TurningPhase.Rising && s2.RiseProgress01 > 0.15f && s2.RiseProgress01 < 0.95f
                && s2.InfectedProgress >= 0.85f && s2.GroanTriggered;

            // Finish rise transition -> handoff to newly risen zombie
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
            _garmentIds.Clear();
            _presets = Array.Empty<DistrictZombieArchetype>();
        }
    }
}
