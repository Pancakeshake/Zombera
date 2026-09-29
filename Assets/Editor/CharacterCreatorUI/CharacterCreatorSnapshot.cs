using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Renders the main-menu canvas to a PNG at the true design size, so the composition can be judged whole.
    /// </summary>
    /// <remarks>
    ///     WHY NOT A SCENE-VIEW SCREENSHOT. The scene view frames whatever happens to be in it, so with the world
    ///     scene loaded the character creator is either cropped, tiny, or both - and its camera framing changes
    ///     between calls, which makes two screenshots of the same layout incomparable. This renders the canvas
    ///     itself, from a camera sized to the canvas rectangle, so every snapshot is the same frame and can be
    ///     diffed against the reference art directly.
    ///     <para>
    ///         The canvas is drawn with its own Screen Space Overlay geometry, so the render camera's own
    ///         projection only has to cover the canvas rectangle - which it does exactly, giving a 1:1 mapping
    ///         between image pixels and design units.
    ///     </para>
    /// </remarks>
    public static class CharacterCreatorSnapshot
    {
        private const string OutputPath = "artifacts/character-creator/latest.png";

        /// <summary>
        ///     Exposure applied to the saved image. The panel is a very dark plate with dark controls on it, which
        ///     is correct against the reference but nearly invisible in a screenshot - doubling the values makes the
        ///     layout legible without changing any colour in the scene.
        /// </summary>
        private const float Exposure = 2.2f;

        private static readonly int[] Layers = { 5 };   // the UI layer

        [MenuItem("Tools/Character Creator/Capture Snapshot")]
        public static void Capture()
        {
            var canvasGo = GameObject.Find("MainMenuCanvas");
            if (canvasGo == null)
            {
                Debug.LogWarning("[CharacterCreatorSnapshot] MainMenuCanvas not found in the active scene.");
                return;
            }

            var canvas = canvasGo.GetComponent<Canvas>();
            if (canvas == null)
            {
                Debug.LogWarning("[CharacterCreatorSnapshot] MainMenuCanvas has no Canvas component.");
                return;
            }

            var canvasRt = (RectTransform)canvasGo.transform;

            // Force a layout pass so the rect is current even if the builder just rewrote geometry. Done twice:
            // the first pass resolves the canvas itself, the second the children that depended on the first.
            Canvas.ForceUpdateCanvases();
            var rect = canvasRt.rect;
            LayoutRebuilder.ForceRebuildLayoutImmediate(canvasRt);
            Canvas.ForceUpdateCanvases();

            var width = Mathf.Max(64, Mathf.RoundToInt(rect.width));
            var height = Mathf.Max(64, Mathf.RoundToInt(rect.height));

            var camGo = new GameObject("__CC_SnapshotCamera", typeof(Camera));
            var cam = camGo.GetComponent<Camera>();

            // A Screen Space OVERLAY canvas is composited by the renderer, not seen by any camera, so rendering
            // the camera alone produces an empty frame - which is exactly what the first attempt did. Switching
            // the canvas to Screen Space CAMERA for the duration makes the camera able to see it, and the mode is
            // restored in the finally block. Plane distance is 10 and the camera sits at z -10, so the canvas
            // plane lands exactly on the camera's position and maps 1:1 onto the render texture.
            var savedMode = canvas.renderMode;
            var savedCamera = canvas.worldCamera;
            var savedPlaneDistance = canvas.planeDistance;
            var savedLayerMask = cam.cullingMask;

            try
            {
                cam.orthographic = true;
                cam.orthographicSize = rect.height * 0.5f;
                cam.aspect = rect.width / rect.height;
                cam.nearClipPlane = 0.01f;
                cam.farClipPlane = 100f;
                cam.clearFlags = CameraClearFlags.SolidColor;

                // Magenta, so an unpainted region is unmistakable rather than looking like dark UI chrome.
                cam.backgroundColor = new Color(1f, 0f, 1f, 1f);
                cam.cullingMask = 1 << canvasGo.layer;
                camGo.transform.position = new Vector3(rect.center.x, rect.center.y, -10f);
                camGo.transform.rotation = Quaternion.identity;

                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.planeDistance = 10f;

                var rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
                try
                {
                    cam.targetTexture = rt;
                    cam.Render();

                    var previous = RenderTexture.active;
                    RenderTexture.active = rt;

                    var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);

                    if (!Mathf.Approximately(Exposure, 1f))
                    {
                        var px = tex.GetPixels();
                        for (var i = 0; i < px.Length; i++)
                            px[i] = new Color(px[i].r * Exposure, px[i].g * Exposure, px[i].b * Exposure, 1f);

                        tex.SetPixels(px);
                    }

                    tex.Apply();
                    RenderTexture.active = previous;

                    var dir = Path.GetDirectoryName(OutputPath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                    File.WriteAllBytes(OutputPath, tex.EncodeToPNG());
                    Object.DestroyImmediate(tex);

                    Debug.Log("[CharacterCreatorSnapshot] Wrote " + OutputPath + " at " + width + "x" + height);
                }
                finally
                {
                    cam.targetTexture = null;
                    RenderTexture.ReleaseTemporary(rt);
                }
            }
            finally
            {
                canvas.renderMode = savedMode;
                canvas.worldCamera = savedCamera;
                canvas.planeDistance = savedPlaneDistance;
                cam.cullingMask = savedLayerMask;
                Object.DestroyImmediate(camGo);
            }
        }
    }
}
