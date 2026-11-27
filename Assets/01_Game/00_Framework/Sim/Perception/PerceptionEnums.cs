// Small closed enums shared by the perception, noise and thievery models.
namespace Zombera.Perception
{
    /// <summary>Target stance; numeric order matches UnitStats.PostureState.</summary>
    public enum PerceptionPosture
    {
        Upright = 0,
        Crouching = 1,
        Crawling = 2
    }

    /// <summary>Awareness of one observer towards one target, ordered by severity.</summary>
    public enum AwarenessState
    {
        Unaware = 0,
        Suspicious = 1,
        Searching = 2,
        Alerted = 3
    }

    /// <summary>Noise source class used to pick a default audible radius.</summary>
    public enum NoiseKind
    {
        Generic = 0,
        Footstep = 1,
        Gunshot = 2,
        Melee = 3,
        Door = 4,
        GlassBreak = 5,
        Horn = 6,
        Voice = 7,
        Explosion = 8,
        Engine = 9
    }

    /// <summary>The three thieving action kinds.</summary>
    public enum TheftKind
    {
        Pickpocket = 0,
        Container = 1,
        Burglary = 2
    }
}
