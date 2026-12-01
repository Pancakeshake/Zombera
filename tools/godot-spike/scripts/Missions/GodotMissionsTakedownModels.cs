// GodotMissionsTakedownModels.cs — Milestone G46: Multi-stage mission contract models,
// behind-back stealth takedown results (matching Unity Takedown.* SFX banks), and
// NPC pickpocketing attempt DTOs (zero UnityEngine deps).

using System;
using System.Collections.Generic;
using Godot;
using Zombera.Wanted;

namespace Zombera.GodotSpike.Missions
{
    public enum MissionStageKind : byte
    {
        GoToLocation,
        ClearZombies,
        RecoverItem,
        RestoreAsset,
        EscortReturn
    }

    public enum MissionContractState : byte
    {
        Available,
        Active,
        Completed,
        Failed
    }

    public enum TakedownKind : byte
    {
        KnifeStab,
        BluntHit,
        Choke
    }

    public sealed class MissionStage
    {
        public string StageId { get; init; } = "";
        public MissionStageKind Kind { get; init; }
        public string Title { get; init; } = "";
        public string ObjectiveText { get; init; } = "";
        public Vector3 TargetPos { get; set; }
        public float RadiusMeters { get; init; } = 12f;
        public int RequiredCount { get; init; } = 1;
        public int CurrentCount { get; set; }
        public bool Completed { get; set; }

        public float Progress01 => RequiredCount <= 0 ? (Completed ? 1f : 0f) : Math.Clamp((float)CurrentCount / RequiredCount, 0f, 1f);
    }

    public sealed class MissionContract
    {
        public string ContractId { get; init; } = "";
        public string Title { get; init; } = "";
        public string FactionId { get; init; } = FactionRoster.Ironhaven;
        public string Briefing { get; init; } = "";
        public MissionContractState State { get; set; } = MissionContractState.Available;
        public List<MissionStage> Stages { get; init; } = new();
        public int CurrentStageIndex { get; set; }
        public int RewardCash { get; init; }
        public int RewardFactionRep { get; init; }
        public List<string> RewardItems { get; init; } = new();

        public MissionStage CurrentStage =>
            CurrentStageIndex >= 0 && CurrentStageIndex < Stages.Count ? Stages[CurrentStageIndex] : null;

        public bool IsComplete => State == MissionContractState.Completed;
    }

    public sealed class MissionSaveRecord
    {
        public string ActiveContractId { get; set; } = "";
        public int ActiveStageIndex { get; set; }
        public int ActiveStageCount { get; set; }
        public List<string> CompletedContractIds { get; set; } = new();
        public int TotalCashEarned { get; set; }
        public int TotalFactionRepEarned { get; set; }
        public int TotalTakedowns { get; set; }
        public int TotalPickpockets { get; set; }
    }

    public sealed record TakedownAttemptResult(
        bool Success, TakedownKind Kind, string SfxBankKey, bool InstantLethal,
        float NoiseRadiusMeters, float AngleDeg, string Reason);

    public sealed record PickpocketAttemptResult(
        bool Success, bool FumbleDetected, string NpcId, string StolenItem, int StolenQty,
        string SfxBankKey, CrimeKind CrimeTriggered, int NewWantedLevel, int NewBounty, string Summary);

    public sealed record MissionsTakedownSelfTestResult(
        bool Ok, int Contracts, bool StageFlowOk, bool WaypointSyncOk, bool TakedownOk, bool PickpocketWantedOk)
    {
        public string FormatSmokeLine() =>
            $"[MissionsTakedown] SelfTest={(Ok ? "PASS" : "FAIL")} Contracts={Contracts} " +
            $"StageFlowOk={StageFlowOk} WaypointSyncOk={WaypointSyncOk} " +
            $"TakedownOk={TakedownOk} PickpocketWantedOk={PickpocketWantedOk}";
    }

    public static class TakedownAudioKeys
    {
        public const string KnifeStab = "Takedown.KnifeStab";
        public const string BluntHit = "Takedown.BluntHit";
        public const string Choke = "Takedown.Choke";
        public const string FailStruggle = "Takedown.FailStruggle";
        public const string PickpocketSuccess = "Pickpocket.Success";
        public const string PickpocketFumble = "Pickpocket.Fumble";

        public static string ForKind(TakedownKind kind) => kind switch
        {
            TakedownKind.KnifeStab => KnifeStab,
            TakedownKind.BluntHit => BluntHit,
            _ => Choke
        };

        public static float NoiseRadiusFor(TakedownKind kind) => kind switch
        {
            TakedownKind.Choke => 2.5f,
            _ => 3.5f
        };
    }
}
