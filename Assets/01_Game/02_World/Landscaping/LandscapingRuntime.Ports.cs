// Scope: the live partner ports. LandscapingRuntime owns the composition point, so this partial
// resolves the material / tool / witness / foreign-land adapters once at session start (or when the
// job board reports ready), wires "landscape" into the real JobBoard, and keeps every missing partner a
// logged, null-port degradation rather than an exception. Structure protection is deliberately NOT
// captured: its source resolves LandscapingStructureFootprints.Current on every read, so a registry
// that arrives late or is replaced reaches the order gate, the decal tint and the job handler without a
// session restart. A missing registry is logged once, never once per order validation.
using System;
using UnityEngine;
using Zombera.AI.Perception;
using Zombera.Characters;
using Zombera.Characters.Work;
using Zombera.Core.Environment;
using Zombera.Inventory;
using Zombera.Jobs;
using Zombera.Landscaping;

namespace Zombera.World.Landscaping
{
    public sealed partial class LandscapingRuntime
    {
        private LandscapeJobBoardAdapter _jobBoardAdapter;
        private InventoryMaterialPort _materialPort;
        private StealthWitnessPort _witnessPort;
        private HouseRegistryForeignLandQuery _foreignLand;
        private EquipmentToolQuery _toolQuery;
        private bool _jobBoardRegistered;
        private bool _boardReadyHooked;
        private static bool _missingWorkManagerLogged;
        private static bool _missingPerceptionLogged;
        private static bool _missingProtectionLogged;
        private static bool _missingMaterialLogged;
        private static bool _xpBlockedLogged;

        /// <summary>The adapter the L4 poster registers each posted job's handler with.</summary>
        public LandscapeJobBoardAdapter JobBoardAdapter => _jobBoardAdapter;

        /// <summary>
        ///     Binds the real ports and the "landscape" handler. Idempotent; called from the component
        ///     lifecycle and from the one BoardReady event, never per frame.
        /// </summary>
        public void BindPorts()
        {
            HookBoardReady();
            EnsureAdapters();
            EnsureJobBoardRegistration();
        }

        /// <summary>
        ///     L4 seam: after JobBoard.Post returns, register the job's handler against that board id.
        ///     Returns false when no board host exists yet, so the poster can retry on BoardReady.
        /// </summary>
        public bool RegisterJobHandler(long boardJobId, LandscapeWorkHandler handler)
        {
            if (boardJobId == 0L || handler == null)
            {
                return false;
            }

            EnsureAdapters();
            EnsureJobBoardRegistration();
            if (_jobBoardAdapter == null)
            {
                return false;
            }

            _jobBoardAdapter.Register(boardJobId, handler);
            return true;
        }

        private LandscapeHandlerContext ComposeHandlerContext()
        {
            LandscapeHandlerContext context = BuildContext();
            EnsureJobBoardRegistration();
            return context;
        }

        private LandscapeHandlerContext BuildContext()
        {
            EnsureAdapters();
            LogXpBlockedOnce();
            return new LandscapeHandlerContext
            {
                Surfaces = _surfaces,
                Queue = _queue,
                Registry = _registry,
                Nav = _navPort,
                XpLedger = _xpLedger,
                Material = _materialPort,
                Witness = _witnessPort,
                ForeignLand = _foreignLand,
                Tools = _toolQuery,
                Protection = new IProtectionSource[] { StructureProtectionSource.ForCurrentRegistry() },

                // BLOCKED (skill registry): UnitStatKey 22 and UnitSkillType 16 are reserved slots,
                // not members, in the LIVE tree. The handler keeps the job-level eased value for
                // flatten precision; XP is recorded in the ledger but granted to no unit.
                XpSink = null,
                Skill = null,
            };
        }

