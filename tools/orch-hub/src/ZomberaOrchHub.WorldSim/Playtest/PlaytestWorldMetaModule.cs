// PlaytestWorldMetaModule.cs — Hosts Zombera's exact Economy, Wanted, Prison, Driving, Riding,
// Landscaping/Jobs, Factions, Social, and Perception pure Unity Core & SimCore systems.

using System;
using System.Collections.Generic;
using Zombera.Combat.Melee;
using Zombera.Core;
using Zombera.Driving;
using Zombera.Economy;
using Zombera.Factions;
using Zombera.Health;
using Zombera.Landscaping;
using Zombera.Perception;
using Zombera.Prison;
using Zombera.Riding;
using Zombera.Social;
using Zombera.Wanted;

namespace ZomberaOrchHub.WorldSim.Playtest
{
    public sealed class PlaytestWorldMetaModule
    {
        private readonly UnityLoadedCatalog _catalog;
        private readonly PlaytestInventoryModule _inv;
        private readonly PlaytestCombatModule _combat;
        private readonly PlaytestSurvivalModule _survival;
        private readonly SystemRandomSource _rng;

        private readonly WantedTuning _wantedTuning = new();
        private readonly DrivingTuning _drivingTuning = new();
        private readonly HorseTuning _horseTuning = new();
        private readonly PrisonTuning _prisonTuning = new();
        private readonly FactionStandingTuning _factionTuning = new();
        private readonly PerceptionTuning _perceptionTuning = new();
        private readonly Zombera.Characters.DirectControl.OwnerKeyedStack<Zombera.Characters.FollowCameraProfile> _cameraProfiles = new();
        private readonly AwarenessTable _awareness;
        private float _simClockSeconds;
        private readonly PrisonBook _prison = new();
        private readonly Dictionary<string, int> _factions = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Law"] = 10, ["Civilians"] = 25, ["Military"] = 0, ["Raiders"] = -40, ["Traders"] = 15
        };

        private int _traderCash = 1500;
        private string _lastTrade = "Trader ready";
        private int _wantedHeat;
        private int _wantedStars;
        private float _wantedCooldownSec;
        private string _wantedDispatch = "Clear";
        private string _officerDecision = "None";
        private double _nowGameHours = 8.5;

        private bool _inVehicle;
        private float _vehicleHp = 100f;
        private float _vehicleMaxHp = 100f;
        private int _vehicleArmourLvl;
        private string _vehicleSummary = "On foot";

        private bool _mounted;
        private HorseState _horse = new() { Stamina = 100f };
        private float _horseHp = 300f;
        private string _ridingSummary = "Dismounted";
        private string _landscapeEstimate = "Idle";
        private string _lastSocial = "No social interaction yet";

        public PlaytestWorldMetaModule(
            UnityLoadedCatalog catalog, PlaytestInventoryModule inv,
            PlaytestCombatModule combat, PlaytestSurvivalModule survival, int seed)
        {
            _catalog = catalog;
            _inv = inv;
            _combat = combat;
            _survival = survival;
            _rng = new SystemRandomSource(seed ^ 0x3C6EF372);
            _awareness = new AwarenessTable(64, _perceptionTuning);
        }

        public void Tick(float dtSeconds, float dtGameHours)
        {
            _nowGameHours += dtGameHours;
            _simClockSeconds += dtSeconds;
            if (_wantedStars > 0)
            {
                _wantedCooldownSec -= dtSeconds;
                if (_wantedCooldownSec <= 0f)
                {
                    _wantedStars = Math.Max(0, _wantedStars - 1);
                    _wantedHeat = _wantedStars * 25;
                    _wantedCooldownSec = _wantedStars > 0 ? CooldownModel.StepSeconds(_wantedStars, _wantedTuning) : 0f;
                    RefreshWantedDispatch();
                }
            }
            if (_mounted)
            {
                var fx = RidingSkillEffects.ForLevel((int)_combat.GetSkillLevel("Riding"));
                var sample = new TerrainSample { GroundKnown = true, SlopeDegrees = 3f, WaterDepth = 0f };
                var verdict = TerrainRules.Evaluate(in sample, _horseTuning);
                var inp = new HorseInput();
                HorseModel.Advance(ref _horse, in inp, _horseTuning, in fx, in verdict, dtSeconds);
            }
            var due = new List<PrisonerKey>();
            if (_prison.CollectDue(_nowGameHours, due) > 0)
                foreach (var k in due) { _prison.RemoveSentence(k); _prison.Remove(k); }
        }

