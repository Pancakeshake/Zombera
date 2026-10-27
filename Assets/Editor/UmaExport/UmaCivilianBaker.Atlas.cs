#if UNITY_EDITOR
// UmaCivilianBaker.Atlas.cs
// The crowd-only material atlas, the height clamp, and the written-texture reporting.
//
// WHY. A NoAtlas UMAMaterial gives every slot its own generated material, so a dressed civilian measured
// 13-14 materials/submeshes and one atlas per slot. UMA merges generated materials only when the
// UMAMaterial is materialType Atlas, so pointing the atlas-eligible slots at ONE Atlas material merges
// body + garments into a single GeneratedMaterial, submesh and atlas at `atlasSize`.
//
// WHICH ATLAS ASSET - THE SHIPPED ONE. UMA content already ships
// UMA_Cutout_Diffuse_Normal_Metallic.asset: materialType 1 (Atlas), channels
// DiffuseTexture/NormalMap/Texture on _BaseMap/_BumpMap/_MetallicGlossMap - exactly the channel shape the
// garment slots use, with channel 0 already the DiffuseTexture type UMA atlases. It is also the only
// shipped Atlas material in the project with that 3-channel diffuse shape, and the 20262029 bake report is
// consistent with the body slots already using it (all three of their channels came back as generated
// RenderTextures, which only an atlased channel produces). It is used AS-IS: no asset is created or
// modified, and only SlotData.altMaterial is touched.
//
// FALLBACK. If that asset ever moves, the pass clones the garment material
// (UMA_Tinted_Diffuse_Normal_Metallic.asset) in memory with materialType -> Atlas and channel 0
// TintedTexture -> DiffuseTexture. The clone is destroyed again; the shipped asset is never written.
//
// RESTORE. Every slot's previous altMaterial goes into a SlotMaterialSwapPlan and is put back in a finally
// at the same point as the generator.atlasResolution override, so a throwing generate cannot leave the
// crowd atlas on the recipe.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;
using Zombera.UI.Menus.CharacterCreation;

namespace Zombera.Editor
{
    public static partial class UmaCivilianBaker
    {
        /// <summary>
        ///     The shipped Atlas UMAMaterial the crowd body + garments are merged onto. UMA content, so it
        ///     is shared with every other UMA character; the crowd pass only reads it.
        /// </summary>
        public const string CrowdAtlasMaterialPath =
            "Assets/UMA/Content/Core/HumanShared/Materials/Standard/UMA_Cutout_Diffuse_Normal_Metallic.asset";

        /// <summary>
        ///     The NoAtlas garment material the fallback clone is derived from. Every garment slot is
        ///     built with it (the clothing pipeline's UMAMaterial), and the clone is never saved.
        /// </summary>
        public const string CrowdAtlasFallbackSourcePath =
            "Assets/02_Shared/ScriptableObjects/UmaContentMaterials/UMA_Tinted_Diffuse_Normal_Metallic.asset";

        /// <summary>Name of the fallback clone; the primary path uses the shipped asset's own name.</summary>
        public const string CrowdAtlasFallbackMaterialName = "UMA_CrowdAtlas_Diffuse_Normal_Metallic";

        /// <summary>
        ///     The live crowd swap: the atlas material plus the plan that puts every touched slot back.
        ///     Restored in the same <c>finally</c> as the generator override.
        /// </summary>
        private sealed class CrowdAtlasSwap
        {
            private readonly SlotData[] _slots;
            private readonly SlotMaterialSwapPlan<UMAMaterial> _plan;
            private readonly List<string> _separate = new List<string>();
            private readonly List<string> _wrongShape = new List<string>();
            private UMAMaterial _atlas;
            private bool _ownsAtlas;
            private int _alreadyAtlas;

            private CrowdAtlasSwap(SlotData[] slots, UMAMaterial atlas, bool ownsAtlas)
            {
                _slots = slots;
                _atlas = atlas;
                _ownsAtlas = ownsAtlas;
                _plan = new SlotMaterialSwapPlan<UMAMaterial>();
            }

            public int Count => _plan.Count;

