#if UNITY_EDITOR
// EditorReloadCostProbe.cs
// Records what the editor looked like around every domain reload, so the cost of a reload can be CORRELATED
// with the state that produced it instead of guessed at.
//
// WHY THIS EXISTS. Measured 2026-10-01 in this project: ordinary editor reloads are cheap - median 0.383 s
// across 21 same-day `RefreshV2` reloads - but play-mode transitions sit in a tail running 148-192 s, with 170
// reloads over 60 s in the log. Inside one of those, Unity reports `Imports: total=0 (actual=0)` and
// `CompileScripts: 1.45 ms`, so the cost is neither importing nor compiling. It is ~150 s of native
// `ImportOutOfDateAssets` plus `ProcessInitializeOnLoadAttributes` (~74 s) and
// `AwakeInstancesAfterBackupRestoration` (~32 s).
//
// The two candidates that would explain a 400x spread are the WINDOWS being restored (the Profiler window is
// known to hold 2,000 resident frames here) and the SCENE being torn down (World.unity is 1.78 GB with 125,820
// renderers). Nothing in this project has ever measured either, and AGENTS.md records that a similar guess
// about the Scene View was made and then REFUTED by experiment. So this probe measures rather than asserts.
//
// IT WRITES TO artifacts/reload-probe/reloads.txt: one line per reload, appended, newest last. Readings are
// taken as close to the reload as the callbacks allow, which is why the "before" values are recorded in
// beforeAssemblyReload and the "after" values in delayCall.
//
// IT NEVER THROWS AND NEVER BLOCKS. Every reading is individually guarded: a diagnostic that breaks the editor
// is worse than no diagnostic.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Zombera.Editor.PlayTest
{
    /// <summary>Logs editor state around each domain reload to correlate reload cost with that state.</summary>
    [InitializeOnLoad]
    internal static class EditorReloadCostProbe
    {
        private const string RelativePath = "artifacts/reload-probe/reloads.txt";

        /// <summary>
        ///     SessionState key for the pre-reload snapshot.
        /// </summary>
        /// <remarks>
        ///     The snapshot is stashed in SessionState rather than a static field because the reload it describes
        ///     DESTROYS the domain: a static written in beforeAssemblyReload and read in afterAssemblyReload
        ///     does not survive, which is why the first version logged "before: (not observed)" on every single
        ///     reload. SessionState is the only state that crosses that boundary.
        /// </remarks>
        private const string PendingKey = "Zombera.ReloadProbe.PendingBefore";

        private const string CountKey = "Zombera.ReloadProbe.Count";

        private static int _reloadCount;

        static EditorReloadCostProbe()
        {
            try
            {
                AssemblyReloadEvents.beforeAssemblyReload += OnBeforeReload;
                AssemblyReloadEvents.afterAssemblyReload += OnAfterReload;
            }
            catch (Exception)
            {
                // Never let a probe stop the editor from loading.
            }
        }

        private static void OnBeforeReload()
        {
            try
            {
                SessionState.SetString(PendingKey, Snapshot("before"));
            }
            catch (Exception)
            {
                // Ignored by design.
            }
        }

        private static void OnAfterReload()
        {
            try
            {
                var before = SessionState.GetString(PendingKey, null);
                SessionState.EraseString(PendingKey);

                _reloadCount = SessionState.GetInt(CountKey, 0) + 1;
                SessionState.SetInt(CountKey, _reloadCount);

                var builder = new StringBuilder(1024);
                builder.AppendLine("--- reload #" + _reloadCount.ToString(CultureInfo.InvariantCulture) +
                                   "  utc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + " ---");
                builder.AppendLine(before ??
                                   "before: (not observed - the reload that first loaded this probe cannot see itself)");
                builder.AppendLine(Snapshot("after"));

                Append(builder.ToString());
            }
            catch (Exception)
            {
                // Ignored by design.
            }
        }

        /// <summary>
        ///     The state most likely to govern reload cost. Window counts are here because window restoration is
        ///     the leading suspect; profiler frames because 2,000 of them ride across every reload in this
        ///     project; scene/object counts because tearing down a 1.78 GB scene is the other suspect.
        /// </summary>
        private static string Snapshot(string phase)
        {
            var builder = new StringBuilder(512);
            builder.Append(phase).Append(": ");

            builder.Append("isPlaying=").Append(Safe(() => EditorApplication.isPlaying ? "1" : "0"));
            builder.Append(" compiling=").Append(Safe(() => EditorApplication.isCompiling ? "1" : "0"));
            builder.Append(" updating=").Append(Safe(() => EditorApplication.isUpdating ? "1" : "0"));

            builder.Append(" profilerEnabled=").Append(Safe(() => UnityEngine.Profiling.Profiler.enabled ? "1" : "0"));
            builder.Append(" profilerFrames=").Append(Safe(() => ProfilerDriver.lastFrameIndex.ToString(CultureInfo.InvariantCulture)));
            builder.Append(" profilerFirst=").Append(Safe(() => ProfilerDriver.firstFrameIndex.ToString(CultureInfo.InvariantCulture)));
            builder.Append(" profilerArea=").Append(Safe(() => ProfilerDriver.profileEditor ? "editor" : "player"));

            builder.Append(" sceneViews=").Append(CountWindows("SceneView"));
            builder.Append(" gameViews=").Append(CountWindows("GameView"));
            builder.Append(" profilerWindows=").Append(CountWindows("ProfilerWindow"));
            builder.Append(" inspectorWindows=").Append(CountWindows("InspectorWindow"));
            builder.Append(" hierarchyWindows=").Append(CountWindows("SceneHierarchyWindow"));
            builder.Append(" projectBrowsers=").Append(CountWindows("ProjectBrowser"));

            builder.Append(" openScenes=").Append(Safe(CountOpenScenes));
            builder.Append(" rootObjects=").Append(Safe(() => UnityEngine.SceneManagement.SceneManager.GetActiveScene().rootCount.ToString(CultureInfo.InvariantCulture)));

            builder.Append(" monoMB=").Append(Safe(() => (UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() / (1024d * 1024d)).ToString("F1", CultureInfo.InvariantCulture)));
            builder.Append(" reservedMB=").Append(Safe(() => (UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong() / (1024d * 1024d)).ToString("F1", CultureInfo.InvariantCulture)));

            return builder.ToString();
        }

        /// <summary>
        ///     Counts open editor windows of a given type.
        /// </summary>
        /// <remarks>
        ///     Resolved by SCANNING loaded assemblies for the type name, not by <c>Type.GetType</c>: the first
        ///     version used GetType with an assembly-qualified name and every window count came back -1, which
        ///     is the probe reporting "I could not tell" rather than "there are none". Types are cached, and the
        ///     scan is one pass per reload, not per reading.
        /// </remarks>
        private static int CountWindows(string typeName)
        {
            try
            {
                var type = ResolveEditorType(typeName);
                if (type == null)
                    return -1;

                var found = Resources.FindObjectsOfTypeAll(type);
                return found != null ? found.Length : 0;
            }
            catch (Exception)
            {
                return -1;
            }
        }

        private static readonly Dictionary<string, Type> ResolvedTypes = new(StringComparer.Ordinal);

        private static Type ResolveEditorType(string typeName)
        {
            if (ResolvedTypes.TryGetValue(typeName, out var cached))
                return cached;

            Type resolved = null;

            try
            {
                var assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (var a = 0; a < assemblies.Length && resolved == null; a++)
                {
                    var assembly = assemblies[a];
                    var name = assembly.GetName().Name;

                    // Editor windows live in UnityEditor assemblies; skip scanning the game and package set.
                    if (name == null || !name.StartsWith("UnityEditor", StringComparison.Ordinal))
                        continue;

                    resolved = assembly.GetType("UnityEditor." + typeName, throwOnError: false);
                }
            }
            catch (Exception)
            {
                resolved = null;
            }

            ResolvedTypes[typeName] = resolved;
            return resolved;
        }

        private static string CountOpenScenes()
        {
            try
            {
                var count = UnityEngine.SceneManagement.SceneManager.sceneCount;
                var builder = new StringBuilder();
                for (var i = 0; i < count; i++)
                {
                    if (i > 0)
                        builder.Append('+');
                    builder.Append(UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).name);
                }

                return count + "(" + builder + ")";
            }
            catch (Exception)
            {
                return "?";
            }
        }

        private static string Safe(Func<string> read)
        {
            try
            {
                return read();
            }
            catch (Exception)
            {
                return "?";
            }
        }

        private static void Append(string text)
        {
            try
            {
                var root = Directory.GetParent(Application.dataPath);
                var basePath = root != null ? root.FullName : Application.dataPath;
                var path = Path.Combine(basePath, RelativePath.Replace('/', Path.DirectorySeparatorChar));
                var directory = Path.GetDirectoryName(path);

                if (directory != null)
                    Directory.CreateDirectory(directory);

                File.AppendAllText(path, text, new UTF8Encoding(false));
            }
            catch (Exception)
            {
                // Ignored by design.
            }
        }
    }
}
#endif
