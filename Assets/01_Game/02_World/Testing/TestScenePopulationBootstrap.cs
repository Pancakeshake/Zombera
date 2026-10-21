#region

using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Data;
using Zombera.Systems;
using Zombera.UI;

#endregion

namespace Zombera.Testing
{
    /// <summary>
    /// Populates a test/dev scene with a starter squad and a small zombie group around the player, so that
    /// animation and gameplay can be exercised without running a full world session.
    /// </summary>
    /// <remarks>
    ///     COMPOSES WITH <see cref="TestScenePlayerBootstrap" /> RATHER THAN REPLACING IT. That component owns the
    ///     player - prefab instantiation, appearance styling, animator restoration, input and camera binding. This one
    ///     owns everything that has to exist <i>around</i> the player, and it polls for the player to appear before
    ///     spawning anything, so the two can sit on the same GameObject with no ordering contract between them.
    ///
    ///     THE SQUAD RECIPE IS COPIED FROM <c>StartupSquadSpawner</c> DELIBERATELY - role, unit id, then
    ///     <c>SquadMember</c> and <c>FollowController</c>. Anything less produces units that render correctly and
    ///     never join the roster, and the world-session spawner is not reachable from a test scene.
    /// </remarks>
    public sealed class TestScenePopulationBootstrap : MonoBehaviour
    {
        [Header("Squad")]
        [Tooltip("Prefab for squad members. Falls back to the spawned player's own prefab when unset.")]
        [SerializeField] private GameObject squadMemberPrefab;

        [SerializeField] [Min(0)] private int squadMemberCount = 3;
        [SerializeField] [Min(0.25f)] private float squadRingRadius = 3.5f;

        [Tooltip("Give each squad member a randomised visual variant. Slower, but exercises more animation rigs.")]
        [SerializeField] private bool randomizeSquadAppearance = true;

        [Header("Zombies")]
        [Tooltip("Zombie prefab to spawn. Required - nothing is spawned when this is unset.")]
        [SerializeField] private ZombieController zombiePrefab;

        [SerializeField] [Min(0)] private int zombieCount = 6;
        [SerializeField] [Min(1f)] private float zombieRingRadius = 16f;

        [Tooltip("Single zombie type applied to every spawned zombie. Used when the scene has no ZombieManager " +
                 "type list, or when single-type spawning is forced below. Left null, the prefab's own defaults apply.")]
        [SerializeField] private ZombieType zombieType;

        [Tooltip("Spawn N copies of the single Zombie Type. Left OFF, the population spreads across every type " +
                 "the scene's ZombieManager is configured with, so all variants are visible in one run.")]
        [SerializeField] private bool spawnSingleZombieTypeOnly;

        [Header("Timing")]
        [Tooltip("How long to keep waiting for a player before giving up and spawning nothing. Generous on " +
                 "purpose: TestScenePlayerBootstrap waits for world readiness first and only then instantiates " +
                 "the player, which on a streamed world scene can take a minute or more.")]
        [SerializeField] [Min(1f)] private float playerWaitTimeoutSeconds = 180f;

        [Header("Debug")]
        [SerializeField] private bool verboseLogs = true;

        private readonly List<UnitController> _spawnedControllers = new(8);

        /// <summary>Squad members spawned by <see cref="SpawnSquad"/>, so dev-mode protection can reach them.</summary>
        private readonly List<Unit> _spawnedSquadMembers = new(8);

        /// <summary>Scratch buffer for the zombie types one population spawn spreads across.</summary>
        private readonly List<ZombieType> _spawnTypeBuffer = new(16);

        private void Start()
        {
            StartCoroutine(PopulateRoutine());
        }

        /// <summary>
        /// Spawns the configured population immediately. Safe to call again from the Inspector context menu
        /// or a debug key while in play mode.
        /// </summary>
        [ContextMenu("Repopulate Now (Play Mode)")]
        public void RepopulateNow()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[TestScenePopulationBootstrap] RepopulateNow only works in play mode.", this);
                return;
            }