            /// <summary>
            ///     Points every eligible slot at one Atlas material. Returns null (leaving every slot
            ///     untouched) when the recipe or the atlas material is unavailable.
            /// </summary>
            public static CrowdAtlasSwap Apply(UMAData umaData, StringBuilder report)
            {
                var slots = umaData != null && umaData.umaRecipe != null ? umaData.umaRecipe.slotDataList : null;
                if (slots == null)
                {
                    report.AppendLine("atlas: SKIPPED - the recipe exposed no slot list");
                    return null;
                }

                var atlas = ResolveCrowdAtlasMaterial(report, out var ownsAtlas);
                if (atlas == null) return null;

                var swap = new CrowdAtlasSwap(slots, atlas, ownsAtlas);
                try
                {
                    swap.SwapEligibleSlots(atlas);
                }
                catch (Exception)
                {
                    // A throw halfway through must not leave half the recipe wearing the crowd atlas.
                    swap.Restore(report);
                    throw;
                }

                report.AppendLine("atlasMaterial=" + atlas.name + " sourceAsset=" +
                                  (ownsAtlas ? CrowdAtlasFallbackSourcePath : CrowdAtlasMaterialPath) +
                                  (ownsAtlas
                                      ? " (in-memory clone: materialType=Atlas, channel0=DiffuseTexture; not saved)"
                                      : " (shipped asset, materialType=" + atlas.materialType + ")"));
                report.AppendLine(swap.Describe());

                if (swap.Count == 0)
                {
                    swap.Restore(report);
                    return null;
                }

                return swap;
            }

            /// <summary>Assigns the atlas to every eligible slot, recording each previous value first.</summary>
            private void SwapEligibleSlots(UMAMaterial atlas)
            {
                var expectedShape = ReadChannelShape(atlas);

                for (var i = 0; i < _slots.Length; i++)
                {
                    var slot = _slots[i];
                    if (slot == null || slot.material == null) continue;

                    if (!UmaCivilianAtlasPolicy.ShouldAtlasSlot(slot.slotName))
                    {
                        _separate.Add(slot.slotName);
                        continue;
                    }

                    if (slot.material == atlas)
                    {
                        // Already on the shared atlas: no override needed, and it still merges.
                        _alreadyAtlas++;
                        continue;
                    }

                    if (!UmaCivilianAtlasPolicy.SameChannelShape(expectedShape, ReadChannelShape(slot.material)))
                    {
                        _wrongShape.Add(slot.slotName);
                        continue;
                    }

                    if (_plan.Record(i, slot.altMaterial))
                        slot.altMaterial = atlas;
                }
            }

            private string Describe() => string.Format(
                CultureInfo.InvariantCulture,
                "atlasSlots={0}/{1} keptSeparate={2} channelMismatch={3} alreadyAtlas={4}",
                _plan.Count, _slots.Length, FormatSlotList(_separate), FormatSlotList(_wrongShape), _alreadyAtlas);

            /// <summary>
            ///     Puts every recorded altMaterial back and destroys a fallback clone. Safe to call twice
            ///     and on a partially applied swap.
            /// </summary>
            public void Restore(StringBuilder report)
            {
                var restored = 0;
                if (_plan != null)
                {
                    _plan.Restore((index, previous) =>
                    {
                        if (_slots == null || index < 0 || index >= _slots.Length) return;
                        if (_slots[index] == null) return;

                        _slots[index].altMaterial = previous;
                        restored++;
                    });
                }

                var destroyed = false;
                if (_ownsAtlas && _atlas != null)
                {
                    UnityEngine.Object.DestroyImmediate(_atlas);
                    destroyed = true;
                }

                _atlas = null;
                _ownsAtlas = false;

                report.AppendLine("atlasSlotsRestored=" + restored.ToString(CultureInfo.InvariantCulture) +
                                  " atlasCloneDestroyed=" + destroyed);
            }

            private static string FormatSlotList(List<string> slotNames) =>
                slotNames == null || slotNames.Count == 0 ? "(none)" : string.Join(",", slotNames);
        }

