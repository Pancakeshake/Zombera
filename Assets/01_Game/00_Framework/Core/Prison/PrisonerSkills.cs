// Scope: the four prisoner skills the pure rules read, filled from UnitStats by the runtime.
namespace Zombera.Prison
{
    /// <summary>Skill levels in the 1-100 range used by escape, talk and catch rules.</summary>
    public struct PrisonerSkills
    {
        /// <summary>Lockpicking level.</summary>
        public int Lockpicking;

        /// <summary>Strength level.</summary>
        public int Strength;

        /// <summary>Stealth level.</summary>
        public int Stealth;

        /// <summary>Agility level.</summary>
        public int Agility;
    }
}
