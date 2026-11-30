// PlaytestCombatModule.cs — Hosts Zombera's exact Firearms/Core (MagazineState, ReloadState,
// FirearmAccuracyModel, FirearmShotPlanner, FirearmDamageFalloff, RecoilBloom, ExplosiveBlast)
// and Sim/Combat/Melee (MeleeAccuracyModel, MeleeDamageModel, MeleeDefenseRules, MeleeTakedownModel,
// MeleeXpAwards, SkillProgressionCurve) with deterministic 3D ray/arc target hits and batch probes.

using System;
using System.Collections.Generic;
using Zombera.Characters;
using Zombera.Combat.Firearms;
using Zombera.Combat.Melee;
using Zombera.Core;

namespace ZomberaOrchHub.WorldSim.Playtest
{
    public sealed class PlaytestCombatTarget
    {
        public int Id { get; set; }
        public string Kind { get; set; } = "Zombie";
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Health { get; set; } = 80f;
        public float AgilityLevel { get; set; } = 5f;
    }

    public sealed partial class PlaytestCombatModule
    {
        private readonly UnityLoadedCatalog _catalog;
        private readonly PlaytestInventoryModule _inv;
        private readonly SystemRandomSource _rng;
        private readonly FirearmAccuracyTuning _accuracyTuning = new();
        private readonly Dictionary<string, MagazineState> _mags = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ReloadState> _reloads = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _skillLevels = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _skillXp = new(StringComparer.OrdinalIgnoreCase);
        private readonly Float3[] _pelletBuf = new Float3[FirearmShotPlanner.MaxPellets];
        private RecoilBloom _bloom;
        private FirearmStance _stance = FirearmStance.Upright;
        private bool _isAiming;
        private float _stamina = 100f;
        private double _simSeconds;
        private int _shotsFired;
        private int _hitsLanded;
        private int _kills;
        private float _lastConeDeg;
        private string _lastSummary = "Ready";

        public PlaytestCombatModule(UnityLoadedCatalog catalog, PlaytestInventoryModule inv, int seed)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _inv = inv ?? throw new ArgumentNullException(nameof(inv));
            _rng = new SystemRandomSource(seed ^ 0x51A7F00D);
            InitSkills();
        }

        public float GetSkillLevel(string key) => _skillLevels.TryGetValue(key, out var v) ? v : 10f;
        public int StrengthLevel => (int)MathF.Round(GetSkillLevel("Strength"));

        public void SetSkillLevel(string key, float level)
        {
            if (string.IsNullOrWhiteSpace(key)) return;
            _skillLevels[key] = Math.Clamp(level, 1f, 100f);
        }

        public void AddSkillXp(string key, float xp)
        {
            if (string.IsNullOrWhiteSpace(key) || xp <= 0f) return;
            var curXp = (_skillXp.TryGetValue(key, out var x) ? x : 0f) + xp;
            var lvl = GetSkillLevel(key);
            var need = SkillXpCost.XpToNext((int)lvl);
            while (lvl < 100f && need > 0 && curXp >= need)
            {
                curXp -= need;
                lvl += 1f;
                need = SkillXpCost.XpToNext((int)lvl);
            }
            _skillXp[key] = MathF.Round(curXp, 2);
            _skillLevels[key] = lvl;
        }

        public void SetStance(string stance, bool? aiming)
        {
            if (!string.IsNullOrWhiteSpace(stance) && Enum.TryParse<FirearmStance>(stance, true, out var parsed))
                _stance = parsed;
            if (aiming.HasValue) _isAiming = aiming.Value;
            _lastSummary = $"Stance={_stance}, ADS={_isAiming}";
        }

        public void Tick(float dtSeconds)
        {
            _simSeconds += dtSeconds;
            var w = _inv.GetActiveWeapon();
            var rec = w != null && w.BloomRecoveryDegreesPerSecond > 0f ? w.BloomRecoveryDegreesPerSecond : 8f;
            _bloom.Decay(dtSeconds, rec);
            TickDefense(dtSeconds);
            _stamina = MathF.Min(100f, _stamina + dtSeconds * (_isBlocking ? 0f : 6f));
            foreach (var (_, reload) in _reloads)
                if (reload.IsReloading && reload.Tick(_simSeconds))
                    _lastSummary = "Reload complete";
        }

