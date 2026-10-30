// Perception occluder profile a piece contributes when complete (PLAN §4.4 / §7.4).
namespace Zombera.Building
{
    /// <summary>
    /// Base sight/sound transmission of a piece. 0 blocks completely, 1 lets everything through;
    /// damage state raises these values (see <see cref="DamageStateThresholds"/>).
    /// </summary>
    public readonly struct OccluderProfile
    {
        public readonly float SightTransmission01;
        public readonly float SoundTransmission01;
        public readonly bool IsOpen;

        public OccluderProfile(float sightTransmission01, float soundTransmission01, bool isOpen)
        {
            SightTransmission01 = sightTransmission01;
            SoundTransmission01 = soundTransmission01;
            IsOpen = isOpen;
        }

        /// <summary>Solid wall / closed leaf: blocks both channels.</summary>
        public static OccluderProfile Blocking => new OccluderProfile(0f, 0f, false);

        /// <summary>Empty opening (doorway arch, gate standing open).</summary>
        public static OccluderProfile Open => new OccluderProfile(1f, 1f, true);

        /// <summary>Boarded window: no sight, sound partly through (PLAN §7.4).</summary>
        public static OccluderProfile BoardedWindow => new OccluderProfile(0f, 0.7f, false);

        public OccluderProfile WithOpen(bool isOpen) =>
            new OccluderProfile(SightTransmission01, SoundTransmission01, isOpen);
    }
}
