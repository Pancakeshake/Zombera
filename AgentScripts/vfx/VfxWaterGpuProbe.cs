using System;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEditor;
using UnityEngine;
using Zombera.Vfx.Runtime;

namespace AgentScripts
{
    /// <summary>P5 GPU probe: A/B/C water-ripple measurement in its own run_script file.</summary>
    public static class VfxWaterGpuProbe
    {
        private const string ArtifactFolder = @"A:\Zombera\artifacts\vfx\p5";
        private const string ShaderName = "Zombera/Water/URP Water";
        private const string GpuRootName = "~VfxWaterGpu";
        private const string RunningKey = "vfx.p5.gpu.running";
        private const string ReportKey = "vfx.p5.gpu.report";
        private const string FramesKey = "vfx.p5.gpu.frames";
        private const double MaxSeconds = 150.0;
        private const int Width = 1280;
        private const int Height = 720;
        private const int SourceCount = 16;
        private const int WindowFrames = 120;
        private const int WarmupFrames = 60;
        private const int WindowCount = 9;
        private const int ExtraCameraCount = 8;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private static readonly string[] WindowLabels = {"A1", "B1", "A2", "B2", "A3", "B3", "A4", "B4", "C"};
        // Tick's state lives in this run_script assembly, which stays loaded and keeps running the subscribed
        // delegate; the running flag and the report live in SessionState so a later call can read them.
        private static GpuState _gpu;

        public static string StartGpu()
        {
            if (SessionState.GetBool(RunningKey, false)) return "{\"ok\":true,\"started\":false,\"running\":true}";
            try { BeginGpu(); return "{\"ok\":true,\"started\":true}"; }
            catch (Exception exception) { return AbortGpu(exception); }
        }

        public static string GpuStatus()
        {
            if (SessionState.GetBool(RunningKey, false))
                return "{\"running\":true,\"frames\":" + SessionState.GetInt(FramesKey, 0) + "}";
            var report = SessionState.GetString(ReportKey, string.Empty);
            return string.IsNullOrEmpty(report) ? "{\"ok\":false,\"error\":\"not started\"}" : report;
        }

        /// <summary>Abort entry for the slot's FAIL path: same cleanup without the Tick assembly's state object.</summary>
        public static string GpuAbort()
        {
            try
            {
                var json = "{\"ok\":false,\"error\":\"aborted by the slot\"}";
                SaveReport(json);
                SessionState.SetInt(FramesKey, 0);
                VfxDirector.DevRainOverride = -1f; VfxDirector.DevClearRipples();
                DestroyNamedRoots();
                return json;
            }
            catch (Exception exception) { return ErrorJson(exception); }
        }

        private static void BeginGpu()
        {
            if (!Application.isPlaying) throw new InvalidOperationException("StartGpu requires play mode");
            if (_gpu != null || SessionState.GetBool(RunningKey, false))
                throw new InvalidOperationException("GPU probe already running");
            var renderer = FindWaterRenderer(out var reason);
            if (renderer == null) throw new InvalidOperationException(reason);
            var bounds = renderer.bounds;
            var state = new GpuState
            {
                Target = new Vector3(bounds.center.x, bounds.max.y, bounds.center.z),
                StartedAt = EditorApplication.timeSinceStartup, Timings = new FrameTiming[1],
                Gpu = new float[WindowFrames], Cpu = new float[WindowFrames],
                Medians = new float[WindowCount], P90S = new float[WindowCount],
                CpuMedians = new float[WindowCount], PushAt = new float[SourceCount]
            };
            _gpu = state;
            state.Root = new GameObject(GpuRootName); state.Root.hideFlags = HideFlags.DontSave;
            state.Rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            state.Rt.name = GpuRootName + "RT"; state.Rt.Create();
            state.Camera = CreateCamera(state.Root.transform, state.Target);
            state.Camera.enabled = true; state.Camera.targetTexture = state.Rt;
            state.Recorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time", 1);
            SessionState.SetBool(RunningKey, true);
            SessionState.SetString(ReportKey, string.Empty);
            SessionState.SetInt(FramesKey, 0);
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            try
            {
                var state = _gpu;
                if (state == null) { EditorApplication.update -= Tick; return; }
                if (!SessionState.GetBool(RunningKey, false)) { Cleanup(state); _gpu = null; return; }
                if (!Application.isPlaying) { FinishError(state, "play mode ended"); return; }
                if (EditorApplication.timeSinceStartup - state.StartedAt > MaxSeconds)
                { FinishError(state, "timed out after 150 s"); return; }
                if (Time.frameCount == state.LastSampleFrame) return;
                state.LastSampleFrame = Time.frameCount;
                state.Frame++;
                SessionState.SetInt(FramesKey, state.Frame);
                if (state.Frame <= WarmupFrames) return;
                if (state.Window < 0) StartWindow(state, 0);
                SampleFrame(state);
                state.SampleCount++;
                if (state.SampleCount >= WindowFrames) EndWindow(state);
            }
            catch (Exception exception) { FailGpu(exception); }
        }

