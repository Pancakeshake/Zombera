#if UNITY_EDITOR
// UmaCivilianBaker.LodCards.cs
// Chooses which SUBMESHES each far LOD keeps, and the matching material array.
//
// THE RULE IS THE BAKE REPORT'S kind=alpha-card RULE, refined by the SOURCE material - never the baked
// clone's name (CivilianMat_<seed>_<renderer>_<index> says nothing about what it is, and matching on it
// would break the moment the seed changes):
//   gate     : the report already classified the submesh alpha-card (renderQueue >= 2450 or an alpha
//              keyword / transparent RenderType);
//   hair     : source material, shader or slot name contains "Hair";
//   brow/lash: source material name contains Eyebrow/Eyelash/Brow/Lash, or the slot is M_Eyebrow /
//              FemaleEyelash;
//   other    : any other alpha card.
// LOD2 drops brow/lash only, so the hair silhouette survives. LOD3 drops every card, which is what
// takes the renderer to ONE material (the crowd atlas). The material array is filtered with the same
// keep list, so no slot can shift out of alignment.
//
// WHAT THIS DOES *NOT* FIX, MEASURED. On 20261027 the cards are 5,390 of 49,844 triangles and the
// simplifier already collapses them to 18; the LOD3 floor is the atlas submesh's UV-island seams
// (6,171 of 6,189). Card stripping is for the MATERIAL COUNT; CivilianTierSimplifier's weld is what
// moves the triangle count.

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class UmaCivilianBaker
    {
        /// <summary>What one submesh is, for the LOD keep list. Mirrors the offline CardRule.</summary>
        private enum LodCardClass
        {
            None = 0,
            Hair = 1,
            BrowLash = 2,
            OtherCard = 3
        }

        private static LodCardClass ClassifyLodCard(BakedSubmeshReport entry)
        {
            if (entry == null || !string.Equals(entry.Kind, "alpha-card", StringComparison.OrdinalIgnoreCase))
                return LodCardClass.None;

            if (LodTextContains(entry.SourceName, "hair") || LodTextContains(entry.ShaderName, "hair") ||
                LodTextContains(entry.Slots, "hair"))
                return LodCardClass.Hair;

            if (LodTextContains(entry.SourceName, "eyebrow") || LodTextContains(entry.SourceName, "eyelash") ||
                LodTextContains(entry.SourceName, "brow") || LodTextContains(entry.SourceName, "lash") ||
                LodTextContains(entry.Slots, "eyebrow") || LodTextContains(entry.Slots, "eyelash"))
                return LodCardClass.BrowLash;

            return LodCardClass.OtherCard;
        }

        /// <summary>
        ///     The submesh indices <paramref name="level" /> keeps, in order. Level 1 and the fallback
        ///     path keep everything; level 2 drops brow/lash cards; level 3 drops every alpha card.
        /// </summary>
        private static int[] LodKeptSubmeshes(
            CivilianBakeRequest request, Mesh source, int level, StringBuilder report)
        {
            if (source == null) return Array.Empty<int>();

            var reports = request != null ? request.SubmeshReports : null;
            if (reports == null || reports.Count != source.subMeshCount)
            {
                // A misaligned report would drop the WRONG submesh and its material. Keep everything and
                // say so: the LOD is then correct-looking but sits at the old floor.
                report.AppendLine("  LOD" + level + " cards: SKIPPED - report has " +
                                  (reports != null ? reports.Count : 0) + " submesh(es), mesh has " +
                                  source.subMeshCount + " (keeping all)");
                return AllSubmeshes(source.subMeshCount);
            }

            var keep = new List<int>(source.subMeshCount);
            var dropped = new List<int>();
            for (var s = 0; s < source.subMeshCount; s++)
            {
                var card = ClassifyLodCard(reports[s]);
                var drop = level >= 3 ? card != LodCardClass.None : level == 2 && card == LodCardClass.BrowLash;
                if (drop) dropped.Add(s);
                else keep.Add(s);
            }

            report.AppendLine("  LOD" + level + " cards: kept=" + DescribeIndices(keep) +
                              " dropped=" + DescribeIndices(dropped));
            return keep.ToArray();
        }

        /// <summary>The same keep order applied to the renderer's material array.</summary>
        private static Material[] LodKeptMaterials(Material[] materials, int[] keep)
        {
            if (materials == null) return null;

            var kept = new Material[keep.Length];
            for (var i = 0; i < keep.Length; i++)
            {
                var index = keep[i];
                kept[i] = index >= 0 && index < materials.Length ? materials[index] : null;
            }
            return kept;
        }

        private static int[] AllSubmeshes(int subMeshCount)
        {
            var all = new int[subMeshCount];
            for (var i = 0; i < all.Length; i++) all[i] = i;
            return all;
        }

        private static bool LodTextContains(string value, string needle)
        {
            return value != null && value.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string DescribeIndices(List<int> values)
        {
            if (values == null || values.Count == 0) return "(none)";
            var names = new string[values.Count];
            for (var i = 0; i < names.Length; i++) names[i] = values[i].ToString();
            return string.Join(",", names);
        }
    }
}
#endif
