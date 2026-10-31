// Crime-group matching, act dedupe, trespass grace and group lifetime.
namespace Zombera.Wanted
{
    public sealed partial class WantedSystem
    {
        private void AdmitRecord(WitnessView record)
        {
            if (HandleGunDischarge(record)) return;
            float window = CrimeCatalog.GroupWindowSeconds(record.Crime, _tuning);
            int groupIndex = FindGroup(record.TargetKey, record.Crime, record.VictimKey, record.TimeSeconds, window);
            if (groupIndex < 0)
            {
                groupIndex = OpenGroup(record);
                if (groupIndex < 0) return;
            }
            else if (record.TimeSeconds > _groups[groupIndex].LastActTime)
            {
                _groups[groupIndex].LastActTime = record.TimeSeconds;
            }

            bool newAct = RegisterAct(groupIndex, record.ActId);
            if (newAct) ApplyNewAct(groupIndex);

            if (_groups[groupIndex].Reported)
            {
                EmitReportAbsorbed(record);
                return;
            }
            AddPendingReport(record, groupIndex);
        }

        private int FindGroup(long targetKey, CrimeKind crime, long victimKey, float timeSeconds, float window)
        {
            for (int i = 0; i < _groupCount; i++)
            {
                if (_groups[i].Closed) continue;
                if (_groups[i].TargetKey != targetKey) continue;
                if (_groups[i].Crime != crime) continue;
                if (_groups[i].VictimKey != victimKey) continue;
                if (timeSeconds > _groups[i].LastActTime + window) continue;
                return i;
            }
            return -1;
        }

        private int OpenGroup(WitnessView record)
        {
            if (_groupCount >= _groups.Length)
            {
                _rejectedItems++;
                return -1;
            }

            int index = _groupCount++;
            ref CrimeGroup group = ref _groups[index];
            group = default(CrimeGroup);
            group.TargetKey = record.TargetKey;
            group.Crime = record.Crime;
            group.VictimKey = record.VictimKey;
            group.LastActTime = record.TimeSeconds;
            group.HouseIdAtOpen = -1;
            group.GraceActive = CrimeCatalog.HasGrace(record.Crime);
            if (!group.GraceActive) return index;

            group.GraceUntil = record.TimeSeconds + _tuning.TrespassGraceSeconds;
            if (_world != null && _world.TryGetPerpetrator(record.TargetKey, out PerpetratorView view))
            {
                group.HouseIdAtOpen = view.HouseId;
            }
            EmitTrespassWarning(record, _tuning.TrespassGraceSeconds);
            return index;
        }

        private bool RegisterAct(int groupIndex, uint actId)
        {
            ref CrimeGroup group = ref _groups[groupIndex];
            if (actId == 0u)
            {
                group.ActCount++;
                return true;
            }

            uint[] acts = _groupActIds[groupIndex];
            for (int i = 0; i < group.StoredActs; i++)
            {
                if (acts[i] == actId) return false;
            }
            if (group.StoredActs < acts.Length)
            {
                acts[group.StoredActs] = actId;
                group.StoredActs++;
            }
            group.ActCount++;
            return true;
        }

        private void ApplyNewAct(int groupIndex)
        {
            ref CrimeGroup group = ref _groups[groupIndex];
            if (group.ActCount <= 1) return;

            int perExtra = CrimeCatalog.PerExtraAct(group.Crime, _tuning);
            if (perExtra <= 0) return;

            int cap = CrimeCatalog.ExtraCap(group.Crime, _tuning);
            if (group.Reported)
            {
                int applied = group.ExtraApplied + perExtra;
                if (applied > cap) applied = cap;
                int delta = applied - group.ExtraApplied;
                group.ExtraApplied = applied;
                group.ExtraHeat = applied;
                if (delta > 0) AddHeatImmediate(group.TargetKey, delta);
                return;
            }

            int total = group.ExtraHeat + perExtra;
            if (total > cap) total = cap;
            group.ExtraHeat = total;
        }