        public (bool Ok, string Summary, object Detail) StartReload(string weaponIdOverride = null)
        {
            var w = ResolveWeapon(weaponIdOverride, preferMelee: false);
            if (w == null || w.IsMelee) return (false, "No reloadable firearm equipped", null);
            var (mag, reload) = EnsureMagAndReload(w);
            if (mag.IsFull) return (false, $"{w.DisplayName} magazine is already full ({mag.Rounds}/{mag.Capacity})", null);
            var started = reload.TryStart(_simSeconds, MathF.Max(0.25f, w.ReloadTimeSeconds));
            _lastSummary = started ? $"Reloading {w.DisplayName} ({w.ReloadTimeSeconds:F1}s)..." : $"No reserve {w.AmmoItemId} left in inventory";
            return (started, _lastSummary, new { weapon = w.WeaponId, mag.Rounds, mag.Capacity, reserve = _inv.CountAvailable(w.AmmoItemId) });
        }

        public (bool Ok, string Summary, object Detail, List<PlaytestFxEventDto> Fx) FireShot(
            float px, float py, float pz, float aimYawRad,
            IReadOnlyList<PlaytestCombatTarget> targets, Action<int, float> applyTargetDamage,
            string weaponIdOverride = null, float moveSpeedRatio = 0f, bool isSprinting = false, long tick = 0, Func<long> nextFxId = null, int? preferredTargetId = null)
        {
            var fx = new List<PlaytestFxEventDto>();
            var w = ResolveWeapon(weaponIdOverride, preferMelee: false);
            if (w == null || w.IsMelee) return (false, "No firearm equipped — equip a gun from Inventory or Weapons first", null, fx);

            var (mag, reload) = EnsureMagAndReload(w);
            if (reload.IsReloading) return (false, $"{w.DisplayName} is reloading ({reload.Progress01(_simSeconds):P0})", null, fx);
            if (!mag.TryConsumeRound())
            {
                _lastSummary = $"{w.DisplayName} click! Empty magazine — press Reload";
                return (false, _lastSummary, new { empty = true, reserve = _inv.CountAvailable(w.AmmoItemId) }, fx);
            }

            var target = PickNearestTarget(px, pz, targets, MathF.Max(45f, w.EffectiveRange * 2f), preferredTargetId);
            var dist = target != null ? MathF.Sqrt((target.X - px) * (target.X - px) + (target.Z - pz) * (target.Z - pz)) : w.EffectiveRange;
            var aimDirX = target != null && dist > 0.1f ? (target.X - px) / dist : MathF.Sin(aimYawRad);
            var aimDirZ = target != null && dist > 0.1f ? (target.Z - pz) / dist : MathF.Cos(aimYawRad);

            var profile = ResolveFirearmProfile(w);
            var inputs = new FirearmShotPlannerInputs
            {
                Profile = profile,
                Tuning = _accuracyTuning,
                Skill01 = SkillProgressionCurve.Eased(GetSkillLevel("Firearms")),
                Perception01 = SkillProgressionCurve.Eased(GetSkillLevel("Perception")),
                BaseSpreadDegrees = MathF.Max(0.25f, w.SpreadAngle),
                MoveSpeedRatio = moveSpeedRatio,
                StaminaRatio = _stamina / 100f,
                BloomDegrees = _bloom.Degrees,
                IsSprinting = isSprinting,
                IsAiming = _isAiming,
                HasTarget = target != null,
                Stance = _stance,
                TargetDistance = MathF.Max(1f, dist),
                TargetRadius = 0.45f,
                TargetHeight = 1.75f,
                PelletCount = Math.Max(1, w.PelletCount)
            };

            var pelletCount = FirearmShotPlanner.Plan(in inputs, _rng, _pelletBuf, out var coneDeg);
            _lastConeDeg = coneDeg;
            _bloom.AddShot(MathF.Max(0.15f, w.BloomPerShotDegrees), MathF.Max(1.5f, w.BloomMaxDegrees));
            _shotsFired++;

            var falloff = FirearmDamageFalloff.Multiplier(dist, MathF.Max(5f, w.EffectiveRange), MathF.Max(15f, w.EffectiveRange * 2.5f), 0.25f);
            var perPelletDmg = (w.BaseDamage / Math.Max(1, pelletCount)) * falloff;
            var hitPellets = 0;
            var totalDmg = 0f;

            for (var i = 0; i < pelletCount; i++)
            {
                var p = _pelletBuf[i];
                var hit = target != null && PelletHitsTarget(in p, dist, 0.48f, 0.92f);
                if (hit) { hitPellets++; totalDmg += perPelletDmg; }
                var endX = hit ? target.X : px + (aimDirX + p.X) * MathF.Min(dist + 8f, w.EffectiveRange * 1.4f);
                var endY = hit ? target.Y + 1.25f : py + 1.35f + p.Y * MathF.Min(dist, 25f);
                var endZ = hit ? target.Z : pz + (aimDirZ + p.X * (-aimDirX)) * MathF.Min(dist + 8f, w.EffectiveRange * 1.4f);
                if (i < 4)
                    fx.Add(new PlaytestFxEventDto { Id = nextFxId?.Invoke() ?? 0, Tick = tick, Kind = hit ? "tracer_hit" : "tracer", X1 = px, Y1 = py + 1.35f, Z1 = pz, X2 = endX, Y2 = endY, Z2 = endZ, Value = MathF.Round(totalDmg, 1), Label = hit ? $"-{totalDmg:F0}" : "miss" });
            }

            var killed = false;
            if (target != null && hitPellets > 0)
            {
                _hitsLanded++;
                var wasAlive = target.Health > 0f;
                applyTargetDamage?.Invoke(target.Id, totalDmg);
                killed = wasAlive && (target.Health - totalDmg) <= 0f;
                if (killed) _kills++;
                AddSkillXp("Firearms", killed ? 8f : 3f);
            }

            _lastSummary = target == null
                ? $"{w.DisplayName} fired ({pelletCount}p, cone {coneDeg:F2}°, no target in range)"
                : $"{w.DisplayName} @ {dist:F1}m: {hitPellets}/{pelletCount} hit for {totalDmg:F1} dmg (falloff {falloff:P0}, cone {coneDeg:F2}°){(killed ? " [KILL]" : "")}";
            return (true, _lastSummary, new { weapon = w.WeaponId, dist = MathF.Round(dist, 1), coneDeg = MathF.Round(coneDeg, 2), falloff = MathF.Round(falloff, 2), hitPellets, pelletCount, totalDmg = MathF.Round(totalDmg, 1), killed, mag = mag.Rounds, cap = mag.Capacity }, fx);
        }

