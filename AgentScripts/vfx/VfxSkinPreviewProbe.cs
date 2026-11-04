using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AgentScripts
{
    /// <summary>P6c edit-mode probe for the queued UMA InfectedSkin preview (start/status/abort only).</summary>
    public static class VfxSkinPreviewProbe
    {
        private const string PreviewTypeName = "Zombera.Editor.UmaZombieInfectedPreview, Zombera.Editor";
        private const string BuildMethodName = "Build", ClearMethodName = "Clear";
        private const string DoneFolder = @"A:\Zombera\artifacts\uma-zombies\infected-preview";
        private const string DonePath = DoneFolder + @"\done.txt", DoneLine = "done=true";
        private const float OriginX = 60f;

        public static string StartPreview()
        {
            var guard = Guard();
            if (guard != null) return JsonUtility.ToJson(new BuildReport {ok = false, error = guard});
            try
            {
                var type = FindType();
                if (type == null) return Missing(PreviewTypeName);
                var build = FindMethod(type, BuildMethodName, new[] {typeof(string), typeof(float)});
                if (build == null) return Missing(PreviewTypeName + "." + BuildMethodName);
                ArchiveDone();
                var report = Invoke(build, new object[] {string.Empty, OriginX}) as string ?? string.Empty;
                return JsonUtility.ToJson(new BuildReport {ok = true, build = report});
            }
            catch (Exception exception)
            {
                return JsonUtility.ToJson(new BuildReport {ok = false, error = Describe(exception)});
            }
        }

        public static string PreviewStatus()
        {
            var status = ReadStatus();
            if (!File.Exists(DonePath) && status.error == null) return "{\"done\":false}";
            return JsonUtility.ToJson(status);
        }

        public static string Abort()
        {
            string error = null;
            try
            {
                var type = FindType();
                MethodInfo clear = type == null ? null : FindMethod(type, ClearMethodName, Type.EmptyTypes);
                if (clear == null) error = "preview entry missing: " + PreviewTypeName + "." + ClearMethodName;
                else
                {
                    try { Invoke(clear, null); }
                    catch (Exception exception) { error = Describe(exception); }
                }
                RemoveProbeRoots();
                var left = TildeRoots();
                return JsonUtility.ToJson(new AbortReport {
                    ok = error == null && left.Length == 0, error = error,
                    tildeRoots = left, tildeRootsLeft = left.Length
                });
            }
            catch (Exception exception)
            {
                return JsonUtility.ToJson(new AbortReport {ok = false, error = Describe(exception), tildeRoots = new string[0]});
            }
        }

        private static void ArchiveDone()
        {
            if (!File.Exists(DonePath)) return;
            var stamp = DateTime.UtcNow.ToString("yyyyMMddTHHmmssZ", CultureInfo.InvariantCulture);
            var target = Path.Combine(DoneFolder, "done-" + stamp + ".txt");
            for (var i = 1; File.Exists(target); i++) target = Path.Combine(DoneFolder, "done-" + stamp + "-" + i + ".txt");
            File.Move(DonePath, target);
        }

        private static StatusReport ReadStatus()
        {
            var status = new StatusReport {done = false, lines = new string[0], allTwinsOk = false};
            try
            {
                if (!File.Exists(DonePath)) return status;
                status.lines = File.ReadAllLines(DonePath);
                for (var i = 0; i < status.lines.Length; i++)
                {
                    var line = (status.lines[i] ?? string.Empty).Trim();
                    if (line.Length == 0) continue;
                    if (string.Equals(line, DoneLine, StringComparison.OrdinalIgnoreCase)) { status.done = true; continue; }
                    status.twinLines++;
                    if (TwinLineOk(line)) status.twinsOk++;
                }
                status.allTwinsOk = status.done && status.twinLines > 0 && status.twinsOk == status.twinLines;
            }
            catch (Exception exception) { status.error = Describe(exception); }
            return status;
        }

        private static bool TwinLineOk(string line)
        {
            var tokens = line.Split(new[] {' ', '\t', ',', ';', '|'}, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < tokens.Length; i++)
            {
                var token = tokens[i].Trim(':').ToLowerInvariant();
                if (token == "ok=true" || token == "ok=1" || token == "ok:true" || token == "ok:1") return true;
                if (token != "ok") continue;
                var next = i + 1 < tokens.Length ? tokens[i + 1].Trim(':').ToLowerInvariant() : string.Empty;
                return next != "false" && next != "no" && next != "0";
            }
            return false;
        }

        private static void RemoveProbeRoots()
        {
            var roots = RootObjects();
            for (var i = 0; i < roots.Length; i++)
                if (roots[i].name.StartsWith("~VfxSkinPreview", StringComparison.Ordinal)) Destroy(roots[i]);
        }

        private static string[] TildeRoots()
        {
            var roots = RootObjects(); var names = new System.Collections.Generic.List<string>();
            for (var i = 0; i < roots.Length; i++)
            {
                var name = roots[i].name;
                if (name.StartsWith("~InfectedPreview", StringComparison.Ordinal) ||
                    name.StartsWith("~VfxSkinPreview", StringComparison.Ordinal)) names.Add(name);
            }
            return names.ToArray();
        }

        private static GameObject[] RootObjects()
        {
            var roots = new System.Collections.Generic.List<GameObject>(16);
            for (var s = 0; s < SceneManager.sceneCount; s++)
            {
                var scene = SceneManager.GetSceneAt(s);
                if (scene.isLoaded) roots.AddRange(scene.GetRootGameObjects());
            }
            return roots.ToArray();
        }

        private static Type FindType()
        {
            try { return Type.GetType(PreviewTypeName, false); }
            catch { return null; }
        }

        private static MethodInfo FindMethod(Type type, string name, Type[] parameters)
        {
            try { return type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, parameters, null); }
            catch { return null; }
        }

        private static string Missing(string entry) =>
            JsonUtility.ToJson(new BuildReport {ok = false, error = "preview entry missing: " + entry});

        private static string Guard()
        {
            if (Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
                return "probe requires edit mode (not playing)";
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return "probe requires a ready editor (not compiling)";
            return null;
        }

        private static object Invoke(MethodInfo method, object[] args)
        {
            try { return method.Invoke(null, args); }
            catch (TargetInvocationException exception) { throw exception.InnerException ?? exception; }
        }

        private static string Describe(Exception exception)
        {
            if (exception is TargetInvocationException invocation && invocation.InnerException != null)
                exception = invocation.InnerException;
            return exception.GetType().Name + ": " + exception.Message;
        }

        private static void Destroy(UnityEngine.Object target)
        {
            if (target == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(target);
            else UnityEngine.Object.DestroyImmediate(target);
        }

        [Serializable] public sealed class BuildReport { public bool ok; public string build, error; }
        [Serializable] public sealed class StatusReport { public bool done; public string[] lines; public bool allTwinsOk; public int twinLines, twinsOk; public string error; }
        [Serializable] public sealed class AbortReport { public bool ok; public string error; public string[] tildeRoots; public int tildeRootsLeft; }
    }
}
