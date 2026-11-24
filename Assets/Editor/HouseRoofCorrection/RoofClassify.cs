#if UNITY_EDITOR
// Part classification and roof-group predicates, ported from kit_place.py.
using System.Collections.Generic;

namespace Zombera.Editor
{
    internal static partial class RoofPartCorrector
    {
        private static string RoofId(RoofPart part)
        {
            var pid = part.Id ?? "";
            if (!pid.StartsWith("Roofs/", System.StringComparison.Ordinal)) return null;
            var pieces = pid.Split('/');
            return pieces.Length > 1 ? pieces[1] : null;
        }

        private static double PitchRise(RoofPart part)
        {
            var pitch = part.Roof == null ? null : part.Roof.Pitch;
            if (pitch == null || pitch.Length == 0) return 0.0;
            return pitch[0];
        }

        private static List<RoofPart> PitchedSurfaces(IEnumerable<RoofPart> group)
        {
            var result = new List<RoofPart>();
            foreach (var part in group)
                if (ROOF_SURFACE.Contains(part.Family ?? "") && PitchRise(part) > 1e-9)
                    result.Add(part);
            return result;
        }
    }
}
#endif