        public (bool Ok, string Summary, object Detail) EconomyAction(string op, string itemId, int qty)
        {
            var q = Math.Clamp(qty <= 0 ? 1 : qty, 1, 50);
            if (!_catalog.ValueTable.TryGet(itemId, out var val))
                return (false, $"Item '{itemId}' has no economy valuation", null);
            var unitPrice = Math.Max(1, (int)Math.Round(val.Value));
            var total = unitPrice * q;

            if (op == "buy")
            {
                var cash = _inv.PlayerBag.Count(EconomyIds.CurrencyCash);
                if (cash < total) return (false, $"Need ${CashFormat.Compact(total)} to buy {q}x {val.Display} (have ${CashFormat.Compact(cash)})", null);
                _inv.RemoveItem(EconomyIds.CurrencyCash, total, out _);
                if (!_inv.GiveItem(itemId, q, false, out var giveMsg))
                {
                    _inv.GiveItem(EconomyIds.CurrencyCash, total, false);
                    return (false, giveMsg, null);
                }
                _traderCash += total;
                _lastTrade = $"Bought {q}x {val.Display} for ${CashFormat.Compact(total)}";
                return (true, _lastTrade, new { op, itemId, qty = q, total });
            }
            if (op == "sell")
            {
                var sellTotal = Math.Max(1, (int)Math.Round(total * 0.65));
                if (_traderCash < sellTotal) return (false, $"Trader only has ${CashFormat.Compact(_traderCash)}", null);
                if (!_inv.RemoveItem(itemId, q, out var remErr)) return (false, remErr, null);
                _traderCash -= sellTotal;
                _inv.GiveItem(EconomyIds.CurrencyCash, sellTotal, false);
                _lastTrade = $"Sold {q}x {val.Display} for ${CashFormat.Compact(sellTotal)}";
                return (true, _lastTrade, new { op, itemId, qty = q, total = sellTotal });
            }
            return (false, $"Unknown economy op '{op}'", null);
        }

        public (bool Ok, string Summary, object Detail) WantedAction(string op, string crimeName)
        {
            if (op == "clear")
            {
                _wantedHeat = 0; _wantedStars = 0; _wantedCooldownSec = 0f;
                _wantedDispatch = "Clear"; _officerDecision = "None";
                return (true, "Wanted stars cleared", null);
            }
            if (!Enum.TryParse<CrimeKind>(crimeName, true, out var crime)) crime = CrimeKind.Assault;
            var baseHeat = CrimeCatalog.BaseHeat(crime, _wantedTuning);
            var lawDelta = CrimeCatalog.LawStandingDelta(crime, _wantedTuning);
            _wantedHeat += Math.Max(10, baseHeat);
            _wantedStars = Math.Clamp(_wantedHeat / 25, 1, 5);
            _wantedCooldownSec = CooldownModel.StepSeconds(_wantedStars, _wantedTuning);
            _factions["Law"] = Math.Clamp(_factions["Law"] + lawDelta, -100, 100);
            RefreshWantedDispatch();
            return (true, $"Crime {crime}: +{baseHeat} heat -> {_wantedStars}★ ({_wantedDispatch}) | Officer: {_officerDecision}", new { crime = crime.ToString(), _wantedStars, _wantedHeat, _wantedDispatch, _officerDecision });
        }

