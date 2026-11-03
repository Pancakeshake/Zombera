using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Core;
using Zombera.Vfx;
using Zombera.Vfx.Editor;
using Zombera.Vfx.Runtime;
using Zombera.Vfx.Runtime.Dev;
namespace AgentScripts
{
    /// <summary>Single-file queue probe for the VFX foundation. It declares no MonoBehaviour.</summary>
    public static class VfxSlotProbe
    {
        private const string ArtifactFolder = @"A:\Zombera\artifacts\vfx";
        private const string StressPath = ArtifactFolder + @"\probe-stress.json";
        private const string GeneratePath = ArtifactFolder + @"\probe-generate.json";
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        public static string Generate() => Run("generate", GenerateCore);
        public static string GenerateReport() => Run("generate-report", GenerateReportCore);
        public static string PlayAll() => Run("play-all", PlayAllCore);
        public static string LongLived() => Run("long-lived", LongLivedCore);
        public static string DustMotes() => Run("dust-motes", DustMotesCore);
        public static string Footsteps() => Run("footsteps", FootstepsCore);
        public static string State() => Run("state", StateCore);
        public static string Stress() => Run("stress", StressCore);
        public static string AllocLoop() => Run("alloc-loop", AllocLoopCore);
        public static string AllocLoopControl() => Run("alloc-loop-control", AllocLoopControlCore);
        public static string Check() => Run("check", CheckCore);
        public static string Cleanup() => Run("cleanup", CleanupCore);
        private static string Run(string entry, Func<string> action)
        {
            try { var json = action(); Write(entry, json); return json; }
            catch (Exception exception)
            {
                var json = JsonUtility.ToJson(new ProbeError
                {
                    ok = false, error = exception.GetType().Name + ": " + exception.Message
                });
                Write(entry, json);
                return json;
            }
        }
        private static string GenerateCore()
        {
            var result = VfxRecipeUtility.GenerateInHouse();
            var provider = AssetDatabase.LoadAssetAtPath<InHouseProvider>(VfxRecipeUtility.ProviderPath);
            var fire = AssetDatabase.LoadAssetAtPath<VfxPackProvider>(VfxRecipeUtility.FireProviderPath);
            var settings = Resources.Load<VfxSettings>("VfxSettings");
            var keys = CollectKeys(provider == null ? null : provider.Definitions);
            var fireKeys = result.firePack ? CollectKeys(fire == null ? null : fire.Definitions) : new List<string>();
            var failures = new List<string>();
            if (result.failedChecks != null) failures.AddRange(result.failedChecks);
            if (result.error != null && failures.Count == 0) failures.Add(result.error);
            if (!KeysMatch(keys)) failures.Add("keys: expected the catalog key set, found " + string.Join(", ", keys));
            if (result.firePack && fireKeys.Count != VefectsFireCatalog.All.Length)
                failures.Add("fire keys: expected " + VefectsFireCatalog.All.Length + ", found " + fireKeys.Count);
            if (settings == null) failures.Add("settings: Resources/VfxSettings.asset is not loadable");
            return JsonUtility.ToJson(new GenerateReportData
            {
                ok = result.ok && failures.Count == 0,
                error = failures.Count == 0 ? null : failures[0],
                failedChecks = failures.ToArray(),
                assets = AssetPaths(),
                resourcesSettings = settings != null,
                firePack = result.firePack,
                fireKeys = fireKeys.ToArray(),
                keys = keys.ToArray()
            });
        }
        private static string GenerateReportCore()
        {
            if (!File.Exists(GeneratePath)) throw new FileNotFoundException("probe-generate.json missing", GeneratePath);
            return File.ReadAllText(GeneratePath, Utf8);
        }
        private static string[] AssetPaths()
        {
            var paths = new List<string>(32 + InHouseCatalog.All.Length + VefectsFireCatalog.All.Length);
            paths.Add(VfxRecipeUtility.SettingsPath);
            paths.Add(VfxRecipeUtility.ProviderPath);
            for (var i = 0; i < 7; i++)
            {
                paths.Add(InHouseTextureRecipe.TexturePath((InHouseTexture)i));
                paths.Add(InHouseTextureRecipe.MaterialPath((InHouseTexture)i));
            }
            for (var i = 0; i < InHouseCatalog.All.Length; i++)
                paths.Add(VfxRecipeUtility.DefinitionRoot + "/" + InHouseCatalog.All[i].Name + ".asset");
            paths.Add(VfxRecipeUtility.FireProviderPath);
            for (var i = 0; i < VefectsFireCatalog.All.Length; i++) paths.Add(VefectsFireCatalog.All[i].DefinitionPath);
            return paths.ToArray();
        }
        private static List<string> CollectKeys(VfxEffectDefinition[] definitions)
        {
            var keys = new List<string>();
            if (definitions == null) return keys;
            for (var i = 0; i < definitions.Length; i++)
                if (definitions[i] != null) keys.Add(definitions[i].KeyId);
            return keys;
        }
        private static bool KeysMatch(List<string> keys)
        {
            var expected = InHouseCatalog.KeyIds();
            if (keys.Count != expected.Length) return false;
            keys.Sort(StringComparer.Ordinal);
            for (var i = 0; i < expected.Length; i++)
                if (!string.Equals(keys[i], expected[i], StringComparison.Ordinal)) return false;
            return true;
        }
        private static string StateCore()
        {
            var categoryActive = new int[VfxCategoryCaps.CategoryCount];
            var hasDirector = VfxDirector.TryGetDiagnostics(out var diagnostics);
            if (hasDirector) VfxDirector.CopyCategoryActive(categoryActive);
            return JsonUtility.ToJson(new StateReport
            {
                ok = true, gameState = ReadGameState(), worldAllowed = WorldSessionGate.IsAllowed,
                camera = Camera.main != null, director = hasDirector, liveOneShots = diagnostics.LiveOneShots,
                liveLongLived = diagnostics.LiveLongLived, visibleLongLived = diagnostics.VisibleLongLived,
                lightsGranted = diagnostics.LightsGranted, pools = diagnostics.PoolsCount,
                pooledInstances = diagnostics.PooledInstancesTotal, rejects = diagnostics.BudgetRejects,
                evictions = diagnostics.BudgetEvictions, categoryActive = categoryActive
            });
        }
        private static string StressCore()
        {
            DestroyDriverRoots();
            var driver = VfxStressDriver.Start(@"A:\Zombera\artifacts\vfx\probe-stress.json");
            if (driver == null) throw new InvalidOperationException("VfxStressDriver.Start returned null");
            return JsonUtility.ToJson(new StartedReport { ok = true, started = true });
        }
        private static string AllocLoopCore() => JsonUtility.ToJson(VfxAllocLoop.Run(300, 4000, 0));
        private static string AllocLoopControlCore() => JsonUtility.ToJson(VfxAllocLoop.Run(300, 4000, 256));
        private static string PlayAllCore()
        {
            if (!Application.isPlaying) throw new InvalidOperationException("PlayAll requires play mode");
            var camera = Camera.main;
            if (camera == null) throw new InvalidOperationException("PlayAll found no Camera.main");
            var effects = InHouseCatalog.All;
            var reports = new VfxProbeKeyReport[effects.Length];
            var clock = Time.unscaledTime;
            var played = 0;
            for (var i = 0; i < effects.Length; i++)
            {
                var point = effects[i].FarOnly
                    ? camera.transform.position + camera.transform.forward * 70f + Vector3.up * 0.2f
                    : GridPoint(camera.transform, i);
                var report = TryPlayKey(effects[i].KeyId, point, ref clock);
                reports[i] = report;
                if (report.Played) played++;
            }
            return VfxProbeJson.WritePlayAll(reports, played, effects.Length - played);
        }
        private static VfxProbeKeyReport TryPlayKey(string keyId, Vector3 point, ref float clock)
        {
            var key = VfxService.Key(keyId);
            var report = new VfxProbeKeyReport { Key = keyId };
            for (var attempt = 0; attempt < 4; attempt++)
            {
                Step(ref clock);
                report.Attempts = attempt + 1;
                if (VfxService.PlayOneShot(key, point, Quaternion.identity, VfxPriority.ActiveCombat, 1f))
                {
                    report.Played = true;
                    return report;
                }
                report.RejectedAttempts++;
            }
            report.Rejected = true;
            return report;
        }
        private static Vector3 GridPoint(Transform camera, int index)
        {
            var lane = index % 8;
            var row = index / 8;
            return camera.position + camera.forward * (6f + lane * 2f)
                   + camera.right * ((row - 2.5f) * 2f) + Vector3.up * 0.2f;
        }
        private static string LongLivedCore()
        {
            if (!Application.isPlaying) throw new InvalidOperationException("LongLived requires play mode");
            var camera = Camera.main;
            if (camera == null) throw new InvalidOperationException("LongLived found no Camera.main");
            var effects = new List<InHouseEffect>(8);
            for (var i = 0; i < InHouseCatalog.All.Length; i++)
                if (InHouseCatalog.All[i].LongLived) effects.Add(InHouseCatalog.All[i]);
            var total = effects.Count + VefectsFireCatalog.All.Length;
            var reports = new VfxProbeKeyReport[total];
            var clock = Time.unscaledTime;
            Step(ref clock, 40);
            var starting = LiveLongLived();
            var farPoint = camera.transform.position + camera.transform.forward * 70f + Vector3.up * 0.2f;
            var valid = 0;
            var visible = 0;
            var index = 0;
            for (var i = 0; i < effects.Count; i++)
            {
                reports[index] = RunLongLived(effects[i].KeyId, LongLivedPoint(camera.transform, index),
                    effects[i].FarOnly, farPoint, ref clock);
                if (reports[index].HandleValid) valid++;
                if (reports[index].Visible) visible++;
                index++;
            }
            for (var i = 0; i < VefectsFireCatalog.All.Length; i++)
            {
                reports[index] = RunLongLived(VefectsFireCatalog.All[i].KeyId,
                    LongLivedPoint(camera.transform, index), false, farPoint, ref clock);
                if (reports[index].HandleValid) valid++;
                if (reports[index].Visible) visible++;
                index++;
            }
            var ending = LiveLongLived();
            return VfxProbeJson.WriteLongLived(reports, total, valid, visible, starting, ending,
                VfxQualityState.QualityTier);
        }
        private static VfxProbeKeyReport RunLongLived(
            string keyId,
            Vector3 point,
            bool farOnly,
            Vector3 farPoint,
            ref float clock)
        {
            var handle = VfxService.Acquire(VfxService.Key(keyId), point, Quaternion.identity, VfxPriority.Critical);
            var report = new VfxProbeKeyReport { Key = keyId, HandleValid = handle.IsValid };
            if (!handle.IsValid) return report;
            Step(ref clock, 3);
            if (farOnly)
            {
                VfxService.Move(handle, farPoint, Quaternion.identity);
                StepUntilVisible(ref clock, handle, 120);
            }
            report.Visible = VfxService.IsVisible(handle);
            if (VfxDirector.DevTryGetKeyState(handle, out var band, out var fill, out var grant))
            {
                report.Band = band;
                report.ScreenFill = fill;
                report.Granted = (grant & VfxGrant.Visual) != 0;
            }
            VfxService.SetRate(handle, 0.5f);
            report.RateSet = true;
            VfxService.Move(handle, point + Vector3.up * 0.5f, Quaternion.identity);
            report.Moved = true;
            VfxService.Release(handle, 0.1f);
            Step(ref clock, 4);
            report.Released = !VfxService.IsVisible(handle);
            return report;
        }
        private static Vector3 LongLivedPoint(Transform camera, int index)
        {
            var distance = 8f + (index % 7) * 2f;
            var lateral = ((index % 5) - 2f) * 0.4f;
            return camera.position + camera.forward * distance + camera.right * lateral + Vector3.up * 0.2f;
        }
        private static bool StepUntilVisible(ref float clock, VfxHandle handle, int maxFrames)
        {
            for (var i = 0; i < maxFrames; i++)
            {
                Step(ref clock);
                if (VfxService.IsVisible(handle)) return true;
            }
            return false;
        }
        private static int LiveLongLived() =>
            VfxDirector.TryGetDiagnostics(out var diagnostics) ? diagnostics.LiveLongLived : -1;
        private static string DustMotesCore() => JsonUtility.ToJson(new DustMotesReport
        {
            ok = true, held = VfxDirector.DevDustMotesHeld,
            cameraHeight = VfxDirector.DevCameraHeightAboveGround, threshold = VfxSettings.Load().DustMotesHeightThreshold
        });
        private static string FootstepsCore()
        {
            if (!Application.isPlaying) throw new InvalidOperationException("Footsteps requires play mode");
            var camera = Camera.main;
            if (camera == null) throw new InvalidOperationException("Footsteps found no Camera.main");
            var listener = VfxService.FootstepListener;
            var isDirector = listener is VfxDirector;
            var before = VfxDirector.DevFootstepsPlayed;
            if (isDirector)
            {
                for (var i = 0; i < 20; i++)
                {
                    var point = camera.transform.position + camera.transform.forward * 4f
                                + camera.transform.right * ((i % 5) - 2) * 0.2f;
                    listener.OnFootstep(point, null, false);
                }
            }
            var delta = VfxDirector.DevFootstepsPlayed - before;
            return JsonUtility.ToJson(new FootstepsReport
            {
                ok = isDirector && delta >= 1, listenerIsDirector = isDirector, calls = 20, playedDelta = delta
            });
        }
        private static string CheckCore()
        {
            var verdict = new CheckReport { probeRoots = CountProbeRoots() };
            if (!File.Exists(StressPath))
            {
                verdict.error = "probe-stress.json missing";
                return JsonUtility.ToJson(verdict);
            }
            var report = JsonUtility.FromJson<VfxStressReport>(File.ReadAllText(StressPath, Utf8));
            if (report == null)
            {
                verdict.error = "probe-stress.json unreadable";
                return JsonUtility.ToJson(verdict);
            }
            verdict.done = report.done;
            verdict.exceptionsZero = report.exceptions == 0;
            verdict.callAllocZero = report.callAllocBytes == 0;
            verdict.allocateInCalls = report.allocateInCalls;
            verdict.allocOk = report.callAllocBytes == 0 && report.tickAllocBytes == 0;
            verdict.allocCountersNote = "not valid in Unity Mono";
            verdict.lightsOk = report.maxLights <= 6;
            verdict.categoriesOk = CategoriesWithinCap(report.categories);
            verdict.grants = GrantChecks(report.handles);
            verdict.grantsOk = GrantSequencesOk(verdict.grants);
            verdict.noProbeRoots = verdict.probeRoots == 0;
            verdict.controlMeanGc = report.controlMeanGc;
            verdict.stressMeanGc = report.stressMeanGc;
            verdict.tickAllocBytes = report.tickAllocBytes;
            verdict.poolGrowths = report.poolGrowths;
            verdict.ok = verdict.done && verdict.exceptionsZero && verdict.lightsOk
                         && verdict.categoriesOk && verdict.grantsOk && verdict.noProbeRoots;
            return JsonUtility.ToJson(verdict);
        }
        private static string CleanupCore() =>
            JsonUtility.ToJson(new CleanupReport { ok = true, destroyed = DestroyDriverRoots() });
        private static bool CategoriesWithinCap(VfxStressCategoryReport[] categories)
        {
            if (categories == null || categories.Length == 0) return false;
            for (var i = 0; i < categories.Length; i++) if (categories[i].max > categories[i].cap) return false;
            return true;
        }
        private static bool GrantSequencesOk(GrantCheckReport[] checks)
        {
            if (checks == null || checks.Length < 8) return false;
            for (var i = 0; i < checks.Length; i++) if (!checks[i].ok) return false;
            return true;
        }
        private static GrantCheckReport[] GrantChecks(VfxStressHandleReport[] handles)
        {
            if (handles == null) return new GrantCheckReport[0];
            var checks = new GrantCheckReport[handles.Length];
            for (var i = 0; i < handles.Length; i++)
            {
                checks[i] = new GrantCheckReport
                {
                    slot = handles[i].slot, ok = VfxGrantSequence.IsValid(handles[i].sequence),
                    sequence = handles[i].sequence
                };
            }
            return checks;
        }
        private static string ReadGameState()
        {
            try
            {
                var type = FindGameManagerType();
                if (type == null) return "Unknown";
                var instance = type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                if (instance == null) return "Unknown";
                return instance.GetType().GetProperty("CurrentState")?.GetValue(instance)?.ToString() ?? "Unknown";
            }
            catch { return "Unknown"; }
        }
        private static Type FindGameManagerType()
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (var i = 0; i < assemblies.Length; i++)
            {
                var named = assemblies[i].GetType("Zombera.Core.GameManager", false);
                if (named != null) return named;
            }
            return null;
        }
        private static GameObject[] GetProbeRoots()
        {
            var roots = new List<GameObject>();
            for (var s = 0; s < SceneManager.sceneCount; s++)
            {
                var scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded) continue;
                var sceneRoots = scene.GetRootGameObjects();
                for (var i = 0; i < sceneRoots.Length; i++)
                    if (sceneRoots[i] != null && sceneRoots[i].name.StartsWith("~", StringComparison.Ordinal))
                        roots.Add(sceneRoots[i]);
            }
            return roots.ToArray();
        }
        private static int CountProbeRoots() => GetProbeRoots().Length;
        private static int DestroyDriverRoots()
        {
            var all = GetProbeRoots();
            var destroyed = 0;
            for (var i = 0; i < all.Length; i++)
            {
                if (all[i] == null || !all[i].name.StartsWith("~VfxProbeDriver", StringComparison.Ordinal)) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(all[i]);
                else UnityEngine.Object.DestroyImmediate(all[i]);
                destroyed++;
            }
            return destroyed;
        }
        private static void Step(ref float clock)
        {
            clock += 1f / 60f;
            VfxDirector.DevStep(clock);
        }
        private static void Step(ref float clock, int frames)
        {
            for (var i = 0; i < frames; i++) Step(ref clock);
        }
        private static void Write(string entry, string json)
        {
            Directory.CreateDirectory(ArtifactFolder);
            File.WriteAllText(Path.Combine(ArtifactFolder, "probe-" + entry + ".json"), json, Utf8);
        }
    }
    [Serializable] public sealed class ProbeError { public bool ok; public string error; }
    [Serializable] public sealed class GenerateReportData { public bool ok; public string error; public string[] failedChecks; public string[] assets; public bool resourcesSettings; public bool firePack; public string[] fireKeys; public string[] keys; }
    [Serializable] public sealed class StateReport { public bool ok; public string gameState; public bool worldAllowed; public bool camera; public bool director; public int liveOneShots; public int liveLongLived; public int visibleLongLived; public int lightsGranted; public int pools; public int pooledInstances; public int rejects; public int evictions; public int[] categoryActive; }
    [Serializable] public sealed class CheckReport { public bool ok; public bool done; public bool exceptionsZero; public bool callAllocZero; public bool allocOk; public bool allocateInCalls; public bool categoriesOk; public bool lightsOk; public bool grantsOk; public bool noProbeRoots; public long controlMeanGc; public long stressMeanGc; public long tickAllocBytes; public int poolGrowths; public string allocCountersNote; public GrantCheckReport[] grants; public int probeRoots; public string error; }
    [Serializable] public sealed class GrantCheckReport { public int slot; public bool ok; public string[] sequence; }
    [Serializable] public sealed class CleanupReport { public bool ok; public int destroyed; }
    [Serializable] public sealed class StartedReport { public bool ok; public bool started; }
    [Serializable] public sealed class DustMotesReport { public bool ok; public bool held; public float cameraHeight; public float threshold; }
    [Serializable] public sealed class FootstepsReport { public bool ok; public bool listenerIsDirector; public int calls; public int playedDelta; }
}
