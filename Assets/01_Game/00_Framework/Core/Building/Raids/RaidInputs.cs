// Inputs and result of one raid-director evaluation (PLAN §7A.1 / §7A.2).
namespace Zombera.Building
{
    /// <summary>
    /// Everything the pure director needs for one base at one game hour. Hosts supply the
    /// numbers; rural pressure travels in <see cref="ZombiesNear"/> (the nearest settlement's
    /// pressure) and is scaled by the distance falloff there.
    /// </summary>
    public struct RaidInputs
    {
        public float Heat;
        public float BaseValue;
        public float ZombiesNear;
        public bool IsRural;
        public float NearestSettlementDistanceMetres;
        public int NearestSettlementTurned;
        public float Hour;
        public bool OutbreakActive;
        public float GameHour;
        public float CooldownUntilGameHour;
        public bool HasStructures;
    }

    /// <summary>Why the director did or did not launch. <see cref="None"/> means launched.</summary>
    public enum RaidReason
    {
        None = 0,
        OutbreakInactive = 1,
        Cooldown = 2,
        NoStructures = 3,
        NoTurnedAvailable = 4,
        ChanceFailed = 5
    }

    /// <summary>One evaluation result. <see cref="Size"/> is 0 unless <see cref="Launch"/> is true.</summary>
    public readonly struct RaidDecision
    {
        public readonly bool Launch;
        public readonly int Size;
        public readonly float Chance;
        public readonly RaidReason Reason;

        public RaidDecision(bool launch, int size, float chance, RaidReason reason)
        {
            Launch = launch;
            Size = size;
            Chance = chance;
            Reason = reason;
        }
    }
}
