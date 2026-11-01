// Ground-click authoring for guard posts and patrol routes. Left click drops a point, Enter finishes,
// Esc cancels; a transparent full-screen raycast target keeps the click from also reaching the move
// order (PlayerInputController reads EventSystem "pointer over UI" and skips movement). Markers follow the
// SquadCommandVisualizer primitive pattern and the route gets a LineRenderer. Added idempotently by
// JobsTabController; lives on the HUD canvas so it survives the Jobs panel being closed.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Zombera.Characters.Work;
using Zombera.Core;
using Zombera.Jobs;
using Zombera.Jobs.Presentation;
using Zombera.Systems;
using Zombera.UI.Menus;

namespace Zombera.UI.SquadManagement
{
    [DisallowMultipleComponent]
    public sealed class GroundClickAuthoringMode : MonoBehaviour
    {
        private const float RayDistance = 1000f;
        private const float MarkerRadius = 0.7f;
        private const float MarkerLift = 0.06f;
        private const float LineLift = 0.14f;
        private const float LineWidth = 0.18f;
        private const int OverlaySortingOrder = 30000;

        private readonly PostAuthoringModel _model = new();
        private readonly List<GameObject> _markers = new();
        private readonly List<Vector3> _positions = new();

        private WorkManager _workManager;
        private Action _onCompleted;
        private GameObject _markerRoot;
        private Material _markerMaterial;
        private LineRenderer _line;
        private GameObject _overlayRoot;
        private LayerMask _groundMask;
        private bool _active;
        private bool _limitLogged;
        private bool _returnPending;

        public bool IsAuthoring => _active;

        public PostAuthoringMode Mode => _model.Mode;

        public void Bind(WorkManager workManager, Action onCompleted)
        {
            _workManager = workManager;
            _onCompleted = onCompleted;
        }

        public bool Begin(PostAuthoringMode mode)
        {
            if (_active || mode == PostAuthoringMode.None)
            {
                return false;
            }

            if (_workManager == null || _workManager.Board == null)
            {
                Debug.LogWarning("[Jobs] Authoring needs a live job board.");
                return false;
            }

            EnsureResources();
            if (!_model.Begin(mode))
            {
                return false;
            }

            _active = true;
            _limitLogged = false;
            SetOverlayActive(true);
            if (!HudTabBridge.CloseTab())
            {
                Debug.LogWarning("[Jobs] The Jobs tab could not be closed; the authoring clicks still work.");
            }

            return true;
        }

        public void Cancel()
        {
            if (!_active)
            {
                return;
            }

            _model.Cancel();
            EndAuthoring();
        }

        public void Finish()
        {
            if (!_active)
            {
                return;
            }

            var board = _workManager != null ? _workManager.Board : null;
            if (board == null)
            {
                Cancel();
                return;
            }

            if (_model.Mode == PostAuthoringMode.PlacingGuard)
            {
                FinishGuard(board);
                return;
            }

            FinishPatrol(board);
        }

        private void FinishGuard(JobBoard board)
        {
            if (!_model.TryFinishGuard(NextGuardPostId(), out var post))
            {
                LogLimitOnce();
                return;
            }

            if (board.AddGuardPost(post).IsNone)
            {
                Debug.LogWarning("[Jobs] The guard post could not be posted.");
            }

            EndAuthoring();
        }

        private void FinishPatrol(JobBoard board)
        {
            if (!_model.TryFinishPatrol(NextPatrolRouteId(), out var route))
            {
                LogLimitOnce();
                return;
            }

            if (board.AddPatrolRoute(route).IsNone)
            {
                Debug.LogWarning("[Jobs] The patrol route could not be posted.");
            }

            EndAuthoring();
        }

        private void Update()
        {
            // Deferred one frame: the HUD's own Escape handler runs in the same frame this mode cancels,
            // so reopening the tab immediately would just be closed again (or the pause menu left open).
            if (_returnPending)
            {
                ReturnToJobs();
            }

            if (!_active || Keyboard.current == null)
            {
                return;
            }

            if (Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                Cancel();
                return;
            }

            if (Keyboard.current.enterKey.wasPressedThisFrame ||
                Keyboard.current.numpadEnterKey.wasPressedThisFrame)
            {
                Finish();
                return;
            }

            if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            {
                TryAddPoint();
            }
        }

        private void OnDisable()
        {
            if (_active)
            {
                _model.Cancel();
                EndAuthoring();
            }

            if (_returnPending)
            {
                ReturnToJobs();
            }
        }

        private void OnDestroy()
        {
            ClearVisuals();
            DestroyMaterial();
            if (_overlayRoot != null)
            {
                Destroy(_overlayRoot);
                _overlayRoot = null;
            }

            if (_markerRoot != null)
            {
                Destroy(_markerRoot);
                _markerRoot = null;
            }
        }

        private void TryAddPoint()
        {
            if (!TryGetGroundPoint(out var point))
            {
                return;
            }

            if (!_model.AddPoint(point.x, point.z))
            {
                LogLimitOnce();
                return;
            }

            _positions.Add(point);
            SpawnMarker(point);
            RefreshLine();
        }

        private long NextGuardPostId()
        {
            var posts = _workManager.Board.Posts;
            var next = 1L;
            for (var i = 0; i < posts.PostCount; i++)
            {
                var id = posts.PostAt(i).Id + 1L;
                if (id > next)
                {
                    next = id;
                }
            }

            return next;
        }