        public (bool Ok, string Summary, object Detail, List<PlaytestFxEventDto> Fx) MeleeSwing(
            float px, float py, float pz, bool heavy, bool takedown,
            IReadOnlyList<PlaytestCombatTarget> targets, Action<int, float> applyTargetDamage,
            string weaponIdOverride = null, long tick = 0, Func<long> nextFxId = null, int? preferredTargetId = null)
        {
            var fx = new List<PlaytestFxEventDto>();
            var w = ResolveWeapon(weaponIdOverride, preferMelee: true);
            var meleeClass = w?.Melee != null && Enum.IsDefined(typeof(MeleeClass), w.Melee.MeleeClass)
                ? (MeleeClass)w.Melee.MeleeClass : MeleeClass.Unarmed;
            var profile = MeleeClassProfiles.For(meleeClass);
            var reach = w?.Melee?.ReachMeters ?? profile.ReachMeters;
            var weight = w?.Melee?.WeightKg ?? 0.5f;
            var staminaCost = heavy ? profile.HeavyStaminaCost : profile.LightStaminaCost;
            _stamina = MathF.Max(0f, _stamina - staminaCost);

            var target = PickNearestTarget(px, pz, targets, reach + 3.0f, preferredTargetId);
            var meleeLvl = GetSkillLevel("Melee");
            var strLvl = GetSkillLevel("Strength");
            var defAgi = target?.AgilityLevel ?? 5f;
            var chances = MeleeAccuracyModel.Compute(in profile, meleeLvl, strLvl, defAgi);
            var outcome = MeleeAccuracyModel.Roll(in chances, _rng);
            var dmg = MeleeDamageModel.SwingDamage(in profile, heavy, strLvl, outcome);
            var tdNote = "";

            if (takedown)
            {
                var tdKind = MeleeTakedownModel.For(meleeClass);
                var tdSuccess = _rng.NextFloat01() < Math.Clamp(0.45f + SkillProgressionCurve.Eased(GetSkillLevel("Stealth")) * 0.5f, 0.3f, 0.95f);
                if (tdKind != TakedownKind.None)
                {
                    var tdRes = MeleeTakedownModel.Resolve(tdSuccess, meleeClass, TakedownTargetType.Zombie, strLvl);
                    dmg = tdRes.Lethal ? MathF.Max(200f, target?.Health ?? 100f) : dmg * tdRes.DamageMultiplier;
                    outcome = MeleeOutcome.Hit;
                    tdNote = tdRes.Lethal ? " [ASSASSINATE]" : (tdRes.KnockedOut ? $" [KO {tdRes.KnockoutSeconds:F0}s]" : " [TD FAIL -> 2x]");
                    if (tdSuccess) AddSkillXp("Melee", MeleeXpAwards.TakedownMeleeXp(tdKind));
                }
            }

            var killed = false;
            if (target != null && dmg > 0f)
            {
                _hitsLanded++;
                var wasAlive = target.Health > 0f;
                applyTargetDamage?.Invoke(target.Id, dmg);
                killed = wasAlive && (target.Health - dmg) <= 0f;
                if (killed) _kills++;
                AddSkillXp("Melee", MeleeXpAwards.MeleeXp(outcome, killed));
                AddSkillXp("Strength", MeleeXpAwards.StrengthXp(outcome, weight, killed));
                fx.Add(new PlaytestFxEventDto { Id = nextFxId?.Invoke() ?? 0, Tick = tick, Kind = "melee", X1 = px, Y1 = py + 1.2f, Z1 = pz, X2 = target.X, Y2 = target.Y + 1.2f, Z2 = target.Z, Value = MathF.Round(dmg, 1), Label = $"{outcome} -{dmg:F0}" });
            }

            var wName = w?.DisplayName ?? "Unarmed";
            _lastSummary = $"{wName} ({meleeClass}, {(heavy ? "Heavy" : "Light")}): {outcome} for {dmg:F1} dmg (P[H/G/M]={chances.Hit:P0}/{chances.Graze:P0}/{chances.Miss:P0}){tdNote}{(killed ? " [KILL]" : "")}";
            return (true, _lastSummary, new { weapon = wName, meleeClass = meleeClass.ToString(), outcome = outcome.ToString(), damage = MathF.Round(dmg, 1), hitChance = MathF.Round(chances.Hit, 3), grazeChance = MathF.Round(chances.Graze, 3), killed }, fx);
        }

