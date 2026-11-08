#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>The v2 hospital ambulance bay as a footprint hole; empty on every other form/level.</summary>
        private static List<RectInt> HospitalFootprintCutouts(GenerationPlan plan,
            ResidentialHouseTemplate template, int level)
        {
            var rects = new List<RectInt>();
            if (level != 0 || !HospitalForms.TryGet(plan.Width, plan.Depth, out var form) ||
                form.BayKind != HospitalBayKind.Cutout)
                return rects;

            rects.Add(new RectInt(HospitalForm.BayX0, HospitalForm.BayZ0,
                HospitalForm.BayX1 - HospitalForm.BayX0, HospitalForm.BayZ1 - HospitalForm.BayZ0));
            return rects;
        }

        /// <summary>One cut door on the bay's centre column, from the corridor row into the cut.</summary>
        private static List<(Vector2Int owned, Vector2Int cut)> HospitalCutoutDoors(GenerationPlan plan,
            ResidentialHouseTemplate template, int level)
        {
            var doors = new List<(Vector2Int owned, Vector2Int cut)>();
            var rects = HospitalFootprintCutouts(plan, template, level);
            if (rects.Count == 0)
                return doors;

            var bay = rects[0];
            var centre = bay.x + bay.width / 2;
            doors.Add((new Vector2Int(centre, HospitalForm.CorridorZ), new Vector2Int(centre, bay.y)));
            return doors;
        }
    }
}
#endif
