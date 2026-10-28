using System.Reflection;
using UnityEngine;
using Zombera.Core.Environment;

namespace Zombera.World.Enviro
{
    /// <summary>
    /// Ambient-only fill for cut-away house interiors. The fog owner scales
    /// <c>EnviroLighting.Settings.ambientIntensityCurve</c> (the curve Enviro multiplies into
    /// <c>RenderSettings.ambientIntensity</c> every frame) from cached base keys, so it never
    /// compounds and restores the original curve reference exactly when the fill reaches zero.
    /// Lever choice: <c>EnviroLightingModule.UpdateAmbientLighting</c> reads the curve and writes
    /// <c>RenderSettings.ambientIntensity</c> at EnviroLightingModule.cs:419/421. The scalar
    /// <c>ambientIntensityModifier</c> is the weather blend's output (EnviroWeatherModule.cs:183),
    /// so the curve is the only ambient multiplier no other runtime code writes.
    /// </summary>
    public sealed partial class EnviroWorldEnvironmentBackend
    {
        private const float DefaultInteriorFillK = 0.6f;
        private const float DefaultInteriorFillEaseSeconds = 0.5f;

        private float _interiorFill01;
        private bool _interiorInside;
        private bool _interiorLeverBound;
        private object _interiorSettings;
        private FieldInfo _interiorCurveField;
        private AnimationCurve _interiorOriginalCurve;
        private AnimationCurve _interiorWorkingCurve;
        private Keyframe[] _interiorBaseKeys;
        private Keyframe[] _interiorWorkingKeys;
        private bool _loggedInteriorLeverMissing;
        private bool _loggedPersistentInteriorLever;
        private float _nextInteriorLeverResolveTime;
        private float _lastInteriorScale = -1f;

        private void EnableInteriorFill()
        {
            GameEnvironment.InteriorFocusChanged -= OnInteriorFocusChanged;
            GameEnvironment.InteriorFocusChanged += OnInteriorFocusChanged;
            // Late subscriber: if we enable already inside a house, start filled instead of
            // fading up from black.
            _interiorInside = GameEnvironment.InteriorFocusInside;
            _interiorFill01 = _interiorInside ? 1f : 0f;
        }

        private void DisableInteriorFill()
        {
            GameEnvironment.InteriorFocusChanged -= OnInteriorFocusChanged;
            RestoreInteriorLever();
            _interiorInside = false;
            _interiorFill01 = 0f;
        }

        private void OnDisable()
        {
            DisableInteriorFill();
        }

        private void OnInteriorFocusChanged(bool inside, int houseId)
        {
            _interiorInside = inside;
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying)
                return;
            // The fog owner is the single runtime writer; the duplicate backend stays passive.
            if (!ReferenceEquals(_fogOwner, this))
                return;

            // At rest (fully outside with the lever already restored) this tick is one compare.
            // InteriorFillMath.Ease is a fixed point at 0/outside (pinned by InteriorFillTests),
            // so nothing is written while the fill is 0 and not changing.
            if (!_interiorInside && _interiorFill01 <= 0f)
            {
                if (_interiorLeverBound)
                    RestoreInteriorLever();
                return;
            }

            var easeSeconds = _profile != null
                ? _profile.InteriorFillEaseSeconds
                : DefaultInteriorFillEaseSeconds;
            var next = InteriorFillMath.Ease(
                _interiorFill01, _interiorInside, Time.unscaledDeltaTime, easeSeconds);
            var changed = next != _interiorFill01;
            _interiorFill01 = next;

            if (!changed && (_interiorLeverBound || next <= 0f))
                return;
            if (next <= 0f)
            {
                RestoreInteriorLever();
                return;
            }

            var k = _profile != null ? _profile.InteriorFillAmbientK : DefaultInteriorFillK;
            ApplyInteriorScale(InteriorFillMath.AmbientScale(next, k));
        }

        private void ApplyInteriorScale(float scale)
        {
            if (scale <= 1f)
            {
                RestoreInteriorLever();
                return;
            }

            // A steady fill changes by well under 0.5% per frame; writing the curve's key array
            // every frame buys nothing and makes Unity rebuild its native curve each tick.
            if (_interiorLeverBound && _lastInteriorScale > 0f)
            {
                var relative = Mathf.Abs(scale - _lastInteriorScale) / _lastInteriorScale;
                if (relative <= 0.005f)
                    return;
            }

            using var scope = InteriorFillApplyMarker.Auto();

            try
            {
                if (!TryEnsureInteriorLever())
                    return;

                ScaleInteriorKeys(scale);
                _interiorWorkingCurve.keys = _interiorWorkingKeys;
                _interiorCurveField.SetValue(_interiorSettings, _interiorWorkingCurve);
                _interiorLeverBound = true;
                _lastInteriorScale = scale;
            }
            catch
            {
                LogInteriorLeverMissingOnce();
                _interiorLeverBound = false;
                _lastInteriorScale = -1f;
                _nextInteriorLeverResolveTime = Time.unscaledTime + 0.25f;
            }
        }

