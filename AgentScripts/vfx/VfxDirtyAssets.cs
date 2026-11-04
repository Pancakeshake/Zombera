using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace AgentScripts
{
    /// <summary>Plain dirty-scene row; no Unity types, so the offline tests can build it.</summary>
    public sealed class DirtyScene
    {
        public string Name;
        public bool Dirty;
        public DirtyScene() { Name = string.Empty; }
        public DirtyScene(string name, bool dirty) { Name = name ?? string.Empty; Dirty = dirty; }
    }

    /// <summary>One dirty snapshot: Before, a Mark, or the final After collection.</summary>
    public sealed class DirtySnapshot
    {
        public string Label = string.Empty;
        public string[] Paths = new string[0];
    }

    /// <summary>One consecutive pair's fresh additions, attributed to the later snapshot.</summary>
    public sealed class DirtyStep
    {
        public string Label = string.Empty;
        public string[] NewlyDirty = new string[0];
    }

    public sealed class DirtyAttribution
    {
        public int Inherited;
        public string[] Cleared = new string[0];
        public string[] NewlyDirty = new string[0];
        public DirtyStep[] Steps = new DirtyStep[0];
    }

    /// <summary>Pure set logic: inherited, cleared, newly dirty and first-step attribution.</summary>
    public static class VfxDirtyLogic
    {
        public static bool IsValidLabel(string label)
        {
            if (string.IsNullOrEmpty(label) || label.Length > 32) return false;
            for (var i = 0; i < label.Length; i++)
            {
                var c = label[i];
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-') continue;
                return false;
            }
            return true;
        }

        public static string[] Normalize(string[] paths)
        {
            if (paths == null || paths.Length == 0) return new string[0];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < paths.Length; i++)
                if (!string.IsNullOrEmpty(paths[i])) seen.Add(paths[i]);
            if (seen.Count == 0) return new string[0];
            var result = new string[seen.Count];
            seen.CopyTo(result);
            Array.Sort(result, StringComparer.Ordinal);
            return result;
        }

        public static DirtyAttribution Attribute(string[] before, DirtySnapshot[] marks, string[] after)
        {
            var beforePaths = Normalize(before);
            var afterPaths = Normalize(after);
            var beforeSet = new HashSet<string>(beforePaths, StringComparer.Ordinal);
            var afterSet = new HashSet<string>(afterPaths, StringComparer.Ordinal);
            var attribution = new DirtyAttribution {
                Inherited = SharedCount(beforePaths, afterSet),
                Cleared = Difference(beforePaths, afterSet),
                NewlyDirty = Difference(afterPaths, beforeSet),
                Steps = BuildSteps(beforeSet, marks, afterPaths)
            };
            return attribution;
        }

        private static int SharedCount(string[] paths, HashSet<string> other)
        {
            var count = 0;
            for (var i = 0; i < paths.Length; i++) if (other.Contains(paths[i])) count++;
            return count;
        }

        private static string[] Difference(string[] paths, HashSet<string> other)
        {
            var kept = new List<string>(paths.Length);
            for (var i = 0; i < paths.Length; i++) if (!other.Contains(paths[i])) kept.Add(paths[i]);
            return kept.ToArray();
        }

        private static DirtyStep[] BuildSteps(HashSet<string> beforeSet, DirtySnapshot[] marks, string[] afterPaths)
        {
            var seen = new HashSet<string>(beforeSet, StringComparer.Ordinal);
            var steps = new List<DirtyStep>((marks == null ? 0 : marks.Length) + 1);
            if (marks != null)
            {
                for (var i = 0; i < marks.Length; i++)
                {
                    var mark = marks[i];
                    steps.Add(NewStep(mark == null ? string.Empty : mark.Label,
                        Normalize(mark == null ? null : mark.Paths), seen));
                }
            }
            steps.Add(NewStep("after", afterPaths, seen));
            return steps.ToArray();
        }

        private static DirtyStep NewStep(string label, string[] paths, HashSet<string> seen)
        {
            var fresh = new List<string>(paths.Length);
            for (var i = 0; i < paths.Length; i++)
            {
                if (!seen.Add(paths[i])) continue;
                fresh.Add(paths[i]);
            }
            return new DirtyStep { Label = label ?? string.Empty, NewlyDirty = fresh.ToArray() };
        }
    }

    /// <summary>StringBuilder JSON writer; JsonUtility drops nested run_script arrays, so this is hand-built.</summary>
    public static class VfxDirtyJson
    {
        public static string Before(int count, DirtyScene[] scenes)
        {
            var sb = new StringBuilder(160);
            sb.Append("{\"ok\":true,\"count\":").Append(count).Append(",\"scenesDirty\":");
            WriteScenes(sb, scenes);
            return sb.Append('}').ToString();
        }

        public static string Mark(string label, int count)
        {
            var sb = new StringBuilder(96);
            sb.Append("{\"ok\":true,\"label\":");
            WriteString(sb, label);
            sb.Append(",\"count\":").Append(count).Append('}');
            return sb.ToString();
        }

        public static string After(DirtyAttribution attribution, int count, DirtyScene[] scenes, bool ok)
        {
            if (attribution == null) attribution = new DirtyAttribution();
            var sb = new StringBuilder(512);
            sb.Append("{\"ok\":").Append(ok ? "true" : "false")
                .Append(",\"inherited\":").Append(attribution.Inherited)
                .Append(",\"cleared\":");
            WritePaths(sb, attribution.Cleared);
            sb.Append(",\"newlyDirty\":");
            WritePaths(sb, attribution.NewlyDirty);
            sb.Append(",\"count\":").Append(count).Append(",\"steps\":");
            WriteSteps(sb, attribution.Steps);
            sb.Append(",\"scenesDirty\":");
            WriteScenes(sb, scenes);
            return sb.Append('}').ToString();
        }

        public static string Error(string message)
        {
            var sb = new StringBuilder(96);
            sb.Append("{\"ok\":false,\"error\":");
            WriteString(sb, message);
            sb.Append('}');
            return sb.ToString();
        }

        private static void WritePaths(StringBuilder sb, string[] paths)
        {
            sb.Append('[');
            if (paths != null)
            {
                for (var i = 0; i < paths.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    WriteString(sb, paths[i]);
                }
            }
            sb.Append(']');
        }

        private static void WriteSteps(StringBuilder sb, DirtyStep[] steps)
        {
            sb.Append('[');
            if (steps != null)
            {
                for (var i = 0; i < steps.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    var step = steps[i] ?? new DirtyStep();
                    sb.Append("{\"label\":");
                    WriteString(sb, step.Label);
                    sb.Append(",\"newlyDirty\":");
                    WritePaths(sb, step.NewlyDirty);
                    sb.Append('}');
                }
            }
            sb.Append(']');
        }

        private static void WriteScenes(StringBuilder sb, DirtyScene[] scenes)
        {
            sb.Append('[');
            var written = 0;
            if (scenes != null)
            {
                for (var i = 0; i < scenes.Length; i++)
                {
                    if (scenes[i] == null) continue;
                    if (written++ > 0) sb.Append(',');
                    sb.Append("{\"name\":");
                    WriteString(sb, scenes[i].Name);
                    sb.Append(",\"dirty\":").Append(scenes[i].Dirty ? "true" : "false").Append('}');
                }
            }
            sb.Append(']');
        }

        private static void WriteString(StringBuilder sb, string value)
        {
            sb.Append('"');
            if (!string.IsNullOrEmpty(value))
                for (var i = 0; i < value.Length; i++) sb.Append(Escape(value[i]));
            sb.Append('"');
        }

        private static string Escape(char c)
        {
            switch (c)
            {
                case '"': return "\\\"";
                case '\\': return "\\\\";
                case '\b': return "\\b";
                case '\f': return "\\f";
                case '\n': return "\\n";
                case '\r': return "\\r";
                case '\t': return "\\t";
                default:
                    return c < ' ' ? "\\u" + ((int)c).ToString("x4", CultureInfo.InvariantCulture) : c.ToString();
            }
        }
    }
}