            StopAllCoroutines();
            StartCoroutine(PopulateRoutine());
        }

        private IEnumerator PopulateRoutine()
        {
            var player = default(Unit);
            var deadline = Time.unscaledTime + playerWaitTimeoutSeconds;
            var nextProgressLogAt = Time.unscaledTime + 10f;

            while (player == null && Time.unscaledTime < deadline)
            {
                player = FindPlayerUnit();
                if (player != null) break;

                if (Time.unscaledTime >= nextProgressLogAt)
                {
                    nextProgressLogAt = Time.unscaledTime + 10f;
                    LogInfo($"Waiting for a player unit ({Time.unscaledTime:0}s of {playerWaitTimeoutSeconds:0}s)...");
                }

                yield return new WaitForSecondsRealtime(0.25f);
            }

            if (player == null)
            {
                Debug.LogWarning(
                    $"[TestScenePopulationBootstrap] No player unit appeared within {playerWaitTimeoutSeconds:0}s; " +
                    "no squad or zombies were spawned. Is TestScenePlayerBootstrap present and configured?",
                    this);
                yield break;
            }

            LogInfo($"Player '{player.name}' found at {player.transform.position}; spawning population.");

            // Unlimited health BEFORE the zombies exist, so the player cannot die during the population
            // spawn itself. Dev/Quick Play only - see DevModeUnitProtection for the gate.
            DevModeUnitProtection.GrantInvulnerability(player.gameObject);

            SpawnSquad(player);
            WireSquadRoster(player);
            ApplyDevModeInventory(player);
            SpawnZombies(player);

            // One frame so every spawned unit has finished Awake/OnEnable before the HUD scans for them.
            yield return null;
            RebindHudPortraitStrips();

            if (_spawnedControllers.Count > 0)
                StartCoroutine(EnableSquadAgentsWhenNavMeshReady(player.transform.position));
        }

        private static Unit FindPlayerUnit()
        {
            var units = FindObjectsByType<Unit>(FindObjectsSortMode.None);
            foreach (var unit in units)
            {
                if (unit != null && unit.Role == UnitRole.Player) return unit;
            }

            return null;
        }

        // ── Squad ─────────────────────────────────────────────────────────────

        private void SpawnSquad(Unit player)
        {
            if (squadMemberCount <= 0) return;

            var prefab = squadMemberPrefab != null ? squadMemberPrefab : player.gameObject;
            var origin = player.transform.position;
            var spawned = 0;

            _spawnedSquadMembers.Clear();

            for (var i = 0; i < squadMemberCount; i++)
            {
                var position = origin + ResolveRingOffset(i, squadMemberCount, squadRingRadius);
                var memberRoot = Instantiate(prefab, position, player.transform.rotation);
                memberRoot.name = $"Squadmate_{i + 1:00}";

                // STRIP THE PLAYER-ONLY COMPONENTS THE SHARED CHARACTER PREFAB CARRIES. The squad members are
                // clones of the same character prefab the player came from, so every one of them arrives with
                // its own enabled PlayerInputController - and then the entire squad obeys one keyboard. The
                // world path does exactly this before wiring (StartupSquadSpawner.SpawnStartupSquadMember calls
                // _sanitizeRuntimeUnitHierarchy first); skipping it is what makes the squad feel like one unit.
                SpawnAppearanceStylingService.SanitizeRuntimeUnitHierarchy(memberRoot, null);

                var member = WireSquadMember(memberRoot);
                if (member == null)
                {
                    Destroy(memberRoot);
                    continue;
                }

                if (randomizeSquadAppearance) ApplyRandomAppearance(member);

                // Same unlimited-health treatment as the player, applied per member as it is wired so a
                // squadmate cannot be killed by a zombie that reaches it before the loop finishes.
                DevModeUnitProtection.GrantInvulnerability(member.gameObject, log: false);
                _spawnedSquadMembers.Add(member);

                spawned++;
            }

            LogInfo(spawned > 0
                ? $"Spawned {spawned}/{squadMemberCount} squad member(s) on a {squadRingRadius:0.#}m ring."
                : "No squad members were spawned - spawned objects failed wiring.");

            // One summary line rather than one per member, so the console stays readable.
            var (protectedUnits, protectedHealths) =
                DevModeUnitProtection.GrantToSquad(null, _spawnedSquadMembers);
            if (protectedUnits > 0)
                LogInfo($"Unlimited health: {protectedUnits} squad member(s), {protectedHealths} health component(s).");
        }

        private Unit WireSquadMember(GameObject squadObject)
        {
            var unit = squadObject.GetComponent<Unit>();
            if (unit == null)
            {
                Debug.LogWarning(
                    "[TestScenePopulationBootstrap] Squad prefab has no Unit component; cannot wire it.",
                    squadObject);
                return null;
            }

            unit.SetRole(UnitRole.SquadMember);
            unit.RegenerateUnitId();

            if (squadObject.GetComponent<SquadMember>() == null) squadObject.AddComponent<SquadMember>();
            if (squadObject.GetComponent<FollowController>() == null) squadObject.AddComponent<FollowController>();

            unit.Health?.ResetHealthToMax();

            var controller = squadObject.GetComponent<UnitController>();
            if (controller != null) _spawnedControllers.Add(controller);

            return unit;
        }

        private static void ApplyRandomAppearance(Unit member)
        {
            var visualSpawner = member.GetComponent<NpcAppearanceVariantSpawner>();
            if (visualSpawner == null) visualSpawner = member.gameObject.AddComponent<NpcAppearanceVariantSpawner>();

            visualSpawner.ApplyRandomAppearanceNow(true);
        }

        /// <summary>
        ///     Joins the spawned units to <see cref="SquadManager" /> so the world HUD has a roster to draw.
        /// </summary>
        /// <remarks>
        ///     WITHOUT THIS THE HUD LOOKS UNWIRED WHILE ACTUALLY BEING FINE. <c>SquadPortraitStrip</c> and the
        ///     squad panel read <c>SquadManager.Instance</c> and nothing else - they never look at the scene for
        ///     units - so a scene that spawns squad members but never refreshes the roster renders an empty strip
        ///     and an empty panel, with no error anywhere. <c>StartupSquadSpawner</c> owns this call on the world
        ///     path, and the world path is not reachable from a test scene.
        ///
        ///     THE PLAYER JOINS THE ROSTER TOO. That is not padding: the portrait strip's first slot is the
        ///     player, and control-swap looks the player up as a <c>SquadMember</c>. A roster of AI members with
        ///     no player entry is a second way to make a working HUD look broken.
        /// </remarks>
        private void WireSquadRoster(Unit player)
        {
            var squadManager = SquadManager.Instance != null
                ? SquadManager.Instance
                : FindFirstObjectByType<SquadManager>(FindObjectsInactive.Include);

            if (squadManager == null)
            {
                Debug.LogWarning(
                    "[TestScenePopulationBootstrap] No SquadManager in the scene - the HUD roster and portrait " +
                    "strip will stay empty. Add one to the scene; the world HUD reads nothing else for squad data.",
                    this);
                return;
            }

            var playerMember = EnsureSquadMember(player.gameObject);

            // SquadMember has demoted its host to an NPC role in the past; reassert so joining the roster can
            // never turn the player into one.
            if (player.Role != UnitRole.Player) player.SetRole(UnitRole.Player);

            squadManager.RefreshSquadRoster();

            if (playerMember != null) squadManager.SetSelectedMembers(new[] { playerMember });

            LogInfo($"Squad roster refreshed: {squadManager.SquadMembers.Count} member(s), " +
                    $"player selected={playerMember != null}.");
        }

        /// <summary>
        ///     Grants the player the dev-mode loadout configured on the scene's PlayerSpawner.
        /// </summary>
        /// <remarks>
        ///     THE SPAWNER'S GAMEOBJECT IS INACTIVE ON PURPOSE in this scene - that is what stops
        ///     TestScenePlayerBootstrap from standing down - so its Awake never ran and it never gets the chance
        ///     to grant its own loadout. <c>ApplyDevModeSpawnInventoryTo</c> exists to make that reachable anyway,
        ///     without activating the spawner and handing it the whole spawn pipeline.
        /// </remarks>
        private void ApplyDevModeInventory(Unit player)
        {
            var spawner = FindFirstObjectByType<PlayerSpawner>(FindObjectsInactive.Include);
            if (spawner == null)
            {
                LogInfo("No PlayerSpawner in the scene; skipping the dev inventory loadout.");
                return;
            }

            spawner.ApplyDevModeSpawnInventoryTo(player);
            LogInfo("Applied the PlayerSpawner dev inventory loadout to the player.");
        }

        private static SquadMember EnsureSquadMember(GameObject unitObject)
        {
            var member = unitObject.GetComponent<SquadMember>();
            if (member == null) member = unitObject.AddComponent<SquadMember>();

            member.RefreshReferences();
            return member;
        }

        /// <summary>
        ///     Re-binds every squad portrait strip now that the squad exists.
        /// </summary>
        /// <remarks>
        ///     THE STRIP HAS NO EVENT AND NO DIRTY FLAG. <c>SquadPortraitStrip.RefreshBindings()</c> runs only
        ///     from the strip's own <c>Start</c> and <c>OnEnable</c>, and the one periodic driver in the project is
        ///     <c>PlayerSpawner.Update</c> -&gt; <c>SquadControlUiCoordinator.TryBindPortraitStrips()</c>. In a test
        ///     scene the strip wakes long before anything is spawned AND the scene's PlayerSpawner is inactive, so
        ///     nothing ever rebinds it: the strip renders empty even though the roster itself is correct, which
        ///     reads exactly like "the HUD is not wired".
        /// </remarks>
        private void RebindHudPortraitStrips()
        {
            var strips = FindObjectsByType<SquadPortraitStrip>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (var i = 0; i < strips.Length; i++)
            {
                if (strips[i] == null) continue;
                strips[i].RefreshBindings();
            }

            LogInfo($"Rebound {strips.Length} squad portrait strip(s) after spawn.");
        }

        /// <summary>
        /// Squad agents are only switched on once a NavMesh exists near them, matching the world-session spawner.
        /// A bounded wait keeps a NavMesh-less test scene from silently producing statues.
        /// </summary>
        private IEnumerator EnableSquadAgentsWhenNavMeshReady(Vector3 origin)
        {
            const float timeoutSeconds = 20f;
            var deadline = Time.unscaledTime + timeoutSeconds;

            while (Time.unscaledTime < deadline)
            {
                if (UnitNavUtils.TryHasNearbyNavMesh(origin))
                {
                    foreach (var controller in _spawnedControllers)
                    {
                        if (controller != null) controller.ForceEnableAgent();
                    }

                    LogInfo($"NavMesh found near {origin}; enabled {_spawnedControllers.Count} squad agent(s).");
                    yield break;
                }

                yield return new WaitForSecondsRealtime(0.5f);
            }

            Debug.LogWarning(
                "[TestScenePopulationBootstrap] No NavMesh appeared within " + timeoutSeconds.ToString("0") +
                "s; squad members spawned but their NavMeshAgents are still disabled.",
                this);
        }

        // ── Zombies ───────────────────────────────────────────────────────────

        private void SpawnZombies(Unit player)
        {
            if (zombieCount <= 0) return;

            var spawner = EnsureZombieSpawner();
            var spawnTypes = ResolveZombieSpawnTypes();

            if (spawnTypes.Count == 0 && zombiePrefab == null)
            {
                Debug.LogWarning(
                    "[TestScenePopulationBootstrap] Zombie Count is above zero but neither a Zombie Prefab nor any " +
                    "configured zombie type is available.", this);
                return;
            }

            var spread = !spawnSingleZombieTypeOnly && spawnTypes.Count > 1;
            var targetCount = spread ? Mathf.Max(zombieCount, spawnTypes.Count) : zombieCount;
            var origin = player.transform.position;
            var spawned = 0;

            for (var i = 0; i < targetCount; i++)
            {
                var position = origin + ResolveRingOffset(i, targetCount, zombieRingRadius);
                var type = spawnTypes.Count > 0 ? spawnTypes[i % spawnTypes.Count] : null;

                if (spawner.SpawnZombie(type, position) != null) spawned++;
            }

            if (spawned <= 0)
            {
                LogInfo("ZombieSpawner returned null for every request; check the zombie prefab wiring.");
                return;
            }

            var coverage = DescribeSpawnCoverage(spawnTypes, spread, targetCount);
            LogInfo($"Spawned {spawned}/{targetCount} zombie(s) on a {zombieRingRadius:0.#}m ring across {coverage}.");
        }

        private string DescribeSpawnCoverage(List<ZombieType> spawnTypes, bool spread, int targetCount)
        {
            if (!spread)
                return spawnTypes.Count > 0
                    ? $"the single type '{DescribeTypes(spawnTypes)}'"
                    : "the prefab default type";

            var raisedNote = targetCount != zombieCount
                ? $" (Zombie Count {zombieCount} raised to {targetCount})"
                : string.Empty;

            return $"{spawnTypes.Count} type(s) [{DescribeTypes(spawnTypes)}]{raisedNote}";
        }

        /// <summary>
        ///     Types to spread the population across: every type the scene's <see cref="ZombieManager" /> is
        ///     configured with, falling back to the single <see cref="zombieType" /> field.
        /// </summary>
        /// <remarks>
        ///     THE MANAGER IS THE AUTHORITATIVE LIST. Its weighted ambient types are what the world actually
        ///     rolls during play, so spreading across them is what makes a test population representative -
        ///     and it needs no per-scene wiring here. Scenes without a manager keep the previous behaviour.
        /// </remarks>
        private List<ZombieType> ResolveZombieSpawnTypes()
        {
            _spawnTypeBuffer.Clear();

            if (!spawnSingleZombieTypeOnly)
            {
                var manager = FindFirstObjectByType<ZombieManager>();
                if (manager != null && manager.CollectConfiguredZombieTypes(_spawnTypeBuffer) > 0)
                    return _spawnTypeBuffer;
            }

            _spawnTypeBuffer.Clear();
            if (zombieType != null) _spawnTypeBuffer.Add(zombieType);
            return _spawnTypeBuffer;
        }

        private static string DescribeTypes(List<ZombieType> types)
        {
            var builder = new System.Text.StringBuilder();

            for (var i = 0; i < types.Count; i++)
            {
                if (i > 0) builder.Append(", ");

                var entry = types[i];
                if (entry == null) continue;

                builder.Append(string.IsNullOrWhiteSpace(entry.displayName) ? entry.name : entry.displayName);
            }

            return builder.ToString();
        }

        private ZombieSpawner EnsureZombieSpawner()
        {
            var spawner = FindFirstObjectByType<ZombieSpawner>();
            if (spawner == null) spawner = gameObject.AddComponent<ZombieSpawner>();

            // Only ever narrows the pool's default prefab. Assigning null here would wipe a default the
            // spawner already had, which now matters: types carry their own prefabs.
            if (zombiePrefab != null) spawner.SetZombiePrefab(zombiePrefab);
            return spawner;
        }

        // ── Shared ────────────────────────────────────────────────────────────

        private static Vector3 ResolveRingOffset(int index, int count, float radius)
        {
            var angle = Mathf.PI * 2f * index / Mathf.Max(1, count);
            return new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
        }

        private void LogInfo(string message)
        {
            if (!verboseLogs) return;
            Debug.Log($"[TestScenePopulationBootstrap] {message}", this);
        }
    }
}