        public (bool Ok, string Summary, object Detail) PrisonAction(string op, float hours)
        {
            var key = new PrisonerKey(default, 0UL, 1UL);
            if (op == "book")
            {
                var sentenceHrs = Math.Clamp(hours <= 0f ? Math.Max(4f, _wantedStars * 6f) : hours, 1f, 72f);
                var rec = new PrisonerRecord { Key = key, HoldSite = HoldSiteKind.GovernmentSite, Restraint = RestraintQuality.Q2, Hunger01 = 0.8f, Mood01 = 0.6f, HpFraction = 1f, Awake = true, Labour = true };
                _prison.Remove(key); _prison.RemoveSentence(key);
                _prison.Add(in rec);
                _prison.AddSentence(new PrisonBook.SentenceRecord { Key = key, ReleaseAtGameHour = _nowGameHours + sentenceHrs });
                _wantedStars = 0; _wantedHeat = 0; _wantedDispatch = "Booked into custody";
                return (true, $"Booked prisoner #1 for {sentenceHrs:F1}h (Labour mult {LabourRules.WorkMultiplier(1f, _prisonTuning):F2}x)", null);
            }
            if (op == "release")
            {
                _prison.Remove(key); _prison.RemoveSentence(key);
                return (true, "Released prisoner #1", null);
            }
            return (false, $"Unknown prison op '{op}'", null);
        }

        public (bool Ok, string Summary, object Detail) VehicleAction(string op, float impactSpeed)
        {
            var drvLvl = (int)_combat.GetSkillLevel("Agility");
            var mechLvl = (int)_combat.GetSkillLevel("Mechanics");
            var elecLvl = (int)_combat.GetSkillLevel("Electronics");
            if (op == "toggle_enter")
            {
                _inVehicle = !_inVehicle;
                if (_inVehicle) _cameraProfiles.Set("vehicle", new Zombera.Characters.FollowCameraProfile(19.5f, 6.5f, 0.12f));
                else _cameraProfiles.Remove("vehicle");
                _vehicleSummary = _inVehicle ? $"Driving (HP {_vehicleHp:F0}/{_vehicleMaxHp:F0}, Armour L{_vehicleArmourLvl})" : "On foot";
                return (true, _vehicleSummary, null);
            }
            if (op == "hotwire")
            {
                var res = HotwireRules.Resolve(new HotwireContext { ElectricianLevel = elecLvl, IsLocked = true }, _rng, _drivingTuning);
                _inVehicle = true;
                _cameraProfiles.Set("vehicle", new Zombera.Characters.FollowCameraProfile(19.5f, 6.5f, 0.12f));
                _combat.AddSkillXp("Electronics", res.Xp);
                _vehicleSummary = $"Hotwired in {res.Seconds:F1}s (Alarm={res.AlarmTriggered}, P={res.AlarmChance:P0})";
                if (res.AlarmTriggered) WantedAction("commit", nameof(CrimeKind.VehicleTheft));
                return (true, _vehicleSummary, res);
            }
            if (op == "crash")
            {
                var spd = Math.Clamp(impactSpeed <= 0f ? 18f : impactSpeed, 2f, 55f);
                var fx = DrivingSkillEffects.From(drvLvl, _drivingTuning);
                var res = CrashRules.Resolve(spd, in fx, _drivingTuning);
                _vehicleHp = MathF.Max(0f, _vehicleHp - res.CarDamage);
                if (res.DriverDamage > 0.5f) _survival.ApplyTestDamage(res.DriverDamage, "Chest", nameof(WoundKind.Impact));
                _vehicleSummary = $"Crash @ {spd:F0} m/s: Car -{res.CarDamage:F1} HP, Driver -{res.DriverDamage:F1}, Noise {res.NoiseRadius:F0}m";
                EmitNoise(res.NoiseRadius, 0f, 0f);
                return (true, _vehicleSummary, res);
            }
            if (op == "repair")
            {
                var hasKit = _inv.PlayerBag.Count("car_repair_kit") > 0;
                var dec = CarRepairRules.Decide(_vehicleHp, _vehicleMaxHp, hasKit);
                if (dec == CarRepairDecision.NotNeeded) return (false, "Vehicle is already at full HP", null);
                if (dec == CarRepairDecision.NeedsKit) { _inv.GiveItem("car_repair_kit", 1, false); }
                var res = CarRepairRules.Resolve(mechLvl, _vehicleHp, _vehicleMaxHp, _drivingTuning);
                _vehicleHp = MathF.Min(_vehicleMaxHp, _vehicleHp + res.Restored);
                _inv.RemoveItem("car_repair_kit", 1, out _);
                _combat.AddSkillXp("Mechanics", res.Xp);
                _vehicleSummary = $"Repaired +{res.Restored:F1} HP in {res.Seconds:F1}s (now {_vehicleHp:F0}/{_vehicleMaxHp:F0})";
                return (true, _vehicleSummary, res);
            }
            if (op == "armour")
            {
                var dec = CarArmourRules.DecideFit(_vehicleArmourLvl, true, _drivingTuning);
                if (dec != CarArmourDecision.Allowed) return (false, $"Armour fit denied: {dec}", null);
                _vehicleArmourLvl++;
                _vehicleMaxHp += 40f; _vehicleHp += 40f;
                _vehicleSummary = $"Fitted Vehicle Armour L{_vehicleArmourLvl} (Max HP {_vehicleMaxHp:F0})";
                return (true, _vehicleSummary, null);
            }
            return (false, $"Unknown vehicle op '{op}'", null);
        }

