// Gun-discharge cross-crime rules: a shot is absorbed by a nearby assault/murder and never double-reported.
namespace Zombera.Wanted
{
    public sealed partial class WantedSystem
    {
        /// <summary>
        ///     Applies the gun-discharge rules before the normal group lookup. Returns true when the record is an
        ///     already-absorbed discharge and must be dropped without opening a group or a report.
        /// </summary>
        private bool HandleGunDischarge(WitnessView record)
        {
            if (CrimeCatalog.AbsorbsGunDischarge(record.Crime))
            {
                CloseUnreportedGunDischargeGroups(record.TargetKey);
                return false;
            }
            if (record.Crime != CrimeKind.GunDischarge) return false;
            return IsGunDischargeAbsorbed(record);
        }

        private bool IsGunDischargeAbsorbed(in WitnessView record)
        {
            for (int i = 0; i < _groupCount; i++)
            {
                if (_groups[i].Closed) continue;
                if (_groups[i].TargetKey != record.TargetKey) continue;
                if (!CrimeCatalog.AbsorbsGunDischarge(_groups[i].Crime)) continue;
                if (record.TimeSeconds > _groups[i].LastActTime + _tuning.GunDischargeWindowSeconds) continue;
                return true;
            }
            return false;
        }

        private void CloseUnreportedGunDischargeGroups(long targetKey)
        {
            for (int i = 0; i < _groupCount; i++)
            {
                if (_groups[i].Closed) continue;
                if (_groups[i].TargetKey != targetKey) continue;
                if (_groups[i].Crime != CrimeKind.GunDischarge) continue;
                // Already-reported heat is final; closing it would take heat back, so leave that group open.
                if (_groups[i].Reported) continue;
                CancelReportsOfGroup(i);
                _groups[i].Closed = true;
            }
        }
    }
}
