// JobBoard posture wiring: raise/decay the squad posture. Alert pauses work, it never releases a
// claim: a paused job keeps its workers and its progress until the posture leaves Alert.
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
    }
}