        public (bool Ok, string Summary, object Detail) RidingAction(string op)
        {
            var ridLvl = (int)_combat.GetSkillLevel("Riding");
            var fx = RidingSkillEffects.ForLevel(ridLvl);
            if (op == "toggle_mount")
            {
                _mounted = !_mounted;
                if (_mounted) _cameraProfiles.Set("horse", new Zombera.Characters.FollowCameraProfile(16.8f, 7.2f, 0.10f));
                else _cameraProfiles.Remove("horse");
                _horse.Gait = _mounted ? HorseGait.Trot : HorseGait.Halt;
                _horse.Speed = _mounted ? _horseTuning.TrotSpeed : 0f;
                _ridingSummary = _mounted ? $"Mounted ({_horse.Gait}, mount {fx.MountSeconds:F1}s, gallop cap {fx.GallopTopSpeed:F1} m/s)" : "Dismounted";
                return (true, _ridingSummary, null);
            }
            if (op == "gallop")
            {
                _mounted = true; _horse.Gait = HorseGait.Gallop; _horse.Speed = fx.GallopTopSpeed;
                _cameraProfiles.Set("horse", new Zombera.Characters.FollowCameraProfile(16.8f, 7.2f, 0.10f));
                var spreadMult = MountedAccuracy.GunSpreadMultiplier(1f, in fx);
                _ridingSummary = $"Galloping @ {_horse.Speed:F1} m/s (Mounted gun spread {spreadMult:F2}x, bow {MountedAccuracy.BowHitMultiplier(1f, in fx):F2}x)";
                return (true, _ridingSummary, null);
            }
            if (op == "lance")
            {
                if (!_mounted) { _mounted = true; _horse.Gait = HorseGait.Gallop; _horse.Speed = fx.GallopTopSpeed; }
                var can = LanceModel.CanStrike(_horse.Speed, _horseTuning);
                var strMult = MeleeStrengthModel.DamageMultiplier(_combat.StrengthLevel);
                var dmg = can ? LanceModel.Damage(28f, _horse.Speed, _horseTuning, strMult, in fx) : 0f;
                if (can) { _horse.Speed = LanceModel.SpeedAfterHit(_horse.Speed, _horseTuning); _combat.AddSkillXp("Riding", _horseTuning.LanceHitXp); }
                _ridingSummary = can ? $"Couched Lance hit @ {_horse.Speed:F1} m/s -> {dmg:F1} dmg (noise {_horseTuning.LanceNoiseRadius:F0}m)" : $"Too slow ({_horse.Speed:F1} m/s < {_horseTuning.LanceMinimumSpeed:F1})";
                return (can, _ridingSummary, new { can, dmg = MathF.Round(dmg, 1), speedAfter = MathF.Round(_horse.Speed, 1) });
            }
            return (false, $"Unknown riding op '{op}'", null);
        }

