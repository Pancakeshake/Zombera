// JobBoard posture wiring: raise/decay the squad posture and release paused claims on Alert.
using System;

namespace Zombera.Jobs
{
    public sealed partial class JobBoard
    {
        public void RaisePosture(ThreatPosture to, float gameHourNow, string reason)
        {
            var before = _posture.Posture;
            _posture.Raise(to, gameHourNow, reason);
            if (_posture.Posture == before)
            {
                return;
            }

            MarkAllDirty();
            if (_posture.Posture == ThreatPosture.Alert)
            {
                ReleasePausedClaims();
            }
        }

        public void TickPosture(float gameHourNow)
        {
            var before = _posture.Posture;
            _posture.Tick(gameHourNow);
            if (_posture.Posture != before)
            {
                MarkAllDirty();
            }
        }

        internal void ReleasePausedClaims()
        {
            for (var i = 0; i < _slots.Count; i++)
            {
                var record = _slots[i];
                if (record == null || !ThreatPostureModel.IsPausedFor(ThreatPosture.Alert, record.Spec.ColumnId))
                {
                    continue;
                }

                ReleaseAllClaims(record, InterruptReason.PosturePause, true, true);
            }

            MarkAllDirty();
        }
    }
}
