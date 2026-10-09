using System;
using UnityEngine;

namespace Zombera.World.City
{
    [Serializable]
    public sealed class CityParkScatterSettings
    {
        [Tooltip("Trees scattered inside each Park district. This is the park's whole canopy, so " +
                 "it is sized for a DENSE park rather than a token few - a bench or two and a " +
                 "handful of trees reads as an empty field with litter in it.")]
        [Min(0)] public int treeCountMin = 80;
        [Min(0)] public int treeCountMax = 120;
        [Min(0)] public int benchCountMin = 1;
        [Min(0)] public int benchCountMax = 4;
        [Min(0.5f)] public float loopPathWidthMeters = 1.4f;
        [Min(0.5f)] public float loopPathInsetMeters = 3f;
        [Min(0f)] public float surfaceLiftMeters = 0.05f;

        [Tooltip("Per-tree scale range, as a multiple of the prefab's own size. Trees are the one " +
                 "scatter category whose size varies naturally, so they draw a per-instance scale.")]
        [Min(0.1f)] public float treeScaleMin = 1f;
        [Min(0.1f)] public float treeScaleMax = 2f;

        public void Clamp()
        {
            treeCountMax = Mathf.Max(treeCountMin, treeCountMax);
            benchCountMax = Mathf.Max(benchCountMin, benchCountMax);

            // A settings asset written before these fields existed deserialises them as 0.
            // Treat "both zero" as UNSET and fall back to no scaling: clamping 0 up to the 0.1
            // floor instead would silently shrink a whole city's trees to a tenth of their size.
            if (treeScaleMin <= 0f && treeScaleMax <= 0f)
            {
                treeScaleMin = 1f;
                treeScaleMax = 1f;
            }

            treeScaleMin = Mathf.Max(0.1f, treeScaleMin);
            treeScaleMax = Mathf.Max(treeScaleMin, treeScaleMax);
        }
    }
}
