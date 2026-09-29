#if UNITY_EDITOR
// WorldProbeCatalog.WorldSessionLoad.cs
// Did a world session actually START, and what did it leave behind?
//
// WHY THIS EXISTS. The loading-stage log lines say how long each stage took, but they cannot say whether the
// session SURVIVED, whether the player still holds UnitRole.Player, or which camera the main menu will inherit.
// Measured before this probe existed: the world loaded for ~80 s and then tore itself down and returned to the
// main menu, and the only evidence was one validator line buried among the stage timings. Every fact needed to
// see that coming is cheap to read and was nowhere in one place.
//
// WHY IT SAMPLES ALMOST NOTHING. This probe touches no terrain and no scene-wide walk. Units and Cameras are
// both naturally small populations, and the two NavMesh questions are answered by the service from its own
// dictionaries. The whole report is a few hundred lines at most, so it runs inside the EditorJobQueue budget
// without a sampling primitive.
//
// WHEN TO RUN IT. While the world session is Running (Play mode, after the loading overlay clears), and again
// after returning to the main menu. In Edit mode with no session the report says so, which is itself the answer.

using System.Text;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;
using Zombera.UI.SquadManagement;
using Zombera.World;

namespace Zombera.Editor
{
    /// <summary>Registered, budget-bounded world probes.</summary>
    public static partial class WorldProbeCatalog
    {
        public const string WorldSessionLoadProbe = "world-session-load-verification";

        /// <summary>Units and cameras are small populations; the cap only exists to bound a pathological scene.</summary>
        private const int MaxUnitsReported = 64;

        private const int MaxCamerasReported = 16;

        private static EditorJobResult RunWorldSessionLoad(int sampleBudget)
        {
            var builder = new StringBuilder();
            builder.AppendLine("budget=" + sampleBudget + " (units and cameras only; no terrain sampling)");

            AppendGameState(builder);
            AppendPlayerSpawner(builder);
            AppendUnitCensus(builder);
            AppendNavMeshService(builder);
            AppendCameras(builder);
            AppendPortraitStudio(builder);

            return EditorJobResult.Success(builder.ToString());
        }

        private static void AppendGameState(StringBuilder builder)
        {
            var manager = GameManager.Instance;
            if (manager == null)
            {
                builder.AppendLine();
                builder.AppendLine("[game] GameManager.Instance = null (no world session has booted)");
                return;
            }

            builder.AppendLine();
            builder.AppendLine("[game] state=" + manager.CurrentState
                               + " initialized=" + manager.IsInitialized
                               + " loadingSession=" + manager.IsLoadingSession);
        }

        private static void AppendPlayerSpawner(StringBuilder builder)
        {
            var spawner = Object.FindFirstObjectByType<PlayerSpawner>();

            builder.AppendLine();
            if (spawner == null)
            {
                builder.AppendLine("[spawner] none in the loaded scenes");
                return;
            }

            var player = spawner.SpawnedPlayer;
            builder.AppendLine("[spawner] found='" + spawner.name + "'"
                               + " finalizedWorldSpawn=" + spawner.HasFinalizedWorldPlayerSpawn
                               + " expectedRoster=" + spawner.GetExpectedStartupSquadTotalRosterCount()
                               + " active=" + spawner.isActiveAndEnabled);
            builder.AppendLine("[spawner] spawnedPlayer=" + (player != null ? DescribeUnit(player) : "<none>"));
            builder.AppendLine("[spawner] spawnerTransform=" + spawner.transform.position.ToString("F2"));
        }

        private static void AppendUnitCensus(StringBuilder builder)
        {
            var active = Object.FindObjectsByType<Unit>(FindObjectsSortMode.None);
            var all = Object.FindObjectsByType<Unit>(FindObjectsInactive.Include, FindObjectsSortMode.None);

            var activePlayers = 0;
            for (var i = 0; i < active.Length; i++)
                if (active[i] != null && active[i].Role == UnitRole.Player)
                    activePlayers++;

            builder.AppendLine();
            builder.AppendLine("[units] active=" + active.Length
                               + " includingInactive=" + all.Length
                               + " activeWithRolePlayer=" + activePlayers);

            var reported = Mathf.Min(all.Length, MaxUnitsReported);
            for (var i = 0; i < reported; i++)
            {
                var unit = all[i];
                if (unit == null) continue;

                builder.AppendLine("  " + DescribeUnit(unit)
                                   + " at " + unit.transform.position.ToString("F1"));
            }

            if (all.Length > reported)
                builder.AppendLine("  ... " + (all.Length - reported) + " more unit(s) not listed");
        }

        private static string DescribeUnit(Unit unit)
        {
            if (unit == null) return "<null>";

            return "unit='" + unit.name + "' role=" + unit.Role
                   + " activeInHierarchy=" + unit.gameObject.activeInHierarchy
                   + " alive=" + unit.IsAlive;
        }

