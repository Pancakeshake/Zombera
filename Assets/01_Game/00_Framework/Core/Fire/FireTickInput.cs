// Scope: F0 fire core - the read-only tick inputs and the result the director consumes.
namespace Zombera.Fire
{
    /// <summary>Everything one tick needs: absolute clock, real and game deltas, and rain.</summary>
    public readonly struct FireTickInput
    {
        public readonly double NowGameHour;

        public readonly float RealDeltaSeconds;

        public readonly double GameHoursDelta;

        public readonly float Rain01;

        public FireTickInput(double nowGameHour, float realDeltaSeconds, double gameHoursDelta, float rain01)
        {
            NowGameHour = nowGameHour;
            RealDeltaSeconds = realDeltaSeconds;
            GameHoursDelta = gameHoursDelta;
            Rain01 = rain01;
        }
    }

    /// <summary>What changed during one tick. OutReason is always the state's current reason.</summary>
    public readonly struct FireTickResult
    {
        public readonly bool PhaseChanged;

        public readonly FirePhase NewPhase;

        public readonly FireOutReason OutReason;

        public FireTickResult(bool phaseChanged, FirePhase newPhase, FireOutReason outReason)
        {
            PhaseChanged = phaseChanged;
            NewPhase = newPhase;
            OutReason = outReason;
        }
    }
}