        private void ScaleInteriorKeys(float scale)
        {
            for (var i = 0; i < _interiorBaseKeys.Length; i++)
            {
                var key = _interiorBaseKeys[i];
                key.value *= scale;
                key.inTangent *= scale;
                key.outTangent *= scale;
                _interiorWorkingKeys[i] = key;
            }
        }

        private bool TryEnsureInteriorLever()
        {
            if (_interiorLeverBound)
                return true;

            // The manager itself is cached by the backend; a failed resolve is retried at 4 Hz
            // rather than every LateUpdate, so a missing Enviro never becomes a per-frame scan.
            var now = Time.unscaledTime;
            if (now < _nextInteriorLeverResolveTime)
                return false;

            if (!TryResolveInteriorSettings(out var settings, out var field))
            {
                _nextInteriorLeverResolveTime = now + 0.25f;
                return false;
            }

            var current = field.GetValue(settings) as AnimationCurve;
            if (current == null)
            {
                LogInteriorLeverMissingOnce();
                _nextInteriorLeverResolveTime = now + 0.25f;
                return false;
            }

            if (ReferenceEquals(current, _interiorWorkingCurve) && _interiorOriginalCurve != null)
            {
                _interiorLeverBound = true;
                return true;
            }

            BindInteriorLever(settings, field, current);
            return true;
        }

        private void BindInteriorLever(object settings, FieldInfo field, AnimationCurve current)
        {
            _interiorSettings = settings;
            _interiorCurveField = field;
            _interiorOriginalCurve = current;
            _interiorBaseKeys = current.keys;
            _interiorWorkingKeys = (Keyframe[])_interiorBaseKeys.Clone();
            _interiorWorkingCurve = new AnimationCurve(_interiorBaseKeys);
            _lastInteriorScale = -1f;
            field.SetValue(settings, _interiorWorkingCurve);
        }

        private bool TryResolveInteriorSettings(out object settings, out FieldInfo field)
        {
            settings = null;
            field = null;
            if (!TryGetEnviroManager(out var manager) || manager == null)
                return false;

            var lighting = GetMemberValue(manager, "Lighting");
            if (lighting == null)
                return false;

            var candidate = GetMemberValue(lighting, "Settings");
            if (candidate == null)
                return false;
            if (IsPersistentObject(lighting) || IsPersistentObject(candidate))
            {
                LogPersistentInteriorLeverOnce();
                return false;
            }

            // Cached on the instance field once; the render path only calls SetValue afterwards.
            var curveField = EnviroMemberCache.FindField(candidate.GetType(), "ambientIntensityCurve");
            if (curveField == null)
                return false;

            settings = candidate;
            field = curveField;
            return true;
        }

        private void RestoreInteriorLever()
        {
            if (_interiorOriginalCurve != null && _interiorSettings != null && _interiorCurveField != null)
            {
                try
                {
                    if (ReferenceEquals(_interiorCurveField.GetValue(_interiorSettings), _interiorWorkingCurve))
                        _interiorCurveField.SetValue(_interiorSettings, _interiorOriginalCurve);
                }
                catch
                {
                    // The module was destroyed underneath us; nothing left to restore.
                }
            }

            _interiorLeverBound = false;
            _lastInteriorScale = -1f;
        }

        private void LogInteriorLeverMissingOnce()
        {
            if (_loggedInteriorLeverMissing)
                return;
            _loggedInteriorLeverMissing = true;
            Debug.LogWarning(
                "[EnviroWorldEnvironmentBackend] Enviro Lighting ambientIntensityCurve is missing; " +
                "house interiors stay unfilled.",
                this);
        }

        private void LogPersistentInteriorLeverOnce()
        {
            if (_loggedPersistentInteriorLever)
                return;
            _loggedPersistentInteriorLever = true;
            Debug.LogWarning(
                "[EnviroWorldEnvironmentBackend] Enviro Lighting is a shared configuration asset; " +
                "interior ambient fill is skipped.",
                this);
        }
    }
}
