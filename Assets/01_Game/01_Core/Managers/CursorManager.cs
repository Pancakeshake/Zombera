#region

using UnityEngine;

#endregion

namespace Zombera.Systems
{
    /// <summary>
    ///     Applies cursor icons from a <see cref="CursorProfile"/> through <see cref="CursorService"/>.
    /// </summary>
    public sealed class CursorManager : MonoBehaviour
    {
        private const string DefaultProfileResourcePath = "DefaultCursorProfile";
        private const string SizeProfileResourcePathFormat = "CursorSizes/{0}/CursorProfile{0}";

        /// <summary>
        ///     Texture sizes shipped under Resources/CursorSizes. Windows rescales a cursor texture to
        ///     whatever size the accessibility slider asks for, so texture size cannot be derived from
        ///     DPI alone -- these exist so the right one can be found by eye with the - / = keys.
        /// </summary>
        private static readonly int[] SizeSeriesPixels = { 16, 24, 32, 43, 48, 64, 96 };

        /// <summary>
        ///     Where - / = starts from when the active profile is NOT one of the size series (the
        ///     default profile is not). Without this the cycle would jump to the smallest size and
        ///     the first keypress would be a surprise. 3 is the 43px entry.
        /// </summary>
        private const int DefaultSizeSeriesIndex = 3;

        private static CursorManager _runtimeInstance;

        public static CursorManager RuntimeInstance => _runtimeInstance;

        [SerializeField] private CursorProfile cursorProfile;

        private readonly CursorHotspotResolver _hotspotResolver = new();
        private readonly CursorIconCatalog _iconCatalog = new();
        private readonly CursorIconResolver _iconResolver = new();
        private readonly CursorRuntimeCalibrationInput _calibrationInput = new();

        private CursorProfile[] _sizeProfiles;
        private int _sizeProfileIndex = -1;
        private float _nextSwapReportAt;

        private CursorIconIntent _activeIconIntent = CursorIconIntent.Default;
        private Vector2 _cachedDefaultOffset;
        private Vector2 _cachedAttackOffset;

        public CursorProfile Profile => cursorProfile;
        public CursorIconIntent ActiveIconIntent => _activeIconIntent;

        private void Awake()
        {
            if (cursorProfile == null)
                cursorProfile = Resources.Load<CursorProfile>(DefaultProfileResourcePath);

            if (cursorProfile == null || !cursorProfile.HasAnyIcon())
            {
                enabled = false;
                return;
            }

            _runtimeInstance = this;

            CursorService.BindProfile(cursorProfile);

            RebuildFromProfile();
            CacheProfileOffsets();
            CursorService.EnsureDefaultState();
            ApplyCursor(CursorIconIntent.Default);
        }

        private void OnDestroy()
        {
            CursorService.UnbindProfile(cursorProfile);
            if (_runtimeInstance == this) _runtimeInstance = null;
        }

        private void Update()
        {
            if (TryCycleCursorSize()) return;

            if (_calibrationInput.Tick(cursorProfile, out _) || ProfileOffsetsChanged())
            {
                CacheProfileOffsets();
                ApplyCursor(_activeIconIntent);
            }
        }

        /// <summary>
        ///     Diagnostic for "the cursor size keys do nothing". Prints what was actually handed to
        ///     the OS and when, so the failure can be localised: no log at all means the key never
        ///     arrived (or CursorManager is not running); a log whose size changed but whose on-screen
        ///     sprite did not means the OS is rescaling and texture size is not the lever.
        ///     Off by default -- it is noisy, and it is only wanted while chasing this.
        /// </summary>
        [SerializeField] private bool logCursorSwapDiagnostics;

        private void ReportSwapTiming()
        {
            if (!logCursorSwapDiagnostics) return;
            if (Time.unscaledTime < _nextSwapReportAt) return;
            _nextSwapReportAt = Time.unscaledTime + 5f;

            var profileName = cursorProfile != null ? cursorProfile.name : "(none)";
            var tex = _iconResolver.Resolve(_activeIconIntent).Texture;
            var texDesc = tex != null ? tex.name + " " + tex.width + "x" + tex.height : "(none)";
            var applied = CursorService.AppliedHotspot;

            Debug.Log("[CursorSwap] t=" + Time.unscaledTime.ToString("0.0")
                + " profile=" + profileName
                + " texture=" + texDesc
                + " hotspot=" + applied
                + " intent=" + _activeIconIntent
                + " visible=" + Cursor.visible);
        }

