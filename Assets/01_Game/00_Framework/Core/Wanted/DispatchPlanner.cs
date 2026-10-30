// DispatchPlanner: turns a PoliceDispatched event (or a 5-star pursuit wave) into the officer spawn requests a
// host issues. Pure, allocation-free when the caller supplies a preallocated request buffer.
namespace Zombera.Wanted
{
    public struct DispatchPlan
    {
        public bool Dispatch;
        public int Cars;
        public int Officers;
        public int OfficersPerCar;
        public bool ArmedResponse;
        public float ArrivalSeconds;
        public int WaveIndex;
    }

    public struct SpawnRequest
    {
        public int OfficerIndex;
        public int CarIndex;
        public int SeatIndex;
        public float DelaySeconds;
    }

    public static class DispatchPlanner
    {
        /// <summary>Plans the opening response carried by a <see cref="WantedEventKind.PoliceDispatched" />.</summary>
        public static bool TryPlan(in WantedEvent dispatch, WantedTuning tuning, out DispatchPlan plan)
        {
            plan = default;
            if (tuning == null || dispatch.Kind != WantedEventKind.PoliceDispatched) return false;
            return Fill(dispatch.Cars, dispatch.Officers, dispatch.Seconds, dispatch.Stars, 0, tuning,
                out plan);
        }

        /// <summary>
        ///     Plans the next wave of a 5-star pursuit (PLAN 3.4: 4 cars, a fresh wave every
        ///     <see cref="WantedTuning.WaveSeconds" />). No wave exists below 5 stars.
        /// </summary>
        public static bool TryWave(int stars, WantedTuning tuning, out DispatchPlan plan)
        {
            plan = default;
            if (tuning == null || stars < 5) return false;
            int cars = ArrayAt(tuning.CarsPerStar, stars);
            int officers = ArrayAt(tuning.OfficersPerStar, stars);
            return Fill(cars, officers, 0f, stars, 1, tuning, out plan);
        }

        /// <summary>Writes one request per officer. Returns the number written, bounded by the buffer.</summary>
        public static int WriteSpawnRequests(in DispatchPlan plan, SpawnRequest[] destination, float seatStaggerSeconds)
        {
            if (destination == null || destination.Length == 0 || !plan.Dispatch) return 0;
            int count = plan.Officers < destination.Length ? plan.Officers : destination.Length;
            int perCar = plan.OfficersPerCar < 1 ? 1 : plan.OfficersPerCar;
            for (int i = 0; i < count; i++)
            {
                destination[i] = new SpawnRequest
                {
                    OfficerIndex = i,
                    CarIndex = plan.Cars > 0 ? i / perCar : 0,
                    SeatIndex = plan.Cars > 0 ? i % perCar : i,
                    DelaySeconds = (plan.Cars > 0 ? i % perCar : 0) * seatStaggerSeconds
                };
            }
            return count;
        }

        private static bool Fill(int cars, int officers, float arrivalSeconds, int stars, int waveIndex,
            WantedTuning tuning, out DispatchPlan plan)
        {
            plan = default;
            if (officers <= 0) return false;
            int safeCars = cars < 0 ? 0 : cars;
            plan.Dispatch = true;
            plan.Cars = safeCars;
            plan.Officers = officers;
            plan.OfficersPerCar = safeCars > 0 ? (officers + safeCars - 1) / safeCars : officers;
            plan.ArmedResponse = OfficerWeaponTierModel.ShootsOnSight(stars, tuning);
            plan.ArrivalSeconds = arrivalSeconds < 0f ? 0f : arrivalSeconds;
            plan.WaveIndex = waveIndex;
            return true;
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
