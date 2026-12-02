// GodotFactionDialogueModels.cs — Milestone G36 data models for branching NPC dialogue graphs,
// 3D faction outposts, roaming patrol squads, and Tier-1 Wanted/Prison/Economy state.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.Economy;
using Zombera.Factions;
using Zombera.Wanted;

namespace Zombera.GodotSpike
{
    public static class FactionRoster
    {
        public const string Government = "Government";
        public const string Bandits = "Bandits";
        public const string Ironhaven = "Ironhaven";
        public const string Scavengers = "Scavengers";
        public const string Traders = "Traders";
        public const string FreeTraders = "Free Traders";

        public static string CanonicalId(string factionId)
        {
            if (string.IsNullOrWhiteSpace(factionId)) return Traders;
            var key = factionId.Trim();
            if (key.Equals("Raiders", StringComparison.OrdinalIgnoreCase) || key.Equals(Bandits, StringComparison.OrdinalIgnoreCase))
                return Bandits;
            if (key.Equals(FreeTraders, StringComparison.OrdinalIgnoreCase) || key.Equals(Traders, StringComparison.OrdinalIgnoreCase))
                return Traders;
            if (key.Equals(Government, StringComparison.OrdinalIgnoreCase) || key.Equals("Law", StringComparison.OrdinalIgnoreCase))
                return Government;
            if (key.Equals(Ironhaven, StringComparison.OrdinalIgnoreCase))
                return Ironhaven;
            if (key.Equals(Scavengers, StringComparison.OrdinalIgnoreCase))
                return Scavengers;
            return key;
        }

        public static string GetDisplayName(string factionId) => CanonicalId(factionId) switch
        {
            Traders => FreeTraders,
            Bandits => Bandits,
            Government => Government,
            Ironhaven => Ironhaven,
            Scavengers => Scavengers,
            var other => other
        };

        public static int GetDefaultStanding(string factionId) => CanonicalId(factionId) switch
        {
            Government => -10,
            Ironhaven => -15,
            Scavengers => -20,
            Traders => -5,
            Bandits => -80,
            _ => -10
        };

        public static Color GetBannerColor(string factionId) => CanonicalId(factionId) switch
        {
            Government => new Color(0.18f, 0.44f, 0.78f, 1f),
            Ironhaven => new Color(0.28f, 0.58f, 0.36f, 1f),
            Scavengers => new Color(0.62f, 0.49f, 0.30f, 1f),
            Traders => new Color(0.84f, 0.62f, 0.18f, 1f),
            Bandits => new Color(0.78f, 0.18f, 0.22f, 1f),
            _ => new Color(0.55f, 0.56f, 0.60f, 1f)
        };

        public static string GetTierId(string factionId) => CanonicalId(factionId) switch
        {
            Government => FactionTierIds.PoliceOfficer,
            Ironhaven => FactionTierIds.IronhavenGuard,
            Bandits => FactionTierIds.BanditRaider,
            _ => FactionTierIds.SurvivorGroup
        };

        public static string FormatStandingLabel(int rep) => rep switch
        {
            >= 50 => "ALLIED",
            >= 15 => "FRIENDLY",
            >= 0 => "NEUTRAL",
            >= -35 => "WARY",
            _ => "HOSTILE"
        };

        public static Color GetStandingColor(int rep) => rep switch
        {
            >= 15 => GodotCrimsonTheme.HpGood,
            >= -35 => GodotCrimsonTheme.AmberWarn,
            _ => GodotCrimsonTheme.CrimsonBright
        };
    }

    public enum DialogueOutcomeKind
    {
        None = 0,
        TradeDiscount,
        RecruitSurvivor,
        PayBounty,
        ReceiveQuest,
        ProvokeAmbush,
        GainRumors,
        Close
    }

    public enum DialogueCheckKind
    {
        None = 0,
        Skill,
        Reputation,
        Money
    }

    public sealed class DialogueChoice
    {
        public string Label = "";
        public string NextNodeId = "";
        public DialogueOutcomeKind Outcome = DialogueOutcomeKind.None;
        public int OutcomeValue;
        public DialogueCheckKind CheckKind = DialogueCheckKind.None;
        public string CheckKey = "";
        public int RequiredValue;
        public string FailNextNodeId = "";
        public string FailReason = "";
    }

