// GodotFactionPatrolAndWantedSystem.cs — Milestone G36 core system: 4 themed Faction Outposts around
// real settlements, 6 Roaming Faction Patrols along town routes, G27 LootTheftRules integration,
// Tier-1 Zombera.Wanted / Zombera.Prison / Zombera.Economy escalation, arrest, bail & escape.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Zombera.Economy;
using Zombera.Factions;
using Zombera.Prison;
using Zombera.Wanted;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotFactionPatrolAndWantedSystem
    {
        private const int MaxStaticOutpostBoxes = 320;
        private const int MaxDynamicPatrolBoxes = 160;
        private const float LosDetectRangeM = 58f;
        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly PrisonerKey PlayerPrisonerKey = new(PrisonerKind.Person, 0UL, 1UL);

        private readonly List<FactionOutpostDescriptor> _outposts = new(4);
        private readonly List<RoamingPatrolSquad> _patrols = new(12);
        private readonly List<DialogueNpcProfile> _npcs = new(6);
        private readonly Dictionary<string, DialogueNpcProfile> _npcById = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _factionRep = new(StringComparer.OrdinalIgnoreCase)
        {
            [FactionRoster.Government] = -10,
            [FactionRoster.Ironhaven] = -15,
            [FactionRoster.Scavengers] = -20,
            [FactionRoster.Traders] = -5,
            [FactionRoster.Bandits] = -80
        };
        private readonly List<string> _recruitedSurvivors = new(8);
        private readonly List<string> _activeQuests = new(8);
        private readonly List<(Transform3D Xform, Color Col)> _staticBoxes = new(256);

        private readonly WantedTuning _wantedTuning = WantedTuning.CreateDefault();
        private readonly PrisonTuning _prisonTuning = new();
        private readonly FactionStandingTuning _standingTuning = new();
        private readonly PrisonBook _prisonBook = new();
        private readonly WantedPrisonState _wanted = new();

        private ZomberaMain _host;
        private LoadedWorldSimScene _scene;
        private GameSimWorldHost _simHost;
        private Vector2 _cityCenter;

        private MultiMesh _outpostMm;
        private MultiMeshInstance3D _outpostNode;
        private MultiMesh _patrolMm;
        private MultiMeshInstance3D _patrolNode;

        private float _simClockSec;
        private double _simGameHours = 8.5;
        private int _localCashBalance = 1800;
        private int _tradeDiscountPct;
        private int _patrolDynamicIdx;
        private string _trackedLootId = "";
        private int _trackedLootCount = -1;
        private int _lastSyncedSimStars;
        private int _lastSyncedSimHeat;
        private float _simWantedPollTimer;

        public IReadOnlyList<FactionOutpostDescriptor> Outposts => _outposts;
        public IReadOnlyList<RoamingPatrolSquad> Patrols => _patrols;
        public IReadOnlyList<DialogueNpcProfile> Npcs => _npcs;
        public WantedPrisonState WantedState => _wanted;
        public int TradeDiscountPct => _tradeDiscountPct;
        public int PlayerCash => GetPlayerCash();
        public IReadOnlyList<string> RecruitedSurvivors => _recruitedSurvivors;
        public IReadOnlyList<string> ActiveQuests => _activeQuests;

        public void Initialize(ZomberaMain host, LoadedWorldSimScene scene, GameSimWorldHost simHost, Vector2 cityCenter)
        {
            _host = host; _scene = scene; _simHost = simHost; _cityCenter = cityCenter;
            _lastSyncedSimStars = 0; _lastSyncedSimHeat = 0; _simWantedPollTimer = 0f;
            _outposts.Clear(); _patrols.Clear(); _npcs.Clear(); _npcById.Clear(); _staticBoxes.Clear();

            PlaceFourFactionOutposts();
            BuildMilitaryOutpostProps(host);
            BuildOutpostMultiMesh(host);
            BuildDefaultNpcRoster();
            TuneWaryDialogueThresholds();
            SpawnSixRoamingPatrols();
            BuildPatrolMultiMesh(host);
            InitializeOutpostGuardsAndTorches(host);
            SyncDynamicPatrolMultiMesh();
            SyncAnimatedGuardsAndTorches(new Vector3(cityCenter.X, SampleTerrainY(cityCenter.X, cityCenter.Y), cityCenter.Y));
        }

        public void Dispose()
        {
            DisposeMilitaryOutpostProps();
            DisposeOutpostGuardsAndTorches();
            if (_outpostNode != null && GodotObject.IsInstanceValid(_outpostNode)) _outpostNode.QueueFree();
            if (_patrolNode != null && GodotObject.IsInstanceValid(_patrolNode)) _patrolNode.QueueFree();
            _outpostNode = null; _outpostMm = null;
            _patrolNode = null; _patrolMm = null;
        }

        public int GetReputation(string factionId)
        {
            var key = FactionRoster.CanonicalId(factionId);
            return _factionRep.TryGetValue(key, out var r) ? r : FactionRoster.GetDefaultStanding(key);
        }

        public bool TryGetOutpostForFaction(string factionId, out FactionOutpostDescriptor outpost)
        {
            var key = FactionRoster.CanonicalId(factionId);
            for (var i = 0; i < _outposts.Count; i++)
                if (string.Equals(_outposts[i].FactionId, key, StringComparison.OrdinalIgnoreCase))
                { outpost = _outposts[i]; return true; }
            outpost = null;
            return false;
        }

        public string GetLeaderNpcIdForFaction(string factionId) =>
            TryGetOutpostForFaction(factionId, out var op) ? op.LeaderNpcId : "";

        private void TuneWaryDialogueThresholds()
        {
            // Keep wary starting standings (-5..-20) compatible with opening trade & security contract dialogue.
            if (_npcs.Count > 2 && _npcs[2].Nodes.TryGetValue("trade_branch", out var tb) && tb.Choices.Length > 0)
            {
                tb.Choices[0].RequiredValue = -10;
                tb.Choices[0].Label = "Negotiate 20% Trade Terms [REP -10+]";
                tb.Choices[0].FailReason = "Need Free Traders Rep >= -10.";
            }
            if (_npcs.Count > 0 && _npcs[0].Nodes.TryGetValue("root", out var govRoot) && govRoot.Choices.Length > 2)
            {
                govRoot.Choices[2].RequiredValue = -15;
                govRoot.Choices[2].Label = "Request Security Contract [REP -15+]";
            }
        }

        public DialogueNpcProfile GetNpc(string npcId) =>
            !string.IsNullOrEmpty(npcId) && _npcById.TryGetValue(npcId, out var n) ? n : null;

        public DialogueNpcProfile FindNearestNpc(Vector3 playerPos, float maxDistM = 18f, bool friendlyOnly = false)
        {
            DialogueNpcProfile best = null;
            var bestSq = maxDistM * maxDistM;
            for (var i = 0; i < _npcs.Count; i++)
            {
                var n = _npcs[i];
                if (friendlyOnly && GetReputation(n.FactionId) <= -50) continue;
                var dx = n.WorldPos.X - playerPos.X;
                var dz = n.WorldPos.Z - playerPos.Z;
                var dSq = dx * dx + dz * dz;
                if (dSq <= bestSq) { bestSq = dSq; best = n; }
            }
            return best;
        }

        public void Tick(float dt, Vector3 playerPos, GodotWorldLootSystem worldLoot = null)
        {
            if (dt <= 0f) return;
            _simClockSec += dt;
            _simGameHours += (dt / 3600.0) * 30.0;

            var playerXZ = new Vector2(playerPos.X, playerPos.Z);
            SyncWantedFromSimHost(dt, playerXZ);
            PollLootTheft(worldLoot, playerPos);
            TickPatrols(dt, playerXZ);
            TickOutpostGuards(dt, playerXZ);
            TickWantedAndPrison(dt, playerXZ);
            SyncDynamicPatrolMultiMesh();
            SyncAnimatedGuardsAndTorches(playerPos);
        }

        public void ReportTheftFromLoot(WorldLootContainer entry, Vector3 pos)
        {
            if (entry == null) return;
            var decision = entry.TheftDecision.IsTheft
                ? entry.TheftDecision
                : LootTheftRules.Decide(entry.CorpseVictimPersonId, "", entry.IsCorpse);
            if (!decision.IsTheft) return;
            ReportCrime(CrimeKind.ContainerTheft, $"Stolen goods from {entry.DisplayName}", new Vector2(pos.X, pos.Z));
        }

        public void ReportCrime(CrimeKind crime, string summary = "", Vector2? locationXZ = null)
            => ApplyCrimeCore(crime, summary, locationXZ ?? _cityCenter, syncToSimHost: true);

        private void ApplyCrimeCore(CrimeKind crime, string summary, Vector2 loc, bool syncToSimHost)
        {
            if (!CrimeCatalog.IsCrime(crime)) return;
            var minHeat = crime is CrimeKind.Assault or CrimeKind.AssaultPolice or CrimeKind.Murder ? 45 : 15;
            var baseHeat = Math.Max(minHeat, CrimeCatalog.BaseHeat(crime, _wantedTuning));
            var prevStars = _wanted.WantedLevel;

            _wanted.Heat = StarThresholds.ClampHeat(_wanted.Heat + baseHeat, _wantedTuning);
            var newStars = Math.Clamp(Math.Max(StarThresholds.StarsFor(_wanted.Heat, _wantedTuning), _wanted.Heat >= 40 ? 2 : 1), 1, 5);
            var bountyAdd = Math.Max(250, baseHeat * 15);
            _wanted.WantedLevel = newStars; _wanted.BountyAmount += bountyAdd;
            _wanted.BailAmount = Math.Max(_wantedTuning.FinePerStar * newStars, _wanted.BountyAmount);
            _wanted.ResponseTier = TierForStars(newStars); _wanted.HasLineOfSight = true;
            _wanted.LosCooldownSec = CooldownModel.StepSeconds(newStars, _wantedTuning);
            _wanted.LastStatusMessage = $"{crime} -> {newStars}★ ({_wanted.ResponseTier})";

            _wanted.CrimeLog.Add(new WantedCrimeEntry { Crime = crime, HeatAdded = baseHeat, BountyAdded = bountyAdd, TimestampSec = _simClockSec, LocationXZ = loc, Summary = string.IsNullOrWhiteSpace(summary) ? crime.ToString() : summary });
            if (_wanted.CrimeLog.Count > 24) _wanted.CrimeLog.RemoveAt(0);

            var lawDelta = CrimeCatalog.LawStandingDelta(crime, _wantedTuning);
            AdjustReputation(FactionRoster.Government, lawDelta != 0 ? lawDelta : -4);
            UpdateOfficerDecision(loc, loc);
            if (newStars > prevStars || _wanted.ActiveResponseUnits == 0) EnsureResponseUnitsForTier(loc);
            if (syncToSimHost)
            {
                SyncWantedToSimHost("wanted.commit", crime.ToString());
                if (newStars >= 2 && (_simHost?.GetPlaytestState()?.WorldMeta?.WantedStars ?? 0) < 2)
                    SyncWantedToSimHost("wanted.commit", crime.ToString());
                RecordSimWantedWatermark();
            }
            RefreshWantedHudImmediate(loc);
        }

        public void ClearWanted(string reason = "Wanted cleared", bool syncToSimHost = true)
        {
            _prisonBook.Remove(PlayerPrisonerKey); _prisonBook.RemoveSentence(PlayerPrisonerKey);
            _wanted.IsImprisoned = false; _wanted.SentenceSec = 0f;
            _wanted.WantedLevel = 0; _wanted.Heat = 0; _wanted.BountyAmount = 0; _wanted.BailAmount = 0;
            _wanted.ResponseTier = WantedResponseTier.None; _wanted.OfficerAction = OfficerAction.Despawn;
            _wanted.HasLineOfSight = false; _wanted.LosCooldownSec = 0f; _wanted.LastStatusMessage = reason;
            ClearResponseUnits();
            if (syncToSimHost) SyncWantedToSimHost("wanted.clear", "");
            _lastSyncedSimStars = 0; _lastSyncedSimHeat = 0;
            RefreshWantedHudImmediate(_cityCenter);
        }

        public bool SurrenderOrArrest(float sentenceSecOverride = -1f)
        {
            if (_wanted.WantedLevel <= 0 && _wanted.BountyAmount <= 0) return false;
            var stars = Math.Max(1, _wanted.WantedLevel);
            var stop = PoliceStopModel.Resolve(PoliceStopOption.Surrender, true, stars, true, 0, _wantedTuning);
            var jailHours = MathF.Max(_wantedTuning.DetentionHours, stop.JailHours > 0f ? stop.JailHours : stars * _wantedTuning.JailHoursPerStar);
            var sentenceSec = sentenceSecOverride > 0f ? sentenceSecOverride : jailHours * 15f;

            var rec = new PrisonerRecord
            {
                Key = PlayerPrisonerKey, HoldSite = HoldSiteKind.GovernmentSite,
                Restraint = RestraintQuality.Q2, Hunger01 = 0.2f, Mood01 = 0.55f,
                HpFraction = 1f, Awake = true, Labour = false, KnownBounty = _wanted.BountyAmount
            };
            _prisonBook.Remove(PlayerPrisonerKey);
            _prisonBook.RemoveSentence(PlayerPrisonerKey);
            _prisonBook.Add(in rec);
            _prisonBook.AddSentence(new PrisonBook.SentenceRecord
            {
                Key = PlayerPrisonerKey, GovernmentSiteId = 1UL, ReleaseAtGameHour = _simGameHours + jailHours
            });

            _wanted.IsImprisoned = true;
            _wanted.SentenceSec = sentenceSec;
            _wanted.BailAmount = Math.Max(250, Math.Max(_wanted.BountyAmount, stars * _wantedTuning.FinePerStar));
            _wanted.HasLineOfSight = false;
            _wanted.LosCooldownSec = 0f;
            _wanted.LastStatusMessage = $"Arrested — {sentenceSec:F0}s sentence or {_wanted.FormatBailCash()} bail";
            ClearResponseUnits();
            return true;
        }

        public bool PayBail(bool allowCredit = false)
        {
            if (!_wanted.IsImprisoned && _wanted.WantedLevel <= 0 && _wanted.BountyAmount <= 0) return false;
            var cost = Math.Max(0, _wanted.IsImprisoned ? _wanted.BailAmount : _wanted.BountyAmount);
            if (!allowCredit && GetPlayerCash() < cost) return false;

            SpendCash(cost);
            AdjustReputation(FactionRoster.Government, _wantedTuning.LawStandingFinePaid);
            ClearWanted($"Cleared via ${CashFormat.Compact(cost)} bail", syncToSimHost: true);
            return true;
        }

        public bool AttemptPrisonEscape(int stealthSkill = 5)
        {
            if (!_wanted.IsImprisoned) return false;
            var breakP = PrisonRules.BreakRestraintChance(RestraintQuality.Q2, _prisonTuning);
            var catchP = PrisonRules.CatchChance(35, new PrisonerSkills { Stealth = stealthSkill * 10, Agility = stealthSkill * 8 }, _prisonTuning);
            if (breakP < 0.15f || catchP >= 0.75f)
            {
                _wanted.SentenceSec += 15f;
                _wanted.LastStatusMessage = "Escape thwarted (+15s added to sentence)";
                return false;
            }
            _prisonBook.Remove(PlayerPrisonerKey);
            _prisonBook.RemoveSentence(PlayerPrisonerKey);
            _wanted.IsImprisoned = false;
            _wanted.SentenceSec = 0f;
            ReportCrime(CrimeKind.AssaultPolice, "Broke out of government custody");
            return true;
        }

        private void TickPatrols(float dt, Vector2 playerXZ)
        {
            for (var i = 0; i < _patrols.Count; i++) StepSinglePatrol(_patrols[i], dt, playerXZ);
        }

        private void StepSinglePatrol(RoamingPatrolSquad sq, float dt, Vector2 playerXZ)
        {
            if (sq.Waypoints == null || sq.Waypoints.Length == 0) return;
            var distToPlayer = (sq.PositionXZ - playerXZ).Length();
            var pursuingLaw = sq.IsResponseUnit || (sq.FactionId == FactionRoster.Government && _wanted.WantedLevel > 0 && !_wanted.IsImprisoned && distToPlayer < 90f);
            var banditAlert = sq.FactionId == FactionRoster.Bandits && distToPlayer < 45f && RoamingEncounterRules.Engages(FactionRelation.Hostile, 1.0f, 0.9f);
            var chasing = pursuingLaw || banditAlert;

            sq.State = pursuingLaw ? (_wanted.WantedLevel >= 3 ? PatrolSquadState.Engage : PatrolSquadState.Pursuit)
                : banditAlert ? PatrolSquadState.Investigate : PatrolSquadState.Patrol;
            var target = chasing ? playerXZ : sq.Waypoints[sq.CurrentWaypointIndex % sq.Waypoints.Length];
            var delta = target - sq.PositionXZ;
            var dist = delta.Length();
            if (dist < (chasing ? 5.5f : 3.0f))
            {
                if (!chasing) sq.CurrentWaypointIndex = (sq.CurrentWaypointIndex + 1) % sq.Waypoints.Length;
                return;
            }
            var dir = delta / dist;
            sq.PositionXZ += dir * MathF.Min(dist, (chasing ? sq.SpeedMps * 1.25f : sq.SpeedMps) * dt);
            sq.YawRad = MathF.Atan2(dir.X, dir.Y);
        }

        private void TickWantedAndPrison(float dt, Vector2 playerXZ)
        {
            if (_wanted.IsImprisoned)
            {
                _wanted.SentenceSec = MathF.Max(0f, _wanted.SentenceSec - dt);
                if (_wanted.SentenceSec <= 0f) PayBail(allowCredit: true);
                return;
            }
            if (_wanted.WantedLevel <= 0) return;

            var minOfficerDist = FindNearestLawUnitDist(playerXZ);
            _wanted.HasLineOfSight = minOfficerDist <= LosDetectRangeM;
            UpdateOfficerDecision(playerXZ, playerXZ + new Vector2(minOfficerDist, 0f));
            if (_wanted.HasLineOfSight) { _wanted.LosCooldownSec = CooldownModel.StepSeconds(_wanted.WantedLevel, _wantedTuning); return; }

            _wanted.LosCooldownSec -= dt;
            if (_wanted.LosCooldownSec > 0f) return;
            _wanted.WantedLevel = Math.Max(0, _wanted.WantedLevel - 1);
            _wanted.Heat = StarThresholds.ThresholdFor(_wanted.WantedLevel, _wantedTuning);
            _wanted.ResponseTier = TierForStars(_wanted.WantedLevel);
            _wanted.LosCooldownSec = _wanted.WantedLevel > 0 ? CooldownModel.StepSeconds(_wanted.WantedLevel, _wantedTuning) : 0f;
            if (_wanted.WantedLevel == 0) { ClearResponseUnits(); _wanted.LastStatusMessage = "Evaded pursuit"; }
        }

        private void PollLootTheft(GodotWorldLootSystem worldLoot, Vector3 playerPos)
        {
            var open = worldLoot?.OpenContainer;
            if (open == null) { _trackedLootId = ""; _trackedLootCount = -1; return; }
            var cnt = open.Container?.Contents?.Count ?? 0;
            if (open.Id == _trackedLootId && _trackedLootCount > cnt && open.TheftDecision.IsTheft)
                ReportTheftFromLoot(open, playerPos);
            _trackedLootId = open.Id;
            _trackedLootCount = cnt;
        }

        private void EnsureResponseUnitsForTier(Vector2 targetXZ)
        {
            ClearResponseUnits();
            var stars = _wanted.WantedLevel;
            if (stars <= 0) return;
            DispatchPlanner.TryWave(stars, _wantedTuning, out _);
            var count = stars >= 5 ? 3 : stars >= 3 ? 2 : 1;
            for (var i = 0; i < count; i++)
            {
                var a = i * 2.1f + 0.5f;
                _patrols.Add(new RoamingPatrolSquad
                {
                    PatrolId = $"RESP-{_wanted.ResponseTier}-{i + 1}", FactionId = FactionRoster.Government,
                    IsCruiser = stars >= 2, IsResponseUnit = true, Waypoints = new[] { targetXZ },
                    MemberOffsets = new[] { Vector2.Zero, new Vector2(-1.4f, -1.6f) },
                    PositionXZ = targetXZ + new Vector2(MathF.Cos(a) * 44f, MathF.Sin(a) * 44f),
                    SpeedMps = stars >= 3 ? 11.5f : 8.8f, State = stars >= 3 ? PatrolSquadState.Engage : PatrolSquadState.Pursuit
                });
            }
            _wanted.ActiveResponseUnits = count;
        }

        private void ClearResponseUnits()
        {
            for (var i = _patrols.Count - 1; i >= 0; i--)
                if (_patrols[i].IsResponseUnit) _patrols.RemoveAt(i);
            _wanted.ActiveResponseUnits = 0;
        }

        private void UpdateOfficerDecision(Vector2 playerXZ, Vector2 nearestUnitXZ)
        {
            var sit = new OfficerSituation
            {
                Stars = _wanted.WantedLevel, DistanceToTarget = (playerXZ - nearestUnitXZ).Length(),
                HasLineOfSight = _wanted.HasLineOfSight, TargetArmed = _wanted.WantedLevel >= 3, OfficerHealth01 = 1f
            };
            _wanted.OfficerAction = OfficerDecisionModel.Decide(in sit, _wantedTuning).Action;
        }

        private float FindNearestLawUnitDist(Vector2 playerXZ)
        {
            var best = float.MaxValue;
            for (var i = 0; i < _patrols.Count; i++)
                if (_patrols[i].FactionId == FactionRoster.Government)
                    best = MathF.Min(best, (_patrols[i].PositionXZ - playerXZ).Length());
            return best;
        }

        private void AdjustReputation(string factionId, int delta)
        {
            var key = FactionRoster.CanonicalId(factionId);
            var step = delta == 0 ? FactionStandingMath.Delta(_standingTuning, StandingEventKind.ZombiesCleared, "other", FactionRank.RankAndFile) : delta;
            _factionRep[key] = Math.Clamp(GetReputation(key) + step, -100, 100);
        }

        private void SyncWantedFromSimHost(float dt, Vector2 playerXZ)
        {
            if (_simHost == null) return;
            var ovStars = _host?.LastFrame?.PlaytestOverlay?.WantedStars ?? -1;
            _simWantedPollTimer -= dt;
            if ((ovStars < 0 || ovStars == _lastSyncedSimStars) && _simWantedPollTimer > 0f) return;
            _simWantedPollTimer = 0.20f;

            var meta = _simHost.GetPlaytestState()?.WorldMeta;
            if (meta == null) return;
            if (meta.WantedStars > _lastSyncedSimStars || meta.WantedHeat > _lastSyncedSimHeat)
            {
                ApplyCrimeCore(CrimeKind.Assault, "Reported Assault", playerXZ, syncToSimHost: false);
                _wanted.Heat = StarThresholds.ClampHeat(Math.Max(_wanted.Heat, Math.Max(45, meta.WantedHeat)), _wantedTuning);
                _wanted.WantedLevel = Math.Clamp(Math.Max(_wanted.WantedLevel, Math.Max(meta.WantedStars, 2)), 1, 5);
                _wanted.BountyAmount = Math.Max(_wanted.BountyAmount, Math.Max(250, _wanted.Heat * 15));
                _wanted.ResponseTier = TierForStars(_wanted.WantedLevel);
                if (meta.WantedStars < 2) SyncWantedToSimHost("wanted.commit", "Assault");
                RecordSimWantedWatermark();
                RefreshWantedHudImmediate(playerXZ);
            }
            else if (meta.WantedStars == 0 && meta.WantedHeat == 0 && (_lastSyncedSimStars > 0 || _lastSyncedSimHeat > 0))
            {
                ClearWanted("Cleared by law dispatch", syncToSimHost: false);
            }
        }

        private void RecordSimWantedWatermark()
        {
            var meta = _simHost?.GetPlaytestState()?.WorldMeta;
            if (meta != null) { _lastSyncedSimStars = meta.WantedStars; _lastSyncedSimHeat = meta.WantedHeat; }
        }

        private void RefreshWantedHudImmediate(Vector2 loc) =>
            _host?.NpcDialogueOverlay?.UpdateHud(0f, new Vector3(loc.X, SampleTerrainY(loc.X, loc.Y), loc.Y), isPlaying: true, hideHud: _host.HideHud);

        private void SyncWantedToSimHost(string action, string crime)
        {
            if (_simHost == null) return;
            try
            {
                var req = new PlaytestActionRequest { Action = action };
                if (!string.IsNullOrEmpty(crime)) req.Args["crime"] = JsonDocument.Parse($"\"{crime}\"").RootElement.Clone();
                _simHost.ExecutePlaytestAction(req);
            }
            catch { /* Optional sync when PlaytestHost not warmed */ }
        }

        public bool TrySpendCash(int amount)
        {
            var cost = Math.Max(0, amount);
            if (GetPlayerCash() < cost) return false;
            SpendCash(cost);
            return true;
        }

        private int GetPlayerCash() => Math.Max(_localCashBalance, _simHost?.GetPlaytestState()?.Inventory?.Cash ?? 0);
        private void SpendCash(int amount) => _localCashBalance = Math.Max(0, _localCashBalance - Math.Max(0, amount));
        private int CountBasePatrols() { var c = 0; for (var i = 0; i < _patrols.Count; i++) if (!_patrols[i].IsResponseUnit) c++; return c; }
        private float SampleTerrainY(float x, float z) => _scene?.Terrain != null ? _scene.Terrain.Sample(x, z) : 0f;

        private static WantedResponseTier TierForStars(int stars) => stars switch
        {
            <= 0 => WantedResponseTier.None,
            1 => WantedResponseTier.LocalOfficer,
            2 => WantedResponseTier.CruiserUnit,
            3 or 4 => WantedResponseTier.SWAT,
            _ => WantedResponseTier.NationalGuard
        };
    }
}
