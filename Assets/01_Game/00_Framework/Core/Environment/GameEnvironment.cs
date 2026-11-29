// GameEnvironment.cs
// The single read-only environment surface for Zombera.Core consumers.
// The game clock (owner) writes it; renderers and gameplay only read it.
// Deliberately Unity-free so the values can be exercised without an Editor.

using System;

namespace Zombera.Core.Environment
{
    public static class GameEnvironment
    {
        private const string DefaultWeatherId = "Clear";

        /// <summary>Current hour of day last published by the clock owner.</summary>
        public static float Hour { get; private set; }

        /// <summary>Current day number last published by the clock owner.</summary>
        public static int DayNumber { get; private set; }

        /// <summary>Current weather id; "Clear" until the weather owner publishes.</summary>
        public static string WeatherId { get; private set; } = DefaultWeatherId;

        /// <summary>Rain amount in [0,1] as published by the weather owner.</summary>
        public static float Rain01 { get; private set; }

        /// <summary>Sum of Enviro fog densities d1 + d2 currently applied.</summary>
        public static float FogDensity { get; private set; }

        /// <summary>How much weather dims the sun and moonlight floor, in [0,1].</summary>
        public static float LightDim01 { get; private set; }

        /// <summary>Visibility in meters; defaults to <see cref="WorldLightMath.ReferenceVisibilityMeters"/>.</summary>
        public static float VisibilityMeters { get; private set; } = WorldLightMath.ReferenceVisibilityMeters;

        /// <summary>Visibility normalised to [0.05, 1].</summary>
        public static float Visibility01 { get; private set; } = 1f;

        /// <summary>Cached ambient light for the current hour and weather dim.</summary>
        public static float AmbientLight01 { get; private set; } = WorldLightMath.Ambient01(0f, 0f);

        /// <summary>True once a clock owner has published a time.</summary>
        public static bool HasClock { get; private set; }

        /// <summary>True once a weather owner has published weather.</summary>
        public static bool HasWeather { get; private set; }

        /// <summary>True while the camera focus is inside a cut-away house interior.</summary>
        public static bool InteriorFocusInside { get; private set; }

        /// <summary>Focused house id while inside; -1 when outside.</summary>
        public static int InteriorFocusHouseId { get; private set; } = -1;

        /// <summary>Raised only when a non-zero positive game-hour delta was published.</summary>
        public static event Action<float> GameHoursAdvanced;

        /// <summary>Raised only when the weather id actually changes.</summary>
        public static event Action<string> WeatherChanged;

        /// <summary>Raised when the clock owner sets hour/day discontinuously (load or SetHour).</summary>
        public static event Action ClockJumped;

        /// <summary>
        ///     Raised when a renderer asks the clock owner to re-push its current time (backend Configure/Restore).
        ///     A clock controller subscribes while enabled; its presence makes it the only Enviro time writer.
        /// </summary>
        public static event Action ClockResyncRequested;

        /// <summary>
        /// Raised only when the inside flag or the focused house id actually changes.
        /// Presentation only: it never feeds <see cref="AmbientLight01"/>.
        /// </summary>
        public static event Action<bool, int> InteriorFocusChanged;

        /// <summary>True while a clock owner is subscribed and can answer <see cref="RequestClockResync"/>.</summary>
        public static bool HasClockOwner => ClockResyncRequested != null;

        /// <summary>
        /// Global-only light sample. Stealth applies its own indoor and point lights on top;
        /// this method intentionally has no indoor factor.
        /// </summary>
        public static float SampleLight01(float x, float y, float z)
        {
            return AmbientLight01;
        }

        /// <summary>Owner only: publish a continuous clock step. Raises <see cref="GameHoursAdvanced"/> when delta &gt; 0.</summary>
        public static void PublishClock(float hour, int dayNumber, float deltaGameHours)
        {
            Hour = hour;
            DayNumber = dayNumber;
            HasClock = true;
            RecomputeAmbient();

            if (deltaGameHours > 0f)
            {
                GameHoursAdvanced?.Invoke(deltaGameHours);
            }
        }

        /// <summary>Owner only: publish a discontinuous clock change (load or SetHour). Raises <see cref="ClockJumped"/>.</summary>
        public static void PublishClockJump(float hour, int dayNumber)
        {
            Hour = hour;
            DayNumber = dayNumber;
            HasClock = true;
            RecomputeAmbient();
            ClockJumped?.Invoke();
        }

        /// <summary>Owner only: publish weather. Raises <see cref="WeatherChanged"/> only when the id changes.</summary>
        public static void PublishWeather(string weatherId, float rain01, float lightDim01)
        {
            var id = weatherId ?? DefaultWeatherId;
            var idChanged = !string.Equals(id, WeatherId, StringComparison.Ordinal);

            WeatherId = id;
            Rain01 = rain01;
            LightDim01 = lightDim01;
            HasWeather = true;
            RecomputeAmbient();

            if (idChanged)
            {
                WeatherChanged?.Invoke(id);
            }
        }

        /// <summary>
        /// Sky renderer only: publish the rain it is drawing right now, in [0,1]. The weather owner
        /// publishes the target at a weather change; the renderer fades its rain in and out over the
        /// transition, and this readback keeps ripples, wetness and gameplay on that live value.
        /// Weather id and light are untouched, so no event is raised.
        /// </summary>
        public static void PublishRain(float rain01)
        {
            Rain01 = rain01 < 0f ? 0f : rain01 > 1f ? 1f : rain01;
        }

        /// <summary>Owner only: publish the fog density sum and the resolved visibility.</summary>
        public static void PublishFog(float fogDensitySum, float visibilityMeters)
        {
            FogDensity = fogDensitySum;
            VisibilityMeters = visibilityMeters;
            Visibility01 = WorldLightMath.Visibility01(visibilityMeters);
            RecomputeAmbient();
        }

        /// <summary>Ask the subscribed clock owner to re-push its current (day, hour) into renderers.</summary>
        public static void RequestClockResync()
        {
            ClockResyncRequested?.Invoke();
        }

        /// <summary>
        /// Owner only: publish which cut-away house the camera focus is in. Presentation only;
        /// <see cref="AmbientLight01"/> is deliberately untouched. Outside normalises the id to -1.
        /// </summary>
        public static void PublishInteriorFocus(bool inside, int houseId)
        {
            var id = inside ? houseId : -1;
            if (InteriorFocusInside == inside && InteriorFocusHouseId == id)
                return;

            InteriorFocusInside = inside;
            InteriorFocusHouseId = id;
            InteriorFocusChanged?.Invoke(inside, id);
        }

        /// <summary>Test/teardown only: restore defaults and drop every event subscriber.</summary>
        public static void ResetForTests()
        {
            Hour = 0f;
            DayNumber = 0;
            WeatherId = DefaultWeatherId;
            Rain01 = 0f;
            FogDensity = 0f;
            LightDim01 = 0f;
            VisibilityMeters = WorldLightMath.ReferenceVisibilityMeters;
            Visibility01 = 1f;
            AmbientLight01 = WorldLightMath.Ambient01(Hour, LightDim01);
            HasClock = false;
            HasWeather = false;
            InteriorFocusInside = false;
            InteriorFocusHouseId = -1;

            GameHoursAdvanced = null;
            WeatherChanged = null;
            ClockJumped = null;
            ClockResyncRequested = null;
            InteriorFocusChanged = null;
        }

        private static void RecomputeAmbient()
        {
            AmbientLight01 = WorldLightMath.Ambient01(Hour, LightDim01);
        }
    }
}