        private void EnsureAdapters()
        {
            if (_materialPort == null)
            {
                ContainerRegistry registry = InventoryRuntime.Registry;
                ItemCatalog catalog = InventoryRuntime.Catalog;
                if (registry != null && catalog != null)
                {
                    _materialPort = new InventoryMaterialPort(registry, catalog);
                }
                else
                {
                    LogMissingOnce(ref _missingMaterialLogged,
                                   "No inventory registry/catalog; landscaping materials stay unmoved.");
                }
            }

            _foreignLand ??= new HouseRegistryForeignLandQuery();

            if (_toolQuery == null)
            {
                if (WorkManager.Instance != null)
                {
                    _toolQuery = new EquipmentToolQuery();
                }
                else
                {
                    LogMissingWorkManagerOnce();
                }
            }

            if (_witnessPort == null)
            {
                if (PerceptionService.Instance == null)
                {
                    LogMissingPerceptionOnce();
                }
                else if (WorkManager.Instance != null)
                {
                    _witnessPort = new StealthWitnessPort(ResolveWorkerUnit);
                }
            }

            if (LandscapingStructureFootprints.Current == null)
            {
                LogMissingOnce(ref _missingProtectionLogged,
                               "No IStructureFootprints registered; player landscaping orders are refused " +
                               "until Base Building calls LandscapingStructureFootprints.Register(...).");
            }
        }

        private void EnsureJobBoardRegistration()
        {
            if (_jobBoardRegistered)
            {
                return;
            }

            WorkManager manager = WorkManager.Instance;
            if (manager == null)
            {
                HookBoardReady();
                LogMissingWorkManagerOnce();
                return;
            }

            _jobBoardAdapter ??= new LandscapeJobBoardAdapter(
                BuildContext(),
                () => GameEnvironment.Rain01,
                () => GameEnvironment.Hour,
                () => Time.unscaledDeltaTime);
            manager.RegisterOwnerHandler(LandscapeJobBoardAdapter.JobTypeId, _jobBoardAdapter);
            _jobBoardRegistered = true;
            Debug.Log("[Landscaping] Registered 'landscape' with the job board.", this);
        }

        private void HookBoardReady()
        {
            if (_boardReadyHooked)
            {
                return;
            }

            WorkManager.BoardReady += HandleBoardReady;
            _boardReadyHooked = true;
        }

        private void HandleBoardReady(JobBoard board)
        {
            _ = board;
            if (_boardReadyHooked)
            {
                WorkManager.BoardReady -= HandleBoardReady;
                _boardReadyHooked = false;
            }

            EnsureAdapters();
            EnsureJobBoardRegistration();
        }

        private void TeardownPorts()
        {
            if (_boardReadyHooked)
            {
                WorkManager.BoardReady -= HandleBoardReady;
                _boardReadyHooked = false;
            }

            if (_jobBoardRegistered && WorkManager.Instance != null)
            {
                WorkManager.Instance.UnregisterOwnerHandler(LandscapeJobBoardAdapter.JobTypeId);
            }

            _jobBoardRegistered = false;
        }

        private static Unit ResolveWorkerUnit(long workerId)
        {
            WorkManager manager = WorkManager.Instance;
            return manager != null && manager.TryGetWorkerUnit(workerId, out Unit unit) ? unit : null;
        }

        private static void LogMissingWorkManagerOnce()
        {
            LogMissingOnce(ref _missingWorkManagerLogged,
                           "No WorkManager; tool and witness ports stay unavailable (hands, no vandalism).");
        }

        private static void LogMissingPerceptionOnce()
        {
            LogMissingOnce(ref _missingPerceptionLogged,
                           "No PerceptionService; vandalism from landscaping is not reported.");
        }

        private static void LogMissingOnce(ref bool logged, string message)
        {
            if (logged)
            {
                return;
            }

            logged = true;
            Debug.LogWarning("[Landscaping] " + message + " Further misses are not logged.");
        }

        private static void LogXpBlockedOnce()
        {
            if (_xpBlockedLogged)
            {
                return;
            }

            _xpBlockedLogged = true;
            Debug.LogWarning("[Landscaping] SkillXpSink/Skill ports are blocked: UnitStatKey.Landscaping (22) " +
                             "and UnitSkillType.Landscaping (16) are reserved, not defined, in the live " +
                             "skill registry. XP is recorded in the landscape ledger but granted to no unit.");
        }
    }
}
