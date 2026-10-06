using System;
using System.Collections;
using System.Collections.Generic;
using UMA;
using UMA.CharacterSystem;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.UI;
using Zombera.UI.Menus.CharacterCreation;

namespace Zombera.UI.SquadManagement
{
    public sealed class PortraitStudioRenderResult
    {
        public string UnitKey = string.Empty;
        public bool Success;
        public RenderTexture Texture;
        public Sprite CachedSprite;
    }

    /// <summary>
    ///     Manages a hidden 3D studio for rendering character portraits to a RenderTexture.
    ///     Supports per-character sync, caching, and UI/HUD consumption.
    /// </summary>
    public sealed partial class PortraitStudioManager : MonoBehaviour
    {
        private static PortraitStudioManager _instance;

        public static PortraitStudioManager Instance
        {
            get
            {
                if (_instance == null)
                    _instance = FindFirstObjectByType<PortraitStudioManager>();

                return _instance;
            }
        }

        [Header("Studio Setup")]
        [SerializeField] private DynamicCharacterAvatar studioAvatar;
        [SerializeField] private Camera studioCamera;
        [SerializeField] private RenderTexture portraitRT;
        [SerializeField] private Vector3 studioOffset = new Vector3(10000f, -10000f, 10000f);

        [Header("Framing")]
        [SerializeField] private Transform portraitAnchor;
        [SerializeField] [Min(0.2f)] private float headshotDistance = 1.15f;
        [SerializeField] private float headshotVerticalOffset = 0.04f;
        [SerializeField] private float headshotLookOffset = 0.06f;
        [SerializeField] [Range(15f, 70f)] private float headshotFieldOfView = 22f;

        [Header("Generation")]
        [SerializeField] [Min(1f)] private float generationTimeoutSeconds = 4f;
        [SerializeField] private bool logGenerationWarnings = true;

        private readonly Dictionary<string, Sprite> _spriteCacheByUnitKey = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Texture2D> _textureCacheByUnitKey = new(StringComparer.Ordinal);
        private readonly Queue<PortraitRequest> _pendingRequests = new(16);
        private readonly HashSet<string> _queuedUnitKeys = new(StringComparer.Ordinal);

        /// <summary>
        ///     Guards the "studioAvatar is null" report so it is emitted once instead of once per call.
        /// </summary>
        /// <remarks>
        ///     MEASURED, and this was the single largest source of console waste in the game: a missing
        ///     studioAvatar is a wiring fact about the scene, but RefreshPortraitFromUnitRoot is reached from
        ///     PlayerSpawner.Update via SquadControlUiCoordinator, so the old unconditional LogError fired 250
        ///     times in 36 seconds on one play session - 74% of every line the console produced. A message that
        ///     cannot change between two calls must not be logged once per call (AGENTS.md section 3, "log
        ///     once"). It is also a warning rather than an error: nothing has failed, portraits are simply
        ///     unavailable in this scene.
        ///     <para>
        ///     Cleared again as soon as a real studioAvatar is seen, so a scene that is wired up later still
        ///     reports if it breaks.
        ///     </para>
        /// </remarks>
        private bool _missingStudioAvatarReported;

        /// <summary>
        ///     Draws the previewed unit's equipped weapons on the shared mannequin. Created on demand the first
        ///     time a unit is previewed - see <c>RefreshEquipmentPreviewVisuals</c> for why it is not a
        ///     serialized field.
        /// </summary>
        private WeaponPreviewAttachments _previewAttachments;

        private bool _isGenerating;
        private Coroutine _renderRoutine;

        private struct PortraitRequest
        {
            public GameObject UnitRoot;
            public string UnitKey;
        }

        public RenderTexture PortraitTexture => portraitRT;

        public event Action<PortraitStudioRenderResult> PortraitRendered;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            _instance = this;
            transform.position = studioOffset;

            if (transform.parent == null)
                DontDestroyOnLoad(gameObject);

            ValidateStudio();
            SetupStudio();
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
            if (studioAvatar != null) studioAvatar.CharacterUpdated.RemoveListener(OnCharacterGenerated);
            ClearPortraitCache();
        }

        /// <summary>
        ///     Destroys a studio instance that made itself survive scene loads, if there is one.
        /// </summary>
        /// <remarks>
        ///     WHY THIS IS NEEDED. <see cref="Awake" /> moves an unparented instance to
        ///     <c>studioOffset</c> - <c>(10000, -10000, 10000)</c>, deliberately far from the world - and then makes
        ///     it <c>DontDestroyOnLoad</c>. The squad UI creates one at runtime named
        ///     <c>PortraitStudio_RuntimeInstance</c>, and nothing ever removed it, so it outlived the world session
        ///     and stayed in the main menu: a preview avatar and a layer-3 backdrop quad parked 10 km below and to
        ///     the side of everything, which a display camera whose culling mask covers layer 3 will draw. That is
        ///     the reported "player preview very far away" that appears after a world session ends.
        ///     <para>
        ///         Scoped to instances that are IN the <c>DontDestroyOnLoad</c> scene, so an authored studio that
        ///         belongs to a scene is never touched - only the one that would otherwise outlive its session.
        ///     </para>
        /// </remarks>
        public static void DestroyRuntimeInstance()
        {
            var instance = _instance;
            if (instance == null) instance = FindFirstObjectByType<PortraitStudioManager>();
            if (instance == null) return;

            var scene = instance.gameObject.scene;
            if (!scene.IsValid() || !string.Equals(scene.name, "DontDestroyOnLoad", StringComparison.Ordinal))
                return;

            if (Application.isPlaying) Destroy(instance.gameObject);
            else DestroyImmediate(instance.gameObject);

            _instance = null;
        }

