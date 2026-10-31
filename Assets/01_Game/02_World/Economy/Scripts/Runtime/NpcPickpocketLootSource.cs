// Stealth's one pickpocket loot hook: victim key resolver -> EconomyService.TakePocket.
using System.Globalization;
using Zombera.AI.Perception.Actions;
using Zombera.Characters;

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

            // Same resolver as OpenLoot: person id, then the victim's NpcTalkable key.
            if (_owner.TryResolveNpcKey(request.VictimOrNull, out var resolved))
            {
                return _owner.TakePocket(request.Thief, resolved, request.ThievingLevel, request.Seed);
            }

            var personId = request.CivilianPersonId;
            if (personId < 0) return 0;

            var npcKey = "p:" + personId.ToString(CultureInfo.InvariantCulture);
            return _owner.TakePocket(request.Thief, npcKey, request.ThievingLevel, request.Seed);
        }
    }
}
