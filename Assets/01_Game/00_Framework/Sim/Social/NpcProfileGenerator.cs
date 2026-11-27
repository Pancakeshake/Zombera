// Deterministic NPC profile generation from NpcSeedInputs (PLAN 6): one seed in, one stable NpcProfile out.
using System;

namespace Zombera.Social
{
    public static class NpcProfileGenerator
    {
        private const int NicknamePercent = 10;

        // ComputeWealthAndCash has no NamePoolSet parameter, so it replays the profile draw sequence with
        // this stand-in pool. Only draw COUNT matters: every real pool has >= 2 first names / surnames and a
        // non-empty nickname pool, so each pick consumes exactly one float, as these two-entry pools do.
        private static readonly NamePoolSet DrawCountPools = new NamePoolSet(
            new[] { "Draw", "Count" },
            new[] { "Draw", "Count" },
            SurnamePool.All,
            NicknamePool.All);

        private struct ProfileDraft
        {
            public int Age;
            public string FirstName;
            public string LastName;
            public string Nickname;
            public OccupationInfo Occupation;
            public string[] Traits;
            public string[] Likes;
            public string[] Dislikes;
            public int TraitMask;
        }

        // Trait weight tables indexed by TraitTable order: brave, cowardly, greedy, generous, suspicious,
        // trusting, flirtatious, shy, hot-headed, calm, kind, cruel, talkative, quiet, proud, humble,
        // pious, cynical, loyal, opportunist.
        private static readonly int[] TrustWeights =
        {
            5, -5, -10, 10, -20, 15, 5, -10, -5, 10, 10, -10, 5, -5, -5, 5, 5, -10, 5, -5
        };

        private static readonly int[] FearWeights =
        {
            -15, 20, 0, 0, 5, -5, 0, 5, 5, -10, 0, 0, 0, 5, 0, 0, 0, 0, 0, 0
        };

        private static readonly int[] MoodWeights =
        {
            0, -10, -5, 5, -5, 5, 5, -3, -8, 8, 10, -10, 5, -5, -3, 3, 3, -8, 4, -2
        };

        private static readonly int[] AttractionWeights =
        {
            0, 0, 0, 0, 0, 0, 10, -5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0
        };

        private static readonly string[] HookTemplates =
        {
            "{first} keeps a routine that has not changed since the outbreak: up before dawn, count what is left, open the door anyway.",
            "Before all this, {first} worked in town as {occupation} and still judges people by how they hold a tool.",
            "{first} has a photograph of someone they will not name, taken somewhere off {place}.",
            "{first} keeps a list of people who owe them a favour and reads it when the lights are low.",
            "There is a boarded room in {first}'s home that nobody is allowed to open.",
            "{first} has stopped saying the names of the people who did not make it, but still counts them.",
            "{first} trades in small favours and remembers every one of them out loud.",
            "{first} once walked out to {place} and came back without saying what they saw.",
            "{first} will not sit with their back to a door, and will not explain why.",
            "{first} carries a tool they no longer have a use for and will not throw it away."
        };

        public static NpcProfile Generate(in NpcSeedInputs inputs, NamePoolSet names)
        {
            if (names == null)
            {
                throw new ArgumentNullException(nameof(names));
            }

            var random = new XorShiftSocialRandom(SocialHash.SplitMix64(inputs.Seed));
            var profile = new NpcProfile
            {
                SchemaVersion = 1,
                PersonId = inputs.PersonId,
                Key = ResolveKey(inputs),
                SeedSource = ParseSource(inputs.SeedSource),
                Sex = SexFromBody(inputs.BodyId)
            };

            ProfileDraft draft = DraftBeforeWealth(inputs, random, names);
            profile.Age = draft.Age;
            profile.FirstName = draft.FirstName;
            profile.LastName = draft.LastName;
            profile.Nickname = draft.Nickname;
            profile.Occupation = draft.Occupation.Name;
            profile.Traits = draft.Traits;
            profile.Likes = draft.Likes;
            profile.Dislikes = draft.Dislikes;
            profile.Wealth = ComputeWealth(inputs, draft.Occupation, NextRange(random, -12, 12));
            profile.Cash = ComputeCash(profile.Wealth, draft.Occupation.CashFactor);
            profile.BaseStats = ComputeStats(profile.Age, profile.Wealth, draft.Occupation, draft.TraitMask, random);
            profile.RomanceOpen = IsRomanceOpen(profile.Age, draft.TraitMask);
            profile.Faction = FactionFor(profile.SeedSource);
            profile.HomeHouseId = ComputeHomeHouseId(inputs);
            profile.HomePlace = string.IsNullOrEmpty(inputs.HomePlace) ? "somewhere out of town" : inputs.HomePlace;
            profile.BackstoryHooks = BuildHooks(profile, random);
            profile.Voice = PickVoice(draft.TraitMask, random);
            profile.EnsureCollections();
            return profile;
        }

