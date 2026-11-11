using System;

namespace Zombera.Editor
{
    /// <summary>Whole-centimetre id mapping that does not depend on float noise around a half centimetre.</summary>
    internal static class LayoutTie
    {
        // 0.0005 cm = 0.005 mm: wider than float noise at building scale, far below the 1 cm id grid.
        private const double TieBandCm = 5e-4;

        internal static int Cm(double metres)
        {
            var cm = metres * 100.0;
            var lower = Math.Floor(cm);
            if (Math.Abs(cm - lower - 0.5) <= TieBandCm)
                return (int)lower + 1;
            return (int)Math.Floor(cm + 0.5);
        }
    }
}