        private long NextPatrolRouteId()
        {
            var posts = _workManager.Board.Posts;
            var next = 1L;
            for (var i = 0; i < posts.RouteCount; i++)
            {
                var route = posts.RouteAt(i);
                if (route != null && route.Id + 1L > next)
                {
                    next = route.Id + 1L;
                }
            }

            return next;
        }

        private void EndAuthoring()
        {
            _active = false;
            ClearVisuals();
            SetOverlayActive(false);
            _returnPending = true;
        }

        private void ReturnToJobs()
        {
            if (!_returnPending)
            {
                return;
            }

            _returnPending = false;
            HudTabBridge.OpenJobsTab();
            ClosePauseMenuIfOpen();
            _onCompleted?.Invoke();
        }

        // The HUD's global Escape handler may have opened the pause menu in the cancel frame.
        private static void ClosePauseMenuIfOpen()
        {
            var pauseMenu = FindFirstObjectByType<PauseMenuController>();
            if (pauseMenu != null && pauseMenu.IsVisible)
            {
                pauseMenu.Resume();
            }
        }

        private bool TryGetGroundPoint(out Vector3 point)
        {
            point = default;
            var camera = CameraRegistry.Main;
            if (camera == null || Mouse.current == null)
            {
                return false;
            }

            var ray = camera.ScreenPointToRay(Mouse.current.position.ReadValue());
            if (!Physics.Raycast(ray, out var hit, RayDistance, _groundMask, QueryTriggerInteraction.Ignore))
            {
                return false;
            }

            point = hit.point;
            return true;
        }

        private void EnsureResources()
        {
            _groundMask = MovementGroundLayers.DefaultMovementGroundMask;
            if (_markerRoot == null)
            {
                _markerRoot = new GameObject("JobsAuthoringMarkers");
            }

            if (_markerMaterial == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Unlit");
                if (shader == null)
                {
                    shader = Shader.Find("Sprites/Default");
                }

                _markerMaterial = shader != null ? new Material(shader) : null;
                if (_markerMaterial != null)
                {
                    _markerMaterial.color = new Color(0.98f, 0.78f, 0.24f, 0.95f);
                }
            }

            if (_line == null)
            {
                var lineRoot = new GameObject("JobsAuthoringRoute");
                lineRoot.transform.SetParent(_markerRoot.transform, false);
                _line = lineRoot.AddComponent<LineRenderer>();
                _line.useWorldSpace = true;
                _line.widthMultiplier = LineWidth;
                _line.positionCount = 0;
                _line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _line.receiveShadows = false;
                if (_markerMaterial != null)
                {
                    _line.sharedMaterial = _markerMaterial;
                }
            }

            if (_overlayRoot == null)
            {
                BuildInputBlocker();
            }
        }

        private void SpawnMarker(Vector3 point)
        {
            var marker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            var collider = marker.GetComponent<Collider>();
            if (collider != null)
            {
                Destroy(collider);
            }

            marker.transform.SetParent(_markerRoot.transform, true);
            marker.transform.position = new Vector3(point.x, point.y + MarkerLift, point.z);
            marker.transform.localScale = new Vector3(MarkerRadius, 0.02f, MarkerRadius);

            var renderer = marker.GetComponent<Renderer>();
            if (renderer != null)
            {
                if (_markerMaterial != null)
                {
                    renderer.sharedMaterial = _markerMaterial;
                }

                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }

            _markers.Add(marker);
        }

        private void RefreshLine()
        {
            if (_line == null)
            {
                return;
            }

            _line.positionCount = _positions.Count;
            for (var i = 0; i < _positions.Count; i++)
            {
                var point = _positions[i];
                _line.SetPosition(i, new Vector3(point.x, point.y + LineLift, point.z));
            }

            _line.enabled = _positions.Count >= 2;
        }

        private void ClearVisuals()
        {
            for (var i = 0; i < _markers.Count; i++)
            {
                if (_markers[i] != null)
                {
                    Destroy(_markers[i]);
                }
            }

            _markers.Clear();
            _positions.Clear();
            if (_line != null)
            {
                _line.positionCount = 0;
                _line.enabled = false;
            }
        }

        private void BuildInputBlocker()
        {
            _overlayRoot = new GameObject("JobsAuthoringInputBlocker", typeof(Canvas), typeof(GraphicRaycaster));
            var canvas = _overlayRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = OverlaySortingOrder;

            var blocker = JobsTabUIPrimitives.CreateRect("Blocker", _overlayRoot.transform);
            JobsTabUIPrimitives.Stretch(blocker, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var image = JobsTabUIPrimitives.AddImage(blocker, new Color(0f, 0f, 0f, 0f), null);
            // A raycast target with no sprite is still a hit: this is what makes the move order skip a click.
            image.raycastTarget = true;
            _overlayRoot.SetActive(false);
        }

        private void SetOverlayActive(bool active)
        {
            if (_overlayRoot != null)
            {
                _overlayRoot.SetActive(active);
            }
        }

        private void LogLimitOnce()
        {
            if (_limitLogged)
            {
                return;
            }

            _limitLogged = true;
            var message = _model.Mode == PostAuthoringMode.PlacingGuard
                ? "A guard post takes one point; press Enter to place it."
                : "A patrol takes 2 to 12 waypoints; press Enter to finish it.";
            Debug.Log("[Jobs] " + message);
        }

        private void DestroyMaterial()
        {
            if (_markerMaterial == null)
            {
                return;
            }

            Destroy(_markerMaterial);
            _markerMaterial = null;
        }
    }
}