        private static void StartWindow(GpuState state, int index)
        {
            state.Window = index; state.SampleCount = 0;
            if (index == WindowCount - 1)
            {
                VfxDirector.DevRainOverride = 0f; VfxDirector.DevClearRipples();
                EnableExtraCameras(state);
                return;
            }
            var rain = (index & 1) == 1;
            VfxDirector.DevRainOverride = rain ? 1f : 0f; VfxDirector.DevClearRipples();
            if (rain) for (var i = 0; i < SourceCount; i++) PushSource(state, i);
        }

        private static void SampleFrame(GpuState state)
        {
            var count = FrameTimingManager.GetLatestTimings(1, state.Timings);
            var gpu = count > 0 ? state.Timings[0].gpuFrameTime : 0.0;
            var recorded = state.Recorder.Valid ? state.Recorder.LastValueAsDouble : 0.0;
            if (gpu <= 0.0 && recorded > 0.0) state.UseRecorder = true;
            if (state.UseRecorder && recorded > 0.0) gpu = recorded / 1000000.0;
            if (gpu <= 0.0) gpu = state.LastGpu; else state.LastGpu = gpu;
            state.Gpu[state.SampleCount] = (float)gpu; state.Cpu[state.SampleCount] = Time.unscaledDeltaTime * 1000f;
            if ((state.Window & 1) == 1)
            {
                var live = VfxDirector.DevRippleLiveCount;
                if (live > state.PeakLiveSources) state.PeakLiveSources = live;
                var now = Time.time;
                for (var i = 0; i < SourceCount; i++)
                    if (now - state.PushAt[i] > VfxRippleRules.Lifetime * 0.8f) PushSource(state, i);
            }
        }

        private static void EndWindow(GpuState state)
        {
            var n = state.SampleCount; Array.Sort(state.Gpu, 0, n); Array.Sort(state.Cpu, 0, n);
            state.Medians[state.Window] = Median(state.Gpu, n);
            state.P90S[state.Window] = state.Gpu[Mathf.Clamp(Mathf.CeilToInt(n * 0.9f) - 1, 0, n - 1)];
            state.CpuMedians[state.Window] = Median(state.Cpu, n);
            if (state.Window == WindowCount - 1) { Finish(state); return; }
            StartWindow(state, state.Window + 1);
        }

        private static void PushSource(GpuState state, int slot)
        {
            var angle = slot * 0.3926991f; var radius = 1.2f + (slot & 3) * 0.9f;
            var point = state.Target + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
            VfxDirector.DevPushRipple(point, 1f);
            state.PushAt[slot] = Time.time;
        }

