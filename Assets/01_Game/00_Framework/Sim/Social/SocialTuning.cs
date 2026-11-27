// Every tunable number in the pure social core lives here so the lab, the host and the tests share one source.
namespace Zombera.Social
{
    public static class SocialTuning
    {
        public const int HungerPerDay = 4;
        public const int HungerMax = 100;

        public const int MinChance = 5;
        public const int MaxChance = 95;

        /// <summary>Chance reported by a noCheck option: it always succeeds, so it is never clamped to 95.</summary>
        public const int NoCheckChance = 100;
        public const float DefaultCritBand = 0.15f;

        public const int RepeatPenaltyPerAsk = 15;
        public const int RepeatAnnoyance = 1;
        public const int MaxAnnoyance = 10;

        /// <summary>Annoyance lost per whole game day without contact with that NPC (user decision: decay 1/day).</summary>
        public const int AnnoyanceDecayPerDay = 1;

        // Beg amount (P0d F6): the chance table is untouched; only the amount side was retuned so begging
        // stays below SCAVENGE_REFERENCE at high skill. Fractions are of the NPC's carried cash.
        public const float BegBaseFraction = 0.03f;
        public const float BegMarginFraction = 0.07f;
        public const int BegCritMultiplier = 2;
        public const int BegMinAmount = 20;

        // Carried cash (P0d F6): cash = round(wealth x cashFactor x CashWealthScale), capped by CashMax.
        // The scale trims the fact that downtown CityCore residents used to carry several hundred dollars,
        // which made one beg worth more than a day of scavenging.
        public const float CashWealthScale = 4.0f;

        public const int RecruitRefusalDays = 3;

        public const int FollowDurationGameMinutes = 20;
        public const int FollowDurationGameHours = 0;

        public const int FearScaredThreshold = 60;
        public const int AnnoyanceAngryThreshold = 5;
        public const int TrustAngryThreshold = -40;

        public const int FearAtLeast50 = 50;
        public const int FearAtLeast60 = 60;
        public const int HungerAtLeast70 = 70;

        public const int SeduceSuccessesPerStage = 2;

        public const int MinProfileAge = 18;
        public const int MaxProfileAge = 80;
        public const int RetirementAge = 62;
        public const int StudentMaxAge = 24;

        // Occupation (P0d F4): a residential house has no work house, so the work kind is unknown. Adults are
        // then split as retired (85% at 62+), student (35% at 18-24), unemployed (8% of the other adults) or
        // drawn from this fixed city-wide mix of work kinds (percentages sum to 100).
        public const int RetiredSharePercent = 85;
        public const int StudentSharePercent = 35;
        public const int UnemployedSharePercent = 8;
        public const int WorkMixCommercialPercent = 35;
        public const int WorkMixIndustrialPercent = 20;
        public const int WorkMixCivicPercent = 15;
        public const int WorkMixCityCorePercent = 15;
        public const int WorkMixOtherPercent = 15;

        // Wealth (P0d F5): the storey term is capped, so a 15-storey CityCore tower no longer saturates
        // WealthMax and the 80-89 histogram bin stops being empty.
        public const int WealthPerStorey = 6;
        public const int WealthStoreyCap = 4;

        /// <summary>Share of generated profiles whose voice register is formal (P0d F1).</summary>
        public const int FormalVoicePercent = 15;

        public const int TrustMin = -100;
        public const int TrustMax = 100;
        public const int MoodMin = -100;
        public const int MoodMax = 100;
        public const int FearMin = 0;
        public const int FearMax = 100;
        public const int AttractionMax = 100;
        public const int WealthMax = 100;
        public const int CashMax = 8000;

        public const int StageAcquaintanceTrust = 10;
        public const int StageFriendlyTrust = 25;
        public const int StageCloseTrust = 45;
        public const int StageDevotedTrust = 70;

        public const float NpcResistWeight = 0.15f;

        public const int BegCooldownDays = 1;
        public const int RecruitCooldownDays = 1;
        public const int SeduceCooldownDays = 1;

        public const int NoTrustGate = -100;

        // Wanted level (P2a): police options are offered inside a star window; outside it they are hidden.
        public const int MaxWantedStars = 5;
        public const int MinWantedStars = 0;

        public static int Clamp(int value, int min, int max)
        {
            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }

        public static float Clamp01(float value)
        {
            if (value < 0f)
            {
                return 0f;
            }

            return value > 1f ? 1f : value;
        }

        public static int HungerAtDay(int baseHunger, int daysSinceOutbreak)
        {
            int days = daysSinceOutbreak < 0 ? 0 : daysSinceOutbreak;
            return Clamp(baseHunger + HungerPerDay * days, 0, HungerMax);
        }

        public static RelationshipStage StageForTrust(int trust)
        {
            if (trust >= StageDevotedTrust)
            {
                return RelationshipStage.Devoted;
            }

            if (trust >= StageCloseTrust)
            {
                return RelationshipStage.Close;
            }

            if (trust >= StageFriendlyTrust)
            {
                return RelationshipStage.Friendly;
            }

            if (trust >= StageAcquaintanceTrust)
            {
                return RelationshipStage.Acquaintance;
            }

            return RelationshipStage.Stranger;
        }

        public static RelationshipStage NextStage(RelationshipStage stage)
        {
            switch (stage)
            {
                case RelationshipStage.Stranger:
                    return RelationshipStage.Acquaintance;
                case RelationshipStage.Acquaintance:
                    return RelationshipStage.Friendly;
                case RelationshipStage.Friendly:
                    return RelationshipStage.Close;
                case RelationshipStage.Close:
                    return RelationshipStage.Devoted;
                default:
                    return RelationshipStage.Devoted;
            }
        }

        public static int RoundToInt(float value)
        {
            return (int)System.Math.Round(value, System.MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// Raw percentage to the clamped chance band. Truncates rather than rounds: the PLAN 7 zombies-near
        /// worked row (Marisol 40.5525 -> 40) only reproduces with truncation, and every other worked row agrees.
        /// </summary>
        public static int ChanceFromRaw(float value)
        {
            return Clamp((int)System.Math.Floor(value), MinChance, MaxChance);
        }
    }
}
