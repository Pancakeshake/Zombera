// Perpetrator response state machine: dispatch, pursuit, search and memory re-raise.
using System;

namespace Zombera.Wanted
{
    public sealed partial class WantedSystem
    {
        private void AdvancePerpetrators()
        {
            if (_world == null) return;
            for (int i = 0; i < _perpCount; i++)
            {
                AdvancePerpetrator(i);
            }
        }

        private void AdvancePerpetrator(int index)
        {
            bool hasAwareness = _world.TryGetPoliceAwareness(_perps[index].Key, out PoliceAwareness awareness);
            bool alerted = hasAwareness && awareness.AnyAlerted;
            ref PerpetratorState perp = ref _perps[index];

            switch (perp.Phase)
            {
                case WantedPhase.Clean:
                    AdvanceClean(ref perp, alerted);
                    break;
                case WantedPhase.Reported:
                    AdvanceReported(ref perp, alerted, in awareness, hasAwareness);
                    break;
                case WantedPhase.Responding:
                    AdvanceResponding(ref perp, alerted, in awareness, hasAwareness);
                    break;
                case WantedPhase.Pursuit:
                    AdvancePursuit(ref perp, alerted, in awareness, hasAwareness);
                    break;
                case WantedPhase.Searching:
                    AdvanceSearching(ref perp, alerted, in awareness, hasAwareness);
                    break;
                case WantedPhase.Cooldown:
                    AdvanceCooldown(ref perp, alerted, in awareness, hasAwareness);
                    break;
            }
        }

        private void AdvanceReported(ref PerpetratorState perp, bool alerted, in PoliceAwareness awareness, bool hasAwareness)
        {
            UpdateKnown(ref perp, in awareness, hasAwareness);
            if (_world == null) return;
            if (perp.Stars <= 0)
            {
                // Sub-star heat never dispatches: keep the heat and decay it from Clean.
                perp.Phase = WantedPhase.Clean;
                perp.SubStarDecayAt = _now + _tuning.SubStarDecaySeconds;
                return;
            }

            CityContext city = _world.GetCity(perp.KnownX, perp.KnownZ);
            float route = RouteMeters(city, perp.KnownX, perp.KnownZ);
            ResponsePlan plan = ResponseModel.Plan(perp.Stars, route, in city, _tuning);
            perp.Presence = plan.Presence;

            if (!plan.Dispatched)
            {
                EnterCooldown(ref perp);
                EmitNoResponse(perp.Key, perp.Stars, plan.Reason);
                return;
            }

            perp.PackageStars = plan.PackageStars;
            perp.Cars = plan.Cars;
            perp.Officers = plan.Officers;
            perp.ArmedResponse = plan.ArmedResponse;
            EmitPoliceDispatched(perp.Key, perp.Stars, plan.Cars, plan.Officers, plan.ArrivalSeconds);

            if (alerted)
            {
                EnterPursuit(ref perp);
                return;
            }
            perp.Phase = WantedPhase.Responding;
            perp.ArrivalAt = _now + plan.ArrivalSeconds;
        }

        private void AdvanceResponding(ref PerpetratorState perp, bool alerted, in PoliceAwareness awareness, bool hasAwareness)
        {
            UpdateKnown(ref perp, in awareness, hasAwareness);
            if (alerted)
            {
                EnterPursuit(ref perp);
                return;
            }
            if (_now < perp.ArrivalAt) return;

            EmitPoliceArrived(perp.Key, perp.Stars, perp.Cars, perp.Officers);
            EnterSearching(ref perp);
        }

        private void AdvancePursuit(ref PerpetratorState perp, bool alerted, in PoliceAwareness awareness, bool hasAwareness)
        {
            if (!alerted)
            {
                EnterSearching(ref perp);
                return;
            }

            UpdateKnown(ref perp, in awareness, hasAwareness);
            if (perp.Stars < 5) return;
            if (perp.WaveAt <= 0f)
            {
                perp.WaveAt = _now + _tuning.WaveSeconds;
                return;
            }
            if (_now < perp.WaveAt) return;

            EmitWave(ref perp);
            perp.WaveAt = _now + _tuning.WaveSeconds;
        }

        private void AdvanceSearching(ref PerpetratorState perp, bool alerted, in PoliceAwareness awareness, bool hasAwareness)
        {
            UpdateKnown(ref perp, in awareness, hasAwareness);
            if (alerted)
            {
                EnterPursuit(ref perp);
                return;
            }
            if (_now < perp.SearchUntil) return;
            EnterCooldown(ref perp);
        }

