// L4 thin Unity shell (PLAN §3.1/§8.7). Owns the pure LandscapeOrderController, reads input the way the
// neighbouring squad-order code does (input action when one exists, Keyboard.current otherwise), and drives
// one code-created decal mesh + one job pip. Created from code by LandscapingRuntimeBootstrap; never a scene
// object, never a per-frame scene search. State is gated by WorldSessionGate (AGENTS.md §3).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Zombera.Characters.Work;
using Zombera.Core;
using Zombera.Core.Environment;
using Zombera.Landscaping;
using Zombera.Systems;

namespace Zombera.World.Landscaping
{
    [DisallowMultipleComponent]
    public sealed partial class LandscapeOrderShell : MonoBehaviour
    {
        private const float DefaultCircleRadius = 8f;
        private const float DefaultFalloffMeters = 2f;
        private const float RotateStepDegrees = 15f;
        private const float ResizeStepMeters = 2f;

        private LandscapingRuntime _runtime;
        private LandscapeHandlerContext _context;
        private LandscapeOrderController _orders;
        private LandscapeJobPoster _poster;
        private LandscapeDecalPresenter _decal;
        private LandscapeJobPip _pip;
        private SquadManager _squad;
        private readonly List<long> _workerIds = new(8);
        private readonly RaycastHit[] _hits = new RaycastHit[16];
        private Camera _camera;
        private bool _active;
        private bool _bound;
        private long _nextBrushOpId = 1L;
        private static bool _missingHostLogged;
        private static bool _emptySelectionLogged;

        private void Awake()
        {
            _runtime = GetComponent<LandscapingRuntime>();
            _camera = Camera.main;
        }

        private void OnDestroy()
        {
            UnsubscribeSquad();
            _decal?.Dispose();
            _pip?.Dispose();
        }

        private void Update()
        {
            if (!WorldSessionGate.IsAllowed || _runtime == null)
            {
                if (!_missingHostLogged && _runtime == null)
                {
                    _missingHostLogged = true;
                    Debug.LogWarning("[Landscaping] Order shell has no LandscapingRuntime on its host; input is idle.");
                }

                StopOrder();
                return;
            }

            EnsureSquad();
            if (!_active)
            {
                if (Pressed(Key.L))
                {
                    BeginOrder();
                }

                return;
            }

            HandleEditKeys();
            if (PlacePressed())
            {
                PlaceAtPointer();
            }

            if (ConfirmPressed())
            {
                ConfirmOrder();
            }

            if (Pressed(Key.Escape))
            {
                CancelOrder();
            }
        }

        /// <summary>Op picker (F1-F4) + brush place/size/rotate/shape. Returns true when the brush changed.</summary>
        private void HandleEditKeys()
        {
            if (_orders == null)
            {
                return;
            }

            bool changed = ChangeOpIfPressed();
            changed |= RotateIfPressed(Key.LeftBracket, -RotateStepDegrees);
            changed |= RotateIfPressed(Key.RightBracket, RotateStepDegrees);
            changed |= ResizeIfPressed(Key.Comma, -ResizeStepMeters);
            changed |= ResizeIfPressed(Key.Period, ResizeStepMeters);
            if (Pressed(Key.T) && _orders.Brush != null)
            {
                BrushKind next = _orders.Brush.Kind == BrushKind.Circle ? BrushKind.Rect : BrushKind.Circle;
                changed |= _orders.SetBrushKind(next);
            }

            if (changed)
            {
                RefreshDecal();
            }
        }

        private bool ChangeOpIfPressed()
        {
            if (Pressed(Key.F1))
            {
                return _orders.ChangeOp(LandscapeOp.Raise, OpParams.Raise(0.5f));
            }

            if (Pressed(Key.F2))
            {
                return _orders.ChangeOp(LandscapeOp.Flatten, OpParams.FlattenAuto());
            }

            if (Pressed(Key.F3))
            {
                return _orders.ChangeOp(LandscapeOp.Lower, OpParams.Lower(0.5f));
            }

            if (Pressed(Key.F4))
            {
                return _orders.ChangeOp(LandscapeOp.Smooth, OpParams.Smooth(1f));
            }

            return false;
        }

        private bool RotateIfPressed(Key key, float degrees)
        {
            BrushShape brush = _orders.Brush;
            if (!Pressed(key) || brush == null || brush.Kind != BrushKind.Rect)
            {
                return false;
            }

            return _orders.RotateBrush(Mathf.Repeat(brush.YawDegrees + degrees, 360f));
        }

        private bool ResizeIfPressed(Key key, float metres)
        {
            BrushShape brush = _orders.Brush;
            if (!Pressed(key) || brush == null)
            {
                return false;
            }

            if (brush.Kind == BrushKind.Circle)
            {
                float diameter = Mathf.Max(2f, brush.Radius * 2f + metres * 2f);
                return _orders.ResizeBrush(diameter, diameter);
            }

            return _orders.ResizeBrush(Mathf.Max(2f, brush.Width + metres),
                                       Mathf.Max(2f, brush.Height + metres));
        }

