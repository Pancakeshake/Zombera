#if UNITY_EDITOR
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>The v2 hospital's two 1-wide stair columns; any other footprint keeps the house cores.</summary>
        private static List<LargeCoreRect> HospitalCoresFor(GenerationPlan plan, ResidentialHouseTemplate template)
        {
            if (UsesClinicProgram(template))
                return new List<LargeCoreRect>();
            if (plan == null || !HospitalForms.TryGet(plan.Width, plan.Depth, out _))
                return LargeCoresForWidth(plan?.Width ?? 0);

            var cores = new List<LargeCoreRect>(2);
            cores.Add(new LargeCoreRect(0, 0, 1, plan.Depth, (0, 1), 0f, (0, 3), 180f));
            var east = plan.Width - 1;
            cores.Add(new LargeCoreRect(east, 0, east + 1, plan.Depth, (east, 1), 0f, (east, 3), 180f));
            return cores;
        }
    }
}
#endif
