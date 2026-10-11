#if UNITY_EDITOR
// SceneShapePlan.cs
// The list of content families a BUILD should drop, read from artifacts/build/scene-shape.txt.
//
// WHY THIS IS A FILE AND NOT A CONSTANT. Attributing ~16 s of scene instantiation takes several builds
// that differ by exactly one content family. A constant means a recompile between every variant, and
// editing a .cs file while a build runs makes BuildPipeline.BuildPlayer return a default summary and the
// job fail in about a second (AGENTS.md). One compile, then as many variant builds as the question needs.
//
// AN ABSENT FILE STRIPS NOTHING. Without artifacts/build/scene-shape.txt the shaper only censuses, so a
// normal build ships exactly what it shipped before this class existed. Deleting the file is the undo.
//
// GRAMMAR (one rule per line, '#' starts a comment)
//   strip-family:<Prefix>       destroy whole GameObjects whose name starts with <Prefix>
//   strip-type:<Full.TypeName>  destroy every component whose type name matches
//   strip-colliders             shorthand for every Collider except TerrainCollider
//   strip-lodgroups             shorthand for every LODGroup
//   merge-report                count what a per-cell mesh merge WOULD do; change nothing. Run this first.
//   merge-meshes                perform that merge. Destroys source objects - see StaticMeshMerger.
//   merge-cell-metres:<n>       cell edge for the merge, default 64
//
// The point of stripping at BUILD time is that the scene asset is never touched. World.unity is a 1.78 GB
// binary scene and a scene save is the operation this project has repeatedly been burned by, so every
// measurement below is taken without editing it.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Zombera.Editor.Build
{
    /// <summary>Parsed contents of the build-time scene-shaping plan.</summary>
    internal sealed class SceneShapePlan
    {
        public const string FileName = "scene-shape.txt";

        private readonly List<string> _familyPrefixes = new();
        private readonly List<string> _typeNames = new();
        private readonly List<string> _unrecognised = new();

        /// <summary>True when the plan file was present. Absent means census-only.</summary>
        public bool FileFound { get; private set; }

        public bool StripColliders { get; private set; }
        public bool StripLodGroups { get; private set; }
        public IReadOnlyList<string> FamilyPrefixes => _familyPrefixes;
        public IReadOnlyList<string> TypeNames => _typeNames;
        public IReadOnlyList<string> UnrecognisedLines => _unrecognised;

        /// <summary>True when a merge rule was given at all, in either mode.</summary>
        public bool MergeRequested { get; private set; }

        /// <summary>
        ///     True only for <c>merge-meshes</c>. <c>merge-report</c> counts what a merge would do and changes
        ///     nothing, and is the mode to run first - the other one destroys objects.
        /// </summary>
        public bool MergeApply { get; private set; }

        /// <summary>Cell edge in metres for the merge, from <c>merge-cell-metres:</c>. Default 64.</summary>
        public float MergeCellMetres { get; private set; } = 64f;

        /// <summary>
        ///     True when at least one rule would remove something. Reported rather than assumed, because a
        ///     typo in a rule name would otherwise read exactly like "stripping changed nothing".
        /// </summary>
        public bool StripsAnything =>
            _familyPrefixes.Count > 0 || _typeNames.Count > 0 || StripColliders || StripLodGroups;

        /// <summary>
        ///     True when the rules must run at all, even if they end up changing nothing. A report-only merge
        ///     is the case that separates this from <see cref="ChangesAnything" />: it has to run or the dry
        ///     run prints no report - which is exactly what the first dry-run build did. The plan was read,
        ///     a census was printed, and the merge section was silently absent, which reads as "there was
        ///     nothing to merge" rather than "the rule never executed".
        /// </summary>
        public bool ShouldRunRules => StripsAnything || MergeRequested;

        /// <summary>True when the built scene will differ from the asset on disk. Decides the re-census.</summary>
        public bool ChangesAnything => StripsAnything || MergeApply;

        public static SceneShapePlan Load()
        {
            var plan = new SceneShapePlan();
            var path = BuildPaths.InBuildDirectory(FileName);
            if (!File.Exists(path)) return plan;

            plan.FileFound = true;

            var lines = File.ReadAllLines(path);
            for (var i = 0; i < lines.Length; i++) plan.Consume(lines[i]);

            return plan;
        }

        public string Describe()
        {
            if (!FileFound) return "absent (census only, nothing stripped)";

            var families = _familyPrefixes.Count == 0 ? "(none)" : string.Join(", ", _familyPrefixes);
            var types = _typeNames.Count == 0 ? "(none)" : string.Join(", ", _typeNames);
            var merge = MergeRequested
                ? (MergeApply ? "merge=APPLY" : "merge=REPORT-ONLY") + " cellMetres=" + MergeCellMetres.ToString("0.#")
                : "merge=(none)";
            return "found | colliders=" + StripColliders + " lodGroups=" + StripLodGroups +
                   " families=[" + families + "] types=[" + types + "] " + merge +
                   (_unrecognised.Count == 0 ? string.Empty : " UNRECOGNISED=" + string.Join(" | ", _unrecognised));
        }

        private void Consume(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;

            var line = raw.Trim();
            if (line.StartsWith("#", StringComparison.Ordinal)) return;

            var separator = line.IndexOf(':');
            var keyword = (separator < 0 ? line : line.Substring(0, separator)).Trim();
            var argument = separator < 0 ? string.Empty : line.Substring(separator + 1).Trim();

            switch (keyword.ToLowerInvariant())
            {
                case "strip-colliders":
                    StripColliders = true;
                    break;
                case "strip-lodgroups":
                    StripLodGroups = true;
                    break;
                case "strip-family":
                    if (argument.Length > 0) _familyPrefixes.Add(argument);
                    else _unrecognised.Add(line);
                    break;
                case "strip-type":
                    if (argument.Length > 0) _typeNames.Add(argument);
                    else _unrecognised.Add(line);
                    break;
                case "merge-report":
                    MergeRequested = true;
                    break;
                case "merge-meshes":
                    MergeRequested = true;
                    MergeApply = true;
                    break;
                case "merge-cell-metres":
                    if (float.TryParse(argument, NumberStyles.Float, CultureInfo.InvariantCulture, out var metres) &&
                        metres > 1f)
                        MergeCellMetres = metres;
                    else
                        _unrecognised.Add(line);
                    break;
                default:
                    _unrecognised.Add(line);
                    break;
            }
        }
    }
}
#endif
