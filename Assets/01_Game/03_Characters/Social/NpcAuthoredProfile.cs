// Scope: hand-authored NPC data (PLAN 5d) - a ScriptableObject that wins over generated profile fields.
using UnityEngine;

namespace Zombera.Social
{
    /// <summary>Which fields of a generated profile an authored asset replaces.</summary>
    [System.Flags]
    public enum NpcProfileOverrides
    {
        None = 0,
        Name = 1 << 0,
        Stats = 1 << 1,
        Traits = 1 << 2,
        Cash = 1 << 3,
        Romance = 1 << 4,
        Voice = 1 << 5,
        All = Name | Stats | Traits | Cash | Romance | Voice
    }

    /// <summary>
    ///     Authored NPC content: the same fields a generated profile has, plus an override mask and an
    ///     optional line pool id. Attached through <see cref="NpcTalkable" />, never looked up globally.
    /// </summary>
    [CreateAssetMenu(fileName = "NpcAuthoredProfile", menuName = "Zombera/Social/NPC Authored Profile")]
    public sealed class NpcAuthoredProfile : ScriptableObject
    {
        [Header("Identity")]
        [SerializeField] private string authoredId = "unknown";
        [SerializeField] private int personId = -1;

        [Header("Name")]
        [SerializeField] private string firstName = "Marisol";
        [SerializeField] private string lastName = "Vance";
        [SerializeField] private string nickname = string.Empty;

        [Header("Person")]
        [SerializeField] private int age = 34;
        [SerializeField] private NpcSex sex = NpcSex.Female;
        [SerializeField] private string occupation = "paramedic";
        [SerializeField] private string faction = "survivors";
        [SerializeField] private string homePlace = string.Empty;
        [SerializeField] private int homeHouseId = -1;
        [SerializeField] private bool romanceOpen = true;

        [Header("Traits and hooks")]
        [SerializeField] private string[] traits = { "calm", "loyal", "kind" };
        [SerializeField] private string[] likes = { "steady hands" };
        [SerializeField] private string[] dislikes = { "panic" };
        [SerializeField] private string[] backstoryHooks = new string[0];

        [Header("Money")]
        [SerializeField] private int wealth = 38;
        [SerializeField] private int cash = 1700;

        [Header("Base stats")]
        [SerializeField] private int trust = 20;
        [SerializeField] private int fear = 22;
        [SerializeField] private int mood = 8;
        [SerializeField] private int hunger = 30;
        [SerializeField] private int attraction = 20;

        [Header("Voice")]
        [SerializeField] private NpcVoiceRegister voiceRegister = NpcVoiceRegister.Plain;
        [SerializeField] private NpcVerbosity verbosity = NpcVerbosity.Normal;

        [Header("Overrides")]
        [SerializeField] private NpcProfileOverrides overridesMask = NpcProfileOverrides.All;
        [SerializeField] private string linePoolId = string.Empty;

        public string AuthoredId => string.IsNullOrEmpty(authoredId) ? "unknown" : authoredId;
        public NpcProfileOverrides OverridesMask => overridesMask;
        public string LinePoolId => linePoolId;

        /// <summary>Probe/test seam: fills the asset from a ready profile so no editor authoring is needed.</summary>
        public void PopulateFrom(NpcProfile profile)
        {
            if (profile == null) return;

            authoredId = profile.Key.IsValid ? profile.Key.Value : authoredId;
            personId = profile.PersonId;
            firstName = profile.FirstName;
            lastName = profile.LastName;
            nickname = profile.Nickname ?? string.Empty;
            age = profile.Age;
            sex = profile.Sex;
            occupation = profile.Occupation;
            faction = profile.Faction;
            homePlace = profile.HomePlace;
            homeHouseId = profile.HomeHouseId;
            romanceOpen = profile.RomanceOpen;
            traits = profile.Traits;
            likes = profile.Likes;
            dislikes = profile.Dislikes;
            backstoryHooks = profile.BackstoryHooks;
            wealth = profile.Wealth;
            cash = profile.Cash;
            trust = profile.BaseStats.Trust;
            fear = profile.BaseStats.Fear;
            mood = profile.BaseStats.Mood;
            hunger = profile.BaseStats.Hunger;
            attraction = profile.BaseStats.Attraction;
            voiceRegister = profile.Voice.Register;
            verbosity = profile.Voice.Verbosity;
        }

        /// <summary>Builds the core profile this asset describes. No generation and no randomness.</summary>
        public NpcProfile ToProfile()
        {
            var profile = new NpcProfile
            {
                SchemaVersion = 1,
                Key = NpcKey.Authored(AuthoredId),
                PersonId = personId,
                SeedSource = NpcSeedSource.Authored,
                FirstName = firstName,
                LastName = lastName,
                Nickname = string.IsNullOrEmpty(nickname) ? null : nickname,
                Age = Mathf.Clamp(age, SocialTuning.MinProfileAge, SocialTuning.MaxProfileAge),
                Sex = sex,
                Occupation = occupation,
                Traits = traits ?? new string[0],
                Likes = likes ?? new string[0],
                Dislikes = dislikes ?? new string[0],
                Wealth = Mathf.Clamp(wealth, 0, SocialTuning.WealthMax),
                Cash = Mathf.Clamp(cash, 0, SocialTuning.CashMax),
                BaseStats = new NpcBaseStats
                {
                    Trust = Mathf.Clamp(trust, SocialTuning.TrustMin, SocialTuning.TrustMax),
                    Fear = Mathf.Clamp(fear, SocialTuning.FearMin, SocialTuning.FearMax),
                    Mood = Mathf.Clamp(mood, SocialTuning.MoodMin, SocialTuning.MoodMax),
                    Hunger = Mathf.Clamp(hunger, 0, SocialTuning.HungerMax),
                    Attraction = Mathf.Clamp(attraction, 0, SocialTuning.AttractionMax)
                },
                RomanceOpen = romanceOpen,
                Faction = string.IsNullOrEmpty(faction) ? "civilians" : faction,
                HomeHouseId = homeHouseId,
                HomePlace = homePlace ?? string.Empty,
                BackstoryHooks = backstoryHooks ?? new string[0],
                Voice = new NpcVoice { Register = voiceRegister, Verbosity = verbosity }
            };

            profile.EnsureCollections();
            return profile;
        }
    }
}