        private static void AppendNavMeshService(StringBuilder builder)
        {
            var services = Object.FindObjectsByType<StreamingNavMeshTileService>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

            builder.AppendLine();
            builder.AppendLine("[navmesh] triangulationTriangles=" +
                               (NavMesh.CalculateTriangulation().indices != null
                                   ? NavMesh.CalculateTriangulation().indices.Length / 3
                                   : 0));
            builder.AppendLine("[navmesh] serviceCount=" + services.Length);

            for (var i = 0; i < services.Length; i++)
            {
                var service = services[i];
                if (service == null) continue;

                builder.AppendLine("  service[" + i + "] '" + service.name + "'"
                                   + " driving=" + service.IsDrivingRuntimeNavMesh
                                   + " active=" + service.isActiveAndEnabled
                                   + " hits=" + service.CachedTileHits
                                   + " misses=" + service.CachedTileMisses
                                   + " rejections=" + service.CachedTileRejections
                                   + " anyBakedTiles=" + service.HasAnyBakedTiles
                                   + " bakedInScene=" + service.HasBakedNavMeshInScene
                                   + " pending=" + service.PendingTileBakeCount
                                   + " burstBudget=" + service.MaxTilesPerRebuildBurst);
            }

            AppendNavMeshFocusGate(builder, services);
        }

        /// <summary>
        ///     Reports the readiness gate the Nav Mesh loading stage actually uses, at the position it uses.
        /// </summary>
        /// <remarks>
        ///     This is the single most valuable line in the report. The stage's old gate was unsatisfiable at the
        ///     position it was given, and nothing in the log said so - it reported "pending=0, rebuilding=False" for
        ///     45 s, which reads exactly like healthy work. Printing the reason and the focus makes the difference
        ///     between "still working" and "waiting for something that will never arrive" visible in one line.
        /// </remarks>
        private static void AppendNavMeshFocusGate(StringBuilder builder, StreamingNavMeshTileService[] services)
        {
            if (services.Length == 0) return;

            var focus = ResolveProbeFocusPosition();
            for (var i = 0; i < services.Length; i++)
            {
                var service = services[i];
                if (service == null) continue;

                var settled = service.IsNavMeshTileSettledAt(focus, out var reason);
                builder.AppendLine("  service[" + i + "] focus=" + focus.ToString("F2")
                                   + " tileSettled=" + settled
                                   + " reason=" + reason);
            }
        }

        private static Vector3 ResolveProbeFocusPosition()
        {
            var spawner = Object.FindFirstObjectByType<PlayerSpawner>();
            if (spawner != null)
            {
                if (spawner.SpawnedPlayer != null) return spawner.SpawnedPlayer.transform.position;
                return spawner.transform.position;
            }

            var playerUnit = UnitManager.Instance != null
                ? UnitManager.Instance.FindFirstUnitByRole(UnitRole.Player)
                : null;

            return playerUnit != null ? playerUnit.transform.position : Vector3.zero;
        }

        private static void AppendCameras(StringBuilder builder)
        {
            var cameras = Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None);

            builder.AppendLine();
            builder.AppendLine("[cameras] count=" + cameras.Length);

            var reported = Mathf.Min(cameras.Length, MaxCamerasReported);
            for (var i = 0; i < reported; i++)
            {
                var camera = cameras[i];
                if (camera == null) continue;

                var follow = camera.GetComponent<PlayerFollowCamera>();
                builder.AppendLine("  '" + camera.name + "'"
                                   + " enabled=" + camera.enabled
                                   + " type=" + camera.cameraType
                                   + " display=" + camera.targetDisplay
                                   + " rt=" + (camera.targetTexture != null ? camera.targetTexture.name : "none")
                                   + " cullingMask=0x" + camera.cullingMask.ToString("X8")
                                   + " scene='" + camera.gameObject.scene.name + "'"
                                   + " pos=" + camera.transform.position.ToString("F2"));
                builder.AppendLine("    follow=" + (follow == null
                    ? "none"
                    : "target=" + (follow.Target != null ? follow.Target.name : "<none>")
                      + " enabled=" + follow.enabled));
            }

            if (cameras.Length > reported)
                builder.AppendLine("  ... " + (cameras.Length - reported) + " more camera(s) not listed");
        }

        /// <summary>
        ///     Reports a portrait studio that made itself survive scene loads.
        /// </summary>
        /// <remarks>
        ///     The squad UI creates one at runtime, and <c>PortraitStudioManager.Awake</c> parks an unparented
        ///     instance at <c>(10000, -10000, 10000)</c> and calls <c>DontDestroyOnLoad</c> on it. Left alive it is
        ///     a preview avatar and a layer-3 backdrop quad sitting kilometres from everything, which any display
        ///     camera whose culling mask covers layer 3 will draw - the reported "player preview very far away" after
        ///     a session ends. Presence here after returning to the menu is the failure.
        /// </remarks>
        private static void AppendPortraitStudio(StringBuilder builder)
        {
            var studio = PortraitStudioManager.Instance;

            builder.AppendLine();
            if (studio == null)
            {
                builder.AppendLine("[portrait-studio] none");
                return;
            }

            builder.AppendLine("[portrait-studio] '" + studio.name + "'"
                               + " scene='" + studio.gameObject.scene.name + "'"
                               + " parent=" + (studio.transform.parent != null ? studio.transform.parent.name : "<none>")
                               + " pos=" + studio.transform.position.ToString("F1"));
        }
    }
}
#endif
