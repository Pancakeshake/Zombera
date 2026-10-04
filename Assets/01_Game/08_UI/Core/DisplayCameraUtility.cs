#region

using UnityEngine;

#endregion

namespace Zombera.UI
{
    /// <summary>
    ///     Locates a camera that actually renders to the screen, for the menu and loading scenes.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS EXISTS. Every one of the shipped non-world scenes renders through RenderTextures or not at all:
    ///     Boot carries only <c>UMAPreviewCamera</c> and <c>PortraitCamera</c> (both RT-targeted), MainMenu carries
    ///     only <c>Preview_Camera</c> (also RT-targeted), and Loading carries no camera whatsoever. Each scene
    ///     therefore found "no display camera" and CREATED one for itself - a MainMenu camera parented to the menu,
    ///     and a Loading camera moved INTO the loading scene - so the display camera was destroyed and rebuilt on
    ///     every transition, and the loading screen could show "no cameras rendering" before its replacement
    ///     existed.
    ///     </para>
    ///     <para>
    ///     The fix is a single persistent display camera on the GameManager (which is already
    ///     <c>DontDestroyOnLoad</c>), plus these helpers so a scene REUSES it instead of building a rival. The
    ///     per-scene creators already understood the right predicate - a Game-type camera with no render texture on
    ///     display 0 - they just restricted the search to their own scene, which made a persistent camera
    ///     invisible to them.
    ///     </para>
    /// </remarks>
    public static class DisplayCameraUtility
    {
        /// <summary>
        ///     How far the display camera renders the world, in metres. The single owner of its far clip plane.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         WHY THIS IS A CONSTANT AND NOT A SCENE VALUE. The far clip used to be whatever
        ///         <c>PersistentDisplayCamera</c> happened to be authored with in <c>Boot.unity</c> - measured in a
        ///         built player at <b>5000 m</b> - while four separate code paths assigned <c>3000f</c> to cameras
        ///         that are only ever created as FALLBACKS. None of those four was in effect on the shipped path and
        ///         nothing in the codebase stated the value the game actually ran with. A scene value can drift
        ///         again silently; a constant cannot, and one constant means the paths cannot disagree.
        ///     </para>
        ///     <para>
        ///         IT IS A GAMEPLAY NUMBER, NOT A RENDERING ONE. The player orbits 5-20 m from their character
        ///         (<c>PlayerFollowCamera.minZoom</c> / <c>maxZoom</c>) and the authored Enviro fog
        ///         (<c>WorldEnvironmentProfile.fogDensity</c> 0.034, volumetric, <c>fogMaxOpacity</c> 1) closes well
        ///         inside this distance - so 300 m already sits past the point where anything is legible. It bounds
        ///         what the player may see rather than what the GPU is asked to draw, which is why it is stated here
        ///         and applied by <c>PlayerSpawnWiringService.NormalizeGameplayCameraForWorld</c> rather than tuned
        ///         per scene.
        ///     </para>
        ///     <para>
        ///         IT STAYS ABOVE THE SHADOW DISTANCE. URP's <c>m_ShadowDistance</c> is 150 m, so every shadow the
        ///         renderer casts lies inside the far plane and no cascade is clipped by lowering this.
        ///     </para>
        ///     <para>
        ///         MEASURED, NOT ASSUMED: a built player run with the far clip forced to 300 m rendered normally
        ///         (600 of 126,048 renderers visible, every shader supported, screenshot written) and reported
        ///         <c>mainThreadMs</c> unchanged at 10.57 ms against a 10.55 ms baseline - so the cut costs the main
        ///         thread nothing. See <c>artifacts/visibility-series/series-1/FINDINGS.md</c>.
        ///     </para>
        /// </remarks>
        public const float WorldRenderDistanceMeters = 300f;

        /// <summary>
        ///     True when the camera renders to the screen rather than to a RenderTexture.
        /// </summary>
        /// <remarks>
        ///     The render-texture test is what excludes the preview/RT cameras, and it is the same test the existing
        ///     fallback creators used, so this cannot disagree with them about what counts.
        /// </remarks>
        public static bool IsUsableDisplayCamera(Camera camera)
        {
            return camera != null
                   && camera.gameObject.activeInHierarchy
                   && camera.enabled
                   && camera.cameraType == CameraType.Game
                   && camera.targetTexture == null
                   && camera.targetDisplay == 0;
        }

        /// <summary>
        ///     Finds any enabled display camera in the loaded scenes, persistent ones included.
        /// </summary>
        /// <remarks>
        ///     Deliberately NOT restricted to the calling scene. A persistent camera is owned by
        ///     <c>DontDestroyOnLoad</c> rather than by whichever scene happens to be active, so a scene-scoped search
        ///     is what forced each scene to build its own.
        /// </remarks>
        public static Camera FindDisplayCamera()
        {
            var cameras = Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (var i = 0; i < cameras.Length; i++)
                if (IsUsableDisplayCamera(cameras[i]))
                    return cameras[i];

            return null;
        }
    }
}
