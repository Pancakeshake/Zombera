// Stealth's one pickpocket loot hook: victim -> p:<PersonId> -> EconomyService.TakePocket.
using System.Globalization;
using Zombera.AI.Perception.Actions;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.Economy.Host
{
    public sealed class NpcPickpocketLootSource : IPickpocketLootSource
    {
        private readonly EconomyService _owner;

        public NpcPickpocketLootSource(EconomyService owner)
        {
            _owner = owner;
        }

        public int TransferPickpocketLoot(in PickpocketLootRequest request)
        {
            if (_owner == null || request.Thief == null) return 0;

            var personId = request.CivilianPersonId;
            if (request.VictimOrNull != null)
            {
                var victimId = PopulationPersonId.Of(request.VictimOrNull);
                if (victimId >= 0) personId = victimId;
            }

            if (personId < 0) return 0;

            var npcKey = "p:" + personId.ToString(CultureInfo.InvariantCulture);
            return _owner.TakePocket(request.Thief, npcKey, request.ThievingLevel, request.Seed);
        }
    }
}
