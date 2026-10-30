// Dialogue-stop availability and outcome resolution: fines, bribes, jail, detention, escape.
namespace Zombera.Wanted
{
    public enum PoliceStopOption
    {
        Surrender = 0,
        Bribe = 1,
        TalkDown = 2,
        Intimidate = 3,
        Flee = 4
    }

    public struct StopResult
    {
        public int NewStars;
        public int FineCash;
        public int BribeCash;
        public float JailHours;
        public float DetentionHours;
        public bool Confiscate;
        public int LawDelta;
        public bool OfficerAttacks;
        public bool StartPursuit;
        public bool OfficerInsists;
    }

    public static class PoliceStopModel
    {
        public static bool IsAvailable(PoliceStopOption option, int stars)
        {
            if (stars <= 0 || stars >= 4) return false;
            switch (option)
            {
                case PoliceStopOption.Surrender: return true;
                case PoliceStopOption.Bribe: return stars <= 2;
                case PoliceStopOption.TalkDown: return stars <= 2;
                case PoliceStopOption.Intimidate: return stars == 1;
                case PoliceStopOption.Flee: return stars <= 2;
                default: return false;
            }
        }

        public static StopResult Resolve(PoliceStopOption option, bool success, int stars, bool hasCurrency, int playerCash, WantedTuning tuning)
        {
            var result = default(StopResult);
            result.NewStars = stars;
            if (tuning == null) return result;

            switch (option)
            {
                case PoliceStopOption.Surrender:
                    return ResolveSurrender(result, stars, hasCurrency, playerCash, tuning);
                case PoliceStopOption.Bribe:
                    return ResolveBribe(result, success, stars, hasCurrency, tuning);
                case PoliceStopOption.TalkDown:
                    return ResolveTalkDown(result, success, stars);
                case PoliceStopOption.Intimidate:
                    return ResolveIntimidate(result, success, stars, tuning);
                case PoliceStopOption.Flee:
                    result.StartPursuit = true;
                    return result;
                default:
                    return result;
            }
        }

        private static StopResult ResolveSurrender(StopResult result, int stars, bool hasCurrency, int playerCash, WantedTuning tuning)
        {
            result.Confiscate = true;
            result.NewStars = 0;
            if (!hasCurrency)
            {
                result.DetentionHours = tuning.DetentionHours;
                return result;
            }

            int fine = tuning.FinePerStar * stars;
            if (playerCash >= fine)
            {
                result.FineCash = fine;
                result.LawDelta = tuning.LawStandingFinePaid;
                return result;
            }

            result.JailHours = tuning.JailHoursPerStar * stars;
            return result;
        }

        private static StopResult ResolveBribe(StopResult result, bool success, int stars, bool hasCurrency, WantedTuning tuning)
        {
            if (!hasCurrency) return result;
            if (!success)
            {
                result.NewStars = CapStars(stars + 1, tuning);
                return result;
            }
            result.NewStars = 0;
            result.BribeCash = tuning.BribePerStar * stars;
            return result;
        }

        private static StopResult ResolveTalkDown(StopResult result, bool success, int stars)
        {
            if (!success)
            {
                result.OfficerInsists = true;
                return result;
            }
            result.NewStars = stars - 1;
            if (result.NewStars < 0) result.NewStars = 0;
            return result;
        }

        private static StopResult ResolveIntimidate(StopResult result, bool success, int stars, WantedTuning tuning)
        {
            if (!success)
            {
                result.NewStars = CapStars(stars + 1, tuning);
                result.OfficerAttacks = true;
                return result;
            }
            result.NewStars = 0;
            result.LawDelta = tuning.LawStandingIntimidate;
            return result;
        }

        private static int CapStars(int stars, WantedTuning tuning)
        {
            int last = tuning.StarThresholds == null ? 5 : tuning.StarThresholds.Length - 1;
            if (last < 0) last = 0;
            return stars > last ? last : stars;
        }
    }
}
