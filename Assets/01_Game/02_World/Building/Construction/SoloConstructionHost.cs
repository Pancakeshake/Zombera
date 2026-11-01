// SoloConstructionHost.cs
// Scope (B3b): let the main character build a committed site themselves. The world starts with only the
// player, and a directly controlled unit is deliberately ineligible for job work, so the player holds
// the existing Interact action (E) next to a Site. While held and in reach the host advances that
// site through the SAME BuildJobHandler a worker's board tick uses: the first tick charges materials
// from the same stores, progress accrues at WorkSpeed for this unit's Engineering skill and fatigue,
// and completion runs ApplyCompletion once. The board job is taken off the board for the hold, so it
// is never claimable by a worker at the same time; releasing returns it (progress kept).
//
// NOT per-frame work: Update only reads input and finds the nearest site (throttled); the actual tick
// is driven by GameEnvironment.GameHoursAdvanced, the same clock the board consumes.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Building;
using Zombera.BuildingSystem;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Characters.Work;
using Zombera.Core.Environment;
using Zombera.Jobs;
using Zombera.Systems;
using Zombera.World.Building.Streaming;

namespace Zombera.World.Building.Construction
{
    [AddComponentMenu("Zombera/World/Building/Solo Construction Host")]
    [DisallowMultipleComponent]
    public sealed class SoloConstructionHost : MonoBehaviour
    {
        private const float AcquireRetrySeconds = 0.25f;
        private const float ReferenceRetrySeconds = 1f;

        private readonly List<PlayerStructure> _pieces = new(32);
        private readonly SoloWorker _worker = new();

        private PlayerInputController _input;
        private Unit _playerUnit;
        private WorkManager _workManager;
        private ConstructionWorkHost _workHost;
        private Unit _boundUnit;
        private int _constructColumn;

        private bool _soloActive;
        private long _soloStructureId;
        private JobView _soloView;
        private long _stoppedLoggedFor;
        private bool _loggedNoHandler;
        private bool _loggedNoJob;
        private float _nextAcquireAt;
        private float _nextReferenceAttemptAt;
        private float _nextRosterRefreshAt;

        /// <summary>Probe-readable reason the hold is not building; written on every early return, never logged.</summary>
        public SoloBuildGate LastGate { get; private set; }

        private void OnEnable()
        {
            _constructColumn = JobColumns.IndexOf(JobColumns.Construct);
            LastGate = SoloBuildGate.Inactive;
            GameEnvironment.GameHoursAdvanced += OnGameHoursAdvanced;
        }

        private void OnDisable()
        {
            GameEnvironment.GameHoursAdvanced -= OnGameHoursAdvanced;
            EndSolo(false);
            LastGate = SoloBuildGate.Inactive;
        }

        private void Update()
        {
            if (!StructureWorldGate.IsPlayingOrPaused)
            {
                LastGate = SoloBuildGate.NotPlaying;
                EndSolo(true);
                return;
            }

            if (!TryResolveHosts())
            {
                LastGate = SoloBuildGate.NoHosts;
                EndSolo(true);
                return;
            }

            // Current is null until a single selected unit is given a move key, so ordinary click-to-move
            // play has no direct control; fall back to the unit this active input controller is attached to.
            var unit = ResolveHeldUnit();
            if (unit == null)
            {
                LastGate = SoloBuildGate.NoUnit;
                EndSolo(true);
                return;
            }

            if (!InteractHeld)
            {
                LastGate = SoloBuildGate.NotHeld;
                ResetTransientLogs();
                EndSolo(true);
                return;
            }

            if (_soloActive)
            {
                LastGate = SoloBuildGate.Active;
                return;
            }

            if (Time.unscaledTime < _nextAcquireAt)
            {
                return;
            }

            _nextAcquireAt = Time.unscaledTime + AcquireRetrySeconds;
            TryBegin(unit);
        }

