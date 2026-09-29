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
