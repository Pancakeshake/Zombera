// GodotZombieTurningAndArchetypesSystem.cs — G50 district-aware owned Modular-Rig zombie archetype
// selector + Tier-1 Zombera.AI.Turning lifecycle (bite -> fever/incubation -> death -> corpse reanimation).
// Pure logic + disk manifest verification (zero Godot, zero GPU). Never touches legacy Retopo/ FBXs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Zombera.AI.Turning;
using Zombera.Characters;
using Zombera.Sim;

namespace Zombera.GodotSpike.ZombieTurning
{
    public readonly record struct ZombieTurningSelfTestResult(
        bool Pass, int ModularBases, int ModularGarments, int DistrictPresets,
        bool TurningReanimOk, bool ArmorBypassOk)
    {
        public string FormatSmokeLine() =>
            $"[ZombieTurning] SelfTest={(Pass ? "PASS" : "FAIL")} ModularBases={ModularBases} " +
            $"ModularGarments={ModularGarments} DistrictPresets={DistrictPresets} " +
            $"TurningReanimOk={TurningReanimOk} ArmorBypassOk={ArmorBypassOk}";
    }

    public sealed class GodotZombieTurningAndArchetypesSystem : IDisposable
    {
        private readonly TurnScheduler _scheduler = new();
        private readonly List<PendingTurn> _dueBuffer = new();
        private DistrictZombieArchetype[] _presets = Array.Empty<DistrictZombieArchetype>();
        private readonly List<string> _garmentIds = new();

        public string ModelsRoot { get; private set; } = "";
        public bool HasBaseMale { get; private set; }
        public bool HasBaseFemale { get; private set; }
        public int ModularBases => (HasBaseMale ? 1 : 0) + (HasBaseFemale ? 1 : 0);
        public int ModularGarmentCount => _garmentIds.Count;
        public IReadOnlyList<DistrictZombieArchetype> Presets => _presets;

        // Resolve the owned ModularCharacters manifest off the full Unity repo root (works from
        // thin worktrees after the G47 repo-root fix), build district presets, then self-verify.
        public void Initialize(ZomberaAssetPaths paths)
        {
            ModelsRoot = ResolveModelsRoot(paths);
            DiscoverManifest(ModelsRoot);
            _presets = GodotZombieTurningModels.BuildDistrictPresets(_garmentIds);
        }

