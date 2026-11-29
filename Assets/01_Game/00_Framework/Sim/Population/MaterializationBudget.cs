using System;

namespace Zombera.World.Population
{
    public static class MaterializationBudget
    {
        public const int Fallback = 260, Ceiling = 500, OverrideMin = 50;
        public const int Low = 150, Mid = 260, High = 380, Top = 500;

        public static int ForHardware(int cpuCores, int systemRamMb, int gpuVramMb)
        {
            if (cpuCores <= 0 || systemRamMb <= 0 || gpuVramMb <= 0) return Fallback;

            // enthusiast desktop; 500 is the design ceiling for live skinned bodies
            if (cpuCores >= 12 && systemRamMb >= 32768 && gpuVramMb >= 12288) return Top;
            // current gaming desktop; about 1.5x the 260 the cap was tuned at
            if (cpuCores >= 8 && systemRamMb >= 16384 && gpuVramMb >= 8192) return High;
            // mainstream PC; keeps the pre-O6 tuned 260
            if (cpuCores >= 6 && systemRamMb >= 12288 && gpuVramMb >= 4096) return Mid;
            // minimum-spec PC; about 0.6x of 260 so animation and skinning stay in budget
            return Low;
        }

        public static int Resolve(int hardwareCap, int overrideCap) =>
            overrideCap <= 0 ? hardwareCap : Math.Clamp(overrideCap, OverrideMin, Ceiling);
    }
}