#if !VFXP6_PURE_TEST
namespace AgentScripts
{
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.SceneManagement;

    /// <summary>P6g read-only dirty-asset guards: per-step attribution of the slot's own dirt.</summary>
    public static class VfxDirtyAssets
    {
        private const string ArtifactFolder = @"A:\Zombera\artifacts\vfx\p6";
        private const string BeforePath = ArtifactFolder + @"\dirty-before.txt";
        private const string AfterPath = ArtifactFolder + @"\dirty-after.txt";
        private const string MarksPath = ArtifactFolder + @"\dirty-marks.txt";
        private const string SceneBeforePath = ArtifactFolder + @"\dirty-before-scenes.txt";
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static string Before()
        {
            try
            {
                var paths = CollectDirtyPaths();
                var scenes = CollectScenes();
                Directory.CreateDirectory(ArtifactFolder);
                WriteLines(BeforePath, paths);
                WriteSceneLines(SceneBeforePath, scenes);
                File.WriteAllText(MarksPath, string.Empty, Utf8);
                return VfxDirtyJson.Before(paths.Length, scenes);
            }
            catch (Exception exception)
            {
                return Error(exception);
            }
        }

        public static string Mark(string label)
        {
            try
            {
                if (!VfxDirtyLogic.IsValidLabel(label)) return VfxDirtyJson.Error("invalid label: " + (label ?? string.Empty));
                var paths = CollectDirtyPaths();
                Directory.CreateDirectory(ArtifactFolder);
                WriteLines(MarkPath(label), paths);
                File.AppendAllText(MarksPath, label + "\n", Utf8);
                return VfxDirtyJson.Mark(label, paths.Length);
            }
            catch (Exception exception)
            {
                return Error(exception);
            }
        }