        private static void EnableExtraCameras(GpuState state)
        {
            state.ExtraRts = new RenderTexture[ExtraCameraCount];
            for (var i = 0; i < ExtraCameraCount; i++)
            {
                var go = new GameObject(GpuRootName + "Extra" + i); go.hideFlags = HideFlags.DontSave;
                go.transform.SetParent(state.Root.transform, false);
                var camera = go.AddComponent<Camera>(); camera.CopyFrom(state.Camera);
                camera.transform.SetPositionAndRotation(
                    state.Camera.transform.position, state.Camera.transform.rotation);
                state.ExtraRts[i] = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
                state.ExtraRts[i].name = GpuRootName + "ExtraRT" + i; state.ExtraRts[i].Create();
                camera.targetTexture = state.ExtraRts[i]; camera.enabled = true;
            }
        }

        private static void Finish(GpuState state)
        {
            try { SaveReport(JsonUtility.ToJson(BuildReport(state))); }
            finally { _gpu = null; Cleanup(state); }
        }

        private static GpuReport BuildReport(GpuState state)
        {
            var report = new GpuReport
            {
                ok = true, source = state.UseRecorder ? "ProfilerRecorder GPU Frame Time (Render)" : "FrameTimingManager",
                totalFrames = state.Frame, peakLiveSources = state.PeakLiveSources,
                windows = new GpuWindowReport[WindowCount], pairDeltas = new float[4]
            };
            for (var i = 0; i < WindowCount; i++)
                report.windows[i] = new GpuWindowReport
                {
                    label = WindowLabels[i], n = WindowFrames, medianMs = state.Medians[i],
                    p90Ms = state.P90S[i], cpuMedianMs = state.CpuMedians[i]
                };
            report.medianA = MedianOfFour(state.Medians[0], state.Medians[2], state.Medians[4], state.Medians[6]);
            report.medianB = MedianOfFour(state.Medians[1], state.Medians[3], state.Medians[5], state.Medians[7]);
            report.medianC = state.Medians[8];
            for (var i = 0; i < 4; i++) report.pairDeltas[i] = state.Medians[i * 2 + 1] - state.Medians[i * 2];
            report.deltaMs = MedianOfFour(report.pairDeltas[0], report.pairDeltas[1],
                report.pairDeltas[2], report.pairDeltas[3]);
            report.controlDeltaMs = report.medianC - report.medianA;
            report.measureSees = report.controlDeltaMs > 0.2f;
            report.featureEnabled = report.deltaMs > 0f;
            report.ok = report.measureSees && report.totalFrames <= 1200;
            return report;
        }

        private static void FinishError(GpuState state, string message)
        {
            try { SaveReport(JsonUtility.ToJson(new GpuReport {ok = false, error = message})); }
            finally { _gpu = null; Cleanup(state); }
        }

        private static void FailGpu(Exception exception)
        {
            var state = _gpu; _gpu = null;
            try { SaveReport(ErrorJson(exception)); }
            catch (Exception) { }
            try { Cleanup(state); }
            catch (Exception) { }
        }

        private static string AbortGpu(Exception exception)
        {
            var json = ErrorJson(exception); SaveReport(json);
            var state = _gpu; _gpu = null; Cleanup(state);
            return json;
        }

        private static void SaveReport(string json)
        {
            SessionState.SetBool(RunningKey, false);
            SessionState.SetString(ReportKey, json);
            Directory.CreateDirectory(ArtifactFolder);
            File.WriteAllText(Path.Combine(ArtifactFolder, "probe-gpu.json"), json, Utf8);
        }

        private static void Cleanup(GpuState state)
        {
            EditorApplication.update -= Tick;
            VfxDirector.DevRainOverride = -1f; VfxDirector.DevClearRipples();
            if (state == null) { DestroyNamedRoots(); return; }
            if (state.Recorder.Valid) state.Recorder.Dispose();
            if (state.ExtraRts != null)
                for (var i = 0; i < state.ExtraRts.Length; i++) DestroyTexture(state.ExtraRts[i]);
            DestroyTexture(state.Rt);
            if (state.Root != null) UnityEngine.Object.Destroy(state.Root);
            state.ExtraRts = null; state.Rt = null; state.Root = null; state.Camera = null;
        }

        private static void DestroyTexture(RenderTexture texture)
        {
            if (texture == null) return;
            texture.Release();
            UnityEngine.Object.Destroy(texture);
        }