        /// <summary>
        ///     The shared Atlas material: the shipped one when present, otherwise a transient clone of the
        ///     garment material (reported, and destroyed on restore).
        /// </summary>
        private static UMAMaterial ResolveCrowdAtlasMaterial(StringBuilder report, out bool owned)
        {
            owned = false;

            var shipped = AssetDatabase.LoadAssetAtPath<UMAMaterial>(CrowdAtlasMaterialPath);
            if (IsUsableAtlasMaterial(shipped))
                return shipped;

            report.AppendLine("atlas: shipped Atlas material unusable (" + CrowdAtlasMaterialPath +
                              "); falling back to an in-memory clone");

            var clone = BuildCrowdAtlasClone(report);
            owned = clone != null;
            return clone;
        }

        private static bool IsUsableAtlasMaterial(UMAMaterial material) =>
            material != null &&
            material.materialType == UMAMaterial.MaterialType.Atlas &&
            material.channels != null &&
            material.channels.Length > 0 &&
            material.channels[0].channelType == UMAMaterial.ChannelType.DiffuseTexture;

        /// <summary>
        ///     Creates the transient Atlas clone of the garment material, or null when that asset is
        ///     missing. The clone is never saved; its only job is to be read by one generate.
        /// </summary>
        private static UMAMaterial BuildCrowdAtlasClone(StringBuilder report)
        {
            var source = AssetDatabase.LoadAssetAtPath<UMAMaterial>(CrowdAtlasFallbackSourcePath);
            if (source == null)
            {
                report.AppendLine("atlas: SKIPPED - fallback material missing: " + CrowdAtlasFallbackSourcePath);
                return null;
            }

            if (source.channels == null || source.channels.Length == 0)
            {
                report.AppendLine("atlas: SKIPPED - fallback material has no channels: " + CrowdAtlasFallbackSourcePath);
                return null;
            }

            var clone = UnityEngine.Object.Instantiate(source);
            clone.name = CrowdAtlasFallbackMaterialName;
            clone.hideFlags = HideFlags.DontSave;
            clone.materialType = UMAMaterial.MaterialType.Atlas;

            // A fresh channel array, so no later edit can write through into the shipped asset.
            var channels = new UMAMaterial.MaterialChannel[source.channels.Length];
            for (var i = 0; i < channels.Length; i++) channels[i] = source.channels[i];
            channels[0].channelType = UMAMaterial.ChannelType.DiffuseTexture;
            clone.channels = channels;

            report.AppendLine("atlasChannelTypes=" + DescribeChannelTypes(channels));
            return clone;
        }

        private static string[] ReadChannelShape(UMAMaterial material)
        {
            var channels = material != null ? material.channels : null;
            if (channels == null || channels.Length == 0) return Array.Empty<string>();

            var shape = new string[channels.Length];
            for (var i = 0; i < channels.Length; i++) shape[i] = channels[i].materialPropertyName ?? string.Empty;
            return shape;
        }

        private static string DescribeChannelTypes(UMAMaterial.MaterialChannel[] channels)
        {
            var builder = new StringBuilder(channels.Length * 12);
            for (var i = 0; i < channels.Length; i++)
            {
                if (i > 0) builder.Append(',');
                builder.Append(channels[i].channelType);
                builder.Append('=');
                builder.Append(channels[i].materialPropertyName ?? "(null)");
            }

            return builder.ToString();
        }

        /// <summary>
        ///     Crowd bodies are clamped into the DNA band the garments were measured against. Requested
        ///     heights outside 0.48-0.52 were the visible fit/height failures; the sidecar records the
        ///     value that actually built, so a later rebuild reproduces the clamped body.
        /// </summary>
        private static void ClampCrowdHeight(CharacterAppearanceProfile profile, StringBuilder report)
        {
            var values = profile != null ? profile.bodyValues : null;
            if (values == null) return;

            for (var i = 0; i < values.Count; i++)
            {
                var entry = values[i];
                if (entry == null) continue;
                if (!string.Equals(entry.dnaName, "height", StringComparison.OrdinalIgnoreCase)) continue;

                var requested = entry.dnaValue;
                entry.dnaValue = UmaCivilianAtlasPolicy.ClampCrowdHeight(requested);
                report.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "dna.height request={0:F3} -> {1:F3} (crowd fit band {2:F2}-{3:F2})",
                    requested, entry.dnaValue,
                    UmaCivilianAtlasPolicy.CrowdHeightMin, UmaCivilianAtlasPolicy.CrowdHeightMax));
                return;
            }
        }
    }
}
#endif
