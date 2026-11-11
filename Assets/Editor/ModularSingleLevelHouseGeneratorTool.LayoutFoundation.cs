#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>
        ///     A band under every ground-level outline edge, from ground to the foundation top. The ground
        ///     floor slab sits on that top, so this also raises every GO2b placement by the same value.
        /// </summary>
        private static bool TryBuildLayoutFoundation(LayoutPlan plan, out string error)
        {
            error = null;
            if (plan.FoundationTop <= 0f)
                return true;
            var ground = plan.Document.Levels[0];
            for (var i = 0; i < ground.Outline.Count; i++)
            {
                var a = ground.Outline[i];
                var b = ground.Outline[(i + 1) % ground.Outline.Count];
                var alongX = Math.Abs(a.Z - b.Z) < 1e-5f;
                var alongZ = Math.Abs(a.X - b.X) < 1e-5f;
                if (!alongX && !alongZ)
                {
                    error = "levels[0].outline[" + i + "]: only axis-aligned edges are supported";
                    return false;
                }

                var axis = alongX ? "x" : "z";
                var line = alongX ? a.Z : a.X;
                var start = alongX ? Mathf.Min(a.X, b.X) : Mathf.Min(a.Z, b.Z);
                var end = alongX ? Mathf.Max(a.X, b.X) : Mathf.Max(a.Z, b.Z);
                if (!TryAddLayoutPlinthRun(plan, "Foundation", "Foundation", axis, line,
                        start, end, plan.FoundationTop, out error))
                    return false;
            }

            return true;
        }
    }
}
#endif