        public void ValidateStudio()
        {
            if (studioAvatar == null) Debug.LogWarning("[PortraitStudioManager] studioAvatar is not assigned.", this);
            if (studioCamera == null) Debug.LogWarning("[PortraitStudioManager] studioCamera is not assigned.", this);
            if (portraitRT == null) Debug.LogError("[PortraitStudioManager] portraitRT is missing! Portraits will not render.", this);
            if (portraitAnchor == null) Debug.LogWarning("[PortraitStudioManager] portraitAnchor is not assigned.", this);
        }

        private void SetupStudio()
        {
            if (studioCamera != null)
            {
                studioCamera.targetTexture = portraitRT;
                studioCamera.enabled = false;
                studioCamera.allowHDR = false;
                ConfigureStudioCameraCullingMask();
            }

            if (studioAvatar != null)
            {
                UmaAnimationControllerUtility.EnsureAnimationController(studioAvatar);
                studioAvatar.CharacterUpdated.AddListener(OnCharacterGenerated);
                EnsureStudioAvatarLayers();
            }
        }

        public void SyncWithPlayer(DynamicCharacterAvatar playerAvatar)
        {
            if (playerAvatar == null) return;
            RefreshPortraitFromUnitRoot(playerAvatar.gameObject, ResolveUnitKey(playerAvatar.gameObject));
        }

        public void RefreshPortrait(DynamicCharacterAvatar targetAvatar)
        {
            if (targetAvatar == null) return;
            RefreshPortraitFromUnitRoot(targetAvatar.gameObject, ResolveUnitKey(targetAvatar.gameObject));
        }

        public void RefreshPortraitFromUnit(Unit unit, bool forceRefresh = false)
        {
            if (unit == null) return;
            RefreshPortraitFromUnitRoot(unit.gameObject, ResolveUnitKey(unit.gameObject), forceRefresh);
        }

        public void RefreshPortraitFromUnitRoot(GameObject unitRoot, string unitKey = null, bool forceRefresh = false)
        {
            if (unitRoot == null)
            {
                Debug.LogWarning("[PortraitStudioManager] RefreshPortraitFromUnitRoot called with null unitRoot.");
                return;
            }

            if (studioAvatar == null)
            {
                if (!_missingStudioAvatarReported)
                {
                    _missingStudioAvatarReported = true;
                    Debug.LogWarning(
                        "[PortraitStudioManager] studioAvatar is not assigned, so squad portraits are " +
                        "unavailable in this scene. Reported once; assign the field to enable them.", this);
                }

                return;
            }

            _missingStudioAvatarReported = false;
            var resolvedKey = string.IsNullOrWhiteSpace(unitKey) ? ResolveUnitKey(unitRoot) : unitKey;
            if (string.IsNullOrWhiteSpace(resolvedKey)) return;

            if (!forceRefresh && TryGetCachedPortrait(resolvedKey, out _))
                return;

            RemoveQueuedRequestsForKey(resolvedKey);

            _pendingRequests.Enqueue(new PortraitRequest
            {
                UnitRoot = unitRoot,
                UnitKey = resolvedKey
            });
            _queuedUnitKeys.Add(resolvedKey);

            if (_renderRoutine == null)
                _renderRoutine = StartCoroutine(ProcessPortraitQueueRoutine());
        }

        private void RemoveQueuedRequestsForKey(string unitKey)
        {
            if (string.IsNullOrWhiteSpace(unitKey) || _pendingRequests.Count == 0) return;

            var retained = new Queue<PortraitRequest>(_pendingRequests.Count);
            while (_pendingRequests.Count > 0)
            {
                var request = _pendingRequests.Dequeue();
                if (string.Equals(request.UnitKey, unitKey, StringComparison.Ordinal))
                {
                    _queuedUnitKeys.Remove(request.UnitKey);
                    continue;
                }

                retained.Enqueue(request);
            }

            while (retained.Count > 0)
                _pendingRequests.Enqueue(retained.Dequeue());
        }

        public bool TryGetCachedPortrait(string unitKey, out Sprite sprite)
        {
            sprite = null;
            if (string.IsNullOrWhiteSpace(unitKey)) return false;
            return _spriteCacheByUnitKey.TryGetValue(unitKey, out sprite) && sprite != null;
        }

        public void ClearPortraitCache()
        {
            foreach (var texture in _textureCacheByUnitKey.Values)
            {
                if (texture == null) continue;
                if (Application.isPlaying) Destroy(texture);
                else DestroyImmediate(texture);
            }

            _textureCacheByUnitKey.Clear();
            _spriteCacheByUnitKey.Clear();
        }

        private IEnumerator ProcessPortraitQueueRoutine()
        {
            while (_pendingRequests.Count > 0)
            {
                var request = _pendingRequests.Dequeue();
                _queuedUnitKeys.Remove(request.UnitKey);

                if (request.UnitRoot == null) continue;

                yield return SyncRoutine(request.UnitRoot, request.UnitKey);
            }

            _renderRoutine = null;
        }

    }
}
