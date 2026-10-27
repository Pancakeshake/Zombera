#if UNITY_EDITOR
// UmaCivilianBaker.Report.cs
// The per-submesh bake report: for every baked submesh, which UMA GeneratedMaterial fed it - the
// UMAMaterial asset, the slots and overlays that landed in it, the shader/queue/keywords and a coarse
// kind (atlas / hair / alpha-card / other).
//
// WHY IT IS CAPTURED BEFORE THE STRIP. StripUmaComponents destroys the UMAData, and with it
// generatedMaterials - the only record of which slot and overlay went into which generated material.
// BakeOne snapshots that map while the UMAData is alive; BakeRenderer then pairs each baked material
// with the snapshot of the material it cloned. Nothing here samples pixels, so the cost is bounded by
// the material and fragment counts.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class UmaCivilianBaker
    {
        /// <summary>What one generated UMA material came from - the part only the UMAData knows.</summary>
        private sealed class UmaMaterialSource
        {
            public string SourceName;
            public string Slots;
            public string Overlays;
            public bool IsCrowdAtlas;
        }

        /// <summary>One baked submesh, resolved at bake time while its source material was still known.</summary>
        private sealed class BakedSubmeshReport
        {
            public string MaterialName;
            public string ShaderName;
            public int Queue;
            public string Keywords;
            public string SourceName;
            public string Slots;
            public string Overlays;
            public string Kind;
        }

        /// <summary>
        ///     The report-only state of a bake request. Kept in this partial so the texture/asset halves of
        ///     <see cref="CivilianBakeRequest" /> do not have to carry it.
        /// </summary>
        private sealed partial class CivilianBakeRequest
        {
            /// <summary>
            ///     Generated material instance id -> the source UMAMaterial / slots / overlays that fed it,
            ///     captured from the live UMAData BEFORE the UMA components are stripped.
            /// </summary>
            public Dictionary<int, UmaMaterialSource> UmaMaterialSources;

            /// <summary>One entry per baked submesh, written to the report as the submeshes section.</summary>
            public readonly List<BakedSubmeshReport> SubmeshReports = new();
        }

        /// <summary>
        ///     Snapshots <c>umaData.generatedMaterials.materials</c> keyed by the generated Material's
        ///     instance id, so <see cref="RecordSubmeshReports" /> can resolve a source after the bake has
        ///     cloned it. MUST run before <see cref="StripUmaComponents" />, which destroys the UMAData.
        ///     <para>
        ///         Each GeneratedMaterial holds the source <c>umaMaterial</c> and a
        ///         <c>materialFragments</c> list whose entries carry <c>slotData</c> and
        ///         <c>overlayData</c> / <c>overlayList</c> (UMAData.cs, GeneratedMaterial and
        ///         MaterialFragment). A fragment is exactly one slot's contribution to that material.
        ///     </para>
        /// </summary>
        private static Dictionary<int, UmaMaterialSource> CaptureUmaMaterialSources(
            UMAData umaData, CivilianBakeRequest request)
        {
            var sources = new Dictionary<int, UmaMaterialSource>();
            var generated = umaData != null && umaData.generatedMaterials != null
                ? umaData.generatedMaterials.materials
                : null;
            if (generated == null) return sources;

            for (var i = 0; i < generated.Count; i++)
            {
                var generatedMaterial = generated[i];
                if (generatedMaterial == null) continue;

                var umaMaterial = generatedMaterial.umaMaterial;
                var source = new UmaMaterialSource
                {
                    SourceName = umaMaterial != null ? umaMaterial.name : "n/a",
                    Slots = DescribeSlots(generatedMaterial.materialFragments),
                    Overlays = DescribeOverlays(generatedMaterial.materialFragments),
                    IsCrowdAtlas = request != null && request.IsCrowd && IsCrowdAtlasMaterial(umaMaterial)
                };

                AddSource(sources, generatedMaterial.material, source);
                AddSource(sources, generatedMaterial.secondPassMaterial, source);
            }

            return sources;
        }

        private static void AddSource(
            Dictionary<int, UmaMaterialSource> sources, Material material, UmaMaterialSource source)
        {
            if (material == null) return;
            sources[material.GetInstanceID()] = source;
        }

        private static string DescribeSlots(List<UMAData.MaterialFragment> fragments)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var names = new List<string>();
            if (fragments == null) return "(none)";

            for (var i = 0; i < fragments.Count; i++)
            {
                var slot = fragments[i] != null ? fragments[i].slotData : null;
                if (slot == null) continue;

                var name = slot.slotName;
                if (string.IsNullOrEmpty(name) || !seen.Add(name)) continue;
                names.Add(name);
            }

            return names.Count > 0 ? string.Join(",", names) : "(none)";
        }

        private static string DescribeOverlays(List<UMAData.MaterialFragment> fragments)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var names = new List<string>();
            if (fragments == null) return "(none)";

            for (var i = 0; i < fragments.Count; i++)
            {
                var fragment = fragments[i];
                if (fragment == null) continue;

                var overlays = fragment.overlayData;
                if (overlays != null && overlays.Length > 0)
                {
                    for (var o = 0; o < overlays.Length; o++)
                        AddOverlayName(overlays[o], seen, names);
                    continue;
                }

                var list = fragment.overlayList;
                if (list == null) continue;
                for (var o = 0; o < list.Count; o++)
                    AddOverlayName(list[o], seen, names);
            }

            return names.Count > 0 ? string.Join(",", names) : "(none)";
        }

        private static void AddOverlayName(OverlayData overlay, HashSet<string> seen, List<string> names)
        {
            if (overlay == null || overlay.asset == null) return;

            var name = overlay.asset.overlayName;
            if (string.IsNullOrEmpty(name) || !seen.Add(name)) return;
            names.Add(name);
        }

        /// <summary>
        ///     Pairs every baked material with the snapshot of the source material it cloned. Runs inside
        ///     BakeRenderer, immediately after the clones replace the renderer's shared materials, so the
        ///     index order still matches the submesh order UMA wrote.
        /// </summary>
        private static void RecordSubmeshReports(
            CivilianBakeRequest request, Material[] sourceMaterials, Material[] bakedMaterials)
        {
            if (request == null || bakedMaterials == null) return;

            for (var i = 0; i < bakedMaterials.Length; i++)
            {
                var baked = bakedMaterials[i];
                var source = ResolveSource(request, sourceMaterials, i);
                request.SubmeshReports.Add(new BakedSubmeshReport
                {
                    MaterialName = baked != null ? baked.name : "(null)",
                    ShaderName = baked != null && baked.shader != null ? baked.shader.name : "n/a",
                    Queue = baked != null ? baked.renderQueue : -1,
                    Keywords = DescribeKeywords(baked),
                    SourceName = source != null ? source.SourceName : "n/a",
                    Slots = source != null ? source.Slots : "(none)",
                    Overlays = source != null ? source.Overlays : "(none)",
                    Kind = ClassifyKind(baked, source)
                });
            }
        }

        private static UmaMaterialSource ResolveSource(
            CivilianBakeRequest request, Material[] sourceMaterials, int index)
        {
            if (request.UmaMaterialSources == null || sourceMaterials == null || index >= sourceMaterials.Length)
                return null;

            var sourceMaterial = sourceMaterials[index];
            if (sourceMaterial == null) return null;

            return request.UmaMaterialSources.TryGetValue(sourceMaterial.GetInstanceID(), out var source)
                ? source
                : null;
        }

        private static string DescribeKeywords(Material material)
        {
            if (material == null) return "(none)";

            var keywords = material.shaderKeywords;
            return keywords != null && keywords.Length > 0 ? string.Join(",", keywords) : "(none)";
        }

        private static string ClassifyKind(Material material, UmaMaterialSource source)
        {
            // The crowd Atlas material is the one UMA merged body + garments onto. Matched by the source
            // UMAMaterial, never by the baked clone, whose asset path is its own CivilianMat_*.mat.
            if (source != null && source.IsCrowdAtlas) return "atlas";

            if (material != null && material.shader != null &&
                material.shader.name.IndexOf("Hair", StringComparison.OrdinalIgnoreCase) >= 0)
                return "hair";

            if (material != null && material.shader != null &&
                (material.renderQueue >= 2450 || UsesAlphaCutout(material)))
                return "alpha-card";

            return "other";
        }

        /// <summary>
        ///     True when the generated material came from the crowd Atlas swap: either the shipped Atlas
        ///     UMAMaterial or the in-memory fallback clone.
        /// </summary>
        private static bool IsCrowdAtlasMaterial(UMAMaterial material)
        {
            if (material == null) return false;
            if (string.Equals(material.name, CrowdAtlasFallbackMaterialName, StringComparison.Ordinal))
                return true;

            var path = AssetDatabase.GetAssetPath(material);
            return string.Equals(path, CrowdAtlasMaterialPath, StringComparison.OrdinalIgnoreCase);
        }

        private static bool UsesAlphaCutout(Material material)
        {
            var keywords = material.shaderKeywords;
            if (keywords != null)
            {
                for (var i = 0; i < keywords.Length; i++)
                {
                    var keyword = keywords[i];
                    if (keyword == "_ALPHATEST_ON" || keyword == "_ALPHABLEND_ON" ||
                        keyword == "_ALPHAPREMULTIPLY_ON")
                        return true;
                }
            }

            var renderType = material.GetTag("RenderType", false, string.Empty);
            return renderType.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        ///     Appends the submesh section to the per-seed report. Called once per bake, after every
        ///     renderer has been baked and immediately before the report is written.
        /// </summary>
        private static void AppendSubmeshReport(CivilianBakeRequest request, StringBuilder report)
        {
            if (request == null || report == null) return;

            var entries = request.SubmeshReports;
            report.AppendLine();
            report.AppendLine("--- submeshes ---");
            report.AppendLine("submeshes=" + entries.Count.ToString(CultureInfo.InvariantCulture));

            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                report.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "submesh[{0}] material={1} shader={2} source={3}",
                    i, entry.MaterialName, entry.ShaderName, entry.SourceName));
                report.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "           slots={0} overlays={1} queue={2} keywords={3}",
                    entry.Slots, entry.Overlays, entry.Queue, entry.Keywords));
                report.AppendLine("           kind=" + entry.Kind);
            }
        }
    }
}
#endif
