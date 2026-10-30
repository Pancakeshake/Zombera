// PoliceDispatchService.Spawn.cs — officer pool, spawn placement and the in-memory weapon tiers.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Data;
using Zombera.Factions;
using Zombera.Systems;
using Zombera.Wanted;
using Zombera.World.Regions;

namespace Zombera.Wanted.Host
{
    public sealed partial class PoliceDispatchService
    {
        private const int GroundHitCapacity = 8;
        private const float GroundProbeHeightMeters = 200f;
        private const float GroundProbeDepthMeters = 600f;
        private static readonly int GroundMaskValue = MovementGroundLayers.DefaultMovementGroundMask.value;
        private readonly RaycastHit[] _groundHits = new RaycastHit[GroundHitCapacity];

        // ── Officers ───────────────────────────────────────────────────────────────────────────────

        private PoliceOfficerBrain SpawnOfficer(Ticket ticket, Vector3 position, int index, float now)
        {
            Unit prefab = ResolvePrefab();
            if (prefab == null) return null;

            PoliceOfficerBrain brain = TakeFromPool();
            if (brain == null) brain = CreateOfficer(prefab);
            Unit unit = brain != null ? brain.GetComponent<Unit>() : null;
            if (unit == null)
            {
                if (brain != null) UnityEngine.Object.Destroy(brain.gameObject);
                return null;
            }

            unit.gameObject.SetActive(false);
            // Add the weapon system BEFORE activation so UnitCombat.Awake resolves it; adding it after
            // activation leaves UnitCombat.weaponSystem null and the officer silently falls back to fists.
            if (unit.GetComponent<WeaponSystem>() == null) unit.gameObject.AddComponent<WeaponSystem>();
            UnitController controller = unit.Controller;
            controller?.HoldAgentBeforeActivation();
            unit.transform.SetParent(_activeRoot != null ? _activeRoot.transform : null, false);
            unit.transform.position = position;
            unit.gameObject.SetActive(true);
            controller = unit.Controller;
            controller?.ConfirmAgentHoldAfterActivation();
            UnitNavUtils.PlaceUnitOnNavMesh(unit.gameObject, position, 8f);

            unit.SetRole(UnitRole.Survivor);
            FactionMember member = unit.GetComponent<FactionMember>();
            if (member == null) member = unit.gameObject.AddComponent<FactionMember>();
            member.SetFactionId(FactionIds.LawPolice);
            PoliceOfficerTag tag = unit.GetComponent<PoliceOfficerTag>();
            if (tag == null) tag = unit.gameObject.AddComponent<PoliceOfficerTag>();
            tag.Bind(ticket.StationHouseId);
            unit.Health?.ResetHealthToMax();

            _world.RegisterOfficerObserver(unit.gameObject.GetInstanceID());
            brain.Bind(this, unit, ticket.Perpetrator, ticket.TargetKey, ticket.Stars, ticket.StationHouseId, now);
            brain.NextTickAt = now + index * 0.03f;
            _active.Add(brain);
            return brain;
        }

        private PoliceOfficerBrain CreateOfficer(Unit prefab)
        {
            EnsureRoots();
            GameObject clone = UnityEngine.Object.Instantiate(prefab.gameObject, _poolRoot.transform);
            clone.name = "PoliceOfficer";
            // The survivor prefab carries SurvivorController, whose EvaluateRecruitment/MarkRecruited make a
            // clone recruit-able through dialogue and whose Awake registers it as a survivor AI. The officer
            // brain owns this clone instead, so the controller is removed. DestroyImmediate is deliberate: the
            // clone lives under the inactive pool root and has never run Awake, and a deferred Destroy would
            // still let Awake run when SpawnOfficer activates it in the same frame.
            SurvivorController survivor = clone.GetComponent<SurvivorController>();
            if (survivor != null) UnityEngine.Object.DestroyImmediate(survivor);
            PoliceOfficerBrain brain = clone.GetComponent<PoliceOfficerBrain>();
            if (brain == null) brain = clone.AddComponent<PoliceOfficerBrain>();
            clone.SetActive(false);
            return brain;
        }

