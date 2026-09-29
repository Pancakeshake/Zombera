#region

using System;
using UnityEngine;
using UnityEngine.UI;

#endregion

namespace Zombera.UI.Effects
{
    /// <summary>
    ///     Alternates the main menu title between the clean and nightmare artwork on a loop, with a horror-sting
    ///     transition between the two halves.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     STATE MACHINE, IN ONE PLACE. The cycle is Peace → GlitchBurst → Nightmare → ReturnFade → Peace, driven by
    ///     unscaled time so pausing the game (which the pause menu does with <c>Time.timeScale</c>) cannot freeze a
    ///     title screen effect. Nothing here waits on coroutines, so the sequence cannot be left half-applied by a
    ///     disabled object.
    ///     </para>
    ///     <para>
    ///     THE REST STATE IS CACHED, NOT ASSUMED. The base texture, colour, anchored position, rotation, scale and
    ///     UV rect are all captured in Awake. Every effect is expressed as a deviation from that baseline, so the
    ///     artwork returns to exactly the authored layout at the end of each cycle rather than accumulating drift.
    ///     </para>
    ///     <para>
    ///     IT DRIVES THE GRAPHIC'S ENABLED FLAG, NOT ITS GAME OBJECT. MainMenuController hides the title while the
    ///     character creator is open by toggling this very component, so re-enabling is also the signal that the
    ///     menu is back on screen — which is why OnEnable restarts the loop at the peaceful half.
    ///     </para>
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class MainTitleNightmareFlasher : MonoBehaviour
    {
        private const float JitterSeed = 11.37f;
        private const string GhostChildName = "TitleGlitchGhost";

        private enum Phase
        {
            Peace,
            GlitchBurst,
            Nightmare,
            ReturnFade
        }

        [Header("Target")]
        [Tooltip("RawImage that shows the title. Falls back to the Graphic on this GameObject.")]
        [SerializeField] private RawImage titleImage;

        [Header("Artwork")]
        [Tooltip("Shown first, and held longer — the 'peace' half of the loop.")]
        [SerializeField] private Texture peacefulTexture;

        [Tooltip("The horror half of the loop.")]
        [SerializeField] private Texture nightmareTexture;

        [Header("Timing")]
        [Tooltip("Seconds the clean title holds before it breaks.")]
        [SerializeField] [Min(0.1f)] private float peaceHoldSeconds = 4f;

        [Tooltip("Seconds the nightmare title holds before it snaps back.")]
        [SerializeField] [Min(0.1f)] private float nightmareHoldSeconds = 3f;

        [Tooltip("Seconds of violent texture strobing while the title breaks.")]
        [SerializeField] [Min(0.01f)] private float glitchSeconds = 0.42f;

        [Tooltip("Seconds for the dissolve back from the nightmare image to the clean one. Long and calm, to " +
                 "contrast with the burst that started it.")]
        [SerializeField] [Min(0f)] private float returnFadeSeconds = 1.2f;

        [Tooltip("Seconds of quiet added to the very first hold, so the artwork never detonates on the opening frame.")]
        [SerializeField] [Min(0f)] private float firstCycleGraceSeconds = 1f;

        [Header("Nightmare Look")]
        [SerializeField] private Color peacefulTint = Color.white;

        [Tooltip("Applied to the raw artwork. Keep it close to neutral: the artwork itself already carries the horror, " +
                 "and a saturated tint over a full-screen backdrop flattens it into a single flat colour.")]
        [SerializeField] private Color nightmareTint = new(0.86f, 0.80f, 0.80f, 1f);

        [Tooltip("Blown-out colour the first burst ticks flash toward.")]
        [SerializeField] private Color burstFlashTint = new(1f, 0.96f, 0.94f, 1f);

        [Header("Glitch")]
        [Tooltip("Seconds between glitch ticks — texture flips and flash frames.")]
        [SerializeField] [Min(0.008f)] private float glitchTickSeconds = 0.055f;

        [Tooltip("How many leading ticks stay blown out toward the flash colour before settling.")]
        [SerializeField] [Min(0)] private int burstPeakTicks = 3;

        [Tooltip("Horizontal pixel offset of the crimson chromatic ghost during the burst. Small values only — this " +
                 "layer is a full-screen backdrop, so a large offset reads as a doubled image rather than a tear.")]
        [SerializeField] [Min(0f)] private float ghostOffsetPixels = 26f;

        [Tooltip("Backing-layer flicker opacity during the burst. Kept low: this layer covers the whole screen.")]
        [SerializeField] [Range(0f, 1f)] private float stutterBackAlpha = 0.5f;

        [Tooltip("Seconds for one full inhale/exhale of the nightmare hold's slow colour pulse.")]
        [SerializeField] [Min(0.5f)] private float nightmarePulsePeriodSeconds = 1.7f;

        [Tooltip("How far the hold's colour pulse drifts toward the peaceful tint. 0 freezes the tint completely.")]
        [SerializeField] [Range(0f, 1f)] private float nightmarePulseDepth = 0.08f;

        [Tooltip("Movement during the nightmare HOLD. 0 keeps the held image perfectly still and reserves all shake " +
                 "for the moment of the swap, which is the calmer, more deliberate reading.")]
        [SerializeField] [Range(0f, 1f)] private float nightmareJitter;

        [Tooltip("Turn off if the title is ever parented under a LayoutGroup, whose own pass would fight the shake.")]
        [SerializeField] private bool allowTransformJitter = true;

        private RawImage _ghostImage;
        private RectTransform _rect;
        private CanvasGroup _canvasGroup;
        private Texture _restTexture;
        private Color _restColor;
        private Vector2 _restAnchoredPosition;
        private Quaternion _restRotation;
        private Vector3 _restScale;
        private Vector4 _restUvRect;
        private Phase _phase;
        private float _phaseElapsed;
        private int _glitchTick;
        private float _tickTimer;
        private float _nightmareElapsed;
        private bool _firstCyclePending;

        private void Awake()
        {
            ResolveTitleImage();
            CacheRestState();
            EnsureGhostImage();
            EnsureCanvasGroup();
            SetImmediateTexture(_restTexture);
        }

        private void OnEnable()
        {
            ResetToPeace();
        }

        private void OnDisable()
        {
            RestoreRestState();
        }

        private void Update()
        {
            var dt = Time.unscaledDeltaTime;
            _phaseElapsed += dt;

            switch (_phase)
            {
                case Phase.Peace:
                    TickPeace();
                    break;
                case Phase.GlitchBurst:
                    TickGlitchBurst(dt);
                    break;
                case Phase.Nightmare:
                    TickNightmare(dt);
                    break;
                case Phase.ReturnFade:
                    TickReturnFade();
                    break;
                default:
                    EnterPeace();
                    break;
            }
        }

        // ---------------------------------------------------------------- phase bodies

        private void TickPeace()
        {
            // The opening grace is folded into the FIRST peace hold only. It is read here and retired on the same
            // frame, so the length lives in a local - clearing the serialized field before the comparison would
            // collapse the hold to a single frame on the second Update.
            var hold = peaceHoldSeconds;

            if (_firstCyclePending)
            {
                _firstCyclePending = false;
                hold += Mathf.Max(0f, firstCycleGraceSeconds);
            }

            if (_phaseElapsed >= hold) EnterGlitchBurst();
        }

        private void TickGlitchBurst(float dt)
        {
            _tickTimer += dt;

            var finished = _phaseElapsed >= glitchSeconds;

            if (finished || _tickTimer >= glitchTickSeconds)
            {
                _tickTimer = 0f;
                ApplyGlitchTick(finished);
                _glitchTick++;
            }

            if (!finished) return;

            SetImmediateTexture(nightmareTexture);
            _nightmareElapsed = 0f;
            EnterPhase(Phase.Nightmare);
        }

        private void TickNightmare(float dt)
        {
            _nightmareElapsed += dt;

            // THE HOLD IS DELIBERATELY STILL. Motion belongs to the transition, not to the held image: a backdrop
            // that shakes for three straight seconds reads as a permanent fault rather than as a moment of impact,
            // and it fights the menu text drawn on top of it. So this phase changes only the tint, and only by the
            // shallow amount the pulse depth allows.
            var pulse = Mathf.Sin(_nightmareElapsed * Mathf.PI * 2f / nightmarePulsePeriodSeconds) * 0.5f + 0.5f;
            var tint = Color.Lerp(nightmareTint, peacefulTint, pulse * nightmarePulseDepth);

            ApplyLook(tint, nightmareJitter);

            if (_phaseElapsed >= nightmareHoldSeconds) EnterReturnFade();
        }

        /// <summary>
        ///     Dissolves the nightmare image back into the clean one.
        /// </summary>
        /// <remarks>
        ///     A REAL CROSSFADE NEEDS TWO LAYERS. Fading the single image's alpha would blend it with the 3D scene
        ///     behind the canvas, and cross-lerping two opaque images just blows out the midpoint. So the main layer
        ///     switches straight to the clean artwork with the tint already resolved to its peaceful value, while the
        ///     ghost layer carries the nightmare artwork opaquely on top and fades out over this phase. The layer
        ///     underneath is revealed rather than mixed.
        /// </remarks>
        private void TickReturnFade()
        {
            var progress = returnFadeSeconds <= 0f ? 1f : Mathf.Clamp01(_phaseElapsed / returnFadeSeconds);

            ApplyReturnCrossfade(peacefulTint, 1f - progress);

            if (progress >= 1f) EnterPeace();
        }

        // ---------------------------------------------------------------- transition helpers

        private void EnterPeace()
        {
            HideGhostLayer();
            SetImmediateTexture(peacefulTexture);
            ApplyLook(peacefulTint, 0f);
            ApplyUvRect(_restUvRect);
            EnterPhase(Phase.Peace);
        }

        private void EnterGlitchBurst()
        {
            _glitchTick = 0;
            _tickTimer = 0f;
            EnterPhase(Phase.GlitchBurst);
        }

        /// <summary>Stages the crossfade: clean artwork underneath, nightmare artwork opaque on top.</summary>
        private void EnterReturnFade()
        {
            SetImmediateTexture(peacefulTexture);

            if (titleImage != null) titleImage.color = peacefulTint;

            if (_ghostImage != null)
            {
                _ghostImage.texture = nightmareTexture;
                _ghostImage.rectTransform.anchoredPosition = _restAnchoredPosition;
                _ghostImage.color = Color.white;
            }

            // The hold is already at rest, so the transform needs no reset here - but doing it keeps this phase
            // correct even if the burst's last decay frame left a fractional offset behind.
            ApplyTransform(_restAnchoredPosition, 0f, _restScale);

            EnterPhase(Phase.ReturnFade);
        }

        private void EnterPhase(Phase phase)
        {
            _phase = phase;
            _phaseElapsed = 0f;
        }

        /// <summary>Applies one burst tick: texture strobe, flash colour, violent shake and ghost separation.</summary>
        private void ApplyGlitchTick(bool settled)
        {
            if (settled)
            {
                SetImmediateTexture(nightmareTexture);
                ApplyLook(burstFlashTint, 1f);
                return;
            }

            SetImmediateTexture(MainTitleNightmareFx.PickGlitchTexture(_glitchTick, peacefulTexture, nightmareTexture));
            ApplyLook(MainTitleNightmareFx.ComputeBurstTint(burstFlashTint, nightmareTint, _glitchTick, burstPeakTicks), 1f);

            if (_ghostImage == null) return;

            // Alternate the ghost left/right each tick, and dip it to zero every third tick: the occasional clean
            // frame is what makes the separation read as a tear rather than a blur.
            var direction = _glitchTick % 2 == 0 ? 1f : -1f;
            var magnitude = _glitchTick % 3 == 2 ? 0f : ghostOffsetPixels;
            var offset = direction * magnitude * Mathf.Lerp(1f, 0.6f, _glitchTick / Mathf.Max(1f, glitchSeconds / glitchTickSeconds));

            _ghostImage.rectTransform.anchoredPosition = _restAnchoredPosition + new Vector2(offset, 0f);
            _ghostImage.color = MainTitleNightmareFx.ComputeGhostTint(nightmareTint, stutterBackAlpha);
        }

        /// <summary>Writes tint plus transform jitter for the given 0..1 intensity.</summary>
        private void ApplyLook(Color tint, float intensity)
        {
            if (titleImage != null) titleImage.color = tint;

            HideGhostLayer();

            if (!allowTransformJitter) return;

            MainTitleNightmareFx.ComputeJitter(intensity, JitterSeed, _restAnchoredPosition, _restScale,
                out var position, out var rotation, out var scale);

            ApplyTransform(position, rotation, scale);
        }

        private void ApplyTransform(Vector2 position, float rotation, Vector3 scale)
        {
            if (_rect == null) return;

            _rect.anchoredPosition = position;
            _rect.localRotation = _restRotation * Quaternion.Euler(0f, 0f, rotation);
            _rect.localScale = scale;
        }

        private void ApplyUvRect(Vector4 rect)
        {
            if (titleImage != null) titleImage.uvRect = new Rect(rect.x, rect.y, rect.z, rect.w);
        }

        /// <summary>
        ///     Applies the return crossfade: the clean artwork sits on the main layer with its tint already resolved,
        ///     and <paramref name="topAlpha" /> dissolves the nightmare artwork away on the layer above.
        /// </summary>
        private void ApplyReturnCrossfade(Color mainTint, float topAlpha)
        {
            if (titleImage != null) titleImage.color = mainTint;

            if (_ghostImage == null) return;

            _ghostImage.rectTransform.anchoredPosition = _restAnchoredPosition;
            _ghostImage.color = new Color(1f, 1f, 1f, Mathf.Clamp01(topAlpha));
        }

        /// <summary>Clears the overlay layer without ever letting it replace the authored texture underneath.</summary>
        private void HideGhostLayer()
        {
            if (_ghostImage == null) return;

            _ghostImage.rectTransform.anchoredPosition = _restAnchoredPosition;
            _ghostImage.color = new Color(1f, 1f, 1f, 0f);
        }

        // ---------------------------------------------------------------- setup

        private void ResolveTitleImage()
        {
            if (titleImage != null) return;

            titleImage = GetComponent<RawImage>();

            if (titleImage == null)
                Debug.LogWarning("[MainTitleNightmareFlasher] No RawImage on this GameObject — title will not animate.",
                    this);
        }

        private void CacheRestState()
        {
            _rect = transform as RectTransform;

            _restTexture = titleImage != null ? titleImage.texture : null;
            _restColor = titleImage != null ? titleImage.color : Color.white;

            if (titleImage != null)
            {
                var uv = titleImage.uvRect;
                _restUvRect = new Vector4(uv.x, uv.y, uv.width, uv.height);
            }

            if (_rect == null) return;

            _restAnchoredPosition = _rect.anchoredPosition;
            _restRotation = _rect.localRotation;
            _restScale = _rect.localScale;
        }

        /// <summary>
        ///     Creates the crimson chromatic ghost behind the title on first run.
        /// </summary>
        /// <remarks>
        ///     The name is the idempotence contract: Awake looks for the same child by name before creating one, so a
        ///     re-entered menu (or a saved scene) reuses the existing object instead of nesting a second ghost.
        /// </remarks>
        private void EnsureGhostImage()
        {
            if (titleImage == null) return;

            var existing = transform.Find(GhostChildName);

            if (existing != null)
            {
                _ghostImage = existing.GetComponent<RawImage>();
                if (_ghostImage != null) return;
            }

            var ghostObject = new GameObject(GhostChildName, typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));

            var ghostRect = (RectTransform)ghostObject.transform;
            ghostRect.SetParent(transform, false);
            // ON TOP OF THE MAIN LAYER, not behind it. This child is promoted to the crossfade's top layer, where it
            // must be able to cover the clean artwork underneath; a low sibling index would hide the very layer the
            // dissolve depends on.
            ghostRect.SetAsLastSibling();
            ghostRect.anchorMin = Vector2.zero;
            ghostRect.anchorMax = Vector2.one;
            ghostRect.offsetMin = Vector2.zero;
            ghostRect.offsetMax = Vector2.zero;
            ghostRect.pivot = new Vector2(0.5f, 0.5f);

            _ghostImage = ghostObject.GetComponent<RawImage>();
            _ghostImage.texture = nightmareTexture;
            _ghostImage.raycastTarget = false;
            _ghostImage.maskable = false;
            _ghostImage.color = new Color(1f, 1f, 1f, 0f);
        }

