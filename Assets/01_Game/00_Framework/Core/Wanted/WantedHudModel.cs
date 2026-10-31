// Pure wanted-stars HUD frame: stars, flash, law plate and witness bell state for one selected unit.
namespace Zombera.Wanted
{
    public enum WantedHudPlate
    {
        Hidden = 0,
        PoliceCountdown = 1,
        NoLaw = 2
    }

    public struct WantedHudFrame
    {
        public int FilledStars;
        public bool RedPhase;
        public bool Grey;
        public WantedHudPlate Plate;
        public int PlateMinutes;
        public int PlateSeconds;
        public bool ShowWitnessBell;
        public int SquadMaxStars;
    }

    public static class WantedHudModel
    {
        public static WantedHudFrame Build(
            bool hasStatus,
            in WantedStatus selected,
            int squadMaxStars,
            bool witnessVisible,
            float clockSeconds)
        {
            var frame = default(WantedHudFrame);
            if (!hasStatus)
            {
                frame.SquadMaxStars = ClampStars(squadMaxStars);
                return frame;
            }

            frame.FilledStars = ClampStars(selected.Stars);
            frame.ShowWitnessBell = witnessVisible && selected.PendingReports > 0;

            if (selected.Presence == PolicePresence.Gone)
            {
                frame.Grey = true;
                frame.Plate = WantedHudPlate.NoLaw;
            }
            else
            {
                frame.RedPhase = IsRedPhase(selected.Phase, frame.FilledStars, clockSeconds);
                frame.Plate = PlateFor(selected.Phase);
                if (frame.Plate == WantedHudPlate.PoliceCountdown) SetCountdown(ref frame, selected.ArrivalRemaining);
            }

            frame.SquadMaxStars = SquadMaxStars(squadMaxStars, frame.FilledStars);
            return frame;
        }

        private static WantedHudPlate PlateFor(WantedPhase phase)
        {
            if (phase == WantedPhase.Reported || phase == WantedPhase.Responding) return WantedHudPlate.PoliceCountdown;
            return WantedHudPlate.Hidden;
        }

        private static bool IsRedPhase(WantedPhase phase, int filledStars, float clockSeconds)
        {
            if (filledStars <= 0) return false;
            if (phase != WantedPhase.Searching && phase != WantedPhase.Cooldown) return false;
            if (clockSeconds < 0f) clockSeconds = 0f;
            return (long)(clockSeconds * 4f) % 2 == 1;
        }

        private static void SetCountdown(ref WantedHudFrame frame, float arrivalRemaining)
        {
            var remaining = arrivalRemaining > 0f ? arrivalRemaining : 0f;
            var totalSeconds = (int)System.Math.Ceiling(remaining);
            frame.PlateMinutes = totalSeconds / 60;
            frame.PlateSeconds = totalSeconds % 60;
        }

        private static int ClampStars(int stars)
        {
            if (stars < 0) return 0;
            return stars > 5 ? 5 : stars;
        }

        private static int SquadMaxStars(int squadMaxStars, int filledStars)
        {
            var clamped = ClampStars(squadMaxStars);
            return clamped < filledStars ? filledStars : clamped;
        }
    }
}