        private static string ResolveModelsRoot(ZomberaAssetPaths paths)
        {
            // shortcut: A:\Zombera hard fallback, upgrade when the repo moves off A:.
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

        // District-aware archetype pick. Rare security/police presets are eligible ONLY near
        // police/military/checkpoint uses; everywhere else civilians/workers spawn.
        public DistrictZombieArchetype PickModularArchetypeForDistrict(string buildingUse, uint seed)
        {
            bool checkpoint = GodotZombieTurningModels.IsCheckpointUse(buildingUse);
            var eligible = _presets.Where(p =>
                (checkpoint || !IsCheckpointPreset(p)) && UseMatches(p, buildingUse)).ToArray();
            if (eligible.Length == 0)
                eligible = _presets.Where(p => !IsCheckpointPreset(p)).ToArray();
            if (eligible.Length == 0) return null;
            return eligible[(int)(seed % (uint)eligible.Length)];
        }

        private static bool IsCheckpointPreset(DistrictZombieArchetype p) =>
            p.DistrictUses.All(GodotZombieTurningModels.IsCheckpointUse);

        private static bool UseMatches(DistrictZombieArchetype p, string buildingUse)
        {
            if (string.IsNullOrEmpty(buildingUse)) return false;
            return p.DistrictUses.Any(u =>
                buildingUse.Contains(u, StringComparison.OrdinalIgnoreCase) ||
                u.Contains(buildingUse, StringComparison.OrdinalIgnoreCase));
        }

        // Armored vest mitigates body hits; a headshot bypasses the vest entirely.
        public static float EffectiveDamage(DistrictZombieArchetype a, float damage, bool headshot) =>
            headshot && a.HeadshotBypassesArmor ? damage : damage * (1f - a.ArmorMitigation);

        // Schedule a bitten survivor's death-to-turn. Returns the due time (sim seconds).
        public double ScheduleTurn(string unitId, int personId, RigGender gender, string hair,
            string[] garments, SimVec3 position, float yaw, double now, int sessionSeed,
            out ReanimationRecord corpse)
        {
            corpse = new ReanimationRecord(unitId, gender, hair, garments ?? Array.Empty<string>(), personId);
            double due = now + TurnRules.DelaySeconds(unitId, sessionSeed, 8f, 20f);
            _scheduler.Schedule(new PendingTurn(unitId, due, position, yaw, BodyHint(gender)));
            return due;
        }

        // Reanimate every corpse whose timer elapsed, inheriting the deceased survivor's exact
        // gender/hair/garment appearance onto a freshly turned Modular-Rig zombie (Zombie.Rise).
        public List<ReanimationRecord> CollectReanimated(double now, IReadOnlyDictionary<string, ReanimationRecord> corpses)
        {
            _dueBuffer.Clear();
            _scheduler.CollectDue(now, _dueBuffer);
            var risen = new List<ReanimationRecord>(_dueBuffer.Count);
            foreach (var turn in _dueBuffer)
                if (corpses.TryGetValue(turn.UnitId, out var c))
                    risen.Add(c); // same gender/hair/garments -> identical UMA appearance
            return risen;
        }

        private static string BodyHint(RigGender g) => g == RigGender.Female ? "female" : "male";

        public ZombieTurningSelfTestResult RunHeadlessSelfTest()
        {
            bool manifestOk = ModularBases == 2 && ModularGarmentCount >= 80 &&
                ModelsRoot.IndexOf("ModularCharacters", StringComparison.OrdinalIgnoreCase) >= 0 &&
                ModelsRoot.IndexOf("Retopo", StringComparison.OrdinalIgnoreCase) < 0 &&
                _presets.Length == 8;

            bool districtOk = CheckDistrictSelection();
            bool armorOk = CheckArmorBypass();
            bool turningOk = CheckTurningLifecycle();

            bool pass = manifestOk && districtOk && armorOk && turningOk;
            return new ZombieTurningSelfTestResult(
                pass, ModularBases, ModularGarmentCount, _presets.Length, turningOk, armorOk);
        }

        private bool CheckDistrictSelection()
        {
            var civ = PickModularArchetypeForDistrict("residential", 1u);
            if (civ == null || IsCheckpointPreset(civ)) return false;
            // Civilians carry zero tactical/backpack garments.
            if (civ.ResolvedGarments.Any(g =>
                    g.Contains("Backpack", StringComparison.OrdinalIgnoreCase) ||
                    g.Contains("Tactical", StringComparison.OrdinalIgnoreCase))) return false;

            var guard = PickModularArchetypeForDistrict("police_checkpoint", 2u);
            if (guard == null || !IsCheckpointPreset(guard)) return false;

            // Security/police never spawn in plain residential districts.
            for (uint s = 0; s < 16; s++)
                if (IsCheckpointPreset(PickModularArchetypeForDistrict("residential", s))) return false;
            return true;
        }

        private bool CheckArmorBypass()
        {
            var armored = _presets.FirstOrDefault(p => p.ArmorMitigation > 0.3f);
            if (armored == null) return false;
            float body = EffectiveDamage(armored, 100f, headshot: false);
            float head = EffectiveDamage(armored, 100f, headshot: true);
            return body < 100f && head > body && Math.Abs(head - 100f) < 0.001f;
        }

        private bool CheckTurningLifecycle()
        {
            if (!TurnRules.RoleTurns(UnitRole.Survivor, turnPlayer: false)) return false;
            if (TurnRules.RoleTurns(UnitRole.Zombie, turnPlayer: false)) return false;
            if (!TurnRules.CanTurn(headDestroyed: false, alreadyTurned: false)) return false;
            if (TurnRules.CanTurn(headDestroyed: true, alreadyTurned: false)) return false; // head gone -> stays dead

            var survivorGarments = _presets
                .First(p => p.Name == "Civilian_Female").ResolvedGarments;
            const string unitId = "surv_42";
            double now = 100.0;
            double due = ScheduleTurn(unitId, personId: 42, RigGender.Female, "Hair_Ponytail",
                survivorGarments, new SimVec3(5f, 0f, -3f), 1.57f, now, sessionSeed: 777, out var corpse);
            if (due <= now) return false;

            var corpses = new Dictionary<string, ReanimationRecord> { [unitId] = corpse };
            if (CollectReanimated(now, corpses).Count != 0) return false; // not yet due

            var risen = CollectReanimated(due + 0.5, corpses);
            if (risen.Count != 1) return false;
            var z = risen[0];
            return z.UnitId == unitId && z.Gender == RigGender.Female &&
                   z.Hair == "Hair_Ponytail" && z.PersonId == 42 &&
                   z.Garments.SequenceEqual(survivorGarments);
        }

        public void Dispose() { _garmentIds.Clear(); _presets = Array.Empty<DistrictZombieArchetype>(); }
    }
}
