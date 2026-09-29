#region

using UnityEngine;

#endregion

namespace Zombera.UI.Menus.CharacterCreation
{
    /// <summary>
    ///     Owns the lighting on the preview character, and keeps the rest of the game's lights off it.
    /// </summary>
    /// <remarks>
    ///     THE PREVIEW WAS LIT BY THE WRONG SCENE ENTIRELY. The avatar is a UMA rig in <c>Boot</c> on layer 3, rendered
    ///     by <c>UMAPreviewCamera</c>, and <c>Boot</c> carries its own three-light rig aimed at exactly that layer -
    ///     which is what the rig is for. But realtime lights are shared across every loaded scene and filtered only by
    ///     their culling mask, and the MENU scene's environment lights are set to <c>Everything</c>, layer 3 included.
    ///     So the character was lit by the encampment's sunset lights and not by its own rig at all.
    ///     <para>
    ///         MEASURED, by zeroing things one at a time and reading the torso's mean colour:
    ///         all normal <c>(219,199,199)</c>; the whole Boot rig at zero <c>(215,189,185)</c> - a change of four, so
    ///         the rig was doing nothing; then the menu lights at zero as well <c>(57,38,40)</c>. Restoring the ambient
    ///         with every light still off changed nothing at all, which rules ambient out.
    ///     </para>
    ///     <para>
    ///         THE ENVIRONMENT LIGHTS ARE MASKED, NOT THE AVATAR RE-LAYERED. Moving the avatar to a layer of its own
    ///         would mean changing the UMA rig, the portrait camera, this rig's three masks and anything else that
    ///         refers to layer 3 - five places, any of which could be missed silently. Clearing one bit from the
    ///         lights that should not have it is one line and is undone by the same call that applies it.
    ///     </para>
    /// </remarks>
    public static class CharacterCreatorPreviewLighting
    {
        /// <summary>The layer the preview avatar is on, and the one the preview rig is aimed at.</summary>
        public const int PreviewLayer = 3;

        // THE RIG'S OWN NAMES, AND THE SPACES MATTER. The menu scene's environment lights are called "Key Light",
        // "Fill Light" and "Rim Light" - with a space - so matching on the unspaced names picks out the preview rig
        // and nothing else, without either set having to be moved or renamed.
        private const string KeyName = "KeyLight";
        private const string FillName = "FillLight";
        private const string RimName = "RimLight";

        /// <summary>
        ///     The sun, BEHIND the character - which is where the reference puts it.
        /// </summary>
        /// <remarks>
        ///     BACKLIT, NOT FRONT-LIT. The creator's backdrop is a sunset with the sun low and to the left of the
        ///     character, so the light that matters arrives from behind him: it rims his shoulders and arms and leaves
        ///     his front to the sky. A key in FRONT of him - which is what the rig had - lights the side the camera is
        ///     looking at and flattens the whole figure, because the one thing a viewer reads a sunset backdrop as is
        ///     light coming towards them.
        ///     <para>
        ///         THE AXES, because they are not guessable. The preview camera sits at z 51.6 looking toward the
        ///         avatar at z 57.7, so the camera side is -Z and BEHIND the character is +Z. A directional light
        ///         travels along its forward vector, so arriving from behind means forward points at -Z, which is yaw
        ///         180. Yaw below that swings the sun round to one side: at yaw 145 it sits up and to the character's
        ///         left, matching the backdrop.
        ///     </para>
        /// </remarks>
        public static readonly Color KeyColor = new(1.00f, 0.72f, 0.42f, 1f);

        public const float KeyIntensity = 1.75f;

        public static readonly Vector3 KeyEuler = new(24f, 145f, 0f);

