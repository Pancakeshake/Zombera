// Scope: the cash hand-over seam. money-trade owns the real implementation; P2 ships a logging no-op default.
using UnityEngine;
using Zombera.Characters;

namespace Zombera.Social
{
    /// <summary>
    ///     What the dialogue host needs from money-trade. The NPC wallet is a virtual, data-only amount keyed by
    ///     npcKey; the real service owns the transfer and the player's cash item.
    /// </summary>
    public interface ISocialCashService
    {
        bool HasCurrency(Unit unit);

        int CashOf(Unit unit);

        /// <summary>NPC wallet read; -1 means "unknown, use the profile's generated cash".</summary>
        int NpcCashOf(string npcKey);

        /// <summary>Seeds the NPC wallet once, when the registry first builds that profile.</summary>
        void SeedNpc(string npcKey, in NpcSeedInputs inputs);

        /// <summary>Moves cash from the NPC wallet to <paramref name="receiver" />. False when nothing moved.</summary>
        bool TryGiveFromNpc(string npcKey, int amount, Unit receiver, out int given);

        /// <summary>Moves cash from <paramref name="payer" /> to the NPC wallet. False when nothing moved.</summary>
        bool TryPayToNpc(Unit payer, string npcKey, int amount, out int paid);
    }

    /// <summary>
    ///     Default until money-trade provides the real service: logs once and reports failure/unknown, so a beg
    ///     succeeds socially (state/XP apply) while the cash half stays visibly pending.
    /// </summary>
    public sealed class NullSocialCashService : ISocialCashService
    {
        private static bool _logged;

        public bool HasCurrency(Unit unit)
        {
            return false;
        }

        public int CashOf(Unit unit)
        {
            return 0;
        }

        public int NpcCashOf(string npcKey)
        {
            LogOnce();
            return -1;
        }

        public void SeedNpc(string npcKey, in NpcSeedInputs inputs)
        {
        }

        public bool TryGiveFromNpc(string npcKey, int amount, Unit receiver, out int given)
        {
            given = 0;
            return false;
        }

        public bool TryPayToNpc(Unit payer, string npcKey, int amount, out int paid)
        {
            paid = 0;
            return false;
        }

        private static void LogOnce()
        {
            if (_logged) return;

            _logged = true;
            Debug.Log("[NpcDialogue] cash pending money-trade: NPC wallets report unknown and transfers are social-only.");
        }
    }
}
