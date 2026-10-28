// EnviroWorldEnvironmentBackend.NightFloor.cs
// Night-only ambient floor for the runtime fog settings. The gradient and its key buffers are
// cached: a steady night writes nothing, and a colour change reuses the same arrays.

using System;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Enviro
{
    public sealed partial class EnviroWorldEnvironmentBackend
    {
        private bool _nightFloorApplied;
        private Gradient _dayAmbientGradient;
        private Gradient _nightGradient;
        private GradientColorKey[] _nightColorKeys;
        private GradientAlphaKey[] _nightAlphaKeys;
        private Color _nightGradientColor;
        private bool _nightGradientInitialised;
        private Func<object, bool> _isNightGetter;

        /// <summary>
        /// The near-black night fog comes from <c>EnviroFogModule.UpdateFogShader</c>:
        /// <c>ambientColorGradient.Evaluate(solarTime) * fogColorMod * solarTime</c> (line ~377).
        /// solarTime reaches 0 at midnight, so no gradient value can floor that product. With
        /// <c>fogColorBlend = 1</c> the shader lerps fully to the (moonlit) sky colour, which is the
        /// real fix; the runtime gradient is additionally raised to the authored floor while
        /// <c>isNight</c> so any blend below 1 cannot go darker than it.
        /// </summary>
        private void ApplyNightFloor(object fog, WeatherFogTuning tuning, Component manager)
        {
            using var scope = ApplyNightFloorMarker.Auto();

            var settings = _fogSettings ?? GetMemberValue(fog, "Settings");
            if (settings == null || IsPersistentObject(settings))
                return;

            if (!ReadIsNight(manager))
            {
                if (!_nightFloorApplied)
                    return;
                if (_dayAmbientGradient != null)
                    TrySetMember(settings, "ambientColorGradient", _dayAmbientGradient);
                _dayAmbientGradient = null;
                _nightFloorApplied = false;
                return;
            }

            if (_nightFloorApplied)
                return;

            _dayAmbientGradient = GetMemberValue(settings, "ambientColorGradient") as Gradient;
            TrySetMember(settings, "ambientColorGradient", ResolveNightGradient(tuning));
            // With ColorBlend 1 the shader uses the sky colour and this multiplied tint is ignored;
            // forcing 1 here keeps a weather preset whose authored blend is lower from going black.
            TrySetMember(settings, "fogColorBlend", 1f);
            _nightFloorApplied = true;
        }

        private bool ReadIsNight(Component manager)
        {
            _isNightGetter ??= EnviroMemberCache.BoolGetter(manager?.GetType(), "isNight");
            if (_isNightGetter == null)
                return GetMemberValue(manager, "isNight") is bool night && night;
            try { return _isNightGetter(manager); }
            catch { return false; }
        }

        private Gradient ResolveNightGradient(WeatherFogTuning tuning)
        {
            var colour = new Color(
                tuning.NightColorR, tuning.NightColorG, tuning.NightColorB, tuning.NightColorA);
            if (_nightGradient == null)
            {
                _nightGradient = new Gradient();
                _nightColorKeys = new GradientColorKey[2];
                _nightAlphaKeys = new GradientAlphaKey[2];
            }

            if (!_nightGradientInitialised || _nightGradientColor != colour)
            {
                _nightColorKeys[0] = new GradientColorKey(colour, 0f);
                _nightColorKeys[1] = new GradientColorKey(colour, 1f);
                _nightAlphaKeys[0] = new GradientAlphaKey(colour.a, 0f);
                _nightAlphaKeys[1] = new GradientAlphaKey(colour.a, 1f);
                _nightGradient.SetKeys(_nightColorKeys, _nightAlphaKeys);
                _nightGradientColor = colour;
                _nightGradientInitialised = true;
            }

            return _nightGradient;
        }
    }
}