        private void AddPendingReport(WitnessView record, int groupIndex)
        {
            if (IsReportSuppressed(record, groupIndex)) return;

            if (_reportCount >= _reports.Length)
            {
                _rejectedItems++;
                return;
            }

            bool grace = _groups[groupIndex].GraceActive;
            float start = grace ? _groups[groupIndex].GraceUntil : record.TimeSeconds;

            int index = _reportCount++;
            ref PendingReport report = ref _reports[index];
            report = default(PendingReport);
            report.Sequence = record.Sequence;
            report.ObserverKey = record.ObserverKey;
            report.TargetKey = record.TargetKey;
            report.Crime = record.Crime;
            report.GroupIndex = groupIndex;
            report.CrimeX = record.X;
            report.CrimeZ = record.Z;
            report.Path = ChoosePath(record);
            report.CompleteAt = start + PathSeconds(report.Path);
            report.Started = !grace;
            if (!grace) EmitReportStarted(report);
        }

        private bool IsReportSuppressed(in WitnessView record, int groupIndex)
        {
            int groupReports = 0;
            for (int i = 0; i < _reportCount; i++)
            {
                if (_reports[i].GroupIndex != groupIndex) continue;
                if (_reports[i].ObserverKey == record.ObserverKey) return true;
                groupReports++;
            }
            return !record.ObserverIsPolice && groupReports >= _tuning.MaxReportsPerGroup;
        }

        private ReportPath ChoosePath(WitnessView record)
        {
            float collapse = 0f;
            if (_world != null)
            {
                CityContext city = _world.GetCity(record.X, record.Z);
                collapse = city.Collapse01;
            }
            return WitnessReportPolicy.Choose(record.ObserverIsPolice, record.ObserverSeed, collapse, _tuning);
        }

        private float PathSeconds(ReportPath path)
        {
            if (path == ReportPath.Police) return _tuning.PoliceReportSeconds;
            return path == ReportPath.Phone ? _tuning.PhoneSeconds : _tuning.FleeSeconds;
        }

        private void ResolveGraceGroups()
        {
            for (int i = 0; i < _groupCount; i++)
            {
                if (!_groups[i].GraceActive) continue;
                if (_now < _groups[i].GraceUntil) continue;
                ResolveGraceAt(i);
            }
        }

        private void ResolveGraceAt(int groupIndex)
        {
            ref CrimeGroup group = ref _groups[groupIndex];
            group.GraceActive = false;
            if (!SameHouse(group))
            {
                group.Closed = true;
                CancelReportsOfGroup(groupIndex);
                return;
            }
            StartReportsOfGroup(groupIndex);
        }

        private bool SameHouse(in CrimeGroup group)
        {
            if (_world == null) return false;
            if (!_world.TryGetPerpetrator(group.TargetKey, out PerpetratorView view)) return false;
            return view.HouseId == group.HouseIdAtOpen;
        }

        private void StartReportsOfGroup(int groupIndex)
        {
            for (int i = 0; i < _reportCount; i++)
            {
                if (_reports[i].GroupIndex != groupIndex || _reports[i].Started) continue;
                _reports[i].Started = true;
                EmitReportStarted(_reports[i]);
            }
        }

        private void CancelReportsOfGroup(int groupIndex)
        {
            for (int i = _reportCount - 1; i >= 0; i--)
            {
                if (_reports[i].GroupIndex != groupIndex) continue;
                bool wasStarted = _reports[i].Started;
                PendingReport removed = _reports[i];
                RemoveReportAt(i);
                if (wasStarted) EmitReportCancelled(removed);
            }
        }

        private bool GroupHasPendingReports(int groupIndex)
        {
            for (int i = 0; i < _reportCount; i++)
            {
                if (_reports[i].GroupIndex == groupIndex) return true;
            }
            return false;
        }

        private void PurgeGroups()
        {
            for (int i = _groupCount - 1; i >= 0; i--)
            {
                if (_groups[i].GraceActive) continue;
                if (GroupHasPendingReports(i)) continue;
                float window = CrimeCatalog.GroupWindowSeconds(_groups[i].Crime, _tuning) + _tuning.TrespassGraceSeconds;
                if (_now <= _groups[i].LastActTime + window) continue;
                RemoveGroupAt(i);
            }
        }

        private void RemoveGroupAt(int groupIndex)
        {
            int last = _groupCount - 1;
            if (groupIndex != last)
            {
                _groups[groupIndex] = _groups[last];
                uint[] swapped = _groupActIds[groupIndex];
                _groupActIds[groupIndex] = _groupActIds[last];
                _groupActIds[last] = swapped;
                for (int i = 0; i < _reportCount; i++)
                {
                    if (_reports[i].GroupIndex == last) _reports[i].GroupIndex = groupIndex;
                }
            }
            _groups[last] = default(CrimeGroup);
            _groupCount--;
        }
    }
}
