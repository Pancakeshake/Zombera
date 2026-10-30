// w3b-dialogue adapter — Dialogue's police option set. Ships only in w3b-dialogue.diff because the main stack
// has no Zombera.Social. It compiles against Dialogue's real pure core, maps the five wire ids to PLANNED
// consequences and leaves the panel itself to the P2 host (NpcDialogueService.OpenFromNpc).
using UnityEngine;
using Zombera.Characters;
using Zombera.Social;
using Zombera.Wanted;

namespace Zombera.Wanted.Host
{
    public sealed class DialoguePoliceStopPresenter : IPoliceStopPresenter
    {
        private const string OptionsResourcePath = "Zombera/Dialogue/options.police";
        private static SocialOptionCatalog _catalog;

        public bool TryPresentStop(Unit officer, Unit target, int stars)
        {
            if (officer == null || target == null) return false;
            if (stars < 1 || stars > 3) return false;
            return HasAllPoliceOptions();
        }

        /// <summary>Maps a wire option id to the stop option Wanted owns.</summary>
        public static bool TryMapOption(string optionId, out PoliceStopOption option)
        {
            switch (optionId)
            {
                case "police_surrender": option = PoliceStopOption.Surrender; return true;
                case "police_bribe": option = PoliceStopOption.Bribe; return true;
                case "police_talk_down": option = PoliceStopOption.TalkDown; return true;
                case "police_intimidate": option = PoliceStopOption.Intimidate; return true;
                case "police_flee": option = PoliceStopOption.Flee; return true;
                default: option = PoliceStopOption.Surrender; return false;
            }
        }

        /// <summary>Resolves a social outcome into the StopResult WantedStars.ApplyStopResult consumes.</summary>
        public static StopResult Resolve(string optionId, bool success, int stars, bool hasCurrency, int cash,
            WantedTuning tuning)
        {
            return TryMapOption(optionId, out PoliceStopOption option)
                ? PoliceStopModel.Resolve(option, success, stars, hasCurrency, cash, tuning)
                : default;
        }

        private static bool HasAllPoliceOptions()
        {
            SocialOptionCatalog catalog = LoadCatalog();
            if (catalog == null) return false;
            return catalog.TryGet(SocialOptionId.PoliceSurrender, out _)
                   && catalog.TryGet(SocialOptionId.PoliceBribe, out _)
                   && catalog.TryGet(SocialOptionId.PoliceTalkDown, out _)
                   && catalog.TryGet(SocialOptionId.PoliceIntimidate, out _)
                   && catalog.TryGet(SocialOptionId.PoliceFlee, out _);
        }

        private static SocialOptionCatalog LoadCatalog()
        {
            if (_catalog != null) return _catalog;
            TextAsset json = Resources.Load<TextAsset>(OptionsResourcePath);
            if (json == null) return null;
            _catalog = SocialOptionCatalog.Parse(json.text);
            return _catalog;
        }
    }
}