        public PlaytestProbeResult RunFirearmBallisticsProbe(PlaytestProbeRequest req)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var w = ResolveWeapon(req.WeaponId, preferMelee: false) ?? FindAnyFirearm();
            var shots = Math.Clamp(req.Shots <= 0 ? 100 : req.Shots, 10, 2000);
            var dist = Math.Clamp(req.Distance <= 0 ? 20f : req.Distance, 2f, 150f);
            Enum.TryParse<FirearmStance>(req.Stance, true, out var stance);
            var profile = ResolveFirearmProfile(w);
            var rng = new SystemRandomSource(1337);
            var bloom = new RecoilBloom();
            var buf = new Float3[FirearmShotPlanner.MaxPellets];
            var totalHits = 0; var totalPellets = 0; var totalDmg = 0f; var avgCone = 0f;
            var falloff = FirearmDamageFalloff.Multiplier(dist, MathF.Max(5f, w.EffectiveRange), MathF.Max(15f, w.EffectiveRange * 2.5f), 0.25f);

            for (var i = 0; i < shots; i++)
            {
                var inp = new FirearmShotPlannerInputs
                {
                    Profile = profile, Tuning = _accuracyTuning,
                    Skill01 = SkillProgressionCurve.Eased(GetSkillLevel("Firearms")),
                    Perception01 = SkillProgressionCurve.Eased(GetSkillLevel("Perception")),
                    BaseSpreadDegrees = MathF.Max(0.25f, w.SpreadAngle),
                    MoveSpeedRatio = req.Moving ? 0.8f : 0f, StaminaRatio = 0.9f, BloomDegrees = bloom.Degrees,
                    IsAiming = req.Aiming, HasTarget = true, Stance = stance,
                    TargetDistance = dist, TargetRadius = 0.45f, TargetHeight = 1.75f, PelletCount = Math.Max(1, w.PelletCount)
                };
                var n = FirearmShotPlanner.Plan(in inp, rng, buf, out var cone);
                avgCone += cone;
                totalPellets += n;
                var shotHit = false;
                for (var p = 0; p < n; p++)
                    if (PelletHitsTarget(in buf[p], dist, 0.48f, 0.92f)) { shotHit = true; totalDmg += (w.BaseDamage / Math.Max(1, n)) * falloff; }
                if (shotHit) totalHits++;
                bloom.AddShot(MathF.Max(0.15f, w.BloomPerShotDegrees), MathF.Max(1.5f, w.BloomMaxDegrees));
                bloom.Decay(1f / MathF.Max(0.5f, w.FireRate), MathF.Max(2f, w.BloomRecoveryDegreesPerSecond));
            }
            sw.Stop();
            var hitRate = (float)totalHits / shots;
            return new PlaytestProbeResult
            {
                Ok = true, Probe = "firearm_ballistics", ElapsedMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                Summary = $"{w.DisplayName} @ {dist:F0}m ({shots} shots, {stance}, ADS={req.Aiming}): {hitRate:P1} hit rate, {totalDmg / shots:F1} avg dmg/shot, avg cone {avgCone / shots:F2}°",
                Metrics = new Dictionary<string, object>
                {
                    ["weapon"] = w.DisplayName, ["distance"] = dist, ["shots"] = shots,
                    ["hitRate"] = MathF.Round(hitRate, 3), ["avgDamagePerShot"] = MathF.Round(totalDmg / shots, 2),
                    ["falloffMultiplier"] = MathF.Round(falloff, 3), ["avgConeDeg"] = MathF.Round(avgCone / shots, 2)
                }
            };
        }

        public PlaytestProbeResult RunMeleeMatchupProbe(PlaytestProbeRequest req)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var w = ResolveWeapon(req.WeaponId, preferMelee: true);
            var mc = w?.Melee != null && Enum.IsDefined(typeof(MeleeClass), w.Melee.MeleeClass) ? (MeleeClass)w.Melee.MeleeClass : MeleeClass.Blade;
            var profile = MeleeClassProfiles.For(mc);
            var swings = Math.Clamp(req.Shots <= 0 ? 200 : req.Shots, 20, 2000);
            var chances = MeleeAccuracyModel.Compute(in profile, GetSkillLevel("Melee"), GetSkillLevel("Strength"), 10f);
            var rng = new SystemRandomSource(7331);
            int hits = 0, grazes = 0, misses = 0; float dmg = 0f;
            for (var i = 0; i < swings; i++)
            {
                var o = MeleeAccuracyModel.Roll(in chances, rng);
                if (o == MeleeOutcome.Hit) hits++; else if (o == MeleeOutcome.Graze) grazes++; else misses++;
                dmg += MeleeDamageModel.SwingDamage(in profile, req.Heavy, GetSkillLevel("Strength"), o);
            }
            sw.Stop();
            var wName = w?.DisplayName ?? mc.ToString();
            return new PlaytestProbeResult
            {
                Ok = true, Probe = "melee_matchup", ElapsedMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                Summary = $"{wName} ({mc}, {(req.Heavy ? "Heavy" : "Light")}, {swings} swings): Hit {hits}/{swings}, Graze {grazes}, Miss {misses}, Avg {dmg / swings:F1} dmg",
                Metrics = new Dictionary<string, object>
                {
                    ["weapon"] = wName, ["meleeClass"] = mc.ToString(), ["swings"] = swings,
                    ["hitRate"] = MathF.Round((float)hits / swings, 3), ["grazeRate"] = MathF.Round((float)grazes / swings, 3),
                    ["avgDamage"] = MathF.Round(dmg / swings, 2), ["expectedHitChance"] = MathF.Round(chances.Hit, 3)
                }
            };
        }

        public PlaytestCombatSnapshot BuildSnapshot()
        {
            var w = _inv.GetActiveWeapon();
            MagazineState mag = null; ReloadState reload = null;
            if (w != null && !w.IsMelee) (mag, reload) = EnsureMagAndReload(w);
            return new PlaytestCombatSnapshot
            {
                EquippedWeaponId = w?.WeaponId ?? "",
                EquippedWeaponName = w?.DisplayName ?? "Unarmed",
                WeaponCategory = w?.CategoryName ?? "Unarmed",
                IsMelee = w == null || w.IsMelee,
                AmmoItemId = w?.AmmoItemId ?? "",
                MagRounds = mag?.Rounds ?? 0,
                MagCapacity = mag?.Capacity ?? 0,
                ReserveRounds = w != null && !string.IsNullOrEmpty(w.AmmoItemId) ? _inv.CountAvailable(w.AmmoItemId) : 0,
                IsReloading = reload?.IsReloading ?? false,
                ReloadProgress01 = reload != null && reload.IsReloading ? MathF.Round(reload.Progress01(_simSeconds), 2) : 0f,
                Stance = _stance.ToString(),
                IsAiming = _isAiming,
                RecoilBloomDeg = MathF.Round(_bloom.Degrees, 2),
                ConeHalfAngleDeg = MathF.Round(_lastConeDeg, 2),
                EffectiveRange = w?.EffectiveRange ?? 1.6f,
                BaseDamage = w?.BaseDamage ?? 8f,
                ShotsFired = _shotsFired,
                HitsLanded = _hitsLanded,
                Kills = _kills,
                Stamina = MathF.Round(_stamina, 1),
                IsBlocking = _isBlocking,
                InParryWindow = IsInParryWindow,
                ParriesLanded = _parriesLanded,
                DodgesPerformed = _dodgesPerformed,
                LastActionSummary = _lastSummary,
                SkillLevels = new Dictionary<string, float>(_skillLevels),
                SkillXp = new Dictionary<string, float>(_skillXp)
            };
        }

        private void InitSkills()
        {
            foreach (var s in new[] { "Strength", "Perception", "Agility", "Endurance", "Firearms", "Melee", "Stealth", "Medical", "Crafting", "Construction", "Farming", "Cooking", "Mechanics", "Electronics", "Riding" })
            { _skillLevels[s] = 15f; _skillXp[s] = 0f; }
        }

        private UnityWeaponAssetDto ResolveWeapon(string weaponIdOverride, bool preferMelee)
        {
            if (!string.IsNullOrWhiteSpace(weaponIdOverride))
            {
                if (_catalog.WeaponsById.TryGetValue(weaponIdOverride, out var byW)) return byW;
                if (_catalog.WeaponsByItemId.TryGetValue(weaponIdOverride, out var byI)) return byI;
            }
            return _inv.GetActiveWeapon(preferMelee);
        }

        private UnityWeaponAssetDto FindAnyFirearm()
        {
            foreach (var w in _catalog.WeaponsById.Values) if (!w.IsMelee) return w;
            return new UnityWeaponAssetDto { WeaponId = "fallback_glock", DisplayName = "Glock", BaseDamage = 14f, EffectiveRange = 25f, MagazineSize = 17, SpreadAngle = 1.8f, FireRate = 4f };
        }

        private (MagazineState, ReloadState) EnsureMagAndReload(UnityWeaponAssetDto w)
        {
            if (!_mags.TryGetValue(w.WeaponId, out var mag))
            {
                var cap = Math.Max(1, w.MagazineSize);
                mag = new MagazineState(cap, cap, 0);
                _mags[w.WeaponId] = mag;
            }
            if (!_reloads.TryGetValue(w.WeaponId, out var rel))
            {
                rel = new ReloadState(mag, _inv, w.AmmoItemId);
                _reloads[w.WeaponId] = rel;
            }
            return (mag, rel);
        }

        private static FirearmAccuracyProfile ResolveFirearmProfile(UnityWeaponAssetDto w)
        {
            var fc = w.WeaponCategory switch { 2 => FirearmClass.Shotgun, 0 => w.WeaponId.Contains("uzi", StringComparison.OrdinalIgnoreCase) ? FirearmClass.SMG : FirearmClass.Pistol, _ => FirearmClass.Rifle };
            return FirearmAccuracyPresets.For(fc) ?? FirearmAccuracyPresets.For(FirearmClass.Rifle);
        }

        private static PlaytestCombatTarget PickNearestTarget(float px, float pz, IReadOnlyList<PlaytestCombatTarget> targets, float maxDist, int? preferredTargetId = null)
        {
            if (targets == null) return null;
            if (preferredTargetId.HasValue && preferredTargetId.Value >= 0)
            {
                var prefMaxSq = (maxDist * 1.15f) * (maxDist * 1.15f);
                for (var i = 0; i < targets.Count; i++)
                {
                    var t = targets[i];
                    if (t.Id != preferredTargetId.Value || t.Health <= 0f) continue;
                    var dx = t.X - px; var dz = t.Z - pz;
                    if (dx * dx + dz * dz <= prefMaxSq) return t;
                }
            }
            PlaytestCombatTarget best = null;
            var bestSq = maxDist * maxDist;
            for (var i = 0; i < targets.Count; i++)
            {
                var t = targets[i];
                if (t.Health <= 0f) continue;
                var dx = t.X - px; var dz = t.Z - pz;
                var d2 = dx * dx + dz * dz;
                if (d2 < bestSq) { bestSq = d2; best = t; }
            }
            return best;
        }

        private static bool PelletHitsTarget(in Float3 dir, float dist, float halfWidth, float halfHeight)
        {
            var z = MathF.Max(0.05f, dir.Z);
            var latX = MathF.Abs(dir.X / z) * dist;
            var latY = MathF.Abs(dir.Y / z) * dist;
            return latX <= halfWidth && latY <= halfHeight;
        }
    }
}