        private void OnGameHoursAdvanced(float hours)
        {
            if (!_soloActive || hours <= 0f)
            {
                return;
            }

            if (!StructureWorldGate.IsPlayingOrPaused)
            {
                LastGate = SoloBuildGate.NotPlaying;
                EndSolo(true);
                return;
            }

            var unit = ResolveHeldUnit();
            if (!TryResolveHosts() || !TryBind(unit))
            {
                LastGate = unit == null ? SoloBuildGate.NoUnit : SoloBuildGate.BindFailed;
                EndSolo(true);
                return;
            }

            if (!TryGetSoloRecord(out var record) || !BuildCatalog.TryGet(record.DefId, out var def))
            {
                LastGate = SoloBuildGate.NoRecord;
                EndSolo(false);
                return;
            }

            if (!SoloBuildRules.IsBuildable(record.State))
            {
                LastGate = SoloBuildGate.NotBuildable;
                EndSolo(true);
                return;
            }

            if (!_workHost.TryGetWorldPose(_soloStructureId, out var centre, out _))
            {
                LastGate = SoloBuildGate.NoWorldPose;
                EndSolo(true);
                return;
            }

            if (!SoloBuildRules.InReach(def, centre, ToVec3(_boundUnit.transform.position)))
            {
                LastGate = SoloBuildGate.OutOfReach;
                EndSolo(true);
                return;
            }

            var board = _workManager.Board;
            var fatigue = board.Profiles.TryGet(_worker.WorkerId, out var profile) ? profile.Fatigue01 : 0f;
            var level = _workManager.ColumnSkillLevel(_worker.WorkerId, _constructColumn);
            var dtWork = WorkSpeed.DtWork(hours * 60f, level, fatigue, board.SkillCurve, _worker.BodyWorkMultiplier);
            if (dtWork <= 0f)
            {
                LastGate = SoloBuildGate.NoWork;
                return;
            }

            var result = _workHost.TickSoloBuild(in _soloView, _worker, dtWork);
            if (result == WorkResult.Done)
            {
                LastGate = SoloBuildGate.Complete;
                EndSolo(false);
            }
            else if (result == WorkResult.Blocked)
            {
                // Tick returns Blocked both for a refused material take and for a Resolve that could
                // not rebuild the site, so the wording must be true for either case.
                LastGate = SoloBuildGate.Blocked;
                LogOnce(ref _stoppedLoggedFor, _soloStructureId,
                    "the build tick was blocked (materials or the site could not be resolved)");
                EndSolo(true);
            }
            else
            {
                LastGate = SoloBuildGate.Active;
            }
        }

        private void TryBegin(Unit unit)
        {
            if (!TryResolveHosts() || !_workHost.IsRegistered || !TryBind(unit))
            {
                LastGate = SoloBuildGate.BindFailed;
                LogNoHandlerOnce();
                return;
            }

            if (!TryFindNearestSite(unit, out var record, out var def))
            {
                LastGate = SoloBuildGate.NoSite;
                return;
            }

            var cost = ConstructionJobRules.ReservedMaterials(
                ConstructionJobType.Build, def, record.Tier, record.Tier, record.Hp);
            var hasMaterials = record.Consumed ||
                               _workHost.CanConsume(_worker.WorkerId, record.StructureId.Value, cost);
            var gate = SoloBuildRules.Decide(
                true, true, record.State, record.Consumed, hasMaterials, true);
            if (gate == SoloBuildReason.NoMaterials)
            {
                LastGate = SoloBuildGate.NoMaterials;
                LogOnce(ref _stoppedLoggedFor, record.StructureId.Value, "not enough materials");
                return;
            }

            if (gate != SoloBuildReason.None)
            {
                LastGate = SoloBuildGate.NotBuildable;
                return;
            }

            if (!_workHost.TryBeginSoloBuild(record, out _, out var view))
            {
                LastGate = SoloBuildGate.NoJob;
                if (!_loggedNoJob)
                {
                    _loggedNoJob = true;
                    Debug.LogWarning("[SoloBuild] could not reserve the build job for piece#" +
                                     record.StructureId.Value + "; is a ConstructionWorkHost registered?", this);
                }

                return;
            }

            _loggedNoJob = false;
            _soloActive = true;
            _soloStructureId = record.StructureId.Value;
            _soloView = view;
            LastGate = SoloBuildGate.Active;
        }

        private bool TryFindNearestSite(Unit unit, out StructureRecord record, out BuildPieceDef def)
        {
            record = null;
            def = null;

            var unitPosition = ToVec3(unit.transform.position);
            var bestDistance = float.MaxValue;

            _pieces.Clear();
            PlayerStructureRegistry.CopyAll(_pieces);
            for (var i = 0; i < _pieces.Count; i++)
            {
                var piece = _pieces[i];
                if (piece == null || piece.StructureId <= 0L)
                {
                    continue;
                }

                if (!_workHost.TryGetRecord(piece.StructureId, out var candidate) ||
                    !SoloBuildRules.IsBuildable(candidate.State) ||
                    !BuildCatalog.TryGet(candidate.DefId, out var candidateDef))
                {
                    continue;
                }

                var position = piece.transform.position;
                if (!SoloBuildRules.InReach(candidateDef, ToVec3(position), unitPosition))
                {
                    continue;
                }

                var dx = position.x - unitPosition.X;
                var dz = position.z - unitPosition.Z;
                var distance = (dx * dx) + (dz * dz);
                if (distance >= bestDistance)
                {
                    continue;
                }

                bestDistance = distance;
                record = candidate;
                def = candidateDef;
            }

            _pieces.Clear();
            return record != null && def != null;
        }