        private void BeginOrder()
        {
            SquadManager squad = SquadManager.Instance;
            if (squad == null || !squad.HasSelection)
            {
                if (!_emptySelectionLogged)
                {
                    _emptySelectionLogged = true;
                    Debug.Log("[Landscaping] Select squad members before starting a landscaping order.");
                }

                return;
            }

            EnsureBound();
            CollectSelectedWorkers(squad);
            _orders.Cancel();
            _orders.SetSelectedWorkers(_workerIds);
            if (!_orders.SelectOp(LandscapeOp.Lower, OpParams.Lower(0.5f), _nextBrushOpId++))
            {
                return;
            }

            _active = true;
            _emptySelectionLogged = false;
            RefreshDecal();
            Debug.Log("[Landscaping] Order mode: F1 raise / F2 flatten / F3 dig / F4 smooth, click ground to " +
                      "place, [ ] rotate, , . resize, T circle/rect, Enter confirm, Esc cancel.");
        }

        private void PlaceAtPointer()
        {
            if (!TryGetGroundPoint(out Vector3 point))
            {
                return;
            }

            if (_orders.State == LandscapeOrderState.OpChosen)
            {
                if (!_orders.Place(DefaultBrush(point)))
                {
                    return;
                }
            }
            else if (_orders.State == LandscapeOrderState.Placing)
            {
                if (!_orders.MoveBrush(point.x, point.z))
                {
                    return;
                }
            }
            else
            {
                return;
            }

            RefreshDecal();
        }

        private void ConfirmOrder()
        {
            if (_orders.State == LandscapeOrderState.Placing)
            {
                if (!_orders.RequestConfirm())
                {
                    Debug.LogWarning("[Landscaping] Order refused: " + _orders.RefusalText);
                    RefreshDecal();
                    return;
                }

                LogEstimate();
                RefreshDecal();
                return;
            }

            if (_orders.State != LandscapeOrderState.Confirm)
            {
                return;
            }

            if (!_orders.Confirm())
            {
                if (_orders.Refusal != LandscapeRefusal.None)
                {
                    Debug.LogWarning("[Landscaping] Order refused: " + _orders.RefusalText);
                    RefreshDecal();
                    return;
                }

                Debug.LogWarning("[Landscaping] " + _orders.PostMessage);
                return;
            }

            ShowPip();
            _active = false;
            _decal?.Hide();
            LandscapeJob job = _orders.PostedJob;
            Debug.Log("[Landscaping] Posted board job " + _orders.PostedJobId + " (" +
                      (job != null ? job.WorkAmountGameMinutes.ToString("F0") : "?") +
                      " game-min, max " + (job != null ? job.Plan.MaxWorkers : 0) + " workers).");
        }

        private void CancelOrder()
        {
            _orders?.Cancel();
            _active = false;
            _decal?.Hide();
        }

        private void StopOrder()
        {
            if (_orders != null)
            {
                _orders.Cancel();
            }

            _active = false;
            _decal?.Hide();
        }

        private void ShowPip()
        {
            LandscapeJob job = _orders.PostedJob;
            if (job == null)
            {
                return;
            }

            EnsureBound();
            _pip ??= new LandscapeJobPip(transform);
            Vector3 pip = _decal != null && _decal.IsVisible ? _decal.Pip : new Vector3(
                job.Brush.CentreX, 0f, job.Brush.CentreZ);
            _pip.Show(pip.x, pip.y, pip.z, job.Brush.YawDegrees, job.Op);
        }

        private void LogEstimate()
        {
            if (!_orders.TryGetEstimate(out JobTimeEstimate estimate))
            {
                return;
            }

            Debug.Log("[Landscaping] Estimate: " + estimate.WorkGameMinutes.ToString("F0") +
                      " game-min work, " + estimate.RealMinutes.ToString("F1") + " real-min wall.");
        }

        private void RefreshDecal()
        {
            if (_decal == null || _orders == null || _orders.Brush == null ||
                (_orders.State != LandscapeOrderState.Placing &&
                 _orders.State != LandscapeOrderState.Confirm))
            {
                _decal?.Hide();
                return;
            }

            _decal.Show(_orders.Brush, _orders.Op);
        }

        private void EnsureBound()
        {
            if (_bound)
            {
                return;
            }

            // Protection is one live source, not a snapshot: a registry that arrives late or replaces an
            // earlier one reaches the controller and the decal tint without a rebind.
            _context = _runtime.CreateHandlerContext();
            _poster = new LandscapeJobPoster(_runtime);
            _orders = new LandscapeOrderController(_context, _poster, () => GameEnvironment.Rain01);
            _decal = new LandscapeDecalPresenter(transform, _context.Surfaces, _context.Protection);
            _bound = true;
        }

        private void EnsureSquad()
        {
            SquadManager squad = SquadManager.Instance;
            if (ReferenceEquals(squad, _squad))
            {
                return;
            }

            UnsubscribeSquad();
            _squad = squad;
            if (_squad != null)
            {
                _squad.SelectionChanged += OnSelectionChanged;
                OnSelectionChanged(_squad.SelectedMembers);
            }
        }

        private void UnsubscribeSquad()
        {
            if (_squad != null)
            {
                _squad.SelectionChanged -= OnSelectionChanged;
                _squad = null;
            }
        }

        private void OnSelectionChanged(IReadOnlyList<SquadMember> members)
        {
            _workerIds.Clear();
            if (members != null)
            {
                WorkManager manager = WorkManager.Instance;
                for (int i = 0; i < members.Count; i++)
                {
                    if (members[i] != null && manager != null &&
                        manager.TryGetWorkerId(members[i], out long workerId))
                    {
                        _workerIds.Add(workerId);
                    }
                }
            }

            _orders?.SetSelectedWorkers(_workerIds);
        }

        private void CollectSelectedWorkers(SquadManager squad)
        {
            OnSelectionChanged(squad.SelectedMembers);
        }
    }
}
