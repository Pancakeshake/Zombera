// Fixed-capacity event ring plus the small emit helpers the system uses.
namespace Zombera.Wanted
{
    public sealed partial class WantedSystem
    {
        public int DrainEvents(WantedEvent[] dest)
        {
            if (dest == null || dest.Length == 0 || _eventCount == 0) return 0;
            int capacity = _events.Length;
            int count = _eventCount < dest.Length ? _eventCount : dest.Length;
            for (int i = 0; i < count; i++)
            {
                dest[i] = _events[(_eventHead + i) % capacity];
            }
            _eventHead = (_eventHead + count) % capacity;
            _eventCount -= count;
            return count;
        }

        private void Emit(WantedEvent e)
        {
            int capacity = _events.Length;
            if (capacity == 0)
            {
                _droppedEvents++;
                return;
            }
            if (_eventCount == capacity)
            {
                _eventHead = (_eventHead + 1) % capacity;
                _eventCount--;
                _droppedEvents++;
            }
            int tail = (_eventHead + _eventCount) % capacity;
            _events[tail] = e;
            _eventCount++;
        }

        private void EmitStarsChanged(long targetKey, int stars, int previousStars)
        {
            var e = default(WantedEvent);
            e.Kind = WantedEventKind.StarsChanged;
            e.TargetKey = targetKey;
            e.Stars = stars;
            e.PreviousStars = previousStars;
            Emit(e);
        }

        private void EmitReportStarted(in PendingReport report)
        {
            var e = default(WantedEvent);
            e.Kind = WantedEventKind.ReportStarted;
            e.TargetKey = report.TargetKey;
            e.ObserverKey = report.ObserverKey;
            e.Sequence = report.Sequence;
            e.Crime = report.Crime;
            e.Seconds = report.CompleteAt - _now;
            Emit(e);
        }

        private void EmitReportCompleted(in PendingReport report, int stars)
        {
            var e = default(WantedEvent);
            e.Kind = WantedEventKind.ReportCompleted;
            e.TargetKey = report.TargetKey;
            e.ObserverKey = report.ObserverKey;
            e.Sequence = report.Sequence;
            e.Crime = report.Crime;
            e.Stars = stars;
            Emit(e);
        }

        private void EmitReportCancelled(in PendingReport report)
        {
            var e = default(WantedEvent);
            e.Kind = WantedEventKind.ReportCancelled;
            e.TargetKey = report.TargetKey;
            e.ObserverKey = report.ObserverKey;
            e.Sequence = report.Sequence;
            e.Crime = report.Crime;
            e.Seconds = report.CompleteAt - _now;
            Emit(e);
        }

        private void EmitReportAbsorbed(in PendingReport report)
        {
            var e = default(WantedEvent);
            e.Kind = WantedEventKind.ReportAbsorbed;
            e.TargetKey = report.TargetKey;
            e.ObserverKey = report.ObserverKey;
            e.Sequence = report.Sequence;
            e.Crime = report.Crime;
            Emit(e);
        }

        private void EmitReportAbsorbed(WitnessView record)
        {
            var e = default(WantedEvent);
            e.Kind = WantedEventKind.ReportAbsorbed;
            e.TargetKey = record.TargetKey;
            e.ObserverKey = record.ObserverKey;
            e.Sequence = record.Sequence;
            e.Crime = record.Crime;
            Emit(e);
        }

        private void EmitTrespassWarning(WitnessView record, float seconds)
        {
            var e = default(WantedEvent);
            e.Kind = WantedEventKind.TrespassWarning;
            e.TargetKey = record.TargetKey;
            e.ObserverKey = record.ObserverKey;
            e.Sequence = record.Sequence;
            e.Crime = record.Crime;
            e.Seconds = seconds;
            Emit(e);
        }

        private void EmitPoliceDispatched(long targetKey, int stars, int cars, int officers, float seconds)
        {
            var e = default(WantedEvent);
            e.Kind = WantedEventKind.PoliceDispatched;
            e.TargetKey = targetKey;
            e.Stars = stars;
            e.Cars = cars;
            e.Officers = officers;
            e.Seconds = seconds;
            Emit(e);
        }

        private void EmitNoResponse(long targetKey, int stars, NoResponseReason reason)
        {
            var e = default(WantedEvent);
            e.Kind = WantedEventKind.NoResponse;
            e.TargetKey = targetKey;
            e.Stars = stars;
            e.Reason = reason;
            Emit(e);
        }

        private void EmitPoliceArrived(long targetKey, int stars, int cars, int officers)
        {
            var e = default(WantedEvent);
            e.Kind = WantedEventKind.PoliceArrived;
            e.TargetKey = targetKey;
            e.Stars = stars;
            e.Cars = cars;
            e.Officers = officers;
            Emit(e);
        }

        private void EmitPursuitStarted(long targetKey, int stars)
        {
            var e = default(WantedEvent);
            e.Kind = WantedEventKind.PursuitStarted;
            e.TargetKey = targetKey;
            e.Stars = stars;
            Emit(e);
        }

        private void EmitSearchStarted(long targetKey, int stars, float seconds)
        {
            var e = default(WantedEvent);
            e.Kind = WantedEventKind.SearchStarted;
            e.TargetKey = targetKey;
            e.Stars = stars;
            e.Seconds = seconds;
            Emit(e);
        }

        private void EmitCooldownStep(long targetKey, int stars, int previousStars, float seconds)
        {
            var e = default(WantedEvent);
            e.Kind = WantedEventKind.CooldownStep;
            e.TargetKey = targetKey;
            e.Stars = stars;
            e.PreviousStars = previousStars;
            e.Seconds = seconds;
            Emit(e);
        }

        private void EmitCleared(long targetKey, int previousStars)
        {
            var e = default(WantedEvent);
            e.Kind = WantedEventKind.Cleared;
            e.TargetKey = targetKey;
            e.PreviousStars = previousStars;
            Emit(e);
        }
    }
}
