// DuplicatePluginScopeJob.cs
//
// Removes the duplicate-assembly conflicts Unity resolves on EVERY domain reload by excluding the losing copy of
// each contested plugin from the Editor platform - the one platform where it is provably already dead weight.
//
// WHY THE EDITOR PLATFORM AND NOT DELETION. Unity logs, on every reload, nine lines of the form
//
//   Duplicate assembly 'System.Reflection.Metadata.dll' with different versions detected, using
//   'Packages/com.unity.ai.assistant/Plugins/Shared/System.Reflection.Metadata.dll' (10.0.0.1) and ignoring
//   'Assets/Plugins/NuGet/System.Reflection.Metadata.dll' (7.0.0.0).
//
// Five of those nine losers live under Assets/Plugins/NuGet. Deleting them was tried and reverted: 41
// *.Player.csproj files carry 205 HintPath references to those exact files, and the ai.assistant copies they lose to
// are declared Editor-only in their own importers (`Any: enabled: 0`, every standalone target excluded), so a PLAYER
// build still needs the Assets copies. Excluding them from the EDITOR only - which is the one platform where Unity
// has already decided to ignore them - cannot change what a player resolves, and cannot remove a reference the
// editor compiler was actually using, because the editor was already loading the other copy.
//
// WHY THE UNITY API AND NOT THE .meta FILE. Hand-editing `Exclude Editor:` / `Editor: enabled:` in the five .meta
// files was tried first and does not survive: Unity re-serialized all five back to their original state within the
// same second, so the edit never reached a reload. The PluginImporter is the authority on its own serialization.
//
// The job is idempotent and writes what it changed, before it changes it, to artifacts/plugin-scope/last-run.txt.
//
// IT LIVES IN CityPipeline, NOT Tooling, because it queues through EditorJobQueue: Assets/Editor/Tooling is its own
// assembly (Zombera.Editor.Tooling.asmdef) and does not reference the one that owns the queue, so a Tooling copy does
// not compile. Verified the hard way.

using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.CityPipeline
{
    /// <summary>Excludes the duplicate plugin copies the Editor already ignores, so the reload conflict goes away.</summary>
    public static class DuplicatePluginScopeJob
    {
        private const string ArtifactDir = "artifacts/plugin-scope";
        private const string ReportFile = "last-run.txt";

        /// <summary>
        ///     The copies Unity ignores in the Editor. Each is a DIFFERENT VERSION of an assembly that
        ///     Packages/com.unity.ai.assistant supplies, and Unity logs the pair as a conflict on every reload.
        /// </summary>
        private static readonly string[] LoserPaths =
        {
            "Assets/Plugins/NuGet/Microsoft.Bcl.AsyncInterfaces.dll",
            "Assets/Plugins/NuGet/System.Reflection.Metadata.dll",
            "Assets/Plugins/NuGet/System.Collections.Immutable.dll",
            "Assets/Plugins/NuGet/System.Runtime.CompilerServices.Unsafe.dll",
            "Assets/Plugins/NuGet/System.Text.Encodings.Web.dll"
        };

        public static string ReportPath =>
            Path.Combine(Directory.GetCurrentDirectory(), ArtifactDir, ReportFile);

        /// <summary>Queues the scope change. Refused rather than queued behind a running job.</summary>
        public static bool Queue(out string error) =>
            EditorJobQueue.TryBegin("duplicate plugin scope", Run, out error);

        /// <summary>Queues the inverse, so a bad outcome is one call away from being undone.</summary>
        public static bool QueueRestore(out string error) =>
            EditorJobQueue.TryBegin("duplicate plugin scope restore", Restore, out error);

        private static EditorJobResult Run()
        {
            var text = new StringBuilder();
            text.Append("duplicate plugin scope\n");
            text.Append("utc=").Append(DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)).Append('\n');
            text.Append("action=excludeFromEditor\n");

            var changed = 0;
            var already = 0;
            var missing = 0;
            for (var i = 0; i < LoserPaths.Length; i++)
            {
                var path = LoserPaths[i];
                var importer = AssetImporter.GetAtPath(path) as PluginImporter;
                if (importer == null)
                {
                    missing++;
                    text.Append("  MISSING ").Append(path).Append('\n');
                    continue;
                }

                var wasEditor = importer.GetCompatibleWithEditor();
                // The value worth recording is the ORIGINAL, so an unexpected editor-side outcome can be undone
                // without knowing what this job did.
                text.Append("  ").Append(path)
                    .Append(" editorBefore=").Append(wasEditor ? '1' : '0')
                    .Append(" anyPlatform=").Append(importer.GetCompatibleWithAnyPlatform() ? '1' : '0')
                    .Append(" standalone=")
                    .Append(importer.GetCompatibleWithPlatform(BuildTarget.StandaloneWindows64) ? '1' : '0')
                    .Append('\n');

                if (!wasEditor)
                {
                    already++;
                    continue;
                }

                WriteReport(text, "writing importers");
                importer.SetCompatibleWithEditor(false);
                importer.SaveAndReimport();
                changed++;
            }

            text.Append("excluded=").Append(changed)
                .Append(" alreadyExcluded=").Append(already)
                .Append(" missing=").Append(missing).Append('\n');
            text.Append("expect=the five Duplicate assembly lines for Assets/Plugins/NuGet disappear from the next\n")
                .Append("       reload, four remain (both CodeAnalysis copies and Bcl.Memory are won by Assets/\n")
                .Append("       copies, and Unity.Collections.Tests loses to ai.assistant - those need a package change)\n");
            return EditorJobResult.Success(Build(text));
        }

        private static EditorJobResult Restore()
        {
            var text = new StringBuilder();
            text.Append("duplicate plugin scope\n");
            text.Append("utc=").Append(DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)).Append('\n');
            text.Append("action=restoreEditorPlatform\n");

            var restored = 0;
            for (var i = 0; i < LoserPaths.Length; i++)
            {
                var importer = AssetImporter.GetAtPath(LoserPaths[i]) as PluginImporter;
                if (importer == null)
                    continue;
                text.Append("  ").Append(LoserPaths[i])
                    .Append(" editorBefore=").Append(importer.GetCompatibleWithEditor() ? '1' : '0').Append('\n');
                if (importer.GetCompatibleWithEditor())
                    continue;
                WriteReport(text, "restoring importers");
                importer.SetCompatibleWithEditor(true);
                importer.SaveAndReimport();
                restored++;
            }

            text.Append("restored=").Append(restored).Append('\n');
            return EditorJobResult.Success(Build(text));
        }

        private static string Build(StringBuilder text) => text.ToString();

        /// <summary>
        ///     Persists the report BEFORE a reimport, because <c>SaveAndReimport</c> triggers the domain reload that
        ///     kills this job - and a job killed mid-flight leaves `running=true` in the queue status, which reads
        ///     like a hang rather than a completed change.
        /// </summary>
        private static void WriteReport(StringBuilder text, string phase)
        {
            var path = ReportPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllText(path, text + "phase=" + phase + "\n");
        }
    }
}
