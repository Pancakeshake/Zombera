// Pending report timers, cancellation, completion, hazard distance and absorption.
namespace Zombera.Wanted
{
    public sealed partial class WantedSystem
    {
        private void AdvanceReports()
        {
            for (int i = 0; i < _reportCount; )
            {
                if (ShouldCancel(i))
                {
                    CancelReportAt(i);
                    continue;
                }
                if (!_reports[i].Started || !IsComplete(i))
                {
                    i++;
                    continue;
                }
                CompleteReportAt(i);
            }
            AbsorbReportsInReportedGroups();
        }

        private bool ShouldCancel(int index)
        {
            if (_world == null) return false;
            if (!_world.TryGetObserver(_reports[index].ObserverKey, out ObserverView view)) return true;
            return !view.Alive || view.Incapacitated;
        }

        private bool IsComplete(int index)
        {
            if (_reports[index].Path == ReportPath.Flee && FleeDistanceExceeded(index)) return true;
            return _now >= _reports[index].CompleteAt;
        }

        private bool FleeDistanceExceeded(int index)
        {
            if (_world == null) return false;
            if (!_world.TryGetObserver(_reports[index].ObserverKey, out ObserverView observer)) return false;
            if (!_world.TryGetPerpetrator(_reports[index].TargetKey, out PerpetratorView target)) return false;

            float dx = observer.X - target.X;
            float dz = observer.Z - target.Z;
            float limit = _tuning.FleeDistanceMeters;
            return dx * dx + dz * dz > limit * limit;
        }

        private void CancelReportAt(int index)
        {
            PendingReport report = _reports[index];
            RemoveReportAt(index);
            EmitReportCancelled(report);
        }

        private void CompleteReportAt(int index)
        {
            PendingReport report = _reports[index];
            RemoveReportAt(index);

            int groupIndex = report.GroupIndex;
            if (groupIndex < 0 || groupIndex >= _groupCount) return;
            if (_groups[groupIndex].Reported)
            {
                EmitReportAbsorbed(report);
                return;
            }

            ref CrimeGroup group = ref _groups[groupIndex];
            group.Reported = true;
            group.ExtraApplied = group.ExtraHeat;
            int heat = CrimeCatalog.BaseHeat(group.Crime, _tuning) + group.ExtraHeat;
            CompleteReportForTarget(report, heat);
        }

        private void CompleteReportForTarget(PendingReport report, int heat)
        {
            int previousStars = 0;
            int newStars = 0;
            int perpIndex = FindPerpetrator(report.TargetKey);
            WantedPhase prior = perpIndex < 0 ? WantedPhase.Clean : _perps[perpIndex].Phase;
            bool added = TryAddHeat(report.TargetKey, heat, report.CrimeX, report.CrimeZ, out previousStars, out newStars);
            if (added) perpIndex = FindPerpetrator(report.TargetKey);

            if (added && prior == WantedPhase.Clean && _perps[perpIndex].MemoryStars > 0)
            {
                ApplyMemoryRaise(perpIndex);
                newStars = _perps[perpIndex].Stars;
            }

            EmitReportCompleted(report, newStars);
            if (added && newStars != previousStars)
            {
                EmitStarsChanged(report.TargetKey, newStars, previousStars);
            }
            if (added) AfterReportHeat(perpIndex, prior, newStars);
        }

        private bool TryAddHeat(long targetKey, int heat, float x, float z, out int previousStars, out int newStars)
        {
            previousStars = 0;
            newStars = 0;
            int index = FindPerpetrator(targetKey);
            if (index < 0)
            {
                if (_perpCount >= _perps.Length)
                {
                    _rejectedItems++;
                    return false;
                }
                index = _perpCount++;
                _perps[index] = default(PerpetratorState);
                _perps[index].Key = targetKey;
            }

            ref PerpetratorState perp = ref _perps[index];
            previousStars = perp.Stars;
            perp.KnownX = x;
            perp.KnownZ = z;
            perp.HasKnown = true;
            perp.Heat = StarThresholds.ClampHeat(perp.Heat + heat, _tuning);
            perp.Stars = StarThresholds.StarsFor(perp.Heat, _tuning);
            newStars = perp.Stars;
            return true;
        }

        private void AddHeatImmediate(long targetKey, int heat)
        {
            int previousStars = 0;
            int newStars = 0;
            int perpIndex = FindPerpetrator(targetKey);
            if (perpIndex < 0) return;
            if (!TryAddHeat(targetKey, heat, _perps[perpIndex].KnownX, _perps[perpIndex].KnownZ, out previousStars, out newStars)) return;
            if (newStars != previousStars) EmitStarsChanged(targetKey, newStars, previousStars);
        }

        private void ApplyMemoryRaise(int perpIndex)
        {
            ref PerpetratorState perp = ref _perps[perpIndex];
            int raised = CooldownModel.MemoryRaiseStars(perp.MemoryStars);
            perp.MemoryStars = 0;
            perp.MemoryExpiry = 0f;
            if (raised <= perp.Stars) return;
            perp.Stars = raised;
            perp.Heat = StarThresholds.ThresholdFor(raised, _tuning);
        }

        private void AbsorbReportsInReportedGroups()
        {
            for (int i = _reportCount - 1; i >= 0; i--)
            {
                int groupIndex = _reports[i].GroupIndex;
                if (groupIndex < 0 || groupIndex >= _groupCount) continue;
                if (!_groups[groupIndex].Reported) continue;
                PendingReport report = _reports[i];
                RemoveReportAt(i);
                EmitReportAbsorbed(report);
            }
        }

        private void RemoveReportAt(int index)
        {
            int last = _reportCount - 1;
            if (index != last) _reports[index] = _reports[last];
            _reports[last] = default(PendingReport);
            _reportCount--;
        }
    }
}