        /// <summary>
        ///     Steps through the shipped cursor texture sizes. Returns true when the size changed,
        ///     meaning the cursor was already re-applied.
        /// </summary>
        private bool TryCycleCursorSize()
        {
            var step = _calibrationInput.ConsumeSizeStep();
            if (step == 0) return false;

            EnsureSizeProfilesLoaded();
            if (_sizeProfiles == null || _sizeProfiles.Length == 0) return false;

            if (_sizeProfileIndex < 0) _sizeProfileIndex = IndexOfCurrentProfile();
            _sizeProfileIndex = Mathf.Clamp(_sizeProfileIndex + step, 0, _sizeProfiles.Length - 1);

            var next = _sizeProfiles[_sizeProfileIndex];
            if (next == null || next == cursorProfile) return false;

            SetProfile(next);
            Debug.Log("[CursorSize] " + SizeSeriesPixels[_sizeProfileIndex] + "px"
                + " (index " + _sizeProfileIndex + "/" + (_sizeProfiles.Length - 1) + ")");
            return true;
        }

        private void EnsureSizeProfilesLoaded()
        {
            if (_sizeProfiles != null) return;

            var loaded = new System.Collections.Generic.List<CursorProfile>(SizeSeriesPixels.Length);
            for (var i = 0; i < SizeSeriesPixels.Length; i++)
            {
                var path = string.Format(SizeProfileResourcePathFormat, SizeSeriesPixels[i]);
                var profile = Resources.Load<CursorProfile>(path);
                if (profile == null || !profile.HasAnyIcon()) continue;

                loaded.Add(profile);
            }

            _sizeProfiles = loaded.ToArray();
            _sizeProfileIndex = IndexOfCurrentProfile();

            Debug.Log("[CursorSize] " + _sizeProfiles.Length + " size profile(s) available;"
                + " press - / = to cycle. Current index " + _sizeProfileIndex + ".");
        }

        private int IndexOfCurrentProfile()
        {
            if (_sizeProfiles == null) return -1;
            if (cursorProfile == null) return DefaultSizeSeriesIndex;

            for (var i = 0; i < _sizeProfiles.Length; i++)
            {
                if (_sizeProfiles[i] == cursorProfile) return i;
            }

            return DefaultSizeSeriesIndex;
        }

        private void OnEnable()
        {
            CursorService.EnsureDefaultState();
        }

        public void SetAttackHover(bool overZombie)
        {
            ApplyCursor(overZombie ? CursorIconIntent.Attack : CursorIconIntent.Default);
        }

        public void ForceDefaultCursor()
        {
            ApplyCursor(CursorIconIntent.Default);
        }

        public void SetIconIntent(CursorIconIntent intent)
        {
            ApplyCursor(intent);
        }

        public void SetProfile(CursorProfile newProfile)
        {
            CursorService.UnbindProfile(cursorProfile);
            cursorProfile = newProfile;
            if (cursorProfile == null || !cursorProfile.HasAnyIcon()) return;

            CursorService.BindProfile(cursorProfile);
            RebuildFromProfile();
            CacheProfileOffsets();
            ApplyCursor(_activeIconIntent);
        }

        private void RebuildFromProfile()
        {
            cursorProfile.PopulateCatalog(_iconCatalog);
            _iconResolver.Configure(_iconCatalog, _hotspotResolver, cursorProfile.AutoDetectAlphaThreshold);
            cursorProfile.ConfigureCalibrationInput(_calibrationInput);
        }

        private void ApplyCursor(CursorIconIntent intent)
        {
            _activeIconIntent = intent;
            CursorService.SetActiveIconIntent(intent);

            var resolved = _iconResolver.Resolve(intent);
            var hotspotOffset = cursorProfile.GetHotspotOffset(intent);
            var hotspot = CursorHotspotResolver.ClampHotspot(
                resolved.Texture,
                resolved.Hotspot + hotspotOffset);

            CursorService.RegisterAppliedHotspot(hotspot);
            CursorService.ApplyCursorIcon(resolved.Texture, hotspot, CursorMode.Auto);
        }

        private void CacheProfileOffsets()
        {
            _cachedDefaultOffset = cursorProfile.GetHotspotOffset(CursorIconIntent.Default);
            _cachedAttackOffset = cursorProfile.GetHotspotOffset(CursorIconIntent.Attack);
        }

        private bool ProfileOffsetsChanged()
        {
            var defaultOffset = cursorProfile.GetHotspotOffset(CursorIconIntent.Default);
            if ((defaultOffset - _cachedDefaultOffset).sqrMagnitude > 0.001f) return true;

            var attackOffset = cursorProfile.GetHotspotOffset(CursorIconIntent.Attack);
            return (attackOffset - _cachedAttackOffset).sqrMagnitude > 0.001f;
        }
    }
}