        /// <summary>Abort cleanup in a fresh run_script assembly, where only names and SessionState survive.</summary>
        private static void DestroyNamedRoots()
        {
            var roots = UnityEngine.Object.FindObjectsByType<GameObject>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (var i = 0; i < roots.Length; i++)
                if (roots[i].name == GpuRootName) UnityEngine.Object.DestroyImmediate(roots[i]);
            var textures = Resources.FindObjectsOfTypeAll<RenderTexture>();
            for (var i = 0; i < textures.Length; i++)
            {
                var name = textures[i].name;
                if (name != GpuRootName && !name.StartsWith(GpuRootName, StringComparison.Ordinal)) continue;
                textures[i].Release(); UnityEngine.Object.DestroyImmediate(textures[i]);
            }
        }

        private static Camera CreateCamera(Transform parent, Vector3 target)
        {
            var go = new GameObject("ProbeCamera");
            go.transform.SetParent(parent, false);
            go.transform.position = target + new Vector3(0f, 3.5f, -5f);
            go.transform.LookAt(target);
            var camera = go.AddComponent<Camera>();
            camera.fieldOfView = 55f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.02f, 0.03f, 0.05f, 1f);
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.enabled = false;
            return camera;
        }

        private static MeshRenderer FindWaterRenderer(out string reason)
        {
            reason = "no water renderer with shader " + ShaderName;
            var all = UnityEngine.Object.FindObjectsByType<MeshRenderer>(
                FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            MeshRenderer lake = null;
            MeshRenderer nearest = null;
            var nearestDistance = float.MaxValue;
            var camera = Camera.main;
            for (var i = 0; i < all.Length; i++)
            {
                var material = all[i].sharedMaterial;
                if (material == null || material.shader == null || material.shader.name != ShaderName) continue;
                if (material.name.IndexOf("Lake", StringComparison.OrdinalIgnoreCase) >= 0) lake = all[i];
                if (camera == null) continue;
                var distance = (all[i].bounds.center - camera.transform.position).sqrMagnitude;
                if (distance < nearestDistance) { nearestDistance = distance; nearest = all[i]; }
            }
            if (lake != null) return lake;
            if (nearest != null) return nearest;
            if (camera == null) reason = "no Camera.main for nearest water selection";
            return null;
        }

        private static string ErrorJson(Exception exception)
        {
            return JsonUtility.ToJson(new GpuReport
                {ok = false, error = exception.GetType().Name + ": " + exception.Message});
        }

        private static float Median(float[] values, int n)
        {
            return (n & 1) == 1 ? values[n / 2] : (values[n / 2 - 1] + values[n / 2]) * 0.5f;
        }

        private static float MedianOfFour(float a, float b, float c, float d)
        {
            if (a > b) { var t = a; a = b; b = t; }
            if (c > d) { var t = c; c = d; d = t; }
            if (a > c) { var t = a; a = c; c = t; }
            if (b > d) { var t = b; b = d; d = t; }
            if (b > c) { var t = b; b = c; c = t; }
            return (b + c) * 0.5f;
        }

        private sealed class GpuState
        {
            public GameObject Root; public Camera Camera; public RenderTexture Rt; public RenderTexture[] ExtraRts;
            public Vector3 Target; public FrameTiming[] Timings; public ProfilerRecorder Recorder;
            public float[] Gpu, Cpu, Medians, P90S, CpuMedians, PushAt;
            public int Frame, LastSampleFrame, Window = -1, SampleCount, PeakLiveSources;
            public bool UseRecorder; public double LastGpu, StartedAt;
        }

        [Serializable] public sealed class GpuWindowReport
        {
            public string label; public int n; public float medianMs, p90Ms, cpuMedianMs;
        }

        [Serializable] public sealed class GpuReport
        {
            public bool ok;
            public string error, source;
            public bool measureSees, featureEnabled;
            public int totalFrames, peakLiveSources;
            public float medianA, medianB, medianC, deltaMs, controlDeltaMs;
            public float[] pairDeltas; public GpuWindowReport[] windows;
        }
    }
}