        public static string After()
        {
            try
            {
                var paths = CollectDirtyPaths();
                var scenes = CollectScenes();
                Directory.CreateDirectory(ArtifactFolder);
                WriteLines(AfterPath, paths);
                var attribution = VfxDirtyLogic.Attribute(ReadLines(BeforePath), ReadSnapshots(ReadMarks()), paths);
                var sceneBecameDirty = SceneBecameDirty(scenes, ReadSceneLines(SceneBeforePath));
                var ok = attribution.NewlyDirty.Length == 0 && !sceneBecameDirty;
                return VfxDirtyJson.After(attribution, paths.Length, scenes, ok);
            }
            catch (Exception exception)
            {
                return Error(exception);
            }
        }

        private static string[] CollectDirtyPaths()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var objects = Resources.FindObjectsOfTypeAll<UnityEngine.Object>();
            for (var i = 0; i < objects.Length; i++)
            {
                var item = objects[i];
                if (item == null) continue;
                if (!EditorUtility.IsPersistent(item) || !EditorUtility.IsDirty(item)) continue;
                var path = AssetDatabase.GetAssetPath(item);
                if (!string.IsNullOrEmpty(path)) seen.Add(path);
            }
            var paths = new string[seen.Count];
            seen.CopyTo(paths);
            Array.Sort(paths, StringComparer.Ordinal);
            return paths;
        }

        private static DirtyScene[] CollectScenes()
        {
            var scenes = new List<DirtyScene>(SceneManager.sceneCount);
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                scenes.Add(new DirtyScene(scene.name, scene.isDirty));
            }
            return scenes.ToArray();
        }

        private static DirtySnapshot[] ReadSnapshots(string[] labels)
        {
            var snapshots = new DirtySnapshot[labels.Length];
            for (var i = 0; i < labels.Length; i++)
                snapshots[i] = new DirtySnapshot { Label = labels[i], Paths = ReadLines(MarkPath(labels[i])) };
            return snapshots;
        }

        private static string[] ReadMarks()
        {
            var lines = ReadLines(MarksPath);
            var labels = new List<string>(lines.Length);
            for (var i = 0; i < lines.Length; i++)
                if (VfxDirtyLogic.IsValidLabel(lines[i])) labels.Add(lines[i]);
            return labels.ToArray();
        }

        private static bool SceneBecameDirty(DirtyScene[] scenes, Dictionary<string, bool> before)
        {
            for (var i = 0; i < scenes.Length; i++)
            {
                if (!scenes[i].Dirty) continue;
                if (!before.TryGetValue(scenes[i].Name, out var wasDirty) || !wasDirty) return true;
            }
            return false;
        }

        private static string MarkPath(string label) => ArtifactFolder + @"\dirty-" + label + ".txt";

        private static void WriteLines(string path, string[] lines)
        {
            var text = lines.Length == 0 ? string.Empty : string.Join("\n", lines) + "\n";
            File.WriteAllText(path, text, Utf8);
        }

        private static void WriteSceneLines(string path, DirtyScene[] scenes)
        {
            var lines = new string[scenes.Length];
            for (var i = 0; i < scenes.Length; i++)
                lines[i] = scenes[i].Name + "=" + (scenes[i].Dirty ? "true" : "false");
            WriteLines(path, lines);
        }

        private static string[] ReadLines(string path)
        {
            if (!File.Exists(path)) return new string[0];
            return Clean(File.ReadAllLines(path, Utf8));
        }

        private static Dictionary<string, bool> ReadSceneLines(string path)
        {
            var states = new Dictionary<string, bool>(StringComparer.Ordinal);
            var lines = ReadLines(path);
            for (var i = 0; i < lines.Length; i++)
            {
                var split = lines[i].LastIndexOf('=');
                if (split <= 0) continue;
                var name = lines[i].Substring(0, split);
                if (bool.TryParse(lines[i].Substring(split + 1), out var dirty)) states[name] = dirty;
            }
            return states;
        }

        private static string[] Clean(string[] lines)
        {
            var kept = new List<string>(lines.Length);
            for (var i = 0; i < lines.Length; i++)
                if (!string.IsNullOrEmpty(lines[i])) kept.Add(lines[i]);
            return kept.ToArray();
        }

        private static string Error(Exception exception)
        {
            return VfxDirtyJson.Error(exception.GetType().Name + ": " + exception.Message);
        }
    }
}
#endif
