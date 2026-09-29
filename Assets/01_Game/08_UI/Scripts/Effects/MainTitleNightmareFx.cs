#region

using UnityEngine;

#endregion

namespace Zombera.UI.Effects
{
    /// <summary>
    ///     Per-frame math for <see cref="MainTitleNightmareFlasher" /> — shake, scale stretch and colour pulses.
    /// </summary>
    /// <remarks>
    ///     Kept in its own static type so the flasher's state machine stays readable and no method grows past the
    ///     project's cognitive-complexity ceiling. Every method here is pure: state in, value out, no Unity side
    ///     effects, which is also what makes the amplitudes safe to change from the inspector.
    /// </remarks>
    internal static class MainTitleNightmareFx
    {
        /// <summary>Smallest axis scale, kept just above zero so the fitter can never divide by it.</summary>
        private const float MinimumAxisScale = 0.05f;

        /// <summary>
        ///     Per-frame position / rotation / scale for the current intensity.
        /// </summary>
        /// <param name="intensity">0 = untouched, 1 = full shake.</param>
        /// <param name="seed">Phase offset so two jittering titles would never move in lockstep.</param>
        /// <param name="basePosition">Resting anchored position, restored at zero intensity.</param>
        /// <param name="baseScale">Resting scale, restored at zero intensity.</param>
        internal static void ComputeJitter(float intensity, float seed, Vector2 basePosition, Vector3 baseScale,
            out Vector2 position, out float rotation, out Vector3 scale)
        {
            if (intensity <= 0f)
            {
                position = basePosition;
                rotation = 0f;
                scale = baseScale;
                return;
            }

            var time = Time.unscaledTime;

            position = basePosition + new Vector2(
                Mathf.Sin(time * 91f + seed) * 15f * intensity,
                Mathf.Sin(time * 137f + seed) * 9f * intensity);

            rotation = Mathf.Sin(time * 57f + seed) * 2.8f * intensity;

            // Horizontal-only stretch: deliberately never touches Y, because the AspectRatioFitter on this same
            // RectTransform drives height FROM width and would fight a vertical change.
            scale = new Vector3(
                Mathf.Max(MinimumAxisScale, baseScale.x * (1f + 0.07f * intensity)),
                baseScale.y,
                baseScale.z);
        }

        /// <summary>
        ///     Colour for the current intensity — the artwork dissolves toward arterial crimson as it rises.
        /// </summary>
        internal static Color ComputeTint(Color rest, Color nightmare, float intensity)
        {
            return Color.Lerp(rest, nightmare, Mathf.Clamp01(intensity));
        }

        /// <summary>
        ///     Display texture for a glitch tick: rapid alternation between the two artworks reads as an unstable
        ///     image rather than a clean crossfade, and lands on the nightmare art when the tick index runs out.
        /// </summary>
        internal static Texture PickGlitchTexture(int tick, Texture peaceful, Texture nightmare)
        {
            return tick % 2 == 0 ? nightmare : peaceful;
        }

        /// <summary>
        ///     The first few ticks are blown out toward white, then the tint bleeds back down to the nightmare
        ///     colour. This is what makes the swap read as an impact instead of a cut.
        /// </summary>
        internal static Color ComputeBurstTint(Color flash, Color nightmare, int tick, int peakTicks)
        {
            if (peakTicks <= 0) return nightmare;

            var overshoot = Mathf.Clamp01(1f - tick / (float)peakTicks);
            return Color.Lerp(nightmare, flash, overshoot);
        }

        /// <summary>
        ///     Crimson chromatic fringe for the ghost layer, derived from the nightmare tint so the two never drift
        ///     apart. Red is pushed to full, green and blue are pulled down hard.
        /// </summary>
        /// <param name="nightmare">Base nightmare tint.</param>
        /// <param name="alpha">Ghost opacity for this tick.</param>
        internal static Color ComputeGhostTint(Color nightmare, float alpha)
        {
            return new Color(1f, nightmare.g * 0.15f, nightmare.b * 0.15f, alpha);
        }
    }
}