        /// <summary>
        /// Wealth and cash exactly as <see cref="Generate"/> computes them, without building a profile
        /// (money-trade / pricing reads the NPC wallet from a seed). Callers pass the same inputs they would
        /// give Generate; the jitter is replayed from the same seeded stream.
        /// </summary>
        public static void ComputeWealthAndCash(in NpcSeedInputs inputs, out int wealth, out int cash)
        {
            var random = new XorShiftSocialRandom(SocialHash.SplitMix64(inputs.Seed));
            ProfileDraft draft = DraftBeforeWealth(inputs, random, DrawCountPools);
            wealth = ComputeWealth(inputs, draft.Occupation, NextRange(random, -12, 12));
            cash = ComputeCash(wealth, draft.Occupation.CashFactor);
        }

        /// <summary>
        /// Every draw Generate makes before wealth: age, names, nickname, occupation, traits, likes and
        /// dislikes. Shared so ComputeWealthAndCash replays the identical stream position.
        /// </summary>
        private static ProfileDraft DraftBeforeWealth(in NpcSeedInputs inputs, ISocialRandom random, NamePoolSet names)
        {
            var draft = new ProfileDraft();
            draft.Age = PickAge(inputs, random);
            draft.FirstName = names.PickFirstName(SexFromBody(inputs.BodyId), random);
            draft.LastName = names.PickSurname(random);
            draft.Nickname = names.PickNickname(random, draft.FirstName, NicknamePercent);
            draft.Occupation = OccupationCatalog.Resolve(inputs.HouseKind, draft.Age, random);
            draft.Traits = PickTraits(random, out draft.TraitMask);
            draft.Likes = PickFromPool(random, LikeDislikePools.Likes);
            draft.Dislikes = PickFromPool(random, LikeDislikePools.Dislikes);
            return draft;
        }

        private static NpcKey ResolveKey(in NpcSeedInputs inputs)
        {
            NpcKey parsed;
            if (NpcKey.TryParse(inputs.NpcKey, out parsed))
            {
                return parsed;
            }

            if (inputs.PersonId >= 0)
            {
                return NpcKey.Person(inputs.PersonId);
            }

            if (ParseSource(inputs.SeedSource) == NpcSeedSource.Survivor)
            {
                return NpcKey.Survivor(inputs.Seed.ToString("x16", System.Globalization.CultureInfo.InvariantCulture));
            }

            return NpcKey.Crowd(SocialHash.SplitMix64(inputs.Seed));
        }

        private static NpcSeedSource ParseSource(string text)
        {
            NpcSeedSource source;
            return SocialEnumText.TryParseSeedSource(text, out source) ? source : NpcSeedSource.Population;
        }

