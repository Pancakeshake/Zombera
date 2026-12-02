// GodotMissionsAndTakedownSystem.cs — Milestone G46: Multi-stage world-anchored mission
// contracts ([F5]) with G30 Waypoint sync & persistence, behind-back stealth takedowns
// (G39 StealthAudio crouch + angle evaluation), and NPC pickpocketing with G36 Wanted escalation.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Zombera.Economy;
using Zombera.Wanted;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike.Missions
{
    public sealed class GodotMissionsAndTakedownSystem
    {
        public const float TakedownMaxRangeM = 2.1f;
        public const float BehindBackMinAngleDeg = 115f;
        public const float PickpocketMaxRangeM = 3.2f;

        private static readonly (string ItemId, int Qty)[] PocketLootTable =
            { ("med_bandage", 1), ("ammo_9mm", 12), (EconomyIds.CurrencyCash, 45), ("med_splint", 1) };

        private readonly List<MissionContract> _contracts = new(4);
        private readonly Dictionary<string, MissionContract> _byId = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _completedIds = new(8);
        private readonly List<string> _opsLog = new(16);

        private ZomberaMain _host;
        private MissionContract _activeContract;
        private int _totalCashEarned, _totalRepEarned, _totalTakedowns, _totalPickpockets, _totalPickpocketFumbles;

        public IReadOnlyList<MissionContract> Contracts => _contracts;
        public IReadOnlyList<string> OpsLog => _opsLog;
        public IReadOnlyList<string> CompletedContractIds => _completedIds;
        public MissionContract ActiveContract => _activeContract;
        public int TotalCashEarned => _totalCashEarned;
        public int TotalFactionRepEarned => _totalRepEarned;
        public int TotalTakedowns => _totalTakedowns;
        public int TotalPickpockets => _totalPickpockets;
        public string LastStatusMessage { get; private set; } = "4 regional contracts available [F5].";

        public void Initialize(ZomberaMain host) { _host = host; BuildWorldAnchoredContracts(); LogOps("OPS BOARD ONLINE — 4 regional contracts posted."); }

        public void Dispose() { _contracts.Clear(); _byId.Clear(); _completedIds.Clear(); _opsLog.Clear(); _activeContract = null; }

        public void Tick(float dt, Vector3 playerPos)
        {
            if (dt <= 0f || _activeContract == null || _activeContract.State != MissionContractState.Active) return;
            var stage = _activeContract.CurrentStage;
            if (stage == null || stage.Completed) return;

            if (stage.Kind == MissionStageKind.GoToLocation || stage.Kind == MissionStageKind.EscortReturn)
            {
                var dx = playerPos.X - stage.TargetPos.X;
                var dz = playerPos.Z - stage.TargetPos.Z;
                if (dx * dx + dz * dz <= stage.RadiusMeters * stage.RadiusMeters)
                    AdvanceCurrentStage(1);
            }
        }

        public bool AcceptContract(string contractId)
        {
            if (string.IsNullOrWhiteSpace(contractId) || !_byId.TryGetValue(contractId.Trim(), out var contract)) return false;
            if (contract.State == MissionContractState.Completed) return false;

            if (_activeContract != null && _activeContract != contract && _activeContract.State == MissionContractState.Active)
                _activeContract.State = MissionContractState.Available;

            _activeContract = contract;
            _activeContract.State = MissionContractState.Active;
            SyncWaypointToActiveStage();
            LastStatusMessage = $"Contract accepted: {contract.Title}";
            LogOps($"ACCEPTED: {contract.Title} [{FactionRoster.GetDisplayName(contract.FactionId)}]");
            return true;
        }

        public bool PlotContractWaypoint(string contractId)
        {
            if (string.IsNullOrWhiteSpace(contractId) || !_byId.TryGetValue(contractId.Trim(), out var contract))
                return false;
            var stage = contract.CurrentStage ?? (contract.Stages.Count > 0 ? contract.Stages[0] : null);
            if (stage == null || _host?.Waypoints == null) return false;
            _host.Waypoints.SetWaypointXZ(stage.TargetPos.X, stage.TargetPos.Z, $"[OP] {stage.Title}", "Mission");
            LastStatusMessage = $"GPS Waypoint plotted -> {stage.Title}";
            LogOps($"GPS PLOTTED: {stage.Title}");
            return true;
        }

        public string GetStealthContextPrompt(Vector3 playerPos)
        {
            var zombies = _host?.LastFrame?.Zombies;
            if (zombies != null)
            {
                float r2 = (TakedownMaxRangeM + 0.8f) * (TakedownMaxRangeM + 0.8f);
                for (int i = 0; i < zombies.Count; i++)
                {
                    float dx = zombies[i].X - playerPos.X, dz = zombies[i].Z - playerPos.Z;
                    if (dx * dx + dz * dz <= r2)
                        return "[Shift+T] STEALTH TAKEDOWN";
                }
            }

            var npc = _host?.FactionsWanted?.FindNearestNpc(playerPos, PickpocketMaxRangeM);
            if (npc != null) return $"[P] PICKPOCKET {npc.Name.ToUpperInvariant()}";
            return "";
        }

        public bool ReportObjectiveProgress(MissionStageKind kind, int delta = 1)
        {
            if (_activeContract == null || _activeContract.State != MissionContractState.Active || delta <= 0) return false;
            var stage = _activeContract.CurrentStage;
            if (stage == null || stage.Completed || stage.Kind != kind) return false;
            return AdvanceCurrentStage(delta);
        }

        public MissionSaveRecord CaptureSaveRecord() => new()
        {
            ActiveContractId = _activeContract?.ContractId ?? "",
            ActiveStageIndex = _activeContract?.CurrentStageIndex ?? 0,
            ActiveStageCount = _activeContract?.CurrentStage?.CurrentCount ?? 0,
            CompletedContractIds = new List<string>(_completedIds),
            TotalCashEarned = _totalCashEarned,
            TotalFactionRepEarned = _totalRepEarned,
            TotalTakedowns = _totalTakedowns,
            TotalPickpockets = _totalPickpockets
        };

        public string SerializeStateJson() => JsonSerializer.Serialize(CaptureSaveRecord());

        public bool RestoreSaveRecord(MissionSaveRecord rec)
        {
            if (rec == null) return false;
            _completedIds.Clear();
            _opsLog.Clear();
            _activeContract = null;
            for (var i = 0; i < _contracts.Count; i++) ResetContract(_contracts[i]);

            if (rec.CompletedContractIds != null)
            {
                for (var i = 0; i < rec.CompletedContractIds.Count; i++)
                {
                    var cid = rec.CompletedContractIds[i];
                    if (!_byId.TryGetValue(cid, out var done)) continue;
                    done.State = MissionContractState.Completed;
                    done.CurrentStageIndex = done.Stages.Count;
                    for (var s = 0; s < done.Stages.Count; s++) { done.Stages[s].Completed = true; done.Stages[s].CurrentCount = done.Stages[s].RequiredCount; }
                    if (!_completedIds.Contains(cid)) _completedIds.Add(cid);
                }
            }

            _totalCashEarned = rec.TotalCashEarned;
            _totalRepEarned = rec.TotalFactionRepEarned;
            _totalTakedowns = rec.TotalTakedowns;
            _totalPickpockets = rec.TotalPickpockets;

            if (!string.IsNullOrWhiteSpace(rec.ActiveContractId) && _byId.TryGetValue(rec.ActiveContractId, out var active) && active.State != MissionContractState.Completed)
            {
                _activeContract = active;
                active.State = MissionContractState.Active;
                active.CurrentStageIndex = Math.Clamp(rec.ActiveStageIndex, 0, Math.Max(0, active.Stages.Count - 1));
                for (var s = 0; s < active.CurrentStageIndex; s++) { active.Stages[s].Completed = true; active.Stages[s].CurrentCount = active.Stages[s].RequiredCount; }
                if (active.CurrentStage != null) active.CurrentStage.CurrentCount = Math.Clamp(rec.ActiveStageCount, 0, active.CurrentStage.RequiredCount);
                SyncWaypointToActiveStage();
            }
            return true;
        }

        public TakedownAttemptResult AttemptStealthTakedown(
            Vector3 playerPos, Vector3 targetPos, Vector3 targetForward, bool targetAlerted,
            TakedownKind kind = TakedownKind.KnifeStab, bool? crouchedOverride = null)
        {
            var isCrouched = crouchedOverride ?? (_host?.StealthAudio?.CurrentStance == PlayerStance.Crouched);
            var horizDist = new Vector2(playerPos.X - targetPos.X, playerPos.Z - targetPos.Z).Length();
            var fwd2 = new Vector2(targetForward.X, targetForward.Z);
            if (fwd2.LengthSquared() < 1e-4f) fwd2 = new Vector2(0f, 1f);
            fwd2 = fwd2.Normalized();

            var toPlayer = new Vector2(playerPos.X - targetPos.X, playerPos.Z - targetPos.Z);
            var angleDeg = toPlayer.LengthSquared() < 1e-4f ? 180f : Mathf.RadToDeg(MathF.Acos(Math.Clamp(fwd2.Dot(toPlayer.Normalized()), -1f, 1f)));

            if (horizDist > TakedownMaxRangeM)
                return new TakedownAttemptResult(false, kind, TakedownAudioKeys.FailStruggle, false, 0f, angleDeg, "Target out of takedown reach (> 2.1m).");

            if (targetAlerted || angleDeg < 95f || (!isCrouched && angleDeg <= BehindBackMinAngleDeg))
            {
                _host?.OutbreakHeatmap?.TriggerNoiseEvent(targetPos.X, targetPos.Z, 92f, "Takedown Struggle", stepImmediately: false);
                PlayCue("melee_hit");
                LastStatusMessage = $"Takedown failed ({TakedownAudioKeys.FailStruggle}) — target alerted!";
                return new TakedownAttemptResult(false, kind, TakedownAudioKeys.FailStruggle, false, 11.0f, angleDeg,
                    targetAlerted ? "Target alerted — struggle triggered." : "Not positioned behind target (> 115 deg).");
            }

            _totalTakedowns++;
            var sfx = TakedownAudioKeys.ForKind(kind);
            var noise = TakedownAudioKeys.NoiseRadiusFor(kind);
            var lethal = kind == TakedownKind.KnifeStab;
            PlayCue("melee_swing");
            ReportObjectiveProgress(MissionStageKind.ClearZombies, 1);
            LastStatusMessage = $"Silent {kind} ({sfx}) — {(lethal ? "LETHAL" : "SUBDUED")} ({noise:F1}m noise).";
            return new TakedownAttemptResult(true, kind, sfx, lethal, noise, angleDeg, "Behind-back stealth takedown succeeded.");
        }

        public PickpocketAttemptResult AttemptPickpocket(
            string npcId, Vector3 targetPos, int playerSkill, bool isCrouched, float? forcedRoll01 = null)
        {
            var id = string.IsNullOrWhiteSpace(npcId) ? "npc_civilian" : npcId.Trim();
            var chance = Math.Clamp(0.32f + playerSkill * 0.06f + (isCrouched ? 0.22f : -0.10f), 0.12f, 0.94f);
            var roll = forcedRoll01.HasValue ? Math.Clamp(forcedRoll01.Value, 0f, 1f) : DeterministicRoll01(id, _totalPickpockets + _totalPickpocketFumbles + 1);

            if (roll >= chance)
            {
                _totalPickpocketFumbles++;
                _host?.FactionsWanted?.ReportCrime(CrimeKind.FailedPickpocket, $"Caught pickpocketing {id}", new Vector2(targetPos.X, targetPos.Z));
                var ws = _host?.FactionsWanted?.WantedState;
                var stars = ws?.WantedLevel ?? 1;
                var bounty = ws?.BountyAmount ?? 180;
                PlayCue("ui_click");
                LastStatusMessage = $"Pickpocket fumble on {id} — Wanted {stars}* (${bounty} bounty)!";
                return new PickpocketAttemptResult(false, true, id, "", 0, TakedownAudioKeys.PickpocketFumble,
                    CrimeKind.FailedPickpocket, stars, bounty, LastStatusMessage);
            }

            _totalPickpockets++;
            var loot = PocketLootTable[(_totalPickpockets - 1) % PocketLootTable.Length];
            GrantSimItem(loot.ItemId, loot.Qty);
            PlayCue("loot_open");
            LastStatusMessage = $"Pickpocketed {loot.Qty}x {loot.ItemId} from {id} silently.";
            return new PickpocketAttemptResult(true, false, id, loot.ItemId, loot.Qty, TakedownAudioKeys.PickpocketSuccess,
                CrimeKind.None, _host?.FactionsWanted?.WantedState?.WantedLevel ?? 0, _host?.FactionsWanted?.WantedState?.BountyAmount ?? 0, LastStatusMessage);
        }

        public TakedownAttemptResult TryInteractiveTakedown(Vector3 playerPos)
        {
            var zombies = _host?.LastFrame?.Zombies;
            if (zombies != null)
            {
                for (var i = 0; i < zombies.Count; i++)
                {
                    var z = zombies[i];
                    var dx = z.X - playerPos.X; var dz = z.Z - playerPos.Z;
                    if (dx * dx + dz * dz > TakedownMaxRangeM * TakedownMaxRangeM) continue;
                    var zFwd = new Vector3(MathF.Sin(z.Yaw), 0f, MathF.Cos(z.Yaw));
                    return AttemptStealthTakedown(playerPos, new Vector3(z.X, playerPos.Y, z.Z), zFwd, targetAlerted: false);
                }
            }
            return new TakedownAttemptResult(false, TakedownKind.KnifeStab, TakedownAudioKeys.FailStruggle, false, 0f, 0f, "No takedown target within 2.1m.");
        }

        public PickpocketAttemptResult TryInteractivePickpocket(Vector3 playerPos)
        {
            var npc = _host?.FactionsWanted?.FindNearestNpc(playerPos, PickpocketMaxRangeM);
            var isCrouched = _host?.StealthAudio?.CurrentStance == PlayerStance.Crouched;
            if (npc == null)
                return new PickpocketAttemptResult(false, false, "", "", 0, "", CrimeKind.None, 0, 0, "No NPC within pickpocket range (3.2m).");
            return AttemptPickpocket(npc.NpcId, npc.WorldPos, playerSkill: 5, isCrouched: isCrouched);
        }

        public MissionsTakedownSelfTestResult RunHeadlessSelfTest()
        {
            var contractsOk = _contracts.Count == 4;
            var prevWpHad = _host?.Waypoints?.HasWaypoint == true;
            var prevWpPos = _host?.Waypoints?.WorldPos ?? Vector3.Zero;
            var prevWpLbl = _host?.Waypoints?.Label ?? "";

            // 1. Multi-stage mission progression + G30 waypoint sync + JSON persistence
            var stageFlowOk = false;
            var waypointSyncOk = false;
            if (AcceptContract("contract_hospital_clear"))
            {
                var s0 = _activeContract.CurrentStage;
                waypointSyncOk = _host?.Waypoints != null && _host.Waypoints.HasWaypoint
                    && new Vector2(_host.Waypoints.WorldPos.X - s0.TargetPos.X, _host.Waypoints.WorldPos.Z - s0.TargetPos.Z).Length() < 1.5f;
                Tick(0.1f, s0.TargetPos); // Stage 0 GoToLocation arrival
                var s1 = _activeContract.CurrentStage;
                var wpMoved = _host?.Waypoints != null && s1 != null && _host.Waypoints.Label.Contains(s1.Title, StringComparison.OrdinalIgnoreCase);
                waypointSyncOk &= wpMoved;

                var snapJson = SerializeStateJson();
                var roundTrip = JsonSerializer.Deserialize<MissionSaveRecord>(snapJson);
                var repBefore = _totalRepEarned; var cashBefore = _totalCashEarned;
                ReportObjectiveProgress(MissionStageKind.ClearZombies, 4);
                ReportObjectiveProgress(MissionStageKind.RecoverItem, 1);
                stageFlowOk = _contracts[0].IsComplete && _totalCashEarned > cashBefore && _totalRepEarned > repBefore
                    && roundTrip != null && roundTrip.ActiveStageIndex == 1;
            }

            // 2. Behind-back silent takedown succeeds; front-facing alerted fails
            var tPos = new Vector3(10f, 0f, 10f);
            var behind = AttemptStealthTakedown(new Vector3(10f, 0f, 8.6f), tPos, new Vector3(0f, 0f, 1f), targetAlerted: false, TakedownKind.KnifeStab, crouchedOverride: true);
            var frontAlert = AttemptStealthTakedown(new Vector3(10f, 0f, 11.2f), tPos, new Vector3(0f, 0f, 1f), targetAlerted: true, TakedownKind.KnifeStab, crouchedOverride: false);
            var takedownOk = behind.Success && behind.InstantLethal && behind.SfxBankKey == TakedownAudioKeys.KnifeStab && behind.NoiseRadiusMeters <= 3.5f
                && !frontAlert.Success && frontAlert.SfxBankKey == TakedownAudioKeys.FailStruggle;

            // 3. Pickpocket success + pickpocket fumble escalates G36 Wanted
            var wantedBefore = _host?.FactionsWanted?.WantedState?.WantedLevel ?? 0;
            var bountyBefore = _host?.FactionsWanted?.WantedState?.BountyAmount ?? 0;
            var pickOk = AttemptPickpocket("npc_ironhaven_guard", tPos, playerSkill: 6, isCrouched: true, forcedRoll01: 0.05f);
            var pickFumble = AttemptPickpocket("npc_ironhaven_guard", tPos, playerSkill: 2, isCrouched: false, forcedRoll01: 0.99f);
            var wantedAfter = _host?.FactionsWanted?.WantedState?.WantedLevel ?? 0;
            var bountyAfter = _host?.FactionsWanted?.WantedState?.BountyAmount ?? 0;
            var pickpocketWantedOk = pickOk.Success && !pickOk.FumbleDetected && pickOk.SfxBankKey == TakedownAudioKeys.PickpocketSuccess
                && !pickFumble.Success && pickFumble.FumbleDetected && pickFumble.SfxBankKey == TakedownAudioKeys.PickpocketFumble
                && wantedAfter > wantedBefore && bountyAfter > bountyBefore;

            // Clean up test mutations so smoke-test leaves clean state
            _host?.FactionsWanted?.PayBail(allowCredit: true);
            RestoreSaveRecord(new MissionSaveRecord());
            if (prevWpHad) _host?.Waypoints?.SetWaypoint(prevWpPos, prevWpLbl);
            else _host?.Waypoints?.ClearWaypoint();

            var ok = contractsOk && stageFlowOk && waypointSyncOk && takedownOk && pickpocketWantedOk;
            return new MissionsTakedownSelfTestResult(ok, _contracts.Count, stageFlowOk, waypointSyncOk, takedownOk, pickpocketWantedOk);
        }

        private bool AdvanceCurrentStage(int delta)
        {
            var stage = _activeContract.CurrentStage;
            stage.CurrentCount = Math.Min(stage.RequiredCount, stage.CurrentCount + delta);
            if (stage.CurrentCount < stage.RequiredCount) return true;

            stage.Completed = true;
            _activeContract.CurrentStageIndex++;
            if (_activeContract.CurrentStageIndex < _activeContract.Stages.Count)
            {
                SyncWaypointToActiveStage();
                LastStatusMessage = $"Stage complete -> Next: {_activeContract.CurrentStage.Title}";
                LogOps($"STAGE COMPLETE: {stage.Title} -> {_activeContract.CurrentStage.Title}");
                return true;
            }

            CompleteActiveContract();
            return true;
        }

        private void CompleteActiveContract()
        {
            var done = _activeContract;
            done.State = MissionContractState.Completed;
            if (!_completedIds.Contains(done.ContractId)) _completedIds.Add(done.ContractId);
            _totalCashEarned += done.RewardCash;
            _totalRepEarned += done.RewardFactionRep;

            GrantSimItem(EconomyIds.CurrencyCash, done.RewardCash);
            for (var i = 0; i < done.RewardItems.Count; i++) GrantSimItem(done.RewardItems[i], 1);
            GrantFactionStanding(done.FactionId, done.RewardFactionRep);
            PlayCue("loot_open");
            LastStatusMessage = $"Contract complete: {done.Title} (+${done.RewardCash}, +{done.RewardFactionRep} {FactionRoster.GetDisplayName(done.FactionId)})";
            LogOps($"COMPLETED: {done.Title} (+${done.RewardCash}, +{done.RewardFactionRep} Rep)");
            _activeContract = null;
        }

        private void LogOps(string entry)
        {
            if (string.IsNullOrWhiteSpace(entry)) return;
            var day = _host?.LastFrame?.DayNumber ?? 1;
            var clk = string.IsNullOrWhiteSpace(_host?.LastFrame?.ClockText) ? "08:30" : _host.LastFrame.ClockText;
            _opsLog.Add($"[D{day} {clk}] {entry}");
            if (_opsLog.Count > 16) _opsLog.RemoveAt(0);
        }

        private void SyncWaypointToActiveStage()
        {
            var stage = _activeContract?.CurrentStage;
            if (stage == null || _host?.Waypoints == null) return;
            _host.Waypoints.SetWaypointXZ(stage.TargetPos.X, stage.TargetPos.Z, $"[OP] {stage.Title}", "Mission");
        }

        private void BuildWorldAnchoredContracts()
        {
            _contracts.Clear();
            _byId.Clear();
            var anchors = ResolveFourWorldAnchors();
            var hub = anchors[0];

            RegisterContract(new MissionContract
            {
                ContractId = "contract_hospital_clear", Title = "Clear Infested Hospital", FactionId = FactionRoster.Ironhaven,
                Briefing = "Clear infected out of the regional hospital wing and recover the trauma surgical kit.",
                RewardCash = 650, RewardFactionRep = 18, RewardItems = new List<string> { "med_bandage", "med_splint" },
                Stages = new List<MissionStage>
                {
                    new() { StageId = "hosp_go", Kind = MissionStageKind.GoToLocation, Title = "Reach Hospital Perimeter", ObjectiveText = "Move to the infested hospital block.", TargetPos = anchors[0], RadiusMeters = 14f },
                    new() { StageId = "hosp_clear", Kind = MissionStageKind.ClearZombies, Title = "Clear Triage Infected", ObjectiveText = "Eliminate 4 infected inside the hospital grounds.", TargetPos = anchors[0] + new Vector3(6f, 0f, 4f), RequiredCount = 4 },
                    new() { StageId = "hosp_kit", Kind = MissionStageKind.RecoverItem, Title = "Recover Surgical Kit", ObjectiveText = "Secure the trauma surgical case.", TargetPos = anchors[0] + new Vector3(-4f, 0f, 6f), RequiredCount = 1 }
                }
            });
            RegisterContract(new MissionContract
            {
                ContractId = "contract_stranded_convoy", Title = "Rescue Stranded Convoy", FactionId = FactionRoster.Government,
                Briefing = "Break the horde surrounding a stalled supply convoy and escort survivors back.",
                RewardCash = 800, RewardFactionRep = 22, RewardItems = new List<string> { "ammo_762", "med_bandage" },
                Stages = new List<MissionStage>
                {
                    new() { StageId = "convoy_go", Kind = MissionStageKind.GoToLocation, Title = "Locate Ambush Site", ObjectiveText = "Reach the stranded armored truck.", TargetPos = anchors[1], RadiusMeters = 16f },
                    new() { StageId = "convoy_clear", Kind = MissionStageKind.ClearZombies, Title = "Break Encirclement", ObjectiveText = "Clear 3 infected pinning down the convoy.", TargetPos = anchors[1], RequiredCount = 3 },
                    new() { StageId = "convoy_escort", Kind = MissionStageKind.EscortReturn, Title = "Escort Survivors Home", ObjectiveText = "Guide survivors back to the checkpoint.", TargetPos = hub, RadiusMeters = 18f }
                }
            });
            RegisterContract(new MissionContract
            {
                ContractId = "contract_harbor_radio", Title = "Restore Harbor Radio Tower", FactionId = FactionRoster.Government,
                Briefing = "Restart the coastal emergency relay transmitter and hold the perimeter.",
                RewardCash = 750, RewardFactionRep = 20, RewardItems = new List<string> { "ammo_9mm", "med_splint" },
                Stages = new List<MissionStage>
                {
                    new() { StageId = "radio_go", Kind = MissionStageKind.GoToLocation, Title = "Approach Relay Compound", ObjectiveText = "Move to the harbor radio hill.", TargetPos = anchors[2], RadiusMeters = 15f },
                    new() { StageId = "radio_fix", Kind = MissionStageKind.RestoreAsset, Title = "Restore Relay Generator", ObjectiveText = "Restart the emergency radio transceiver.", TargetPos = anchors[2], RequiredCount = 1 },
                    new() { StageId = "radio_def", Kind = MissionStageKind.ClearZombies, Title = "Defend Boot Sequence", ObjectiveText = "Eliminate 2 infected drawn by the generator.", TargetPos = anchors[2], RequiredCount = 2 }
                }
            });
            RegisterContract(new MissionContract
            {
                ContractId = "contract_ironhaven_medrun", Title = "Ironhaven Medical Supply Run", FactionId = FactionRoster.Traders,
                Briefing = "Retrieve sealed pharmacy crates from town and deliver them to Ironhaven.",
                RewardCash = 550, RewardFactionRep = 15, RewardItems = new List<string> { "med_bandage", "ammo_12gauge" },
                Stages = new List<MissionStage>
                {
                    new() { StageId = "med_pick", Kind = MissionStageKind.RecoverItem, Title = "Collect Pharmacy Crates", ObjectiveText = "Recover 2 sealed antibiotic crates.", TargetPos = anchors[3], RequiredCount = 2 },
                    new() { StageId = "med_deliver", Kind = MissionStageKind.GoToLocation, Title = "Deliver to Ironhaven", ObjectiveText = "Bring the medical crates to the trade drop.", TargetPos = hub + new Vector3(12f, 0f, -10f), RadiusMeters = 16f },
                    new() { StageId = "med_confirm", Kind = MissionStageKind.EscortReturn, Title = "Confirm Manifest", ObjectiveText = "Sign off with the quartermaster.", TargetPos = hub, RadiusMeters = 16f }
                }
            });
        }

        private void RegisterContract(MissionContract c) { _contracts.Add(c); _byId[c.ContractId] = c; }

        private Vector3[] ResolveFourWorldAnchors()
        {
            var center = _host?.CityCenter ?? Vector2.Zero;
            var result = new Vector3[4];
            var buildings = _host?.WorldScene?.Buildings;
            var stride = buildings != null && buildings.Count >= 4 ? Math.Max(1, buildings.Count / 4) : 0;
            for (var i = 0; i < 4; i++)
            {
                float x, z;
                if (stride > 0) { var b = buildings[(i * stride) % buildings.Count]; x = b.X; z = b.Z; }
                else { var ang = i * Mathf.Pi * 0.5f; x = center.X + MathF.Cos(ang) * 90f; z = center.Y + MathF.Sin(ang) * 90f; }
                result[i] = new Vector3(x, _host?.WorldScene?.Terrain?.Sample(x, z) ?? 0f, z);
            }
            return result;
        }

        private static void ResetContract(MissionContract c)
        {
            c.State = MissionContractState.Available;
            c.CurrentStageIndex = 0;
            for (var i = 0; i < c.Stages.Count; i++) { c.Stages[i].Completed = false; c.Stages[i].CurrentCount = 0; }
        }

        private void GrantSimItem(string itemId, int qty)
        {
            if (_host?.SimHost == null || string.IsNullOrWhiteSpace(itemId) || qty <= 0) return;
            try
            {
                var args = new Dictionary<string, JsonElement> { ["itemId"] = JsonSerializer.SerializeToElement(itemId), ["qty"] = JsonSerializer.SerializeToElement(qty) };
                _host.SimHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "inventory.give", Args = args });
            }
            catch { }
        }

        private void GrantFactionStanding(string factionId, int delta)
        {
            if (_host?.SimHost == null || string.IsNullOrWhiteSpace(factionId) || delta == 0) return;
            try
            {
                var args = new Dictionary<string, JsonElement> { ["faction"] = JsonSerializer.SerializeToElement(factionId), ["delta"] = JsonSerializer.SerializeToElement((float)delta) };
                _host.SimHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "meta.faction", Args = args });
            }
            catch { }
        }

        private void PlayCue(string cue) => (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.AudioBridge?.PlayCue(cue);

        private static float DeterministicRoll01(string key, int salt)
        {
            uint h = 2166136261u ^ (uint)salt * 16777619u;
            for (var i = 0; i < key.Length; i++) h = (h ^ key[i]) * 16777619u;
            return (h & 0xFFFFu) / 65535f;
        }
    }
}