        private void AfterReportHeat(int perpIndex, WantedPhase prior, int newStars)
        {
            ref PerpetratorState perp = ref _perps[perpIndex];
            if (newStars <= 0)
            {
                // Below one star there is nothing to dispatch; the heat stays on the record and
                // each new report restarts the sub-star decay clock.
                perp.Phase = WantedPhase.Clean;
                perp.SubStarDecayAt = _now + _tuning.SubStarDecaySeconds;
                return;
            }
            perp.SubStarDecayAt = 0f;
            if (prior == WantedPhase.Responding || prior == WantedPhase.Pursuit || prior == WantedPhase.Searching)
            {
                Escalate(ref perp, newStars);
                return;
            }
            if (prior == WantedPhase.Reported) return;
            perp.Phase = WantedPhase.Reported;
        }

        private void Escalate(ref PerpetratorState perp, int newStars)
        {
            if (newStars <= perp.PackageStars) return;
            if (_world == null) return;

            CityContext city = _world.GetCity(perp.KnownX, perp.KnownZ);
            ResponsePlan plan = ResponseModel.Plan(newStars, 0f, in city, _tuning);
            if (!plan.Dispatched) return;

            int extraCars = ExtraUnits(plan.Cars, perp.Cars);
            int extraOfficers = ExtraUnits(plan.Officers, perp.Officers);
            MergePackage(ref perp, in plan);
            if (perp.Phase == WantedPhase.Pursuit && perp.Stars >= 5) perp.WaveAt = _now + _tuning.WaveSeconds;
            if (extraCars == 0 && extraOfficers == 0) return;
            EmitPoliceDispatched(perp.Key, perp.Stars, extraCars, extraOfficers, 0f);
        }

        private static int ExtraUnits(int next, int current)
        {
            int extra = next - current;
            return extra < 0 ? 0 : extra;
        }

        private static void MergePackage(ref PerpetratorState perp, in ResponsePlan plan)
        {
            if (plan.PackageStars > perp.PackageStars) perp.PackageStars = plan.PackageStars;
            if (plan.Cars > perp.Cars) perp.Cars = plan.Cars;
            if (plan.Officers > perp.Officers) perp.Officers = plan.Officers;
            if (plan.ArmedResponse) perp.ArmedResponse = true;
            perp.Presence = plan.Presence;
        }

        private void EmitWave(ref PerpetratorState perp)
        {
            if (_world == null) return;
            CityContext city = _world.GetCity(perp.KnownX, perp.KnownZ);
            ResponsePlan plan = ResponseModel.Plan(perp.Stars, 0f, in city, _tuning);
            if (!plan.Dispatched) return;
            EmitPoliceDispatched(perp.Key, perp.Stars, plan.Cars, plan.Officers, 0f);
        }

        private void EnterPursuit(ref PerpetratorState perp)
        {
            perp.Phase = WantedPhase.Pursuit;
            perp.ArrivalAt = 0f;
            perp.SearchUntil = 0f;
            perp.WaveAt = perp.Stars >= 5 ? _now + _tuning.WaveSeconds : 0f;
            EmitPursuitStarted(perp.Key, perp.Stars);
        }

        private void EnterSearching(ref PerpetratorState perp)
        {
            perp.Phase = WantedPhase.Searching;
            perp.ArrivalAt = 0f;
            perp.SearchStart = _now;
            float seconds = SearchModel.SearchSeconds(perp.Stars, _tuning);
            perp.SearchUntil = _now + seconds;
            EmitSearchStarted(perp.Key, perp.Stars, seconds);
        }

        private float RouteMeters(in CityContext city, float toX, float toZ)
        {
            if (!city.HasStation || _world == null) return 0f;
            float route = _world.EstimateRouteMeters(city.StationX, city.StationZ, toX, toZ);
            if (route >= 0f) return route;

            float dx = toX - city.StationX;
            float dz = toZ - city.StationZ;
            return MathF.Sqrt(dx * dx + dz * dz) * _tuning.StraightLineRouteFactor;
        }

        private static void UpdateKnown(ref PerpetratorState perp, in PoliceAwareness awareness, bool hasAwareness)
        {
            if (!hasAwareness || !awareness.HasLastKnown) return;
            perp.KnownX = awareness.LastKnownX;
            perp.KnownZ = awareness.LastKnownZ;
            perp.HasKnown = true;
        }
    }
}
