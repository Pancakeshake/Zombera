// GodotCombatDojoAndLanceSystem.cs — G56 parity lane: Orch Combat Arena Dojo runner (Tier-1
// Zombera.Combat.Melee.Actions.CombatArenaSim), Kenshi Elevation Combat (+18% high-ground /
// -14% uphill), Couched Mounted Lance (Tier-1 Zombera.Riding LanceRules/LanceModel/LanceState),
// and cached Extended Animation Catalog scanning Kevin Iglesias & 02_Shared/Animations.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;
using Zombera.Combat.Melee.Actions;
using Zombera.Riding;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatDojoAndLanceSystem
    {
        public const float ElevationThresholdM = 1.2f;
        public const float HighGroundDamageMult = 1.18f;
        public const float HighGroundGuardMult = 1.12f;
        public const float HighGroundStaminaMult = 0.92f;
        public const float UphillDamageMult = 0.86f;
        public const float UphillGuardMult = 0.90f;
        public const float UphillStaminaMult = 1.15f;

        public const float CouchedGallopMinSpeedMps = 10.0f;
        public const float CouchedKineticScale = 2.25f;
        public const float LanceDurabilityWearPerHit = 8.0f;
        public const string DefaultAnimCachePath = @"A:\ZomberaTemp\worldsim-cache\extended-anim-catalog.json";

        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        private static readonly CombatDojoPreset[] BuiltInPresets =
        {
            new("1v1_Katana", "1v1 Duel", "1v1_katana_vs_zombie", 45, 1, "Balanced 1v1 Katana"),
            new("Squad_vs_Horde", "Squad vs Horde", "solo_kenshi_1v3", 55, 3, "Outnumbered Horde Defense"),
            new("Mounted_Lance_Joust", "Mounted Lance Charge", "mounted_couched_lance_pass", 60, 2, "Gallop Kinetic Couched Lance"),
            new("Hill_HighGround_Duel", "Hill Elevation", "rooftop_downward_defense", 50, 3, "High Ground +18% Damage"),
            new("Shield_Wall", "Shield Wall", "1v1_human_duel", 80, 1, "Heavy Guard & Parry Discipline")
        };

        private readonly HorseTuning _horseTuning = new();
        private readonly SwingTraceSet _traces = SwingTraceSet.CreateDefaultFallback();
        private readonly Dictionary<string, CombatDojoPreset> _presetsById = new(StringComparer.Ordinal);

        private ZomberaMain _host;
        private LanceState _lanceState;
        private float _lanceDurability = 100.0f;
        private float _hitStopTimerSec;
        private int _selectedPresetIndex;
        private int _totalCouchedHits;
        private bool _couchedStanceActive;
        private ElevationCombatModifier _liveElevation = new(0f, 1f, 1f, 1f, false, false);
        private ExtendedAnimCatalogSummary _animCatalog;

        public IReadOnlyList<CombatDojoPreset> Presets => BuiltInPresets;
        public int SelectedPresetIndex => _selectedPresetIndex;
        public CombatDojoPreset ActivePreset => BuiltInPresets[_selectedPresetIndex];
        public bool IsCouchedStanceActive => _couchedStanceActive;
        public float LanceDurability => _lanceDurability;
        public float LanceRecouchRemainingSec => _lanceState.ReCouchRemaining;
        public float HitStopRemainingSec => _hitStopTimerSec;
        public int TotalCouchedHits => _totalCouchedHits;
        public ElevationCombatModifier LiveElevation => _liveElevation;
        public ExtendedAnimCatalogSummary AnimCatalog => _animCatalog;

        public GodotCombatDojoAndLanceSystem()
        {
            for (int i = 0; i < BuiltInPresets.Length; i++)
                _presetsById[BuiltInPresets[i].PresetId] = BuiltInPresets[i];
            _presetsById["1v3_Outnumbered"] = BuiltInPresets[1];
            _presetsById["Lv1_vs_Lv80_Kenshi"] = BuiltInPresets[4];
        }

        public void Initialize(string repoRoot = null, ZomberaMain host = null)
        {
            _host = host;
            _lanceState = default;
            _lanceDurability = 100.0f;
            _hitStopTimerSec = 0f;
            _couchedStanceActive = false;
            _animCatalog = ScanOrLoadExtendedAnimCatalog(forceRescan: false, repoRootOverride: repoRoot);
            InitializeDojoVisualsAndHud(host);
        }

        public void Dispose()
        {
            StopNpcDuel();
            _couchedStanceActive = false;
            _hitStopTimerSec = 0f;
            DisposeDojoVisualsAndHud();
            _host = null;
        }

        public void SelectPreset(int index) =>
            _selectedPresetIndex = ((index % BuiltInPresets.Length) + BuiltInPresets.Length) % BuiltInPresets.Length;

        public CombatDojoPreset CyclePreset()
        {
            SelectPreset(_selectedPresetIndex + 1);
            return ActivePreset;
        }

        public DojoDuelResult RunActivePreset(int maxTicks = 240, ulong seed = 5601)
        {
            var res = RunDojoDuel(ActivePreset.PresetId, maxTicks, seed);
            NotifyDojoDuelBanner(ActivePreset, res);
            return res;
        }

        public void Tick(float dt, float liveMountSpeedMps, bool liveMounted, bool lanceEquipped = true, bool blockHeld = false)
        {
            var clampedDt = Mathf.Max(0f, dt);
            TickNpcDuel(clampedDt);
            if (_hitStopTimerSec > 0f) _hitStopTimerSec = Mathf.Max(0f, _hitStopTimerSec - clampedDt);
            _lanceState.Tick(clampedDt);
            bool canCouch = liveMounted && LanceRules.CanBeginCouch(lanceEquipped, blockHeld, _lanceState.IsCouchReady, _horseTuning);
            _couchedStanceActive = canCouch && liveMountSpeedMps >= CouchedGallopMinSpeedMps && _lanceDurability > 0f;
            SyncDojoVisualsAndHud(clampedDt, liveMountSpeedMps, liveMounted);
        }

        // --- 1. Orch Combat Arena Dojo Runner (Tier-1 Zombera.Sim CombatArenaSim) ---

        public DojoDuelResult RunDojoDuel(string presetId, int maxTicks = 450, ulong seed = 5601)
        {
            var preset = _presetsById.TryGetValue(presetId ?? string.Empty, out var found)
                ? found
                : BuiltInPresets[0];

            var sim = preset.ArenaScenarioKey == "solo_kenshi_1v3"
                ? CombatArenaSim.CreateSoloKenshiTrial(preset.SurvivorSkillLevel, preset.EnemyCount, seed, _traces)
                : new CombatArenaSim(preset.ArenaScenarioKey, seed, _traces);

            var report = sim.RunToCompletion(Mathf.Clamp(maxTicks, 30, 1800));
            float durationSec = Mathf.Max(CombatArenaSim.FixedDt, report.DurationSec);
            int totalHits = report.TotalHits + report.TotalProjectileHits + report.CouchedLanceHits;
            float estDamage = totalHits * 24.0f + report.CouchedLanceHits * 42.0f;
            float dps = estDamage / durationSec;
            float parryRate = report.TotalExchanges > 0
                ? (float)(report.TotalParries + report.TotalBlocks) / report.TotalExchanges
                : 0f;
            int staggers = report.TotalParries + report.TotalWallBounces + report.CouchedLanceHits;

            return new DojoDuelResult(
                preset.PresetId,
                string.IsNullOrEmpty(report.Winner) ? "Draw" : report.Winner,
                report.TicksSimulated,
                dps,
                Mathf.Clamp(parryRate, 0f, 1f),
                staggers,
                totalHits,
                report.CouchedLanceHits,
                report.DeterministicHash ?? string.Empty);
        }

        // --- 2. Kenshi Elevation Combat ---

        public static ElevationCombatModifier EvaluateElevation(Vector3 attackerPos, Vector3 defenderPos)
        {
            float deltaY = attackerPos.Y - defenderPos.Y;
            if (deltaY >= ElevationThresholdM)
                return new ElevationCombatModifier(deltaY, HighGroundDamageMult, HighGroundGuardMult, HighGroundStaminaMult, true, false);
            if (deltaY <= -ElevationThresholdM)
                return new ElevationCombatModifier(deltaY, UphillDamageMult, UphillGuardMult, UphillStaminaMult, false, true);

            float t = Mathf.Clamp(deltaY / ElevationThresholdM, -1f, 1f);
            float dmg = t >= 0f ? Mathf.Lerp(1f, HighGroundDamageMult, t) : Mathf.Lerp(1f, UphillDamageMult, -t);
            float guard = t >= 0f ? Mathf.Lerp(1f, HighGroundGuardMult, t) : Mathf.Lerp(1f, UphillGuardMult, -t);
            float stam = t >= 0f ? Mathf.Lerp(1f, HighGroundStaminaMult, t) : Mathf.Lerp(1f, UphillStaminaMult, -t);
            return new ElevationCombatModifier(deltaY, dmg, guard, stam, false, false);
        }

        public static ElevationCombatModifier EvaluateElevationXZ(
            Vector2 attackerXZ, Vector2 defenderXZ, WorldTerrainSampler terrain)
        {
            float ay = terrain?.Sample(attackerXZ.X, attackerXZ.Y) ?? 0f;
            float dy = terrain?.Sample(defenderXZ.X, defenderXZ.Y) ?? 0f;
            return EvaluateElevation(new Vector3(attackerXZ.X, ay, attackerXZ.Y), new Vector3(defenderXZ.X, dy, defenderXZ.Y));
        }

        public static float ComputeStanceDispersionRad(CombatStance stance, float skillLevel) =>
            ElevationCombatRules.ComputeDispersionRad(stance, skillLevel);

        // --- 3. Couched Mounted Lance (Tier-1 Zombera.Riding LanceRules + LanceModel + LanceState) ---

        public CouchedLanceHitResult TryStrikeCouchedLance(
            float baseDamage,
            float speedMps,
            bool mounted,
            bool lanceEquipped = true,
            bool blockHeld = true,
            int ridingSkill = 55,
            bool targetMounted = false)
        {
            bool canCouch = mounted && LanceRules.CanBeginCouch(lanceEquipped, blockHeld, _lanceState.IsCouchReady, _horseTuning);
            bool fastEnough = speedMps >= CouchedGallopMinSpeedMps && LanceRules.CanStrike(canCouch, speedMps, _horseTuning);
            _couchedStanceActive = canCouch && fastEnough && _lanceDurability > 0f;

            if (!_couchedStanceActive || baseDamage <= 0f)
                return new CouchedLanceHitResult(false, speedMps, 0f, 0f, 0f, false, _lanceDurability);

            var effects = RidingSkillEffects.ForLevel(Mathf.Clamp(ridingSkill, 1, 100));
            float speedFactor = Mathf.Max(1.0f, speedMps / _horseTuning.LanceReferenceSpeed);
            float tier1Damage = LanceModel.Damage(baseDamage, speedMps, _horseTuning, CouchedKineticScale * speedFactor, effects);
            float impactDamage = Mathf.Max(baseDamage * 2.2f, tier1Damage);
            float dmgMult = impactDamage / baseDamage;
            float knockback = LanceRules.KnockbackSpeed(speedMps, _horseTuning);
            bool unhorsed = targetMounted && knockback >= 12.0f;

            _lanceDurability = Mathf.Max(0f, _lanceDurability - LanceDurabilityWearPerHit);
            _lanceState.OnHit(_horseTuning);
            _hitStopTimerSec = 0.075f;
            _totalCouchedHits++;
            TriggerCouchedLanceImpactFx(impactDamage, speedMps, unhorsed);
            return new CouchedLanceHitResult(true, speedMps, impactDamage, dmgMult, knockback, unhorsed, _lanceDurability);
        }

        // --- 4. Extended Animation Clips Catalog (Kevin Iglesias + 02_Shared/Animations, disk-cached) ---

        public ExtendedAnimCatalogSummary ScanOrLoadExtendedAnimCatalog(
            bool forceRescan = false, string cachePathOverride = null, string repoRootOverride = null)
        {
            string cachePath = string.IsNullOrWhiteSpace(cachePathOverride) ? DefaultAnimCachePath : cachePathOverride;
            if (!forceRescan && TryLoadCatalogCache(cachePath, out var cached) && cached.TotalClips >= 200)
            {
                _animCatalog = cached;
                return cached;
            }

            string repoRoot = ResolveAnimRepoRoot(repoRootOverride);
            var summary = new ExtendedAnimCatalogSummary { CachePath = cachePath, LoadedFromCache = false };
            ScanAnimationDirectory(Path.Combine(repoRoot, "Assets", "Kevin Iglesias"), summary);
            ScanAnimationDirectory(Path.Combine(repoRoot, "Assets", "02_Shared", "Animations"), summary);
            SaveCatalogCache(summary, cachePath);
            _animCatalog = summary;
            return summary;
        }

        private static string ResolveAnimRepoRoot(string overrideRoot)
        {
            if (!string.IsNullOrWhiteSpace(overrideRoot) && Directory.Exists(Path.Combine(overrideRoot, "Assets", "Kevin Iglesias")))
                return overrideRoot;
            if (Directory.Exists(@"A:\Zombera\Assets\Kevin Iglesias"))
                return @"A:\Zombera";
            return overrideRoot ?? @"A:\Zombera";
        }

        private static void ScanAnimationDirectory(string dirPath, ExtendedAnimCatalogSummary summary)
        {
            if (string.IsNullOrEmpty(dirPath) || !Directory.Exists(dirPath)) return;
            foreach (string file in Directory.EnumerateFiles(dirPath, "*.*", SearchOption.AllDirectories))
            {
                if (!file.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase) &&
                    !file.EndsWith(".anim", StringComparison.OrdinalIgnoreCase))
                    continue;

                summary.TotalClips++;
                CategorizeClipPath(file, summary);
                if (summary.SamplePaths.Count < 16) summary.SamplePaths.Add(Path.GetFileName(file));
            }
        }

        private static void CategorizeClipPath(string path, ExtendedAnimCatalogSummary s)
        {
            string p = path.ToLowerInvariant();
            if (p.Contains("bow") || p.Contains("archer") || p.Contains("arrow")) { s.Bow++; return; }
            if (p.Contains("crouch") || p.Contains("stealth") || p.Contains("sneak") || p.Contains("prone")) { s.StealthCrouch++; return; }
            if (p.Contains("swim") || p.Contains("tread") || p.Contains("water")) { s.Swim++; return; }
            if (p.Contains("ladder") || p.Contains("climb")) { s.Ladder++; return; }
            if (p.Contains("female") && p.Contains("zombie")) { s.FemaleZombie++; return; }
            if (p.Contains("horse") || p.Contains("mount") || p.Contains("ride") || p.Contains("lance")) { s.Horse++; return; }
            if (p.Contains("sword") || p.Contains("melee") || p.Contains("slash") || p.Contains("katana") ||
                p.Contains("punch") || p.Contains("axe") || p.Contains("spear") || p.Contains("combat") || p.Contains("attack"))
            { s.Melee++; return; }
            s.Other++;
        }

        private static bool TryLoadCatalogCache(string cachePath, out ExtendedAnimCatalogSummary summary)
        {
            summary = null;
            if (!File.Exists(cachePath)) return false;
            try
            {
                summary = JsonSerializer.Deserialize<ExtendedAnimCatalogSummary>(File.ReadAllText(cachePath));
                if (summary == null) return false;
                summary.CachePath = cachePath;
                summary.LoadedFromCache = true;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void SaveCatalogCache(ExtendedAnimCatalogSummary summary, string cachePath)
        {
            try
            {
                string dir = Path.GetDirectoryName(cachePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string tmp = cachePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(summary, JsonOptions));
                File.Move(tmp, cachePath, overwrite: true);
            }
            catch { }
        }
    }
}
