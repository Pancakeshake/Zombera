// Arrival estimate, unit package and no-response decision for one dispatch.
namespace Zombera.Wanted
{
    public enum NoResponseReason
    {
        None = 0,
        LawGone,
        NoStation,
        NoOfficers,
        TooFar,
        NoStars
    }

    public struct ResponsePlan
    {
        public bool Dispatched;
        public float ArrivalSeconds;
        public int PackageStars;
        public int Cars;
        public int Officers;
        public bool ArmedResponse;
        public PolicePresence Presence;
        public NoResponseReason Reason;
    }

    public static class ResponseModel
    {
        public static ResponsePlan Plan(int stars, float routeMeters, in CityContext city, WantedTuning tuning)
        {
            var plan = default(ResponsePlan);
            if (tuning == null) return plan;

            int wantedStars = ClampStars(stars, tuning);
            PolicePresence presence = PolicePresenceModel.Classify(city.Collapse01, tuning);
            plan.Presence = presence;
            if (wantedStars <= 0)
            {
                plan.Reason = NoResponseReason.NoStars;
                return plan;
            }

            int package = wantedStars;
            int maxPackage = PolicePresenceModel.MaxPackageStars(presence, tuning);
            if (package > maxPackage) package = maxPackage;

            plan.PackageStars = package;
            plan.Cars = ArrayAt(tuning.CarsPerStar, package);
            int officers = ArrayAt(tuning.OfficersPerStar, package);
            plan.Officers = officers < city.LivingOfficers ? officers : city.LivingOfficers;
            if (plan.Officers < 0) plan.Officers = 0;
            plan.ArmedResponse = package >= 4;
            plan.Reason = NoResponseReason.None;

            if (presence == PolicePresence.Gone)
            {
                plan.Reason = NoResponseReason.LawGone;
                return plan;
            }
            if (!city.HasStation)
            {
                plan.Reason = NoResponseReason.NoStation;
                return plan;
            }
            if (city.LivingOfficers <= 0)
            {
                plan.Reason = NoResponseReason.NoOfficers;
                return plan;
            }

            float meters = routeMeters < 0f ? 0f : routeMeters;
            float beyond = meters - tuning.FreeRouteMeters;
            if (beyond < 0f) beyond = 0f;
            float baseSeconds = ArrayAt(tuning.ResponseBaseSeconds, wantedStars);
            float seconds = baseSeconds + beyond / tuning.RouteSpeedMetersPerSecond;
            seconds *= PolicePresenceModel.Multiplier(presence, tuning);

            if (seconds > tuning.ArrivalClampSeconds)
            {
                plan.Reason = NoResponseReason.TooFar;
                return plan;
            }

            plan.Dispatched = true;
            plan.ArrivalSeconds = seconds;
            return plan;
        }

        private static int ClampStars(int stars, WantedTuning tuning)
        {
            int last = tuning.StarThresholds == null ? 5 : tuning.StarThresholds.Length - 1;
            if (last < 0) last = 0;
            if (stars < 0) return 0;
            return stars > last ? last : stars;
        }

        private static int ArrayAt(int[] values, int index)
        {
            if (values == null || values.Length == 0) return 0;
            if (index < 0) return 0;
            if (index >= values.Length) return values[values.Length - 1];
            return values[index];
        }
    }
}
