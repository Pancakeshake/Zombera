// Pure throttle for the civilian trespass scan: one report per window for the current player and house, armed only
// by a scan that wrote a record, so a house nobody can see is scanned again on the next refresh.
namespace Zombera.Perception
{
    public sealed class CivilianTrespassThrottle
    {
        private readonly float _windowSeconds;
        private bool _hasReport;
        private int _playerId;
        private int _houseId;
        private float _reportedAt;

        public CivilianTrespassThrottle(float windowSeconds)
        {
            _windowSeconds = windowSeconds;
        }

        /// <summary>False inside the window after a report for this player and house. A clock that went back scans.</summary>
        public bool MayScan(int playerId, int houseId, float now)
        {
            if (!_hasReport || playerId != _playerId || houseId != _houseId) return true;
            return now < _reportedAt || now - _reportedAt >= _windowSeconds;
        }

        public void MarkReported(int playerId, int houseId, float now)
        {
            _hasReport = true;
            _playerId = playerId;
            _houseId = houseId;
            _reportedAt = now;
        }
    }
}
