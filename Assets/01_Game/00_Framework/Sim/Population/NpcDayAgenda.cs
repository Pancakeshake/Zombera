using System;

namespace Zombera.World.Population
{
    /// <summary>Where one living resident is during one hour. None means the record has no home.</summary>
    public enum NpcAgendaPlace : byte
    {
        Home = 0,
        Work = 1,
        None = 2
    }

    /// <summary>
    ///     Minimal two-place agenda: residents are at home outside the work window and at their assigned
    ///     workplace inside it. A barricaded resident stays home for every hour. Commuting and street time are
    ///     deliberately not modelled; they are a separate crowd decision.
    /// </summary>
    public static class NpcDayAgenda
    {
        public const int WorkStartHour = 7;
        public const int WorkEndHour = 19; // exclusive; matches Zombera.Jobs.DaySchedule.ApplyDayShift Work 7-19

        public static NpcAgendaPlace PlaceAt(int hour, bool hasHome, bool hasWork, bool barricaded)
        {
            if (!hasHome) return NpcAgendaPlace.None;
            if (barricaded || !hasWork) return NpcAgendaPlace.Home;
            if (hour < 0 || hour >= 24) return NpcAgendaPlace.Home;
            return hour >= WorkStartHour && hour < WorkEndHour ? NpcAgendaPlace.Work : NpcAgendaPlace.Home;
        }
    }
}