        public (bool Ok, string Summary, object Detail) MetaAction(string op, string arg1, float arg2)
        {
            if (op == "landscape")
            {
                var vol = Math.Clamp(arg2 <= 0f ? 6f : arg2, 1f, 80f);
                var crew = new[] { new CrewMember((int)_combat.GetSkillLevel("Construction"), 1f, 1f) };
                var est = JobTimeEstimator.Estimate(vol, 0f, LandscapeOp.Flatten, 0.25f, crew, 0f);
                var dirt = YieldModel.RaiseDirtUnits(vol);
                _landscapeEstimate = $"Flatten {vol:F0} m³: {est.WorkGameMinutes:F0} work-min ({est.WallGameHours:F1}h wall), yields ~{dirt} dirt";
                return (true, _landscapeEstimate, est);
            }
            if (op == "faction")
            {
                var fac = string.IsNullOrWhiteSpace(arg1) ? "Civilians" : arg1;
                var delta = FactionStandingMath.Delta(_factionTuning, arg2 >= 0 ? StandingEventKind.ZombiesCleared : StandingEventKind.Attacked, "other", FactionRank.RankAndFile);
                if (arg2 != 0f && MathF.Abs(arg2) >= 2f) delta = (int)arg2;
                _factions[fac] = Math.Clamp((_factions.TryGetValue(fac, out var cur) ? cur : 0) + delta, -100, 100);
                return (true, $"Faction '{fac}' standing {(delta >= 0 ? "+" : "")}{delta} -> {_factions[fac]}", new Dictionary<string, int>(_factions));
            }
            if (op == "perception_noise")
            {
                var r = Math.Clamp(arg2 <= 0f ? 35f : arg2, 5f, 150f);
                EmitNoise(r, 0f, 0f);
                return (true, $"Emitted {r:F0}m noise -> {_awareness.Count} active observer pairs, max awareness {_awareness.MaxValueForTarget(1):P0}", null);
            }
            if (op == "social")
            {
                var likeIdx = Math.Clamp((int)(_rng.NextFloat01() * LikeDislikePools.Likes.Length), 0, LikeDislikePools.Likes.Length - 1);
                var dislikeIdx = Math.Clamp((int)(_rng.NextFloat01() * LikeDislikePools.Dislikes.Length), 0, LikeDislikePools.Dislikes.Length - 1);
                var like = LikeDislikePools.Likes[likeIdx];
                var dislike = LikeDislikePools.Dislikes[dislikeIdx];
                _lastSocial = $"NPC likes '{like}', dislikes '{dislike}' (+2 Civilians rapport)";
                _factions["Civilians"] = Math.Clamp(_factions["Civilians"] + 2, -100, 100);
                return (true, _lastSocial, null);
            }
            return (false, $"Unknown meta op '{op}'", null);
        }

        public void EmitNoise(float radius, float x, float z)
        {
            for (var obs = 100; obs < 105; obs++)
            {
                var d = 6f + (obs - 100) * 9f;
                var rec = NoiseModel.Received01(radius, d, 1f, 1f);
                if (rec > 0.01f) _awareness.ApplyNoise(obs, 1, rec, 1f, new PVec2(x, z));
            }
        }

