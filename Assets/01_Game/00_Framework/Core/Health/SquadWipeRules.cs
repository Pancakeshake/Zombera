// Active-squad wipe evaluation: all down vs game over.
namespace Zombera.Health
{
    public enum SquadWipeState : byte
    {
        Fine = 0,
        AllDown = 1,
        GameOver = 2
    }

    public static class SquadWipeRules
    {
        public static SquadWipeState Evaluate(int livingMembers, int membersAbleToAct)
        {
            if (livingMembers <= 0) return SquadWipeState.GameOver;
            if (membersAbleToAct <= 0) return SquadWipeState.AllDown;
            return SquadWipeState.Fine;
        }
    }
}
