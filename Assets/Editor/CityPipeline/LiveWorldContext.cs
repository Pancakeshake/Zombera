#if UNITY_EDITOR
// LiveWorldContext.cs
// Supplies the live WorldBuildContext the live-edit tools re-run stages against.
//
// WHY THIS IS NOT JUST A CACHED STATIC: a WorldBuildContext points at live scene objects (the
// WorldBuilderService artifact bag, the city builder, the state manager). None of that survives the domain
// reload that every script edit triggers, so a cached context is either null or silently stale precisely when
// the author wants to tune something. This rebuilds one on demand and verifies it still describes the world
// the snapshots came from.
//
// The window is a ScriptableObject held alive here rather than destroyed after the run, because the pipeline's
// configuration (map tier, seed, road quality, reset mode) lives ON it - a fresh window per call would silently
// fall back to defaults and replay against a different world than the one that was built.

using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Builds and retains the editor-side <see cref="WorldBuildContext"/> for live replays.</summary>
    public static class LiveWorldContext
    {
        private static CityPipelineRunnerWindow _window;
        private static WorldBuildContext _context;
        private static string _status = "not resolved yet";

        /// <summary>Human-readable state, for a tool window to show.</summary>
        public static string Status => _status;

        /// <summary>
        ///     The context the live editor should re-run stages against, or null with <paramref name="error"/>
        ///     set. Cheap after the first call: the context is only rebuilt when the cached one is gone or the
        ///     builder changed.
        /// </summary>
        public static WorldBuildContext Resolve(out string error)
        {
            error = null;

            var builder = Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(FindObjectsInactive.Include);
            if (builder == null)
            {
                error = "CityPrefabRoadNetworkBuilder is not in the open scene(s) - open the world scene first.";
                _status = error;
                return null;
            }

            if (_window == null)
            {
                _window = ScriptableObject.CreateInstance<CityPipelineRunnerWindow>();
                _window.hideFlags = HideFlags.HideAndDontSave;
                _window.SetBuilder(builder);
                // Same configuration the coast iteration loop uses, so a replay edits the SAME world a build
                // produced: Large tier, seed 1, Fast Iteration off.
                _window.ApplyHydrologyLoopConfiguration(
                    WorldBuilderHubPipelineRunner.HydrologyLoopCampaignWorldSeed,
                    fixedRegionSeedOverride: null);
                _window.DisableFastIterationMode();
            }

            if (_window.EditorMapTier != WorldMapSizeTier.Large)
            {
                error = "live editing needs the Large tier; the pipeline window reports " + _window.EditorMapTier;
                _status = error;
                return null;
            }

            if (_context != null)
            {
                _status = "context reused (seed " + _context.Session.Seed + ")";
                return _context;
            }

            try
            {
                _context = _window.CreateHubBuildContext();
            }
            catch (System.Exception exception)
            {
                error = "could not build a live context: " + exception.GetType().Name + ": " + exception.Message;
                _status = error;
                return null;
            }

            _status = "context built (seed " + _context.Session.Seed +
                      ", field " + (_context.Artifacts?.Landforms != null
                          ? _context.Artifacts.Landforms.Width + "x" + _context.Artifacts.Landforms.Height
                          : "unbound") + ")";
            return _context;
        }

        /// <summary>
        ///     Drops the cached context. Call after a full rebuild or a scene change, both of which replace the
        ///     artifacts this context points at.
        /// </summary>
        public static void Invalidate(string reason)
        {
            _context = null;
            _status = "context invalidated: " + (reason ?? "unspecified");
        }

        /// <summary>World seed the live context is configured for, for the window to display.</summary>
        public static int Seed =>
            _window != null
                ? (_window.EditorWorldSeed == 0 ? 1 : _window.EditorWorldSeed)
                : WorldBuilderHubPipelineRunner.HydrologyLoopCampaignWorldSeed;
    }
}
#endif