        private bool TryGetSoloRecord(out StructureRecord record)
        {
            if (_soloStructureId != 0L && _workHost != null)
            {
                return _workHost.TryGetRecord(_soloStructureId, out record);
            }

            record = null;
            return false;
        }

        private bool TryResolveHosts()
        {
            if (_workManager == null)
            {
                _workManager = WorkManager.Instance;
            }

            if (_workHost == null)
            {
                _workHost = ConstructionWorkHost.Instance;
            }

            // Re-resolve when control moves: the old controller is disabled, the new controlled unit's is enabled.
            if (_input != null && !_input.isActiveAndEnabled)
            {
                _input = null;
                _playerUnit = null;
                _nextReferenceAttemptAt = 0f;
            }

            if (_input == null && Time.unscaledTime >= _nextReferenceAttemptAt)
            {
                _nextReferenceAttemptAt = Time.unscaledTime + ReferenceRetrySeconds;
                var controllers = PlayerInputController.ActiveInstances;
                for (var i = controllers.Count - 1; i >= 0; i--)
                {
                    var candidate = controllers[i];
                    if (candidate == null) continue;
                    var unit = candidate.GetComponent<Unit>();
                    if (unit == null) continue;
                    _input = candidate;
                    _playerUnit = unit;
                    break;
                }
            }

            return _input != null && _workManager != null && _workManager.Board != null && _workHost != null;
        }

        /// <summary>The direct-controlled unit when one exists, otherwise the active player's unit.</summary>
        private Unit ResolveHeldUnit()
        {
            var controlled = DirectControlRegistry.Current;
            return controlled != null ? controlled : _playerUnit;
        }

        private bool TryBind(Unit unit)
        {
            if (unit == null)
            {
                return false;
            }

            if (ReferenceEquals(unit, _boundUnit))
            {
                return _worker.WorkerId != 0L;
            }

            var member = unit.GetComponent<SquadMember>();
            if (member == null || _workManager == null)
            {
                return false;
            }

            if (!_workManager.TryGetWorkerId(member, out var workerId) || workerId == 0L)
            {
                // The player can spawn after the roster rebuild; retry it before declaring no worker.
                if (Time.unscaledTime < _nextRosterRefreshAt)
                {
                    return false;
                }

                _nextRosterRefreshAt = Time.unscaledTime + ReferenceRetrySeconds;
                _workManager.RefreshRosterFromSquad();
                if (!_workManager.TryGetWorkerId(member, out workerId) || workerId == 0L)
                {
                    return false;
                }
            }

            _boundUnit = unit;
            _worker.Bind(unit, workerId);
            return true;
        }

        private void EndSolo(bool repost)
        {
            if (!_soloActive)
            {
                return;
            }

            _soloActive = false;
            _soloStructureId = 0L;
            var view = _soloView;
            _soloView = default;

            if (_workHost != null)
            {
                _workHost.EndSoloBuild(in view, _worker, !repost);
            }
        }

        private void ResetTransientLogs()
        {
            _stoppedLoggedFor = 0L;
            _loggedNoJob = false;
        }

        private void LogNoHandlerOnce()
        {
            if (_loggedNoHandler)
            {
                return;
            }

            _loggedNoHandler = true;
            Debug.LogWarning(
                "[SoloBuild] no registerable ConstructionWorkHost / WorkManager / PlayerInputController; " +
                "the player cannot build a site yet.", this);
        }

        private void LogOnce(ref long loggedFor, long structureId, string reason)
        {
            if (loggedFor == structureId)
            {
                return;
            }

            loggedFor = structureId;
            Debug.LogWarning("[SoloBuild] piece#" + structureId + " stopped: " + reason + ".", this);
        }

        private static Vec3 ToVec3(Vector3 value) => new(value.x, value.y, value.z);

        private bool InteractHeld =>
            _input != null && _input.IsGameplayActionPressed(PlayerInputController.InputActionNameInteract);

        /// <summary>Minimal IJobWorker for the held player; the handler only reads WorkerId on a tick.</summary>
        private sealed class SoloWorker : IJobWorker
        {
            private Unit _unit;

            public long WorkerId { get; private set; }

            public string SaveKey => string.Empty;

            public JobVec2 Position
            {
                get
                {
                    if (_unit == null)
                    {
                        return JobVec2.Zero;
                    }

                    var position = _unit.transform.position;
                    return new JobVec2(position.x, position.z);
                }
            }

            public bool IsPlayerLeader => true;

            public bool EligibleNow => true;

            public bool IsHeldForCombat => false;

            public bool IsAtWorkPoint => true;

            public bool IsSleeping => false;

            public bool IsInBed => false;

            public int LevelOf(string skillKey) => 0;

            public float BodyWorkMultiplier => 1f;

            public bool CanUseColumn(string columnId) => true;

            public void Bind(Unit unit, long workerId)
            {
                _unit = unit;
                WorkerId = workerId;
            }
        }
    }
}
