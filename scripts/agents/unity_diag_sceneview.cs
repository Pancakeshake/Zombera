// unity_diag_sceneview.cs - run through `unity command run_script`, never imported (it lives outside Assets/).
//
// Two entry points for the "Scene View is laggy in the World scene" question:
//
//   UnityDiagSceneView.Census        what the Scene View has to draw and what runs in edit mode: open scenes,
//                                    every SceneView's draw settings, renderer/terrain/light/LOD counts, the
//                                    [ExecuteAlways] and OnDrawGizmos types and how many instances each has,
//                                    the selection size. One pass per component type; timed and returned as JSON.
//   UnityDiagSceneView.StartCapture  records EDITOR frames in the Profiler for N seconds while forcing every Scene
//                                    View to repaint each editor tick, and measures the tick interval itself.
//                                    It returns at once; an EditorApplication.update hook stops the recording,
//                                    restores the profiler flags and writes artifacts/unity-diag/sceneview-capture.txt.
//
// The capture is then dumped by the existing queued job, PlayTestProfilerDump.DumpResidentFocus.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class UnityDiagSceneView
{
    private const BindingFlags DeclaredInstance =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static readonly string[] EditModeCallbacks = { "Update", "LateUpdate", "OnGUI", "OnRenderObject", "OnWillRenderObject" };

    // ------------------------------------------------------------------ census

    public static string Census()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var json = new Json();
        json.Open();
        json.Field("unityVersion", Application.unityVersion);
        json.Field("isPlaying", EditorApplication.isPlaying);
        json.Field("activeScene", SceneManager.GetActiveScene().name);
        WriteScenes(json);
        WriteSceneViews(json);
        WriteRenderers(json);
        WriteTerrains(json);
        WriteLights(json);
        json.Field("lodGroups", Count<LODGroup>());
        json.Field("colliders", Count<Collider>());
        json.Field("meshColliders", Count<MeshCollider>());
        json.Field("particleSystems", Count<ParticleSystem>());
        json.Field("reflectionProbes", Count<ReflectionProbe>());
        json.Field("canvases", Count<Canvas>());
        json.Field("transforms", Count<Transform>());
        WriteBehaviours(json);
        WriteSelection(json);
        WriteWindows(json);
        json.Field("censusMs", clock.ElapsedMilliseconds);
        json.Close();
        return json.ToString();
    }

    private static int Count<T>() where T : UnityEngine.Object =>
        UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Length;

    private static void WriteScenes(Json json)
    {
        json.Array("scenes");
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            json.Open();
            json.Field("name", scene.name);
            json.Field("loaded", scene.isLoaded);
            json.Field("dirty", scene.isDirty);
            json.Field("roots", scene.isLoaded ? scene.rootCount : 0);
            json.Close();
        }
        json.EndArray();
    }

    private static void WriteSceneViews(Json json)
    {
        json.Array("sceneViews");
        foreach (SceneView view in SceneView.sceneViews)
        {
            json.Open();
            json.Field("pixels", (int)view.position.width + "x" + (int)view.position.height);
            json.Field("drawMode", view.cameraMode.drawMode.ToString());
            json.Field("sceneLighting", view.sceneLighting);
            json.Field("drawGizmos", view.drawGizmos);
            json.Field("in2DMode", view.in2DMode);
            json.Field("orthographic", view.orthographic);
            var settings = view.cameraSettings;
            json.Field("dynamicClip", settings.dynamicClip);
            json.Field("occlusionCulling", settings.occlusionCulling);
            json.Field("farClip", view.camera != null ? view.camera.farClipPlane : -1f);
            json.Field("pivot", view.pivot.ToString("F0"));
            json.Field("size", view.size);
            WriteBoolMembers(json, "state", view.sceneViewState);
            json.Close();
        }
        json.EndArray();
    }

    private static void WriteBoolMembers(Json json, string name, object target)
    {
        json.Object(name);
        if (target != null)
        {
            foreach (var field in target.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
                if (field.FieldType == typeof(bool)) json.Field(field.Name, (bool)field.GetValue(target));
            foreach (var property in target.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
                if (property.PropertyType == typeof(bool) && property.CanRead && property.GetIndexParameters().Length == 0)
                    json.Field(property.Name, (bool)property.GetValue(target));
        }
        json.Close();
    }

    private static void WriteRenderers(Json json)
    {
        var renderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        int enabled = 0, shadowCasters = 0, visible = 0;
        var byType = new Dictionary<string, int>();
        foreach (var renderer in renderers)
        {
            if (!renderer.enabled) continue;
            enabled++;
            if (renderer.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off) shadowCasters++;
            if (renderer.isVisible) visible++;
            var type = renderer.GetType().Name;
            byType[type] = byType.TryGetValue(type, out var n) ? n + 1 : 1;
        }
        json.Object("renderers");
        json.Field("active", renderers.Length);
        json.Field("enabled", enabled);
        json.Field("shadowCasters", shadowCasters);
        json.Field("isVisibleAnyCamera", visible);
        json.Counts("byType", byType, 6);
        json.Close();
    }

    private static void WriteTerrains(Json json)
    {
        var terrains = Terrain.activeTerrains;
        int trees = 0, detailLayers = 0, foliage = 0, instanced = 0;
        float maxDetail = 0f, maxTree = 0f, minPixelError = float.MaxValue, maxBasemap = 0f;
        foreach (var terrain in terrains)
        {
            if (terrain == null || terrain.terrainData == null) continue;
            trees += terrain.terrainData.treeInstanceCount;
            detailLayers += terrain.terrainData.detailPrototypes.Length;
            if (terrain.drawTreesAndFoliage) foliage++;
            if (terrain.drawInstanced) instanced++;
            maxDetail = Mathf.Max(maxDetail, terrain.detailObjectDistance);
            maxTree = Mathf.Max(maxTree, terrain.treeDistance);
            minPixelError = Mathf.Min(minPixelError, terrain.heightmapPixelError);
            maxBasemap = Mathf.Max(maxBasemap, terrain.basemapDistance);
        }
        json.Object("terrains");
        json.Field("active", terrains.Length);
        json.Field("drawInstanced", instanced);
        json.Field("drawTreesAndFoliage", foliage);
        json.Field("treeInstances", trees);
        json.Field("detailPrototypesTotal", detailLayers);
        json.Field("maxDetailObjectDistance", maxDetail);
        json.Field("maxTreeDistance", maxTree);
        json.Field("minHeightmapPixelError", terrains.Length > 0 ? minPixelError : -1f);
        json.Field("maxBasemapDistance", maxBasemap);
        json.Close();
    }

    private static void WriteLights(Json json)
    {
        var lights = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        var byType = new Dictionary<string, int>();
        int shadowed = 0, realtime = 0;
        foreach (var light in lights)
        {
            if (!light.enabled) continue;
            byType[light.type.ToString()] = byType.TryGetValue(light.type.ToString(), out var n) ? n + 1 : 1;
            if (light.shadows != LightShadows.None) shadowed++;
            if (light.lightmapBakeType != LightmapBakeType.Baked) realtime++;
        }
        json.Object("lights");
        json.Field("active", lights.Length);
        json.Field("realtimeOrMixed", realtime);
        json.Field("shadowed", shadowed);
        json.Counts("byType", byType, 5);
        json.Close();
    }

    // [ExecuteAlways] / [ExecuteInEditMode] behaviours run their callbacks in EDIT mode, every repaint for
    // OnGUI/OnRenderObject; OnDrawGizmos runs for every instance whenever gizmos are drawn. Both are classic
    // Scene View lag sources, so they are counted per type rather than in total.
    private static void WriteBehaviours(Json json)
    {
        var behaviours = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        var perType = new Dictionary<Type, int>();
        foreach (var behaviour in behaviours)
        {
            if (behaviour == null || !behaviour.isActiveAndEnabled) continue;
            var type = behaviour.GetType();
            perType[type] = perType.TryGetValue(type, out var n) ? n + 1 : 1;
        }
        var executeAlways = new Dictionary<string, int>();
        var gizmos = new Dictionary<string, int>();
        foreach (var pair in perType)
        {
            if (RunsInEditMode(pair.Key)) executeAlways[Label(pair.Key, EditModeMethods(pair.Key))] = pair.Value;
            if (Declares(pair.Key, "OnDrawGizmos")) gizmos[Label(pair.Key, null)] = pair.Value;
        }
        json.Object("behaviours");
        json.Field("enabled", perType.Values.Sum());
        json.Field("distinctTypes", perType.Count);
        json.Counts("topTypes", perType.ToDictionary(p => Label(p.Key, null), p => p.Value), 12);
        json.Counts("executeInEditMode", executeAlways, 15);
        json.Counts("onDrawGizmos", gizmos, 15);
        json.Close();
    }

    private static bool RunsInEditMode(Type type) =>
        type.IsDefined(typeof(ExecuteAlways), true) || type.IsDefined(typeof(ExecuteInEditMode), true);

    private static string EditModeMethods(Type type) =>
        string.Join("+", EditModeCallbacks.Where(name => Declares(type, name)));

    private static bool Declares(Type type, string method)
    {
        for (var t = type; t != null && t != typeof(MonoBehaviour); t = t.BaseType)
            if (t.GetMethod(method, DeclaredInstance, null, Type.EmptyTypes, null) != null) return true;
        return false;
    }

    private static string Label(Type type, string suffix) =>
        string.IsNullOrEmpty(suffix) ? type.FullName : type.FullName + " [" + suffix + "]";

    private static void WriteSelection(Json json)
    {
        var selected = Selection.gameObjects;
        var renderersUnder = 0;
        foreach (var go in selected.Take(50))
            renderersUnder += go.GetComponentsInChildren<Renderer>(false).Length;
        json.Object("selection");
        json.Field("objects", selected.Length);
        json.Field("active", Selection.activeGameObject != null ? Selection.activeGameObject.name : "");
        json.Field("renderersUnderFirst50", renderersUnder);
        json.Close();
    }

    private static void WriteWindows(Json json)
    {
        var byType = new Dictionary<string, int>();
        foreach (var window in Resources.FindObjectsOfTypeAll<EditorWindow>())
            byType[window.GetType().Name] = byType.TryGetValue(window.GetType().Name, out var n) ? n + 1 : 1;
        json.Counts("editorWindows", byType, 12);
    }

    // ------------------------------------------------------------------ capture

    private static double _captureEnd;
    private static double _lastTick;
    private static bool _previousProfileEditor;
    private static readonly List<double> Intervals = new List<double>(4096);

    private const int CaptureSeconds = 8;

    // run_script v1 refuses overloaded entry points, so the window length is a constant, not a parameter.
    public static string StartCapture()
    {
        var seconds = CaptureSeconds;
        if (EditorApplication.isPlayingOrWillChangePlaymode) return "REFUSED: exit play mode first (this measures the edit-mode Scene View)";
        if (SceneView.sceneViews.Count == 0) return "REFUSED: no Scene View is open";
        File.Delete(CapturePath());
        Intervals.Clear();
        _previousProfileEditor = ProfilerDriver.profileEditor;
        ProfilerDriver.ClearAllFrames();
        ProfilerDriver.profileEditor = true;
        ProfilerDriver.enabled = true;
        _captureEnd = EditorApplication.timeSinceStartup + seconds;
        _lastTick = EditorApplication.timeSinceStartup;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
        return "CAPTURING " + seconds + " s of editor frames -> " + CapturePath();
    }

    private static void Tick()
    {
        var now = EditorApplication.timeSinceStartup;
        Intervals.Add((now - _lastTick) * 1000.0);
        _lastTick = now;
        if (now < _captureEnd)
        {
            SceneView.RepaintAll();
            return;
        }
        EditorApplication.update -= Tick;
        ProfilerDriver.enabled = false;
        ProfilerDriver.profileEditor = _previousProfileEditor;
        WriteCaptureFile();
    }

    private static void WriteCaptureFile()
    {
        var sorted = Intervals.Skip(1).OrderBy(v => v).ToList();
        var text = new StringBuilder();
        text.AppendLine("ticks=" + sorted.Count);
        text.AppendLine("tickMedianMs=" + Pct(sorted, 0.5));
        text.AppendLine("tickP95Ms=" + Pct(sorted, 0.95));
        text.AppendLine("tickMaxMs=" + (sorted.Count > 0 ? sorted[sorted.Count - 1] : 0).ToString("F1", CultureInfo.InvariantCulture));
        text.AppendLine("ticksOver50ms=" + sorted.Count(v => v > 50));
        text.AppendLine("ticksOver100ms=" + sorted.Count(v => v > 100));
        text.AppendLine("profilerFirstFrame=" + ProfilerDriver.firstFrameIndex);
        text.AppendLine("profilerLastFrame=" + ProfilerDriver.lastFrameIndex);
        text.AppendLine("profileEditorRestoredTo=" + _previousProfileEditor);
        text.AppendLine("completeUtc=" + DateTime.UtcNow.ToString("o"));
        File.WriteAllText(CapturePath(), text.ToString());
    }

    private static string Pct(List<double> sorted, double p) =>
        (sorted.Count == 0 ? 0 : sorted[(int)Math.Min(sorted.Count - 1, Math.Floor(p * sorted.Count))]).ToString("F1", CultureInfo.InvariantCulture);

    private static string CapturePath()
    {
        var dir = Path.Combine(Path.GetDirectoryName(Application.dataPath), "artifacts", "unity-diag");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "sceneview-capture.txt");
    }

    /// <summary>Drop the resident profiler frames after the dump (a loaded capture costs ~1.3 GB, AGENTS.md section 9).</summary>
    public static string ClearFrames()
    {
        ProfilerDriver.enabled = false;
        ProfilerDriver.ClearAllFrames();
        return "cleared resident profiler frames";
    }

    // ------------------------------------------------------------------ tiny JSON writer

    private sealed class Json
    {
        private readonly StringBuilder _text = new StringBuilder();
        private bool _needComma;

        public void Open() { Comma(); _text.Append('{'); _needComma = false; }
        public void Close() { _text.Append('}'); _needComma = true; }
        public void Object(string name) { Key(name); _text.Append('{'); _needComma = false; }
        public void Array(string name) { Key(name); _text.Append('['); _needComma = false; }
        public void EndArray() { _text.Append(']'); _needComma = true; }
        public void Field(string name, string value) { Key(name); Quote(value); _needComma = true; }
        public void Field(string name, bool value) { Key(name); _text.Append(value ? "true" : "false"); _needComma = true; }
        public void Field(string name, long value) { Key(name); _text.Append(value.ToString(CultureInfo.InvariantCulture)); _needComma = true; }
        public void Field(string name, float value) { Key(name); _text.Append(value.ToString("0.###", CultureInfo.InvariantCulture)); _needComma = true; }

        public void Counts(string name, Dictionary<string, int> counts, int top)
        {
            Object(name);
            foreach (var pair in counts.OrderByDescending(p => p.Value).Take(top)) Field(pair.Key, pair.Value);
            if (counts.Count > top) Field("(other types)", counts.Count - top);
            Close();
        }

        private void Key(string name) { Comma(); Quote(name); _text.Append(':'); }
        private void Comma() { if (_needComma) _text.Append(','); }

        private void Quote(string value)
        {
            _text.Append('"');
            foreach (var c in value ?? string.Empty)
            {
                if (c == '"' || c == '\\') _text.Append('\\').Append(c);
                else if (c < ' ') _text.Append(' ');
                else _text.Append(c);
            }
            _text.Append('"');
        }

        public override string ToString() => _text.ToString();
    }
}
