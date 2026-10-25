#if UNITY_EDITOR
// ItemPipelineDiscovery.cs
// Finds the items in the inbox and resolves their MODEL. It does NOT decide what they are.
//
// WHY THE CATEGORY MOVED OUT OF HERE: this used to read the category from the inbox FOLDER NAME and
// refuse anything it could not classify. That made a path load-bearing - renaming a folder silently
// changed which branch of the stage DAG ran - and it meant the operator's intent was never stated, only
// implied by where they happened to put a file. The category now comes from an UmaPipelinePreset chosen
// per item in the window, so the inbox is FLAT and the choice is explicit.
//
// PRESETS ARE ASSETS, SO THIS FILE STILL MUST NOT TOUCH THE ASSETDATABASE. That is the property that lets
// the window show the plan before anything runs, and it is why a candidate leaves here with no preset
// attached: the window loads the presets and calls AttachPreset. A candidate with a model but no preset
// is not runnable, and says so.
//
// Accepted shapes, in a FLAT inbox (no category folders):
//     <inbox>/<Item>.fbx              one loose model per item
//     <inbox>/<Item>/<anything>.fbx   one folder per item, model (plus textures) inside
//
// See docs/uma-content-pipeline.md.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Zombera.Inventory;

namespace Zombera.Editor
{
    /// <summary>What the filesystem could establish about an entry. Category is deliberately absent.</summary>
    public enum ItemPipelineCandidateStatus
    {
        /// <summary>Item name and model both resolved. A preset must still be chosen before it can run.</summary>
        Resolved,

        /// <summary>The same item name was supplied twice (a loose file and a folder, say).</summary>
        DuplicateItem,

        /// <summary>An item folder exists but holds no model file at all.</summary>
        MissingModel,

        /// <summary>An item folder holds more than one model, so which one is the item is undefined.</summary>
        MultipleModels
    }

    /// <summary>One entry from the inbox: where its model is, what preset it carries, and whether it can run.</summary>
    public sealed class ItemPipelineCandidate
    {
        public ItemPipelineCandidate(
            string sourceFolder,
            string itemName,
            string modelPath,
            ItemPipelineCandidateStatus status,
            string detail)
        {
            SourceFolder = sourceFolder;
            ItemName = itemName;
            ModelPath = modelPath;
            Status = status;
            Detail = detail;
        }

        /// <summary>The item's folder relative to the inbox root. Empty for a loose model file.</summary>
        public string SourceFolder { get; }

        public string ItemName { get; }

        /// <summary>Absolute path of the model, or the folder for MissingModel/MultipleModels.</summary>
        public string ModelPath { get; }

        public ItemPipelineCandidateStatus Status { get; internal set; }

        /// <summary>Why the FILESYSTEM refused it. Always populated for a refusal.</summary>
        public string Detail { get; internal set; }

        /// <summary>The preset chosen in the window. Null until an operator picks one.</summary>
        public UmaPipelinePreset Preset { get; private set; }

        /// <summary>Why the attached preset cannot route a build. Empty when it can, or when none is set.</summary>
        public string PresetError { get; private set; }

        public bool HasPreset => Preset != null;

        /// <summary>The category a run is keyed on - supplied by the preset, never by a folder name.</summary>
        public string Category => Preset != null ? Preset.Category : "(no preset)";

        public UmaContentKind Kind => Preset != null ? Preset.Kind : UmaContentKind.Clothing;

        /// <summary>
        ///     Both halves are required: a model with no preset has no category, and a preset with no model
        ///     has nothing to build. A preset that names a slot the race does not declare is refused here
        ///     too, so the failure appears in the plan rather than as an item that never equips.
        /// </summary>
        public bool IsRunnable =>
            Status == ItemPipelineCandidateStatus.Resolved
            && Preset != null
            && string.IsNullOrEmpty(PresetError);

        /// <summary>Empty when runnable; otherwise the one thing the operator has to fix.</summary>
        public string BlockReason
        {
            get
            {
                if (Status != ItemPipelineCandidateStatus.Resolved)
                    return Detail;

                if (Preset == null)
                    return "no preset assigned - choose one.";

                return PresetError;
            }
        }

        /// <summary>
        ///     Attaches the operator's choice and validates it immediately, so an invalid preset shows as a
        ///     refusal in the list rather than surfacing later as a recipe that never equips.
        /// </summary>
        public void AttachPreset(UmaPipelinePreset preset)
        {
            Preset = preset;
            PresetError = null;

            if (preset != null && !preset.IsValid(out var reason))
                PresetError = reason;
        }

        /// <summary>
        ///     The colour variants to build FROM this item, which becomes their shape. Empty means "just the
        ///     item itself".
        ///     <para>
        ///     Attached rather than discovered because a variant is a decision, not a file: nothing on disk
        ///     says a garment should also exist in blue. <see cref="ItemPipelineDiscovery" /> stays
        ///     filesystem-only and knows nothing about this.
        ///     </para>
        /// </summary>
        public IReadOnlyList<UmaContentVariant> Variants => _variants;