        private static NpcSex SexFromBody(string bodyId)
        {
            if (bodyId != null && bodyId.IndexOf("female", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return NpcSex.Female;
            }

            return NpcSex.Male;
        }

        private static int PickAge(in NpcSeedInputs inputs, ISocialRandom random)
        {
            if (inputs.WorkKind == NpcWorkKind.Retiree)
            {
                return NextRange(random, 60, SocialTuning.MaxProfileAge);
            }

            return NextRange(random, SocialTuning.MinProfileAge, 75);
        }

        private static string[] PickTraits(ISocialRandom random, out int mask)
        {
            var traits = new string[TraitTable.ProfileTraitCount];
            mask = 0;
            for (int i = 0; i < traits.Length; i++)
            {
                int index = PickTraitIndex(random, mask);
                traits[i] = TraitTable.NameOf(index);
                mask |= 1 << index;
            }

            return traits;
        }

        private static int PickTraitIndex(ISocialRandom random, int mask)
        {
            for (int attempt = 0; attempt < 64; attempt++)
            {
                int index = NextRange(random, 0, TraitTable.TraitCount - 1);
                if (IsTraitAllowed(mask, index))
                {
                    return index;
                }
            }

            for (int index = 0; index < TraitTable.TraitCount; index++)
            {
                if (IsTraitAllowed(mask, index))
                {
                    return index;
                }
            }

            return 0;
        }

        private static bool IsTraitAllowed(int mask, int index)
        {
            int bit = 1 << index;
            if ((mask & bit) != 0)
            {
                return false;
            }

            int partner = TraitTable.PartnerOf(index);
            return partner < 0 || (mask & (1 << partner)) == 0;
        }

        private static string[] PickFromPool(ISocialRandom random, string[] pool)
        {
            int count = NextRange(random, LikeDislikePools.PickMin, LikeDislikePools.PickMax);
            if (count > pool.Length)
            {
                count = pool.Length;
            }

            var picks = new string[count];
            long used = 0L;
            for (int i = 0; i < count; i++)
            {
                int index = NextUnusedIndex(random, pool.Length, used);
                used |= 1L << index;
                picks[i] = pool[index];
            }

            return picks;
        }

        private static int NextUnusedIndex(ISocialRandom random, int count, long usedMask)
        {
            int index = NextRange(random, 0, count - 1);
            for (int step = 0; step < count; step++)
            {
                int candidate = (index + step) % count;
                if ((usedMask & (1L << candidate)) == 0L)
                {
                    return candidate;
                }
            }

            return 0;
        }

        private static int ComputeWealth(in NpcSeedInputs inputs, OccupationInfo occupation, int jitter)
        {
            // Storeys are capped (P0d F5): 15-storey CityCore towers used to pin every resident on WealthMax.
            int storeys = SocialTuning.Clamp(inputs.Storeys, 0, SocialTuning.WealthStoreyCap);
            int wealth = 15 + KindBase(inputs.HouseKind) + SocialTuning.WealthPerStorey * storeys
                + occupation.WealthBias + jitter;
            return SocialTuning.Clamp(wealth, 0, SocialTuning.WealthMax);
        }

        private static int ComputeCash(int wealth, float cashFactor)
        {
            float cash = wealth * cashFactor * SocialTuning.CashWealthScale;
            return SocialTuning.Clamp(SocialTuning.RoundToInt(cash), 0, SocialTuning.CashMax);
        }

        private static int KindBase(NpcHouseKind kind)
        {
            switch (kind)
            {
                case NpcHouseKind.CityCore: return 30;
                case NpcHouseKind.Civic: return 22;
                case NpcHouseKind.Commercial: return 18;
                case NpcHouseKind.Industrial: return 10;
                case NpcHouseKind.Apartment: return 4;
                case NpcHouseKind.Residential: return 2;
                default: return 0;
            }
        }

        private static NpcBaseStats ComputeStats(int age, int wealth, OccupationInfo occupation, int traitMask, ISocialRandom random)
        {
            var stats = new NpcBaseStats
            {
                Trust = 0,
                Fear = 35,
                Mood = 0,
                Hunger = 25,
                Attraction = AgeBandAttraction(age)
            };

            for (int i = 0; i < TraitTable.TraitCount; i++)
            {
                if ((traitMask & (1 << i)) == 0)
                {
                    continue;
                }

                stats.Trust += TrustWeights[i];
                stats.Fear += FearWeights[i];
                stats.Mood += MoodWeights[i];
                stats.Attraction += AttractionWeights[i];
            }

            stats.Trust = SocialTuning.Clamp(stats.Trust + NextRange(random, -5, 5), SocialTuning.TrustMin, SocialTuning.TrustMax);
            stats.Fear = SocialTuning.Clamp(stats.Fear + NextRange(random, -5, 5), SocialTuning.FearMin, SocialTuning.FearMax);
            stats.Mood = SocialTuning.Clamp(stats.Mood + NextRange(random, -5, 5), SocialTuning.MoodMin, SocialTuning.MoodMax);
            stats.Hunger = SocialTuning.Clamp(
                25 + (50 - wealth) / 2 + occupation.HungerBias + NextRange(random, 0, 15),
                0,
                SocialTuning.HungerMax);
            stats.Attraction = SocialTuning.Clamp(stats.Attraction + NextRange(random, -3, 3), 0, 40);
            return stats;
        }

        private static int AgeBandAttraction(int age)
        {
            if (age < 30)
            {
                return 20;
            }

            if (age < 45)
            {
                return 15;
            }

            return age < 60 ? 8 : 3;
        }

        private static bool IsRomanceOpen(int age, int traitMask)
        {
            if (age < 20 || age > 65)
            {
                return false;
            }

            if (TraitTable.Has(traitMask, TraitTable.IndexOf("pious")))
            {
                return false;
            }

            if (TraitTable.Has(traitMask, TraitTable.IndexOf("suspicious")))
            {
                return false;
            }

            return !TraitTable.Has(traitMask, TraitTable.IndexOf("cruel"));
        }

        private static string FactionFor(NpcSeedSource source)
        {
            return source == NpcSeedSource.Survivor ? "survivors" : "civilians";
        }

        private static int ComputeHomeHouseId(in NpcSeedInputs inputs)
        {
            ulong mixed = SocialHash.Mix(inputs.Seed ^ (ulong)(uint)inputs.PersonId);
            return (int)(mixed % 10000UL);
        }

        private static string[] BuildHooks(NpcProfile profile, ISocialRandom random)
        {
            int count = NextRange(random, 1, 3);
            var hooks = new string[count];
            long used = 0L;
            for (int i = 0; i < count; i++)
            {
                int index = NextUnusedIndex(random, HookTemplates.Length, used);
                used |= 1L << index;
                hooks[i] = ApplyHook(HookTemplates[index], profile);
            }

            return hooks;
        }

        private static string ApplyHook(string template, NpcProfile profile)
        {
            string text = template
                .Replace("{first}", profile.FirstName)
                .Replace("{occupation}", profile.Occupation)
                .Replace("{place}", profile.HomePlace);
            if (text.Length <= 180)
            {
                return text;
            }

            return text.Substring(0, 177) + "...";
        }

        private static NpcVoice PickVoice(int traitMask, ISocialRandom random)
        {
            var voice = new NpcVoice();
            if (NextRange(random, 0, 99) < SocialTuning.FormalVoicePercent)
            {
                voice.Register = NpcVoiceRegister.Formal;
            }
            else if (TraitTable.Has(traitMask, TraitTable.IndexOf("hot-headed")) ||
                TraitTable.Has(traitMask, TraitTable.IndexOf("cynical")) ||
                TraitTable.Has(traitMask, TraitTable.IndexOf("opportunist")))
            {
                voice.Register = NpcVoiceRegister.Street;
            }
            else if (TraitTable.Has(traitMask, TraitTable.IndexOf("humble")) ||
                     TraitTable.Has(traitMask, TraitTable.IndexOf("generous")) ||
                     TraitTable.Has(traitMask, TraitTable.IndexOf("pious")))
            {
                voice.Register = NpcVoiceRegister.Folksy;
            }
            else
            {
                voice.Register = NpcVoiceRegister.Plain;
            }

            if (TraitTable.Has(traitMask, TraitTable.IndexOf("quiet")))
            {
                voice.Verbosity = NpcVerbosity.Terse;
            }
            else if (TraitTable.Has(traitMask, TraitTable.IndexOf("talkative")))
            {
                voice.Verbosity = NpcVerbosity.Chatty;
            }
            else
            {
                voice.Verbosity = NpcVerbosity.Normal;
            }

            return voice;
        }

        private static int NextRange(ISocialRandom random, int min, int max)
        {
            if (max <= min)
            {
                return min;
            }

            int span = max - min + 1;
            int value = min + (int)(random.NextFloat01() * span);
            return value > max ? max : value;
        }
    }
}
