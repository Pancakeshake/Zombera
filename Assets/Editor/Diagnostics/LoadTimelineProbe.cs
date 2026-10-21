// LoadTimelineProbe.cs
// Stamps every console line during a play session into artifacts/diag/load-timeline.txt, and calls out
// any GAP between consecutive lines that is long enough to matter.
//
// WHY THIS EXISTS. The world load is reported by Unity as one opaque block - "Integration: 390533 ms" for
// World.unity - and no stage instrumentation can see inside it, because Integration covers native object
// creation AND every script's Awake/OnEnable. What IS observable is the console: the game logs a handful of
// lines during the load, and the time between two of those lines is time spent in whatever runs between them.
// So the slow step is located by finding the GAP, not by guessing a subsystem.
//
// WHY A FILE AND NOT THE CONSOLE. The load blocks the main thread, which is exactly when Unity.Pipeline
// tool calls time out and no agent can read the console. A file written with a flush per line survives a
// wedged editor, and can be read with ordinary file tools while the editor is still busy.
//
// IT IS OFF BY DEFAULT AND GATES ON SessionState, so a normal play session pays nothing and the flag
// survives the domain reload that play mode itself causes. Enable with LoadTimelineProbe.Enable().

#if UNITY_EDITOR
using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor.Diagnostics
{
    /// <summary>Records a timestamped timeline of console output across a play session.</summary>
    [InitializeOnLoad]
    public static class LoadTimelineProbe
    {
        private const string EnabledKey = "Zombera.LoadTimeline.Enabled";
        private const string RelativePath = "artifacts/diag/load-timeline.txt";

        /// <summary>Gaps at or above this are called out explicitly. Below a second is ordinary noise.</summary>
        private const double GapSeconds = 1.0;

        /// <summary>Hard cap per session so a runaway log source cannot fill the disk.</summary>
        private const int MaxLines = 20000;

        private static double _runStart;
        private static double _lastLineAt;
        private static int _lines;
        private static bool _subscribed;

        static LoadTimelineProbe()
        {
            try
            {
                EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
                _runStart = 0d;
            }
            catch (Exception)
            {
                // A diagnostic that breaks the editor is worse than no diagnostic.
            }
        }

        private static bool IsEnabled
        {
            get
            {
                try
                {
                    return SessionState.GetBool(EnabledKey, false);
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        /// <summary>Turns the probe on for this editor session, arming it for the next play mode entry.</summary>
        public static string Enable()
        {
            SessionState.SetBool(EnabledKey, true);
            Subscribe();
            return "load timeline ENABLED -> " + AbsolutePath();
        }

        /// <summary>Turns the probe off. Existing output is left in place.</summary>
        public static string Disable()
        {
            SessionState.SetBool(EnabledKey, false);
            Unsubscribe();
            return "load timeline DISABLED";
        }

        /// <summary>Reports whether the probe is armed, so a caller can confirm before spending a run.</summary>
        public static string Status()
        {
            return "enabled=" + IsEnabled + " subscribed=" + _subscribed +
                   " linesThisRun=" + _lines.ToString(CultureInfo.InvariantCulture) +
                   " file=" + AbsolutePath();
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (!IsEnabled)
                return;

            try
            {
                if (change == PlayModeStateChange.EnteredPlayMode)
                {
                    BeginRun();
                }
                else if (change == PlayModeStateChange.EnteredEditMode)
                {
                    Write(Elapsed(), "FOOTER", "play mode exited");
                    Unsubscribe();
                }
            }
            catch (Exception)
            {
                // Ignored by design.
            }
        }

        private static void BeginRun()
        {
            _runStart = EditorApplication.timeSinceStartup;
            _lastLineAt = _runStart;
            _lines = 0;

            Write(0d, "HEADER", "play session started; gap threshold " +
                                GapSeconds.ToString("F1", CultureInfo.InvariantCulture) + "s");

            Subscribe();

            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
        }

        private static void Subscribe()
        {
            if (_subscribed)
                return;

            Application.logMessageReceived += OnLog;
            _subscribed = true;
        }

        private static void Unsubscribe()
        {
            if (!_subscribed)
                return;

            Application.logMessageReceived -= OnLog;
            _subscribed = false;
        }

        /// <summary>
        ///     Subscribes to the console. Called here as well as from play mode entry because the probe can be
        ///     enabled AFTER play mode has already begun.
        /// </summary>
        private static void OnLog(string message, string stackTrace, LogType type)
        {
            if (_runStart <= 0d || _lines >= MaxLines)
                return;

            Write(Elapsed(), "LOG/" + type, FirstLine(message));
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            Write(Elapsed(), "SCENE-LOADED", scene.name + " (" + mode + ")");
        }

        private static void OnActiveSceneChanged(Scene previous, Scene next)
        {
            Write(Elapsed(), "ACTIVE-SCENE", (previous.IsValid() ? previous.name : "<none>") + " -> " + next.name);
        }

        private static double Elapsed()
        {
            if (_runStart <= 0d)
                return 0d;

            return EditorApplication.timeSinceStartup - _runStart;
        }

        /// <summary>
        ///     Appends one timestamped line, plus a GAP marker when a long silence preceded it. Flushed on every
        ///     write on purpose: the case this exists for is a wedged main thread, and a buffered tail would be
        ///     lost exactly then.
        /// </summary>
        private static void Write(double elapsed, string kind, string text)
        {
            try
            {
                if (_lines >= MaxLines)
                    return;

                var builder = new StringBuilder(160);
                var delta = _runStart > 0d ? elapsed - _lastLineAt : 0d;

                if (_runStart > 0d && delta >= GapSeconds)
                {
                    builder.Append(">>> GAP ").Append(delta.ToString("F1", CultureInfo.InvariantCulture))
                        .Append("s before ").Append(kind).AppendLine();
                    _lines++;
                }

                builder.Append('+').Append(elapsed.ToString("F3", CultureInfo.InvariantCulture))
                    .Append("s  ").Append(kind).Append("  ").Append(text).AppendLine();

                File.AppendAllText(AbsolutePath(), builder.ToString(), Utf8NoBom);

                _lastLineAt = elapsed;
                _lines++;
            }
            catch (Exception)
            {
                // Ignored by design: a full disk or a locked file must not disturb the session under test.
            }
        }

        private static readonly UTF8Encoding Utf8NoBom = new(false);

        private static string FirstLine(string message)
        {
            if (string.IsNullOrEmpty(message))
                return string.Empty;

            var newline = message.IndexOf('\n');
            var line = newline >= 0 ? message.Substring(0, newline) : message;

            return line.Length > 300 ? line.Substring(0, 300) + "..." : line.TrimEnd();
        }

        private static string AbsolutePath()
        {
            var root = Directory.GetParent(Application.dataPath);
            var basePath = root != null ? root.FullName : Application.dataPath;
            var path = Path.Combine(basePath, RelativePath.Replace('/', Path.DirectorySeparatorChar));
            var directory = Path.GetDirectoryName(path);

            if (directory != null)
                Directory.CreateDirectory(directory);

            return path;
        }
    }
}
#endif
