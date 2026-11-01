// Gameplay adapter seam over a squad member; the board never reads a Unit or a transform.
namespace Zombera.Jobs
{
    public interface IJobWorker
    {
        long WorkerId { get; }

        // Unit.UnitId: the stable save identity for profiles.
        string SaveKey { get; }

        JobVec2 Position { get; }

        bool IsPlayerLeader { get; }

        // Alive, not controlled/suspended/fighting/on orders.
        bool EligibleNow { get; }

        // A renewed combat lease: the board pauses this worker's claim tick while it is held.
        bool IsHeldForCombat { get; }

        bool IsAtWorkPoint { get; }

        bool IsSleeping { get; }

        bool IsInBed { get; }

        // 0 when the skill is unknown.
        int LevelOf(string skillKey);

        // UnitStats' body work-speed multiplier; 1 when the member has no body stat.
        float BodyWorkMultiplier { get; }

        // Tool + min-level gate; also drives cell dimming in the UI.
        bool CanUseColumn(string columnId);
    }
}
