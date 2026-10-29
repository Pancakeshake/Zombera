// StealthActions.Knockout — who put this victim out. A successful Knockout takedown records its attacker
// here; when Melee's UnitKnockout later wakes the victim, PerceptionService.Knockout reads the entry so the
// victim starts Searching for the right unit. Bounded and time-limited (KnockoutAttackerMemory), and cleared
// on world exit with the rest of the pending session state.
using Zombera.Characters;

namespace Zombera.AI.Perception.Actions
{
    public static partial class StealthActions
    {
        private static KnockoutAttackerMemory<Unit> _knockoutAttackers;

        /// <summary>Remembers who knocked this victim out (the latest successful act wins).</summary>
        private static void NoteKnockoutAttacker(Unit victim, Unit attacker)
        {
            if (victim == null || attacker == null) return;

            var memory = _knockoutAttackers ??= new KnockoutAttackerMemory<Unit>();
            memory.Record(victim.GetInstanceID(), attacker.GetInstanceID(), attacker, GameNow);
        }

        /// <summary>
        ///     The last successful Knockout attacker recorded for this victim, or false when none was recorded
        ///     or the 300 s game-time entry has expired.
        /// </summary>
        public static bool TryGetKnockoutAttacker(Unit victim, out Unit attacker)
        {
            attacker = null;
            if (victim == null) return false;

            var memory = _knockoutAttackers;
            if (memory == null) return false;

            return memory.TryGet(victim.GetInstanceID(), GameNow, out _, out attacker) && attacker != null;
        }
    }
}