        public PlaytestProbeResult RunWantedProbe()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var waves = new List<string>();
            for (var stars = 1; stars <= 5; stars++)
            {
                DispatchPlanner.TryWave(stars, _wantedTuning, out var p);
                var dec = OfficerDecisionModel.Decide(new OfficerSituation { Stars = stars, DistanceToTarget = 18f, HasLineOfSight = true, TargetArmed = stars >= 3, OfficerHealth01 = 1f }, _wantedTuning);
                waves.Add($"{stars}★:{p.Cars}c/{p.Officers}o/{dec.Action}");
            }
            sw.Stop();
            return new PlaytestProbeResult
            {
                Ok = true, Probe = "wanted_escalation", ElapsedMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                Summary = "Stars 1..5: " + string.Join(" | ", waves),
                Metrics = new Dictionary<string, object> { ["ladder"] = waves }
            };
        }

        public PlaytestWorldMetaSnapshot BuildSnapshot()
        {
            var wantedStatus = new WantedStatus
            {
                Stars = _wantedStars,
                Phase = _wantedStars > 0 ? (_wantedCooldownSec > 0f ? WantedPhase.Responding : WantedPhase.Searching) : default,
                Presence = default,
                ArrivalRemaining = _wantedStars > 0 ? MathF.Max(0f, _wantedCooldownSec * 0.25f) : 0f
            };
            var wHud = WantedHudModel.Build(_wantedStars > 0, in wantedStatus, _wantedStars, false, _simClockSeconds);
            var hasCamProf = _cameraProfiles.TryPeekTop(out var camProf);
            var activeProfName = _inVehicle ? "vehicle" : (_mounted ? "horse" : "foot");

            return new PlaytestWorldMetaSnapshot
            {
                TraderCash = _traderCash,
                PlayerCash = _inv.PlayerBag.Count(EconomyIds.CurrencyCash),
                LastTradeSummary = _lastTrade,
                WantedStars = wHud.FilledStars,
                WantedHeat = _wantedHeat,
                WantedDispatchSummary = _wantedDispatch,
                OfficerDecision = _officerDecision,
                WantedRedPhase = wHud.RedPhase,
                WantedGrey = wHud.Grey,
                WantedPlate = wHud.Plate.ToString(),
                WantedPlateMinutes = wHud.PlateMinutes,
                WantedPlateSeconds = wHud.PlateSeconds,
                ActiveCameraProfile = activeProfName,
                CameraProfileDistance = hasCamProf ? camProf.Distance : 14.42f,
                CameraProfileSmoothSpeed = hasCamProf ? camProf.SmoothSpeed : 8f,
                CameraProfileFocusSmoothTime = hasCamProf ? camProf.FocusSmoothTime : 0.08f,
                PrisonerCount = _prison.Count,
                PrisonStatus = _prison.Count > 0 ? $"Incarcerated ({_prison.SentenceCount} active sentence)" : "Free",
                InVehicle = _inVehicle,
                VehicleHp = MathF.Round(_vehicleHp, 1),
                VehicleMaxHp = _vehicleMaxHp,
                VehicleArmourLevel = _vehicleArmourLvl,
                VehicleSummary = _vehicleSummary,
                MountedHorse = _mounted,
                HorseGait = _horse.Gait.ToString(),
                HorseSpeedMps = MathF.Round(_horse.Speed, 1),
                HorseStamina = MathF.Round(_horse.Stamina, 1),
                HorseHp = MathF.Round(_horseHp, 1),
                RidingSummary = _ridingSummary,
                LandscapeEstimate = _landscapeEstimate,
                FactionStandings = new Dictionary<string, int>(_factions),
                PerceptionActivePairs = _awareness.Count,
                MaxAwareness01 = MathF.Round(_awareness.MaxValueForTarget(1), 2),
                LastSocialLine = _lastSocial
            };
        }

        private void RefreshWantedDispatch()
        {
            if (_wantedStars <= 0) { _wantedDispatch = "Clear"; _officerDecision = "None"; return; }
            DispatchPlanner.TryWave(_wantedStars, _wantedTuning, out var plan);
            var dec = OfficerDecisionModel.Decide(new OfficerSituation { Stars = _wantedStars, DistanceToTarget = 20f, HasLineOfSight = true, TargetArmed = _wantedStars >= 3, OfficerHealth01 = 1f }, _wantedTuning);
            _wantedDispatch = $"{plan.Cars} car(s), {plan.Officers} officer(s), ETA {plan.ArrivalSeconds:F0}s (Armed={plan.ArmedResponse})";
            _officerDecision = $"{dec.Action} ({dec.WeaponTier})";
        }
    }
}
