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
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static string Generate() => Run("generate", GenerateCore);

        public static string PlayAll() => Run("play-all", PlayAllCore);

        public static string Footsteps() => Run("footsteps", FootstepsCore);

        public static string State() => Run("state", StateCore);

        public static string Stress() => Run("stress", StressCore);

        public static string AllocLoop() => Run("alloc-loop", AllocLoopCore);

        public static string AllocLoopControl() => Run("alloc-loop-control", AllocLoopControlCore);

        public static string Check() => Run("check", CheckCore);

        public static string Cleanup() => Run("cleanup", CleanupCore);

        private static string Run(string entry, Func<string> action)
        {
            try
            {
                var json = action();
                Write(entry, json);
                return json;
            }
            catch (Exception exception)
            {
                var json = JsonUtility.ToJson(new ProbeError
                {
                    ok = false,
                    error = exception.GetType().Name + ": " + exception.Message
                });
                Write(entry, json);
                return json;
            }
        }

        private static string GenerateCore()
        {
            var result = VfxRecipeUtility.GenerateInHouse();
            var provider = AssetDatabase.LoadAssetAtPath<InHouseProvider>(VfxRecipeUtility.ProviderPath);
            var settings = Resources.Load<VfxSettings>("VfxSettings");
            var keys = CollectKeys(provider);
            var failures = new List<string>();
            if (result.failedChecks != null) failures.AddRange(result.failedChecks);
            if (result.error != null && failures.Count == 0) failures.Add(result.error);
            if (!KeysMatch(keys))
            {
                failures.Add("keys: expected the catalog key set, found " + string.Join(", ", keys));
            }

            if (settings == null) failures.Add("settings: Resources/VfxSettings.asset is not loadable");

            return JsonUtility.ToJson(new GenerateReport
            {
                ok = result.ok && failures.Count == 0,
                error = failures.Count == 0 ? null : failures[0],
                failedChecks = failures.ToArray(),
                assets = AssetPaths(),
                resourcesSettings = settings != null,
                keys = keys.ToArray()
            });
        }

        private static string[] AssetPaths()
        {
            var paths = new string[2 + 14 + InHouseCatalog.All.Length];
            var index = 0;
            paths[index++] = VfxRecipeUtility.SettingsPath;
            paths[index++] = VfxRecipeUtility.ProviderPath;
            for (var i = 0; i < 7; i++)
            {
                paths[index++] = InHouseTextureRecipe.TexturePath((InHouseTexture)i);
                paths[index++] = InHouseTextureRecipe.MaterialPath((InHouseTexture)i);
            }

            for (var i = 0; i < InHouseCatalog.All.Length; i++)
            {
                paths[index++] = VfxRecipeUtility.DefinitionRoot + "/" + InHouseCatalog.All[i].Name + ".asset";
            }

            return paths;
        }

        private static List<string> CollectKeys(InHouseProvider provider)
        {
            var keys = new List<string>();
            if (provider == null || provider.Definitions == null) return keys;
            for (var i = 0; i < provider.Definitions.Length; i++)
            {
                if (provider.Definitions[i] != null) keys.Add(provider.Definitions[i].KeyId);
            }

            return keys;
        }

        private static bool KeysMatch(List<string> keys)
        {
            var expected = InHouseCatalog.KeyIds();
            if (keys.Count != expected.Length) return false;
            keys.Sort(StringComparer.Ordinal);
            for (var i = 0; i < expected.Length; i++)
            {
                if (!string.Equals(keys[i], expected[i], StringComparison.Ordinal)) return false;
            }

            return true;
        }

        private static string StateCore()
        {
            var categoryActive = new int[VfxCategoryCaps.CategoryCount];
            var hasDirector = VfxDirector.TryGetDiagnostics(out var diagnostics);
            if (hasDirector) VfxDirector.CopyCategoryActive(categoryActive);

            return JsonUtility.ToJson(new StateReport
            {
                ok = true,
                gameState = ReadGameState(),
                worldAllowed = WorldSessionGate.IsAllowed,
                camera = Camera.main != null,
                director = hasDirector,
                liveOneShots = diagnostics.LiveOneShots,
                liveLongLived = diagnostics.LiveLongLived,
                visibleLongLived = diagnostics.VisibleLongLived,
                lightsGranted = diagnostics.LightsGranted,
                pools = diagnostics.PoolsCount,
                pooledInstances = diagnostics.PooledInstancesTotal,
                rejects = diagnostics.BudgetRejects,
                evictions = diagnostics.BudgetEvictions,
                categoryActive = categoryActive
            });
        }

        private static string StressCore()
        {
            DestroyDriverRoots();
            var driver = VfxStressDriver.Start(@"A:\Zombera\artifacts\vfx\probe-stress.json");
            if (driver == null) throw new InvalidOperationException("VfxStressDriver.Start returned null");
            return JsonUtility.ToJson(new StartedReport { ok = true, started = true });
        }

        // Quiet run: 300 warm frames then 4000 measured frames with no control garbage.
        private static string AllocLoopCore()
        {
            return JsonUtility.ToJson(VfxAllocLoop.Run(300, 4000, 0));
        }

        // Control: 256 B per frame for 4000 frames = 1 MB of garbage in the measured section.
        private static string AllocLoopControlCore()
        {
            return JsonUtility.ToJson(VfxAllocLoop.Run(300, 4000, 256));
        }

        private static string PlayAllCore()
        {
            if (!Application.isPlaying) throw new InvalidOperationException("PlayAll requires play mode");
            var camera = Camera.main;
            if (camera == null) throw new InvalidOperationException("PlayAll found no Camera.main");

            var effects = InHouseCatalog.All;
            var reports = new PlayAllKeyReport[effects.Length];
            var clock = Time.unscaledTime;
            var played = 0;
            var rejected = 0;
            for (var i = 0; i < effects.Length; i++)
            {
                var point = GridPoint(camera.transform, i);
                var report = TryPlayKey(effects[i].KeyId, point, ref clock);
                reports[i] = report;
                if (report.played) played++;
                else rejected++;
            }

            return JsonUtility.ToJson(new PlayAllReport
            {
                ok = played == effects.Length,
                played = played,
                rejected = rejected,
                keys = reports
            });
        }

        private static PlayAllKeyReport TryPlayKey(string keyId, Vector3 point, ref float clock)
        {
            var key = VfxService.Key(keyId);
            var report = new PlayAllKeyReport { key = keyId };
            for (var attempt = 0; attempt < 4; attempt++)
            {
                clock += 1f / 60f;
                VfxDirector.DevStep(clock);
                report.attempts = attempt + 1;
                if (VfxService.PlayOneShot(key, point, Quaternion.identity, VfxPriority.ActiveCombat, 1f))
                {
                    report.played = true;
                    return report;
                }

                report.rejectedAttempts++;
            }

            report.rejected = true;
            return report;
        }

        private static Vector3 GridPoint(Transform camera, int index)
        {
            var lane = index % 8;
            var row = index / 8;
            var forward = 6f + lane * 2f;
            var lateral = (row - 2.5f) * 2f;
            return camera.position + camera.forward * forward + camera.right * lateral + Vector3.up * 0.2f;
        }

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
                ok = isDirector && delta >= 1,
                listenerIsDirector = isDirector,
                calls = 20,
                playedDelta = delta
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

        private static string CleanupCore()
        {
            return JsonUtility.ToJson(new CleanupReport { ok = true, destroyed = DestroyDriverRoots() });
        }

        private static bool CategoriesWithinCap(VfxStressCategoryReport[] categories)
        {
            if (categories == null || categories.Length == 0) return false;
            for (var i = 0; i < categories.Length; i++)
            {
                if (categories[i].max > categories[i].cap) return false;
            }

            return true;
        }

        private static bool GrantSequencesOk(GrantCheckReport[] checks)
        {
            if (checks == null || checks.Length < 8) return false;
            for (var i = 0; i < checks.Length; i++)
            {
                if (!checks[i].ok) return false;
            }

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
                    slot = handles[i].slot,
                    ok = VfxGrantSequence.IsValid(handles[i].sequence),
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
                var instanceProperty = type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
                var instance = instanceProperty == null ? null : instanceProperty.GetValue(null);
                if (instance == null) return "Unknown";
                var stateProperty = instance.GetType().GetProperty("CurrentState");
                var state = stateProperty == null ? null : stateProperty.GetValue(instance);
                return state == null ? "Unknown" : state.ToString();
            }
            catch
            {
                return "Unknown";
            }
        }

        private static Type FindGameManagerType()
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (var i = 0; i < assemblies.Length; i++)
            {
                var named = assemblies[i].GetType("Zombera.Core.GameManager", false);
                if (named != null) return named;
            }

            for (var i = 0; i < assemblies.Length; i++)
            {
                Type[] types;
                try { types = assemblies[i].GetTypes(); }
                catch (ReflectionTypeLoadException exception) { types = exception.Types; }
                catch { continue; }
                if (types == null) continue;
                for (var t = 0; t < types.Length; t++)
                {
                    if (types[t] != null && types[t].Name == "GameManager") return types[t];
                }
            }

            return null;
        }

        private static GameObject[] GetProbeRoots()
        {
            var roots = new List<GameObject>();
            for (var sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
            {
                var scene = SceneManager.GetSceneAt(sceneIndex);
                if (!scene.isLoaded) continue;
                var sceneRoots = scene.GetRootGameObjects();
                for (var i = 0; i < sceneRoots.Length; i++)
                {
                    if (sceneRoots[i] != null && sceneRoots[i].name.StartsWith("~", StringComparison.Ordinal))
                        roots.Add(sceneRoots[i]);
                }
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

        private static void Write(string entry, string json)
        {
            Directory.CreateDirectory(ArtifactFolder);
            File.WriteAllText(Path.Combine(ArtifactFolder, "probe-" + entry + ".json"), json, Utf8);
        }
    }

    [Serializable] public sealed class ProbeError { public bool ok; public string error; }
    [Serializable] public sealed class GenerateReport { public bool ok; public string error; public string[] failedChecks; public string[] assets; public bool resourcesSettings; public string[] keys; }
    [Serializable] public sealed class StateReport { public bool ok; public string gameState; public bool worldAllowed; public bool camera; public bool director; public int liveOneShots; public int liveLongLived; public int visibleLongLived; public int lightsGranted; public int pools; public int pooledInstances; public int rejects; public int evictions; public int[] categoryActive; }
    [Serializable] public sealed class CheckReport { public bool ok; public bool done; public bool exceptionsZero; public bool callAllocZero; public bool allocOk; public bool allocateInCalls; public bool categoriesOk; public bool lightsOk; public bool grantsOk; public bool noProbeRoots; public long controlMeanGc; public long stressMeanGc; public long tickAllocBytes; public int poolGrowths; public string allocCountersNote; public GrantCheckReport[] grants; public int probeRoots; public string error; }
    [Serializable] public sealed class GrantCheckReport { public int slot; public bool ok; public string[] sequence; }
    [Serializable] public sealed class CleanupReport { public bool ok; public int destroyed; }
    [Serializable] public sealed class StartedReport { public bool ok; public bool started; }
    [Serializable] public sealed class PlayAllReport { public bool ok; public int played; public int rejected; public PlayAllKeyReport[] keys; }
    [Serializable] public sealed class PlayAllKeyReport { public string key; public bool played; public bool rejected; public int attempts; public int rejectedAttempts; }
    [Serializable] public sealed class FootstepsReport { public bool ok; public bool listenerIsDirector; public int calls; public int playedDelta; }
}