    public sealed class DialogueNode
    {
        public string NodeId = "";
        public string SpeakerName = "";
        public string FactionId = FactionRoster.Traders;
        public string RoleTitle = "";
        public string Text = "";
        public DialogueChoice[] Choices = Array.Empty<DialogueChoice>();
    }

    public sealed class DialogueNpcProfile
    {
        public string NpcId = "";
        public string Name = "";
        public string FactionId = FactionRoster.Traders;
        public string RoleTitle = "";
        public string PortraitFile = "portrait_01.jpg";
        public Vector3 WorldPos;
        public int Reputation;
        public string RootNodeId = "root";
        public readonly Dictionary<string, DialogueNode> Nodes = new(StringComparer.Ordinal);
    }

    public sealed class DialogueOutcomeResult
    {
        public bool Success;
        public DialogueOutcomeKind Outcome;
        public string Summary = "";
        public string NextNodeId = "";
        public int CashDelta;
        public int ReputationDelta;
        public bool BountyCleared;
        public int TradeDiscountPct;
        public string RecruitedName = "";
        public string QuestGranted = "";
        public bool AmbushTriggered;
    }

    public sealed class FactionOutpostDescriptor
    {
        public string OutpostId = "";
        public string FactionId = FactionRoster.Government;
        public string SettlementName = "";
        public Vector2 CenterXZ;
        public int GuardCount = 4;
        public Color BannerColor;
        public Vector3 CampfirePos;
        public string LeaderNpcId = "";
    }

    public enum PatrolSquadState
    {
        Patrol = 0,
        Investigate,
        Engage,
        Pursuit
    }

    public sealed class RoamingPatrolSquad
    {
        public string PatrolId = "";
        public string FactionId = FactionRoster.Government;
        public bool IsCruiser;
        public bool IsResponseUnit;
        public Vector2[] Waypoints = Array.Empty<Vector2>();
        public Vector2[] MemberOffsets = Array.Empty<Vector2>();
        public PatrolSquadState State = PatrolSquadState.Patrol;
        public int CurrentWaypointIndex;
        public Vector2 PositionXZ;
        public float YawRad;
        public float SpeedMps = 4.2f;
        public float AlertTimerSec;
        public float Health01 = 1f;
    }

    public enum WantedResponseTier
    {
        None = 0,
        LocalOfficer,
        CruiserUnit,
        SWAT,
        NationalGuard
    }

    public sealed class WantedCrimeEntry
    {
        public CrimeKind Crime;
        public int HeatAdded;
        public int BountyAdded;
        public float TimestampSec;
        public Vector2 LocationXZ;
        public string Summary = "";
    }

    public sealed class WantedPrisonState
    {
        public int WantedLevel;
        public int Heat;
        public int BountyAmount;
        public readonly List<WantedCrimeEntry> CrimeLog = new(16);
        public WantedResponseTier ResponseTier = WantedResponseTier.None;
        public OfficerAction OfficerAction = OfficerAction.Despawn;
        public bool HasLineOfSight;
        public float LosCooldownSec;
        public int ActiveResponseUnits;
        public bool IsImprisoned;
        public float SentenceSec;
        public int BailAmount;
        public string LastStatusMessage = "Clear";

        public string FormatBountyCash() => "$" + CashFormat.Compact(BountyAmount);
        public string FormatBailCash() => "$" + CashFormat.Compact(BailAmount);
    }

    public sealed record FactionsWantedSelfTestResult(
        bool Ok, int Outposts, int Patrols, bool DialogueBranchesOk,
        bool WantedEscalationOk, bool ArrestBailOk)
    {
        public string FormatSmokeLine() =>
            $"[FactionsWanted] SelfTest={(Ok ? "PASS" : "FAIL")} Outposts={Outposts} Patrols={Patrols} " +
            $"DialogueBranchesOk={DialogueBranchesOk} WantedEscalationOk={WantedEscalationOk} ArrestBailOk={ArrestBailOk}";
    }
}