        private readonly List<UmaContentVariant> _variants = new List<UmaContentVariant>();

        public void AttachVariants(IReadOnlyList<UmaContentVariant> variants)
        {
            _variants.Clear();
            if (variants == null)
                return;

            for (var i = 0; i < variants.Count; i++)
            {
                if (variants[i] == null) continue;
                if (!variants[i].IsValid(out _)) continue; // an invalid row is reported by the window, not built

                // TWO ROWS, ONE NAME, ONE SET OF FILES. Every path a variant writes is derived from
                // itemName + "_" + variantName, so a second row with the same name would load the first row's
                // recipe and item and overwrite them - one variant on disk while both are reported. The first
                // row keeps the name; later ones are dropped (the window marks them before a run).
                if (UmaContentVariant.IndexOfName(_variants, variants[i].Name) >= 0) continue;

                _variants.Add(variants[i]);
            }
        }

        /// <summary>One report line: status, category, item, and why not when refused.</summary>
        public string Describe()
        {
            var subject = Subject();
            var reason = BlockReason;

            return (IsRunnable ? "Runnable" : "Refused") + "  " + Category + "  " + subject
                   + (string.IsNullOrEmpty(reason) ? string.Empty : "  -- " + reason);
        }

        /// <summary>
        ///     The path the operator can find on disk. <see cref="SourceFolder" /> already names the item's
        ///     folder, so appending <see cref="ItemName" /> to it printed <c>Hat/Hat</c> - a path that does
        ///     not exist. A resolved entry names its model file; a folder-level refusal names the folder.
        /// </summary>
        private string Subject()
        {
            if (string.IsNullOrEmpty(SourceFolder))
                return ItemName;

            return Status == ItemPipelineCandidateStatus.Resolved
                ? SourceFolder + "/" + Path.GetFileName(ModelPath)
                : SourceFolder;
        }
    }

    /// <summary>Scans a flat inbox into pipeline items. Filesystem only - never touches the AssetDatabase.</summary>
    public static class ItemPipelineDiscovery
    {
        /// <summary>
        ///     Where the Item Pipeline window looks by default, project-relative.
        ///     INSIDE <c>Assets/</c>, so the inbox is visible in the Project window and an FBX can be dropped
        ///     straight into it. The consequence to know about: Unity imports whatever lands here using
        ///     DEFAULT importer settings, before the pipeline ever sees it -- including a material import
        ///     mode that auto-creates materials. <c>IngestStage</c> sets the real settings on its own copy
        ///     under the item folder, so the pipeline result is correct either way; only the inbox copy is
        ///     imported loosely.
        /// </summary>
        public const string DefaultInboxRoot = "Assets/00_Inbox/Models";

        /// <summary>
        ///     Resolves an inbox root to an absolute path. Accepts either an absolute path or a
        ///     project-relative one, because the default is project-relative while an operator pasting a
        ///     path out of Explorer will paste an absolute one.
        /// </summary>
        public static string ResolveRoot(string inboxRoot)
        {
            if (string.IsNullOrWhiteSpace(inboxRoot))
                return UmaFolderUtility.ToAbsolute(DefaultInboxRoot);

            return Path.IsPathRooted(inboxRoot)
                ? inboxRoot
                : UmaFolderUtility.ToAbsolute(inboxRoot);
        }

        /// <summary>
        ///     Scans <paramref name="inboxRoot" /> and returns every entry it found. Refused entries are
        ///     RETURNED rather than dropped, so the window can show what it refused and why instead of
        ///     silently doing nothing. <paramref name="report" /> is a readable summary.
        /// </summary>
        public static List<ItemPipelineCandidate> Scan(string inboxRoot, out string report)
        {
            var root = ResolveRoot(inboxRoot);
            var candidates = new List<ItemPipelineCandidate>();
            var builder = new StringBuilder();

            builder.AppendLine("inbox=" + root);

            if (!Directory.Exists(root))
            {
                builder.AppendLine("(no such folder - nothing to do. Create it and drop <Item>.fbx " +
                                   "or <Item>/<model>.fbx into it.)");
                report = builder.ToString();
                return candidates;
            }

            // Loose models: <root>/<Item>.fbx
            var loose = Directory.GetFiles(root);
            Array.Sort(loose, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < loose.Length; i++)
            {
                if (!ItemPipelineAssetUtility.IsSupportedModelPath(loose[i]))
                    continue;

                candidates.Add(new ItemPipelineCandidate(
                    string.Empty, Path.GetFileNameWithoutExtension(loose[i]), loose[i],
                    ItemPipelineCandidateStatus.Resolved, "ok"));
            }

            // Item folders: <root>/<Item>/<model>. One level only - deeper nesting would make "which model
            // is the item" ambiguous, which is a refusal rather than a guess.
            var folders = Directory.GetDirectories(root);
            Array.Sort(folders, StringComparer.OrdinalIgnoreCase);
            builder.AppendLine("itemFolders=" + folders.Length);
            for (var i = 0; i < folders.Length; i++)
                ScanItemFolder(folders[i], root, candidates);

            Deduplicate(candidates, builder);

            candidates.Sort(static (a, b) =>
                string.Compare(a.ItemName, b.ItemName, StringComparison.OrdinalIgnoreCase));

            AppendSummary(candidates, builder);
            report = builder.ToString();
            return candidates;
        }

