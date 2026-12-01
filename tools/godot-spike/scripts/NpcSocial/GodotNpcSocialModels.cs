// GodotNpcSocialModels.cs — Milestone G53: Godot bridge models over Tier-1 Zombera.Social
// (NpcProfile, NpcSocialState, SocialOutcome), world-space CrowdTalk bubbles, social check
// & survivor recruitment DTOs (zero UnityEngine deps).

using System;
using System.Collections.Generic;
using Godot;
using Zombera.Social;

namespace Zombera.GodotSpike.NpcSocial
{
    public enum SocialCheckKind : byte
    {
        Persuasion,
        Intimidation,
        Barter,
        MedHelp
    }

    public enum CrowdTalkTopic : byte
    {
        Ambient,
        StormWeather,
        OutbreakSurge,
        WantedBounty,
        PowerShutoff
    }

    public sealed class ProceduralNpcRecord
    {
        public string NpcId { get; init; } = "";
        public NpcProfile Profile { get; init; }
        public NpcSocialState SocialState { get; init; }
        public string FullName { get; init; } = "";
        public string Occupation { get; init; } = "";
        public string Backstory { get; init; } = "";
        public string[] Traits { get; init; } = Array.Empty<string>();
        public string FactionId { get; init; } = FactionRoster.Traders;
        public string AssignedDistrict { get; init; } = "Downtown";
        public Vector3 WorldPos { get; set; }
        public int Disposition { get; set; }
        public bool Recruitable { get; set; } = true;
        public bool Recruited { get; set; }
        public bool Hostile { get; set; }
        public int RecruitCostCash { get; set; } = 250;
        public int TradeDiscountPct { get; set; }
        public SquadJobType PrimaryJob { get; init; } = SquadJobType.HaulLoot;
        public SquadJobType SecondaryJob { get; init; } = SquadJobType.GuardGate;
        public int ChecksToday { get; set; }
    }

    public sealed class CrowdTalkBubble
    {
        public int Id { get; set; }
        public string NpcId { get; set; } = "";
        public string SpeakerName { get; set; } = "";
        public CrowdTalkTopic Topic { get; set; }
        public string Text { get; set; } = "";
        public Vector3 SpeakerPos { get; set; }
        public float RemainingSec { get; set; }
        public float MaxTtlSec { get; set; } = 4.5f;
        public bool Active { get; set; }
    }

    public sealed record SocialAttemptResult(
        bool Success, SocialCheckKind CheckKind, SocialOutcome Outcome, int ChancePct,
        int DispositionBefore, int DispositionAfter, int TradeDiscountPct,
        bool HostileProvoked, string IntelRumor, string Summary);

    public sealed record RecruitAttemptResult(
        bool Success, string NpcId, string FullName, int CostPaid,
        SquadJobType AssignedJob, int SquadMemberCount, string Reason);

    public sealed record NpcSocialSelfTestResult(
        bool Ok, int Profiles, bool SocialChecksOk, bool RecruitOk, bool CrowdTalkOk)
    {
        public string FormatSmokeLine() =>
            $"[NpcSocial] SelfTest={(Ok ? "PASS" : "FAIL")} Profiles={Profiles} " +
            $"SocialChecksOk={SocialChecksOk} RecruitOk={RecruitOk} CrowdTalkOk={CrowdTalkOk}";
    }

    internal sealed class FixedRollSocialRandom : ISocialRandom
    {
        private readonly float _value;
        public FixedRollSocialRandom(float value01) => _value = Math.Clamp(value01, 0f, 0.9999f);
        public float NextFloat01() => _value;
    }

    public static class NpcSocialPools
    {
        public static readonly string[] MaleFirstNames =
        {
            "Marcus", "Caleb", "Hector", "Owen", "Darius", "Gavin", "Victor", "Nolan",
            "Rafael", "Trevor", "Lukas", "Devon", "Garrett", "Isaac", "Miles", "Roman",
            "Arthur", "Dante", "Elias", "Felix", "Grant", "Hollis", "Jonas", "Kieran",
            "Leon", "Mateo", "Nathan", "Oscar", "Pierce", "Quentin", "Soren", "Wyatt"
        };

        public static readonly string[] FemaleFirstNames =
        {
            "Elena", "Nadia", "Tessa", "Maren", "Sonia", "Claire", "Valerie", "Hannah",
            "Carmen", "Lydia", "Naomi", "Rachel", "Simone", "Freya", "Iris", "Maya",
            "Astrid", "Bianca", "Cora", "Dahlia", "Evelyn", "Fiona", "Gemma", "Heidi",
            "Jolene", "Keira", "Leila", "Miriam", "Nora", "Petra", "Rosa", "Wren"
        };

        public static readonly string[] DistrictNames =
        {
            "Downtown Core", "Westbridge", "Harbor Docks", "Rail Yard",
            "Hospital Hill", "Industrial Park", "Old Quarter", "North Ridge"
        };

        public static NamePoolSet CreateNamePools() => new(MaleFirstNames, FemaleFirstNames);

        public static (SquadJobType Primary, SquadJobType Secondary) JobsForOccupation(string occ)
        {
            var o = (occ ?? "").ToLowerInvariant();
            if (o.Contains("med") || o.Contains("nurse") || o.Contains("doc") || o.Contains("pharm"))
                return (SquadJobType.HealWounded, SquadJobType.HaulLoot);
            if (o.Contains("mech") || o.Contains("elec") || o.Contains("eng") || o.Contains("tech"))
                return (SquadJobType.RefuelGenerator, SquadJobType.CraftAmmo);
            if (o.Contains("farm") || o.Contains("gard") || o.Contains("cook") || o.Contains("baker"))
                return (SquadJobType.FarmCrops, SquadJobType.ChopWood);
            if (o.Contains("guard") || o.Contains("polic") || o.Contains("sold") || o.Contains("sec"))
                return (SquadJobType.GuardGate, SquadJobType.CraftAmmo);
            if (o.Contains("carp") || o.Contains("build") || o.Contains("lumb") || o.Contains("weld"))
                return (SquadJobType.ChopWood, SquadJobType.RefuelGenerator);
            return (SquadJobType.HaulLoot, SquadJobType.GuardGate);
        }
    }
}
