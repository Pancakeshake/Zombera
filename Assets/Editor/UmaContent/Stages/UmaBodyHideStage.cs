#if UNITY_EDITOR
// UmaBodyHideStage.cs
// BuildBodyHide: turns the item's offline body-hide mask into MeshHideAssets and puts exactly those assets
// on the recipe. This is the pipeline replacement for artifacts/garmentswap-unity/tools/ApplyGarmentHide.cs.
//
// WHAT THE HAND TOOL GOT RIGHT, AND IS KEPT HERE:
//  * the real triangle count comes from slot.meshData.submeshes[i].getBaseTriangles(), not from the JSON;
//  * a multi-submesh slot is refused rather than addressed with an index that means something else;
//  * triangleFlags[0][i] is written DIRECTLY, because MeshHideAsset.SetTriangleFlag silently drops the
//    last three indices of every submesh (MeshHideAsset.cs:305);
//  * the recipe's list is keyed by the asset itself, so a removed slot cannot linger.
//
// WHAT IT DID NOT DO, AND THIS DOES:
//  * the decision is data-driven from BodyHideRequired.txt, and a listed item with no file FAILS;
//  * the recipe's MeshHideAssets is REPLACED by exactly the file's slots;
//  * after saving, the recipe and every hide asset are reimported and read back, and a mismatch fails;
//  * an existing asset is loaded rather than recreated, so its GUID survives a rebuild;
//  * hand-painted flags survive: live XOR the last write becomes a per-slot user delta.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Builds the per-triangle body hide from the item's <c>&lt;Item&gt;_bodyhide.json</c>.</summary>
    public sealed partial class UmaBuildBodyHideStage : IUmaContentStage
    {
        private const string RequiredListRelativePath = "Assets/Editor/UmaContent/BodyHideRequired.txt";

        public UmaContentStageId Id => UmaContentStageId.BuildBodyHide;

        public void Execute(UmaContentContext context)
        {
            context.Section("BuildBodyHide");

            if (string.IsNullOrEmpty(context.ItemFolder))
            {
                context.Fail("no item folder, so the body-hide mask path is unknown.");
                return;
            }

            var recipe = context.Recipe;
            if (recipe == null)
            {
                context.Fail("no recipe to attach the body hide to.");
                return;
            }

            var required = ReadRequiredList(context);
            if (required == null)
                return;

            var maskPath = UmaBodyHideMask.RelativePath(context.ItemFolder, context.ItemName);
            var absoluteMaskPath = UmaFolderUtility.ToAbsolute(maskPath);
            UmaBodyHideMask mask = null;
            if (File.Exists(absoluteMaskPath) &&
                !UmaBodyHideMask.TryRead(absoluteMaskPath, out mask, out var readError))
            {
                context.Fail("could not read " + maskPath + ": " + readError);
                return;
            }

            var decision = UmaBodyHideRules.Decide(
                required.Contains(context.ItemName),
                mask,
                UmaContentPipelineRegistry.HidesTorso(context.ItemName),
                context.Category,
                context.ItemName,
                maskPath);

            if (decision.Action == UmaBodyHideAction.Fail)
            {
                context.Fail(decision.Message);
                return;
            }

            context.Line(decision.Message);
            if (decision.Action == UmaBodyHideAction.None)
                return;

            if (!UmaBodyHidePaintSession.TryLoad(absoluteMaskPath, mask, out var paintSession, out var slots, out var loadError))
            {
                context.Fail(loadError);
                return;
            }

            if (!paintSession.TryValidateExistingAssets(context, slots, out var recordError))
            {
                context.Fail(recordError);
                return;
            }

            var assets = new List<MeshHideAsset>(slots.Count);
            var paths = new List<string>(slots.Count);
            var guids = new List<string>(slots.Count);
            var hiddenCounts = new List<int>(slots.Count);

            for (var i = 0; i < slots.Count; i++)
            {
                var paintOnly = !mask.Covers(slots[i].SlotName);
                if (!ApplySlot(slots[i], paintOnly, paintSession, context, out var asset, out var path,
                        out var guid, out var hiddenCount, out var resolvedTriangleCount, out var error))
                {
                    context.Fail(error);
                    return;
                }

                assets.Add(asset);
                paths.Add(path);
                guids.Add(guid);
                hiddenCounts.Add(hiddenCount);
                context.Line("slot=" + slots[i].SlotName + " triangleCount=" + resolvedTriangleCount +
                             " hidden=" + hiddenCount + " asset=" + path + " guid=" + guid);
            }

            paintSession.KeepWrittenFor(slots);
            if (!paintSession.TrySave(out var saveError))
            {
                context.Fail(saveError);
                return;
            }

            ReplaceRecipeAssets(recipe, assets);
            EditorUtility.SetDirty(recipe);
            var toSave = new UnityEngine.Object[assets.Count + 1];
            toSave[0] = recipe;
            for (var i = 0; i < assets.Count; i++)
                toSave[i + 1] = assets[i];
            UmaScopedSave.Save(context, toSave);
            context.Line("MeshHideAssets replaced with " + assets.Count + " asset(s)");

            if (!VerifyReadBack(recipe, paths, guids, hiddenCounts, context))
                return;

            context.Line("body hide OK");
        }

        private static HashSet<string> ReadRequiredList(UmaContentContext context)
        {
            var path = UmaFolderUtility.ToAbsolute(RequiredListRelativePath);
            if (!File.Exists(path))
            {
                context.Fail("body-hide list not found: " + RequiredListRelativePath);
                return null;
            }

            return UmaBodyHideMask.ParseRequired(File.ReadAllLines(path));
        }

        /// <summary>
        ///     Validates one slot and writes its flags. The live bits are copied before Initialize resets
        ///     them; the computed mask is then combined with the user's delta. Validation happens first, so
        ///     a bad mask does not leave a half-written asset behind.
        /// </summary>
        private static bool ApplySlot(
            UmaBodyHideSlot maskSlot,
            bool paintOnly,
            UmaBodyHidePaintSession session,
            UmaContentContext context,
            out MeshHideAsset asset,
            out string path,
            out string guid,
            out int hiddenCount,
            out int triangleCount,
            out string error)
        {
            asset = null;
            path = null;
            guid = null;
            hiddenCount = 0;
            triangleCount = 0;

            if (!TryResolveSlot(maskSlot.SlotName, out var slot, out error))
                return false;

            if (!ValidateSlot(maskSlot, slot, paintOnly, out triangleCount, out error))
                return false;

            // Initialize() resolves the slot through UMAAssetIndexer. Without the indexer it cannot size
            // the flags at all, so fail with the slot name instead of letting a NullReference escape.
            if (UMAAssetIndexer.Instance == null)
            {
                error = "UMAAssetIndexer.Instance is null, so MeshHideAsset.Initialize cannot resolve '" +
                        slot.slotName + "'.";
                return false;
            }

            if (!TryOpenAsset(maskSlot.SlotName, context, out asset, out path, out guid, out var existed,
                    out error))
                return false;

            var written = session.Written(maskSlot.SlotName);
            var user = session.User(maskSlot.SlotName);
            if (!UmaBodyHidePaint.CanApplyExistingAsset(context.ItemName, existed, written, out error))
                return false;

            var liveBits = existed ? CaptureLiveBits(asset, triangleCount) : null;
            asset.AssetSlotName = slot.slotName;
            asset.Initialize();

            if (!TryGetBits(asset, maskSlot.SlotName, triangleCount, out var bits, out error))
                return false;

            var outcome = UmaBodyHidePaint.Apply(
                maskSlot.SlotName,
                triangleCount,
                maskSlot.Hidden,
                liveBits,
                written,
                user);

            if (outcome.TriangleCountChanged)
            {
                if (!session.TryDropChangedSlot(
                        maskSlot.SlotName,
                        written == null ? -1 : written.TriangleCount,
                        user == null ? -1 : user.TriangleCount,
                        triangleCount,
                        out var warning,
                        out error))
                    return false;
                context.Line(warning);
            }

            SetFinalBits(bits, outcome.FinalBits);
            hiddenCount = outcome.HiddenCount;
            if (asset.HiddenCount != hiddenCount)
            {
                error = "'" + maskSlot.SlotName + "': HiddenCount " + asset.HiddenCount + " != final " +
                        hiddenCount + " written";
                return false;
            }

            context.Line(UmaBodyHidePaint.FormatSlotLog(
                maskSlot.SlotName, outcome.Added.Length, outcome.Removed.Length));
            session.Record(maskSlot.SlotName, triangleCount, outcome);

            EditorUtility.SetDirty(asset);
            return true;
        }

        private static bool TryOpenAsset(
            string slotName,
            UmaContentContext context,
            out MeshHideAsset asset,
            out string path,
            out string guid,
            out bool existed,
            out string error)
        {
            asset = null;
            path = null;
            guid = null;
            existed = false;
            error = null;

            var umaFolder = context.ItemFolder + "/" +
                            UmaContentPipelineRegistry.UmaSubfolderName(context.ItemName);
            UmaFolderUtility.EnsureFolder(umaFolder);
            path = umaFolder + "/" + context.ItemName + "_Hide_" + slotName + ".asset";

            asset = AssetDatabase.LoadAssetAtPath<MeshHideAsset>(path);
            existed = asset != null;
            if (!existed)
            {
                asset = ScriptableObject.CreateInstance<MeshHideAsset>();
                AssetDatabase.CreateAsset(asset, path);
            }

            guid = AssetDatabase.AssetPathToGUID(path);
            if (!string.IsNullOrEmpty(guid))
                return true;

            error = "could not obtain a GUID for " + path;
            return false;
        }

        /// <summary>Copies the serialized flags before Initialize() replaces the live BitArray.</summary>
        private static bool[] CaptureLiveBits(MeshHideAsset asset, int triangleCount)
        {
            var flags = asset.triangleFlags;
            if (flags == null || flags.Length != 1 || flags[0] == null || flags[0].Length != triangleCount)
                return null;

            var bits = flags[0];
            var live = new bool[bits.Length];
            for (var i = 0; i < bits.Length; i++)
                live[i] = bits[i];
            return live;
        }

        private static bool TryGetBits(
            MeshHideAsset asset,
            string slotName,
            int triangleCount,
            out BitArray bits,
            out string error)
        {
            bits = null;
            error = null;
            var flags = asset.triangleFlags;
            if (flags == null || flags.Length != 1 || flags[0] == null)
            {
                error = "MeshHideAsset.Initialize produced " + (flags == null ? 0 : flags.Length) +
                        " submesh flag array(s) for '" + slotName + "'; the mask addresses exactly one.";
                return false;
            }

            bits = flags[0];
            if (bits.Length == triangleCount)
                return true;
            error = "MeshHideAsset bit array is " + bits.Length + " long, expected the real triangle count " +
                    triangleCount + " for '" + slotName + "'. Refusing to guess.";
            return false;
        }

        private static void SetFinalBits(BitArray bits, bool[] finalBits)
        {
            // DIRECT writes. SetTriangleFlag rejects triangleIndex >= Length - 3 (MeshHideAsset.cs:305).
            for (var i = 0; i < bits.Length; i++)
                bits[i] = finalBits[i];
        }

        private static bool TryResolveSlot(string slotName, out SlotDataAsset slot, out string error)
        {
            slot = null;
            error = null;

            var indexer = UMAAssetIndexer.Instance;
            if (indexer != null)
                slot = indexer.GetAsset<SlotDataAsset>(slotName);
            if (slot != null)
                return true;

            var guids = AssetDatabase.FindAssets("t:SlotDataAsset");
            for (var i = 0; i < guids.Length; i++)
            {
                var candidate = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(
                    AssetDatabase.GUIDToAssetPath(guids[i]));
                if (candidate != null && string.Equals(candidate.slotName, slotName, StringComparison.Ordinal))
                {
                    slot = candidate;
                    return true;
                }
            }

            error = "SlotDataAsset '" + slotName + "' was not found by slotName.";
            return false;
        }

        private static bool ValidateSlot(
            UmaBodyHideSlot maskSlot,
            SlotDataAsset slot,
            bool paintOnly,
            out int triangleCount,
            out string error)
        {
            triangleCount = 0;
            error = null;

            var data = slot.meshData;
            if (data == null || data.submeshes == null)
            {
                error = "slot '" + maskSlot.SlotName + "' has no mesh data, so its triangle count is unknown.";
                return false;
            }

            if (data.submeshes.Length != 1)
            {
                error = "slot '" + maskSlot.SlotName + "' has " + data.submeshes.Length +
                        " submesh(es); the mask JSON's triangle index concatenates submeshes and cannot be " +
                        "addressed per submesh. Refusing.";
                return false;
            }

            var triangles = data.submeshes[0].getBaseTriangles();
            triangleCount = triangles == null ? 0 : triangles.Length / 3;
            if (!paintOnly && triangleCount != maskSlot.TriangleCount)
            {
                error = "slot '" + maskSlot.SlotName + "': Unity triangle count " + triangleCount +
                        " != mask triangleCount " + maskSlot.TriangleCount + ". Refusing to guess.";
                return false;
            }

            if (slot.subMeshIndex != 0)
            {
                error = "slot '" + maskSlot.SlotName + "': slot.subMeshIndex is " + slot.subMeshIndex +
                        ", not 0. Refusing to flag the wrong submesh.";
                return false;
            }

            return true;
        }

        private static void ReplaceRecipeAssets(UMAWardrobeRecipe recipe, List<MeshHideAsset> assets)
        {
            recipe.MeshHideAssets ??= new List<MeshHideAsset>();
            recipe.MeshHideAssets.Clear();
            recipe.MeshHideAssets.AddRange(assets);
        }

        /// <summary>
        ///     Reimports the recipe and every hide asset, reloads the recipe, and confirms the asset set and each
        ///     hidden count. The GUIDs are carried through the same reload so a rebuilt item keeps its assets.
        /// </summary>
        private static bool VerifyReadBack(
            UMAWardrobeRecipe recipe,
            List<string> expectedPaths,
            List<string> expectedGuids,
            List<int> expectedHidden,
            UmaContentContext context)
        {
            var recipePath = AssetDatabase.GetAssetPath(recipe);
            if (string.IsNullOrEmpty(recipePath))
            {
                context.Fail("could not resolve the recipe's asset path for the read-back.");
                return false;
            }

            for (var i = 0; i < expectedPaths.Count; i++)
                AssetDatabase.ImportAsset(expectedPaths[i], ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(recipePath, ImportAssetOptions.ForceUpdate);

            var reloaded = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(recipePath);
            if (reloaded == null)
            {
                context.Fail("read-back could not reload " + recipePath);
                return false;
            }

            var actual = reloaded.MeshHideAssets ?? new List<MeshHideAsset>();
            if (actual.Count != expectedPaths.Count)
            {
                context.Fail("read-back: " + recipePath + " holds " + actual.Count +
                             " MeshHideAsset(s), expected " + expectedPaths.Count);
                return false;
            }

            var expected = new HashSet<string>(expectedPaths, StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < actual.Count; i++)
            {
                var asset = actual[i];
                var path = asset == null ? null : AssetDatabase.GetAssetPath(asset);
                if (string.IsNullOrEmpty(path) || !expected.Contains(path) || !seen.Add(path))
                {
                    context.Fail("read-back: " + recipePath + " holds an unexpected MeshHideAsset '" +
                                 (path ?? "(null)") + "'.");
                    return false;
                }

                var expectedIndex = expectedPaths.IndexOf(path);
                if (asset.HiddenCount != expectedHidden[expectedIndex])
                {
                    context.Fail("read-back: " + path + " hides " + asset.HiddenCount +
                                 " triangle(s), expected " + expectedHidden[expectedIndex]);
                    return false;
                }

                var guid = AssetDatabase.AssetPathToGUID(path);
                if (!string.Equals(guid, expectedGuids[expectedIndex], StringComparison.Ordinal))
                {
                    context.Fail("read-back: GUID of " + path + " changed from " +
                                 expectedGuids[expectedIndex] + " to " + guid);
                    return false;
                }
            }

            context.Line("read-back recipe=" + recipePath + " MeshHideAssets=" + actual.Count +
                         " hidden=" + HiddenSummary(expectedPaths, expectedHidden) + " GUID(s) unchanged");
            return true;
        }

        private static string HiddenSummary(List<string> paths, List<int> hidden)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < paths.Count; i++)
            {
                if (i > 0)
                    builder.Append(',');
                builder.Append(Path.GetFileNameWithoutExtension(paths[i])).Append('=').Append(hidden[i]);
            }

            return builder.Length == 0 ? "(none)" : builder.ToString();
        }
    }
}
#endif
