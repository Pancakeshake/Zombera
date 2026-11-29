using System;

namespace Zombera.World.Population
{
    /// <summary>One record's place in the outbreak state machine. The vocabulary matches the turning layer.</summary>
    public enum PersonState
    {
        Alive = 0,
        Infected = 1,
        Collapsed = 2,
        Turned = 3,
        Dead = 4,
        Fled = 5,
        Sheltering = 6
    }

    /// <summary>Household summary used for the map colour and for interior spawning.</summary>
    public enum HouseholdState
    {
        Safe = 0,
        Barricaded = 1,
        Infected = 2,
        Overrun = 3,
        Empty = 4
    }

    [Flags]
    public enum PersonFlags
    {
        None = 0,

        /// <summary>Lives in a residential house of this city.</summary>
        Resident = 1,

        /// <summary>Has a daytime workplace in this city. Always also a <see cref="Resident" />.</summary>
        DaytimeOccupant = 2,

        /// <summary>Was sealed inside a barricaded household at generation (survives unless it is overrun).</summary>
        Barricaded = 4,

        /// <summary>Turned record claimed by a horde (PopulationStore.TryClaimZombies). Not saved: a load re-forms hordes.</summary>
        HordeMember = 8
    }

    /// <summary>Pure helpers over the person state values. No Unity types, no allocation.</summary>
    public static class PopulationStates
    {
        public const int Count = 7;

        /// <summary>Alive outside, or sealed inside a barricaded house. Used by counts and household rules.</summary>
        public static bool IsExposed(int state)
        {
            return state == (int)PersonState.Alive || state == (int)PersonState.Sheltering;
        }

        /// <summary>
        ///     Alive and out in the city, so it can be seeded or infected by cell spread. A barricaded
        ///     household's <see cref="PersonState.Sheltering" /> members are deliberately NOT cell-exposed.
        /// </summary>
        public static bool IsCellExposed(int state)
        {
            return state == (int)PersonState.Alive;
        }

        /// <summary>Eligible for outdoor civilian materialization. Sheltering residents stay in their homes.</summary>
        public static bool IsCivilian(int state)
        {
            return IsCellExposed(state);
        }

        public static bool IsInfectedFamily(int state)
        {
            return state == (int)PersonState.Infected
                   || state == (int)PersonState.Collapsed
                   || state == (int)PersonState.Turned;
        }

        public static string Name(int state)
        {
            switch (state)
            {
                case (int)PersonState.Alive: return "alive";
                case (int)PersonState.Infected: return "infected";
                case (int)PersonState.Collapsed: return "collapsed";
                case (int)PersonState.Turned: return "turned";
                case (int)PersonState.Dead: return "dead";
                case (int)PersonState.Fled: return "fled";
                case (int)PersonState.Sheltering: return "sheltering";
                default: return "unknown";
            }
        }
    }
}
