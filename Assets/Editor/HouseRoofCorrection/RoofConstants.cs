#if UNITY_EDITOR
// Roof correction tolerances, ported name-for-name from kit_place.py and overlap_depth.py.
using System.Collections.Generic;

namespace Zombera.Editor
{
    internal static partial class RoofPartCorrector
    {
        private const double ROOF_SIT_TOL = 0.6;
        private const double ROOF_OVERLAP_MIN = 0.01;
        private const double ROOF_CLEARANCE = 0.002;
        private const double ROOF_JOIN_TOL = 0.05;
        private const double ROOF_SEAT_TOL = 1e-6;
        private const double ROOF_CROSS_MIN = 0.2;
        private const double ROOF_ABOVE_INSET = 0.05;
        private const double ROOF_ABOVE_TOL = 0.02;
        private const double ROOF_SEAT_WALL_TOL = 0.12;
        private const double ROOF_WALL_POKE = 0.25;
        private const double ROOF_JOIN_GAP = 0.025;
        private const double FLASHING_EMBED = 0.001;
        private const double ROOF_TRIM_GAP = 0.02;
        private const double ROOF_TRIM_MIN = 0.05;
        private const double ROOF_TRIM_MAX = 2.0;
        private const double ROOF_GRAZE_MAX = 0.3;
        private const double GATE_TOL = 0.002;

        private static readonly HashSet<string> ROOF_SURFACE =
            new HashSet<string> { "roof_panel", "roof_cut" };
        private static readonly HashSet<string> ROOF_CAP =
            new HashSet<string> { "roof_ridge", "roof_hip", "roof_valley", "roof_flashing" };
        private static readonly HashSet<string> ROOF_BOARD =
            new HashSet<string> { "roof_barge", "roof_fascia" };
        private static readonly HashSet<string> ROOF_VALLEY =
            new HashSet<string> { "roof_valley", "roof_hip" };
        private static readonly HashSet<string> ROOF_STRUCTURE =
            new HashSet<string> { "roof_panel", "roof_cut", "wall", "wall_ext" };
        private static readonly HashSet<string> ROOF_SUPPORT =
            new HashSet<string> { "wall_ext", "wall_int", "ceiling" };
        private static readonly HashSet<string> ROOF_WALLS =
            new HashSet<string> { "wall_ext", "wall_int", "wall_window" };
        private static readonly HashSet<string> ROOF_MEET_EDGE =
            new HashSet<string> { "roof_flashing" };
        private static readonly HashSet<string> GATE_CLASSES =
            new HashSet<string> { "contact", "by-design" };
    }
}
#endif