        /// <summary>
        ///     Caches the CanvasGroup if the prefab already carries one. NOT added automatically — a CanvasGroup on a
        ///     title would silently start blocking raycasts and inheriting alpha for every child, which is a much
        ///     larger change than this effect is entitled to make.
        /// </summary>
        private void EnsureCanvasGroup()
        {
            _canvasGroup = GetComponent<CanvasGroup>();
        }

        private void ResetToPeace()
        {
            // Awake may not have run yet if this component is enabled later than the object it sits on, and the rest
            // transform would then still be default - which would snap the title to the canvas origin.
            ResolveTitleImage();
            if (_rect == null) CacheRestState();

            SetImmediateTexture(peacefulTexture);
            ApplyLook(peacefulTint, 0f);
            ApplyUvRect(_restUvRect);
            _phase = Phase.Peace;
            _phaseElapsed = 0f;
            _nightmareElapsed = 0f;
            _glitchTick = 0;
            _tickTimer = 0f;
            _firstCyclePending = true;
        }

        private void RestoreRestState()
        {
            SetImmediateTexture(_restTexture);

            if (titleImage != null) titleImage.color = _restColor;

            HideGhostLayer();
            ApplyUvRect(_restUvRect);
            ApplyTransform(_restAnchoredPosition, 0f, _restScale);

            if (_canvasGroup != null) _canvasGroup.alpha = 1f;
        }

        /// <summary>
        ///     Assigns the texture directly rather than through the property, which during a burst would multiply a
        ///     Texture2D against the ghost's own texture and produce a blend instead of a replacement.
        /// </summary>
        private void SetImmediateTexture(Texture texture)
        {
            if (titleImage != null) titleImage.texture = texture;
        }
    }
}
