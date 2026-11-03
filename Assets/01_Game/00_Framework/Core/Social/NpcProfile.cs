// Static, seed-regenerated NPC profile (PLAN 5a). Never saved for generated NPCs; authored NPCs override it.
using System;
using Zombera.Factions;

namespace Zombera.Social
{
    public struct NpcBaseStats
    {
        public int Trust;
        public int Fear;
        public int Mood;
        public int Hunger;
        public int Attraction;
    }

    public struct NpcVoice
    {
        public NpcVoiceRegister Register;
        public NpcVerbosity Verbosity;
    }

    public sealed class NpcProfile
    {
        public int SchemaVersion = 1;
        public NpcKey Key;
        public int PersonId = -1;
        public NpcSeedSource SeedSource;
        public string FirstName = string.Empty;
        public string LastName = string.Empty;
        public string Nickname;
        public int Age;
        public NpcSex Sex;
        public string Occupation = string.Empty;
        public string[] Traits = new string[0];
        public string[] Likes = new string[0];
        public string[] Dislikes = new string[0];
        public int Wealth;
        public int Cash;
        public NpcBaseStats BaseStats;
        public bool RomanceOpen;
        public string Faction = "civilians";
        /// <summary>A FactionIds value such as "law.police"; null means unaffiliated.</summary>
        public string FactionId;
        /// <summary>World-start tier: the sub-group a person started in. Stats and recruitability key on BaseTierId + BaseRank; never changes on promotion.</summary>
        public string BaseTierId;
        /// <summary>Current rank, read from the rank owner.</summary>
        public FactionRank Rank;
        /// <summary>World-start rank; stat rolls always use this, never Rank.</summary>
        public FactionRank BaseRank;
        public int HomeHouseId = -1;
        public string HomePlace = string.Empty;
        public string[] BackstoryHooks = new string[0];
        public NpcVoice Voice;

        public bool HasNickname
        {
            get { return !string.IsNullOrEmpty(Nickname); }
        }

        public bool HasFaction
        {
            get { return !string.IsNullOrEmpty(FactionId); }
        }

        public bool IsAdult
        {
            get { return Age >= SocialTuning.MinProfileAge; }
        }

        public bool HasTrait(string trait)
        {
            if (trait == null || Traits == null)
            {
                return false;
            }

            for (int i = 0; i < Traits.Length; i++)
            {
                if (string.Equals(Traits[i], trait, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>True when any entry of the candidate list names one of this NPC's traits.</summary>
        public bool HasAnyTrait(string[] candidates)
        {
            if (candidates == null || candidates.Length == 0 || Traits == null)
            {
                return false;
            }

            for (int i = 0; i < candidates.Length; i++)
            {
                if (HasTrait(candidates[i]))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>A profile without a key can never be talked to; the registry rebuilds it from the seed source.</summary>
        public bool IsValid()
        {
            if (!Key.IsValid || Age < SocialTuning.MinProfileAge || Age > SocialTuning.MaxProfileAge)
            {
                return false;
            }

            if (string.IsNullOrEmpty(FirstName) || string.IsNullOrEmpty(LastName))
            {
                return false;
            }

            return Traits != null && Traits.Length == TraitTable.ProfileTraitCount;
        }

        /// <summary>Fills null collections so the loader can tolerate omitted optional arrays.</summary>
        public void EnsureCollections()
        {
            if (Traits == null)
            {
                Traits = new string[0];
            }

            if (Likes == null)
            {
                Likes = new string[0];
            }

            if (Dislikes == null)
            {
                Dislikes = new string[0];
            }

            if (BackstoryHooks == null)
            {
                BackstoryHooks = new string[0];
            }

            if (FirstName == null)
            {
                FirstName = string.Empty;
            }

            if (LastName == null)
            {
                LastName = string.Empty;
            }

            if (Occupation == null)
            {
                Occupation = string.Empty;
            }

            if (HomePlace == null)
            {
                HomePlace = string.Empty;
            }

            if (Faction == null)
            {
                Faction = "civilians";
            }
        }
    }
}