        private static void ScanItemFolder(
            string itemFolder, string inboxRoot, List<ItemPipelineCandidate> candidates)
        {
            var itemName = Path.GetFileName(itemFolder);
            // Relative to the inbox root, which is what SourceFolder's contract says. Handing it the item
            // name conflated the two fields; on a flat inbox the two strings are equal, so the report is
            // fixed by printing this once (Describe) rather than by the value here.
            var sourceFolder = itemFolder.StartsWith(inboxRoot, StringComparison.OrdinalIgnoreCase)
                ? itemFolder.Substring(inboxRoot.Length)
                    .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                : itemName;
            var files = Directory.GetFiles(itemFolder);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            var found = new List<string>();
            for (var i = 0; i < files.Length; i++)
            {
                if (ItemPipelineAssetUtility.IsSupportedModelPath(files[i]))
                    found.Add(files[i]);
            }

            if (found.Count == 0)
            {
                candidates.Add(new ItemPipelineCandidate(
                    sourceFolder, itemName, itemFolder, ItemPipelineCandidateStatus.MissingModel,
                    "item folder holds no model file (.fbx/.obj/.dae/.blend)."));
                return;
            }

            if (found.Count > 1)
            {
                candidates.Add(new ItemPipelineCandidate(
                    sourceFolder, itemName, itemFolder, ItemPipelineCandidateStatus.MultipleModels,
                    "item folder holds " + found.Count + " models (" + string.Join(", ", ToNames(found)) +
                    "); keep exactly one so the item is unambiguous."));
                return;
            }

            candidates.Add(new ItemPipelineCandidate(
                sourceFolder, itemName, found[0], ItemPipelineCandidateStatus.Resolved, "ok"));
        }

        /// <summary>
        ///     Marks every entry sharing an item name as a duplicate - ALL of them, not just the later ones.
        ///     Which of the two is "the real one" is not ours to decide, and running either would be a coin
        ///     flip that silently overwrites the other's assets.
        ///     <para>
        ///     Only RESOLVED entries count. A folder the folder scan already refused (no model, several
        ///     models) is not a second copy of the item, so counting it refused the only real model:
        ///     <c>&lt;inbox&gt;/Hat.fbx</c> beside a texture-only <c>&lt;inbox&gt;/Hat/</c> reported "supplied
        ///     2 times; keep one" for a duplicate that does not exist.
        ///     </para>
        /// </summary>
        private static void Deduplicate(List<ItemPipelineCandidate> candidates, StringBuilder builder)
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < candidates.Count; i++)
            {
                if (candidates[i].Status != ItemPipelineCandidateStatus.Resolved)
                    continue;

                counts.TryGetValue(candidates[i].ItemName, out var count);
                counts[candidates[i].ItemName] = count + 1;
            }

            var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                if (candidate.Status != ItemPipelineCandidateStatus.Resolved)
                    continue;

                if (counts[candidate.ItemName] < 2)
                    continue;

                candidate.Status = ItemPipelineCandidateStatus.DuplicateItem;
                candidate.Detail = "supplied " + counts[candidate.ItemName] + " times; keep one.";

                // Report each duplicate name ONCE. Every entry in the group is marked, so logging without
                // this guard printed the same refusal twice.
                if (reported.Add(candidate.ItemName))
                    builder.AppendLine("  REFUSED duplicate '" + candidate.ItemName + "' ("
                                       + counts[candidate.ItemName] + " entries)");
            }
        }

        private static void AppendSummary(List<ItemPipelineCandidate> candidates, StringBuilder builder)
        {
            var usableModels = 0;
            var refused = 0;
            for (var i = 0; i < candidates.Count; i++)
            {
                if (candidates[i].Status == ItemPipelineCandidateStatus.Resolved)
                    usableModels++;
                else
                    refused++;
            }

            builder.AppendLine("models=" + usableModels + " refused=" + refused
                               + " (a preset is still required for each model)");
            for (var i = 0; i < candidates.Count; i++)
                builder.AppendLine("  " + candidates[i].Describe());
        }

        private static List<string> ToNames(List<string> paths)
        {
            var names = new List<string>(paths.Count);
            for (var i = 0; i < paths.Count; i++)
                names.Add(Path.GetFileName(paths[i]));
            return names;
        }
    }
}
#endif
