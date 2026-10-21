#if UNITY_EDITOR
// CivilianLineupTool.DistanceCamera.cs
// THE LENS THE DISTANCE SHEET LOOKS THROUGH: a 60 degree, 1920x1080 camera placed straight and horizontally on
// the character's +Z side, the transient lifetime that keeps it out of the saved rig scene, the control frame it
// is gated by, and the one render/readback the capture loop uses.
//
// WHY 60 DEGREES AND NOTHING ELSE FROM THE PORTRAIT PATH. The portrait camera is framed - it fits model AND
// label into a 35 degree view with padding, which is a picture of a specimen. This camera frames NOTHING: it is
// told a world point, a distance and a direction, and what lands in the frame is whatever a player's screen
// would receive from that position. That is the whole point of the mode, so it does not share the framing code.
//
// WHY IT IS TRANSIENT. The rig scene (NpcCreator.unity) is a PORTRAIT rig, saved when a run changes it. A saved
// distance camera would sit at whichever distance ran last and read as part of the rig; worse, it would make an
// identical re-run write the scene again if its transform ever disagreed. So the camera is created at the start
// of a run and destroyed BEFORE the before/after descriptions are compared, which is what keeps the save policy
// idempotent. A camera left behind by a crashed run is adopted by name and removed, so a crash cannot poison it.
//
// WHY THE CONTROL FRAME LIVES HERE. The portrait path's control frame is a different camera at a different
// resolution, so it cannot vouch for this one: a leftover on the isolation layer could be inside this frame and
// outside that one. The control therefore runs through THIS camera, at the CLOSEST distance (the widest frame,
// hence the hardest test), with every slot deactivated, and must report exactly 0 non-background pixels before
// any model is rendered.
//
// WHY allowMSAA IS OFF. The URP asset is RenderScale 1 and MSAA 0 (measured in
// Assets/Settings/Zombera_HighQuality_URPAsset.asset), so the render target is already 1:1 and unanti-aliased;
// the flag is set so a future asset change cannot quietly blend the character's edge pixels with the background.
// At 120 m the figure is ~15 px tall, and its edge pixels are most of the figure - blurring them would blur the
// only evidence the measurement has.
//
// SPLIT OUT OF CivilianLineupTool.DistanceSheet.cs because that file passed AGENTS.md section 2's 500 lines
// (571) once the camera, the control frame and the readback were in it. Same partial class, same namespace.

using System.Text;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    public static partial class CivilianLineupTool
    {
        /// <summary>
        ///     Creates this run's camera in the rig scene, adopted-and-removed if a crashed run left one behind.
        /// </summary>
        private static void CreateDistanceCamera(DistanceRun run, StringBuilder log)
        {
            RemoveLeftoverDistanceCamera(run.Scene);
            var holder = new GameObject(DistanceCameraName);
            SceneManager.MoveGameObjectToScene(holder, run.Scene);
            run.CameraObject = holder;
            run.Camera = holder.AddComponent<Camera>();
            ConfigureDistanceCamera(run.Camera, run.Layer);
            log.AppendLine("distance camera: " + DistanceFieldOfView + " deg vertical FOV, " + DistanceWidth + "x" +
                           DistanceHeight + ", culling layer " + run.Layer +
                           ", transient (gone before the rig scene is compared)");
        }

        /// <summary>Removes a DistanceCamera an earlier, crashed run left in the rig scene.</summary>
        private static void RemoveLeftoverDistanceCamera(Scene scene)
        {
            var roots = scene.GetRootGameObjects();
            for (var i = 0; i < roots.Length; i++)
                if (roots[i].name == DistanceCameraName)
                    Object.DestroyImmediate(roots[i]);
        }

        /// <summary>
        ///     The camera that answers the question: flat background, 60 degree vertical FOV, its own isolation
        ///     layer, no anti-aliasing, and disabled so it is not a live camera in the editor.
        /// </summary>
        private static void ConfigureDistanceCamera(Camera camera, int layer)
        {
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Background;
            camera.fieldOfView = DistanceFieldOfView;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 500f;
            camera.cullingMask = 1 << layer;
            camera.allowMSAA = false; // an anti-aliased edge would blur the boundary this measurement is about
            camera.enabled = false; // Camera.Render() still draws it; saved disabled as the portrait rig is
        }

        /// <summary>Idempotent: destroys the run's camera so the scene comparison sees the saved scene again.</summary>
        private static void CleanupDistanceCamera(DistanceRun run)
        {
            if (run.CameraObject == null) return;

            Object.DestroyImmediate(run.CameraObject);
            run.CameraObject = null;
            run.Camera = null;
        }

        /// <summary>
        ///     THE CONTROL, through THIS camera at THIS resolution, at the CLOSEST distance because that is the
        ///     widest frame and therefore the hardest test. Every slot deactivated, one frame, which must be pure
        ///     background. Runs before any model is rendered, and the caller fails the run on a non-zero count - a
        ///     control that always passes would be worthless, so its pixel count is the assertion.
        /// </summary>
        private static int RunDistanceControlFrame(DistanceRun run, StringBuilder log)
        {
            ActivateOnly(run.Slots, null);
            AimAt(run.Camera, run.Slots[0].Bounds.center, Distances[0]);
            var count = CivilianScreenPixels.CountNonBackground(RenderDistanceFrame(run.Camera), BackgroundBytes);
            log.AppendLine("\ncontrol (every slot deactivated, " + Distances[0] + " m frame): pixels=" + count +
                           (count == 0 ? " - clean, the isolated layer really is empty" : " - NOT EMPTY"));
            return count;
        }

        /// <summary>
        ///     STRAIGHT AND HORIZONTAL: the eye at the body's mid-height on +Z, looking along -Z with no pitch, so
        ///     the character's centre is the frame's centre and nothing is foreshortened. No padding, no framing.
        /// </summary>
        private static void AimAt(Camera camera, Vector3 centre, float distance)
        {
            camera.transform.position = new Vector3(centre.x, centre.y, centre.z + distance);
            camera.transform.rotation = Quaternion.LookRotation(Vector3.back, Vector3.up);
        }

        /// <summary>
        ///     Renders one frame at full resolution and hands back its pixels, bottom-up as GetPixels32 gives them.
        /// </summary>
        private static Color32[] RenderDistanceFrame(Camera camera)
        {
            RenderTexture target = null;
            Texture2D readback = null;
            try
            {
                target = RenderTexture.GetTemporary(DistanceWidth, DistanceHeight, 24, RenderTextureFormat.ARGB32);
                camera.targetTexture = target;
                camera.Render();
                var prior = RenderTexture.active;
                RenderTexture.active = target;
                readback = new Texture2D(DistanceWidth, DistanceHeight, TextureFormat.RGBA32, false);
                readback.ReadPixels(new Rect(0, 0, DistanceWidth, DistanceHeight), 0, 0);
                readback.Apply();
                RenderTexture.active = prior;
                return readback.GetPixels32();
            }
            finally
            {
                camera.targetTexture = null;
                if (readback != null) Object.DestroyImmediate(readback);
                if (target != null) RenderTexture.ReleaseTemporary(target);
            }
        }
    }
}
#endif