        /// <summary>
        ///     The sky, filling the shadow side from the front.
        /// </summary>
        /// <remarks>
        ///     A BACKLIT SUBJECT IS LIT BY ITS SHADOW LIGHT, and this is it. What reaches the character's front in the
        ///     reference is not the sun but the sky it is standing under, which is why this is cool while the key is
        ///     warm - the split is what makes the figure read as being in a sunset rather than under a lamp. Take it
        ///     away and the character becomes a silhouette; make it warm and the backlight stops reading as a sun.
        /// </remarks>
        public static readonly Color FillColor = new(0.62f, 0.72f, 0.95f, 1f);

        public const float FillIntensity = 0.50f;

        public static readonly Vector3 FillEuler = new(20f, -50f, 0f);

        /// <summary>A second edge of the same sun, catching the opposite side of the silhouette.</summary>
        public static readonly Color RimColor = new(1.00f, 0.82f, 0.52f, 1f);

        public const float RimIntensity = 0.40f;

        public static readonly Vector3 RimEuler = new(16f, -155f, 0f);

        /// <summary>
        ///     Points the scene's lights away from the preview layer and styles the preview rig.
        /// </summary>
        /// <remarks>
        ///     IDEMPOTENT, because it is called from both the editor's presentation pass and the runtime's start-up.
        ///     Clearing a bit that is already clear and writing a colour that is already set both do nothing, so a
        ///     second call costs a scan and changes no state.
        /// </remarks>
        public static void Apply()
        {
            var layer = 1 << PreviewLayer;
            var styled = 0;

            foreach (var light in Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (light == null) continue;
                if ((light.cullingMask & layer) == 0) continue;

                switch (light.name)
                {
                    case KeyName:
                        Style(light, KeyColor, KeyIntensity, KeyEuler, LightShadows.Soft);
                        styled++;
                        break;
                    case FillName:
                        Style(light, FillColor, FillIntensity, FillEuler, LightShadows.None);
                        styled++;
                        break;
                    case RimName:
                        Style(light, RimColor, RimIntensity, RimEuler, LightShadows.None);
                        styled++;
                        break;
                    default:
                        light.cullingMask &= ~layer;
                        break;
                }
            }

            if (styled < 3)
            {
                Debug.LogWarning("[CharacterCreatorPreviewLighting] Found " + styled + " of 3 preview lights on layer "
                                 + PreviewLayer + ". The character will be lit by whatever else reaches it.");
            }

            RerenderPreview();
        }

        /// <summary>
        ///     Re-renders every camera that draws into a texture.
        /// </summary>
        /// <remarks>
        ///     PUBLIC BECAUSE THE PIPELINE NEEDS IT AT THE SHUTTER. See the note on the capture step: the render has to
        ///     happen after the avatar rebuild and immediately before the screenshot, which is a different moment from
        ///     where the lighting is decided.
        /// </remarks>
        public static void RenderPreviews()
        {
            RerenderPreview();
        }

        /// <summary>
        ///     Re-renders the cameras that draw the character into a texture.
        /// </summary>
        /// <remarks>
        ///     A CAMERA WITH A TARGET TEXTURE DOES NOT RE-RENDER BECAUSE ITS LIGHTS CHANGED. In play mode it draws every
        ///     frame and the new lighting appears on its own; in the editor there is no frame to draw it on, so the
        ///     render texture keeps whatever was last in it - and every tuning pass comes back byte-identical to the
        ///     one before, which reads exactly like the change not being applied at all. It cost three runs to find.
        /// </remarks>
        private static void RerenderPreview()
        {
            foreach (var camera in Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (camera == null || camera.targetTexture == null) continue;
                if (!camera.gameObject.activeInHierarchy) continue;

                camera.Render();
            }
        }

        private static void Style(Light light, Color color, float intensity, Vector3 euler, LightShadows shadows)
        {
            light.color = color;
            light.intensity = intensity;
            light.transform.rotation = Quaternion.Euler(euler);
            light.shadows = shadows;
            light.shadowStrength = shadows == LightShadows.None ? light.shadowStrength : 0.85f;
        }
    }
}
