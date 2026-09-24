#if UNITY_EDITOR
using System;
using System.Collections;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>
    ///     Drives the world-build pipeline up to a chosen stage at a chosen tier/seed, then invokes a
    ///     caller-supplied inspector delegate ONCE the run has settled - so a hydrology question can be
    ///     answered from a single stage run instead of the full Reset → Apply City Pads verification.
    /// </summary>
    /// <remarks>
    ///     The window's per-stage entry points are <c>internal</c>, so this reflects into
    ///     <see cref="CityPipelineRunnerWindow" /> rather than duplicating the runner. It pumps on
    ///     <c>EditorApplication.update</c>, which is what keeps an MCP <c>script-execute</c> call from
    ///     blocking (and being retried ten times) while a stages-long build runs.
    /// </remarks>
    internal static class WaterStageProbeRunner
    {
        private static CityPipelineRunnerWindow _window;
        private static IEnumerator _routine;
        private static Action<WorldBuilderService, string> _inspect;
        private static string _label;

        /// <summary>
        ///     Starts a run to <paramref name="lastStageInclusive" /> and calls
        ///     <paramref name="inspect" /> with the service and the run error once it settles.
        /// </summary>
        public static void Run(
            WorldBuildStageId lastStageInclusive,
            WorldMapSizeTier tier,
            int worldSeed,
            string label,
            Action<WorldBuilderService, string> inspect)
        {
            // One size only. The parameter is kept so existing call sites and their log lines still compile, but a
            // verification run must measure the world the game actually builds, not a smaller stand-in.
            tier = WorldMapSizeTierDefaults.Default;

            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError($"[WATERPROBE:{label}] leave play mode first.");
                return;
            }

            if (_routine != null)
            {
                Debug.LogWarning($"[WATERPROBE:{label}] a probe run is already in progress.");
                return;
            }

            var builder = UnityEngine.Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(
                FindObjectsInactive.Include);
            if (builder == null)
            {
                Debug.LogError($"[WATERPROBE:{label}] CityPrefabRoadNetworkBuilder not found.");
                return;
            }

            var window = ScriptableObject.CreateInstance<CityPipelineRunnerWindow>();
            window.hideFlags = HideFlags.HideAndDontSave;
            Invoke(window, "SetBuilder", builder);
            Invoke(window, "SetVerificationWorldConfig", tier, worldSeed);
            Invoke(window, "DisableFastIterationMode");

            _window = window;
            _label = label;
            _inspect = inspect;
            _routine = (IEnumerator)Invoke(window, "EnumeratePipelineUpTo", lastStageInclusive);
            if (_routine == null)
            {
                Debug.LogError($"[WATERPROBE:{label}] EnumeratePipelineUpTo not found.");
                return;
            }

            EditorApplication.update += Pump;
            Debug.Log($"[WATERPROBE:{label}] started up to {lastStageInclusive}, tier={tier} seed={worldSeed}.");
        }

        private static void Pump()
        {
            if (_routine == null)
                return;

            string error = null;
            try
            {
                if (_routine.MoveNext())
                    return;
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }

            EditorApplication.update -= Pump;
            _routine = null;

            WorldBuilderService service = null;
            try
            {
                service = (WorldBuilderService)Invoke(_window, "TryGetWorldBuilderService");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[WATERPROBE:{_label}] service unavailable: {ex.Message}");
            }

            Debug.Log(error == null
                ? $"[WATERPROBE:{_label}] pipeline ok."
                : $"[WATERPROBE:{_label}] pipeline error: {error}");

            try
            {
                _inspect?.Invoke(service, error);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[WATERPROBE:{_label}] inspector threw: {ex}");
            }

            Debug.Log($"[WATERPROBE:{_label}] done.");
        }

        private static object Invoke(object target, string name, params object[] args)
        {
            var method = target.GetType().GetMethod(
                name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (method == null)
            {
                Debug.LogError($"[WATERPROBE] {target.GetType().Name}.{name} not found.");
                return null;
            }

            return method.Invoke(target, args);
        }

        // ---- scheduling helpers ----------------------------------------------------------------------
        // These exist so an MCP `script-execute` body can arm a diagnostic and start a run without needing
        // a lambda of its own: Roslyn-compiled bodies cannot convert one to EditorApplication's delegate
        // types, and the two-step (arm the flag, start the stage) has to happen in one editor tick.

        /// <summary>
        ///     Arms the inland-water per-cell dump at the start of the next editor tick and, on the tick
        ///     after that, runs <paramref name="lastStageInclusive" />.
        /// </summary>
        public static void ScheduleDiagRun(WorldBuildStageId lastStageInclusive, WorldMapSizeTier tier, int worldSeed)
        {
            _pendingStage = lastStageInclusive;
            _pendingTier = tier;
            _pendingSeed = worldSeed;
            EditorApplication.delayCall += ArmDiag;
        }

        private static WorldBuildStageId _pendingStage;
        private static WorldMapSizeTier _pendingTier;
        private static int _pendingSeed;

        private static void ArmDiag()
        {
            InlandWaterFootprintPlan.DiagLog = true;
            Run(_pendingStage, _pendingTier, _pendingSeed, "diag", null);
        }

        /// <summary>
        ///     Arms the inland-water per-cell dump and starts the city-pad verification run
        ///     (Tools → World → Verify City Pad Placement) on the next editor tick.
        /// </summary>
        public static void ScheduleCityPadVerification()
        {
            EditorApplication.delayCall += ArmVerification;
        }

        private static void ArmVerification()
        {
            InlandWaterFootprintPlan.DiagLog = true;
            var type = Type.GetType("Zombera.Editor.CityPadFixVerifyRunner, Zombera.World.City.Editor");
            var method = type?.GetMethod(
                "MenuVerify",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (method == null)
            {
                Debug.LogError("[WATERPROBE] CityPadFixVerifyRunner.MenuVerify not found.");
                return;
            }

            method.Invoke(null, null);
            Debug.Log("[WATERPROBE] DiagLog armed; city-pad verification started.");
        }
    }
}
#endif
