// Preset button labels, built once and indexed by JobPreset so a refresh never concatenates a string.
namespace Zombera.Jobs.Presentation
{
    public static class JobPresetLabels
    {
        public static readonly string[] All =
        {
            "PRESET: BUILDER",
            "PRESET: SCAVENGER",
            "PRESET: GUARD",
            "PRESET: MEDIC",
            "PRESET: ALL-ROUNDER",
            "PRESET: SUGGESTED",
            "PRESET: CUSTOM"
        };

        public static string For(JobPreset preset)
        {
            var index = (int)preset;
            return (uint)index < (uint)All.Length ? All[index] : All[(int)JobPreset.Suggested];
        }

        public static string For(byte preset)
        {
            var value = (int)preset;
            return (uint)value < (uint)All.Length ? All[value] : All[(int)JobPreset.Suggested];
        }
    }
}