        private PoliceOfficerBrain TakeFromPool()
        {
            while (_pool.Count > 0)
            {
                PoliceOfficerBrain brain = _pool.Dequeue();
                if (brain != null) return brain;
            }
            return null;
        }

        private void ReturnToPool(PoliceOfficerBrain brain)
        {
            if (brain == null) return;
            _active.Remove(brain);
            Unit unit = brain.GetComponent<Unit>();
            if (unit != null) _world.UnregisterOfficerObserver(unit.gameObject.GetInstanceID());
            brain.ResetBrain();
            EnsureRoots();
            brain.transform.SetParent(_poolRoot.transform, false);
            brain.gameObject.SetActive(false);
            _pool.Enqueue(brain);
        }

        private void TickBrains(float now)
        {
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                PoliceOfficerBrain brain = _active[i];
                if (brain == null)
                {
                    _active.RemoveAt(i);
                    continue;
                }
                if (now < brain.NextTickAt) continue;
                brain.NextTickAt = now + _tuning.OfficerTickSeconds;
                brain.Tick(now);
            }
        }

        private void RetireOfficersFor(long targetKey)
        {
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                PoliceOfficerBrain brain = _active[i];
                if (brain == null || brain.TargetKey == targetKey) ReturnToPool(brain);
            }
        }

        // ── Spawn placement ───────────────────────────────────────────────────────────────────────

        /// <summary>
        ///     Grounds a Traffic curb point, whose y is 0 until Traffic v9b. Probes straight down from well
        ///     above the XZ against the movement ground layers and keeps the highest hit, so the raw curb y
        ///     is never used. Reuses <see cref="_groundHits" />: no allocation per car arrival.
        /// </summary>
        private bool TryGroundPoint(Vector3 point, out Vector3 grounded)
        {
            grounded = point;
            var origin = new Vector3(point.x, point.y + GroundProbeHeightMeters, point.z);
            int count = Physics.RaycastNonAlloc(origin, Vector3.down, _groundHits,
                GroundProbeHeightMeters + GroundProbeDepthMeters, GroundMaskValue, QueryTriggerInteraction.Ignore);
            if (count <= 0) return false;
            float best = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _groundHits[i];
                if (hit.collider == null || hit.distance >= best) continue;
                best = hit.distance;
                grounded.y = hit.point.y;
            }
            return best < float.MaxValue;
        }

        /// <summary>
        ///     A curb point that cannot be grounded (or later snapped to the NavMesh) is discarded for the
        ///     whole ticket: the existing 40-60 m foot spawn serves every remaining officer, and nothing is
        ///     ever placed at y = 0.
        /// </summary>
        private void FallBackToFoot(Ticket ticket, float now, string reason)
        {
            ticket.FootFallback = true;
            ticket.SpawnAt = now;
            Debug.LogWarning("[Wanted] police curb spawn rejected (" + reason + "); spawning on foot");
            SpawnFoot(ticket, now);
        }

        private bool TryFindSpawnPoint(Vector3 target, out Vector3 point)
        {
            float min = _tuning.OfficerSpawnMinMeters;
            float max = _tuning.OfficerSpawnMaxMeters;
            int directions = Mathf.Max(4, _tuning.OfficerSpawnDirections);
            Vector3 eye = target + Vector3.up * 1.5f;
            for (int i = 0; i < directions; i++)
            {
                int index = _spawnCounter + i;
                float fraction = index * 0.61803398875f;
                fraction -= Mathf.Floor(fraction);
                float distance = Mathf.Lerp(min, max, fraction);
                float angle = index * 2.39996323f;
                var candidate = new Vector3(target.x + Mathf.Cos(angle) * distance, target.y,
                    target.z + Mathf.Sin(angle) * distance);
                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 6f, NavMesh.AllAreas)) continue;
                if (IsVisible(eye, hit.position)) continue;
                point = hit.position;
                _spawnCounter = index + 1;
                return true;
            }
            point = target;
            return false;
        }

        private bool IsVisible(Vector3 from, Vector3 point)
        {
            Vector3 to = point + Vector3.up * 1.2f;
            Vector3 direction = to - from;
            float distance = direction.magnitude;
            if (distance < 0.01f) return true;
            int count = Physics.RaycastNonAlloc(from, direction / distance, _sightHits, distance - 0.2f,
                ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider collider = _sightHits[i].collider;
                if (collider == null) continue;
                if (collider.GetComponentInParent<Unit>() != null) continue;
                return true;
            }
            return false;
        }

        // ── Shared state ──────────────────────────────────────────────────────────────────────────

        private Unit ResolvePrefab()
        {
            if (_officerPrefab != null) return _officerPrefab;
            RegionRuntimeCatalog catalog = RegionRuntimeCatalog.Load();
            if (catalog == null || catalog.SurvivorPrefab == null)
            {
                LogNoPrefabOnce();
                return null;
            }
            _officerPrefab = catalog.SurvivorPrefab.GetComponent<Unit>();
            if (_officerPrefab == null) LogNoPrefabOnce();
            return _officerPrefab;
        }

        private Unit ResolveUnit(long key)
        {
            return _world.TryGetUnit(key, out Unit unit) ? unit : null;
        }

        private void RefreshZombies()
        {
            // No active officer consumes the zombie list, so the all-units scan buys nothing.
            if (_active.Count == 0) return;
            _zombies.Clear();
            UnitManager manager = UnitManager.Instance;
            if (manager == null) return;
            manager.GetAllActiveUnits(_allUnits);
            for (int i = 0; i < _allUnits.Count; i++)
            {
                Unit unit = _allUnits[i];
                if (unit == null || !unit.IsAlive || unit.Role != UnitRole.Zombie) continue;
                _zombies.Add(unit);
            }
        }

        private void EnsureRoots()
        {
            if (_poolRoot == null)
            {
                _poolRoot = new GameObject(WantedRootSweepRule.OfficerPoolRootName)
                    { hideFlags = HideFlags.HideAndDontSave };
                _poolRoot.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_poolRoot);
            }
            if (_activeRoot == null)
            {
                _activeRoot = new GameObject(WantedRootSweepRule.OfficersRootName)
                    { hideFlags = HideFlags.HideAndDontSave };
                UnityEngine.Object.DontDestroyOnLoad(_activeRoot);
            }
        }

        private static WeaponData CreateWeapon(OfficerWeaponTier tier)
        {
            WeaponData data = ScriptableObject.CreateInstance<WeaponData>();
            data.hideFlags = HideFlags.HideAndDontSave;
            data.weaponId = "police_" + tier.ToString().ToLowerInvariant();
            data.displayName = "Police " + tier;
            data.weaponCategory = tier == OfficerWeaponTier.Sidearm ? WeaponCategory.Pistol : WeaponCategory.Rifle;
            data.baseDamage = tier == OfficerWeaponTier.Heavy ? 35f : tier == OfficerWeaponTier.Rifle ? 22f : 12f;
            data.effectiveRange = tier == OfficerWeaponTier.Heavy ? 55f : tier == OfficerWeaponTier.Rifle ? 45f : 18f;
            data.fireRate = tier == OfficerWeaponTier.Sidearm ? 2.5f : 6f;
            data.magazineSize = tier == OfficerWeaponTier.Heavy ? 60 : tier == OfficerWeaponTier.Rifle ? 30 : 12;
            return data;
        }

        private void LogNoPrefabOnce()
        {
            if (_loggedNoPrefab) return;
            _loggedNoPrefab = true;
            Debug.LogWarning("[Wanted] no officer prefab: RegionRuntimeCatalog has no SurvivorPrefab" +
                             " — police dispatch spawns nobody");
        }

        private void LogCapOnce()
        {
            if (_loggedCap) return;
            _loggedCap = true;
            Debug.Log("[Wanted] officer cap reached (" + _tuning.OfficerMaxActive + "); extra officers wait");
        }
    }
}
