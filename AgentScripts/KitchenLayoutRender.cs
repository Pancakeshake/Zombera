// Renders the built kitchen layout so it can be LOOKED at. Every check in the builder is a number, and numbers
// have twice reported success on an arrangement that was plainly wrong - so the last word is an image.
//
// Renders three views into artifacts/: a plan from directly above (does it sit against the right two walls and
// clear the doorway?), and two perspectives from inside the room.
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class KitchenLayoutRender
{
    private const string LayoutPath =
        "Assets/02_Shared/Prefabs/Prop_Placement/Kitchen/2x2/KitchenLayout_L.prefab";

    /// <summary>Room clear half-span, matching the builder's own constant.</summary>
    private const float RoomHalfSpan = 3f - 0.05f;

    public static void Run()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(LayoutPath);
        if (prefab == null)
        {
            Debug.LogError("[KitchenLayoutRender] missing " + LayoutPath);
            return;
        }

        var preview = EditorSceneManager.NewPreviewScene();
        var layout = (GameObject)PrefabUtility.InstantiatePrefab(prefab, preview);

        // The layout's own frame already has the room's centre at the origin, so the room's floor can be drawn
        // around it directly.
        BuildRoomShell(preview, layout);

        var outDir = Path.Combine(Directory.GetCurrentDirectory(), "artifacts");
        Directory.CreateDirectory(outDir);

        Render(outDir, "kitchen-plan.png", new Vector3(0f, 13f, 0f), new Vector3(90f, 0f, 0f), 42f, preview);
        Render(outDir, "kitchen-corner.png", new Vector3(-5.2f, 3.6f, 5.0f), new Vector3(30f, 226f, 0f), 55f,
            preview);
        Render(outDir, "kitchen-inside.png", new Vector3(-1.9f, 1.55f, 1.1f), new Vector3(2f, 128f, 0f), 62f,
            preview);
        Render(outDir, "kitchen-return.png", new Vector3(1.2f, 1.55f, 1.6f), new Vector3(2f, 168f, 0f), 62f,
            preview);

        EditorSceneManager.ClosePreviewScene(preview);
        Debug.Log("[KitchenLayoutRender] wrote 4 views to " + outDir);
    }

    /// <summary>
    ///     Draws the room's floor, its four walls and the doorway opening, so the render shows whether the
    ///     furniture is against the right wall and clear of the door.
    /// </summary>
    private static void BuildRoomShell(UnityEngine.SceneManagement.Scene scene, GameObject layout)
    {
        // A CUBE, NOT A PLANE PRIMITIVE. A Unity Plane scaled down is 10 units wide before scaling and its
        // orientation is easy to get wrong; a flat cube at the room's centre is exactly where it is put.
        var span = RoomHalfSpan * 2f;
        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "RoomFloor";
        floor.transform.position = new Vector3(0f, -0.05f, 0f);
        floor.transform.localScale = new Vector3(span, 0.1f, span);
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(floor, scene);

        // The +X wall and the -Z wall are where the counter stands; the -X wall holds the doorway. Each is drawn
        // as a low slab so it frames the view without hiding the furniture from above.
        Wall(scene, "Wall_PlusX", new Vector3(RoomHalfSpan + 0.05f, 1.5f, 0f),
            new Vector3(0.1f, 3f, span));
        Wall(scene, "Wall_MinusZ", new Vector3(0f, 1.5f, -RoomHalfSpan - 0.05f),
            new Vector3(span, 3f, 0.1f));
        Wall(scene, "Wall_MinusX_Left", new Vector3(-RoomHalfSpan - 0.05f, 1.5f, -2.2f),
            new Vector3(0.1f, 3f, 1.5f));
        Wall(scene, "Wall_MinusX_Right", new Vector3(-RoomHalfSpan - 0.05f, 1.5f, 2.3f),
            new Vector3(0.1f, 3f, 1.4f));

        var light = new GameObject("KeyLight").AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.3f;
        light.transform.rotation = Quaternion.Euler(48f, 42f, 0f);
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(light.gameObject, scene);

        var fill = new GameObject("FillLight").AddComponent<Light>();
        fill.type = LightType.Directional;
        fill.intensity = 0.4f;
        fill.transform.rotation = Quaternion.Euler(30f, 240f, 0f);
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(fill.gameObject, scene);

        _ = layout;
    }

    private static void Wall(UnityEngine.SceneManagement.Scene scene, string name, Vector3 position,
        Vector3 size)
    {
        var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        wall.name = name;
        wall.transform.position = position;
        wall.transform.localScale = size;
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(wall, scene);
    }

    private static void Render(string outDir, string fileName, Vector3 position, Vector3 euler, float fov,
        UnityEngine.SceneManagement.Scene scene)
    {
        const int width = 1280;
        const int height = 900;

        var cameraObject = new GameObject("CaptureCamera");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(cameraObject, scene);

        var camera = cameraObject.AddComponent<Camera>();
        camera.transform.SetPositionAndRotation(position, Quaternion.Euler(euler));
        camera.fieldOfView = fov;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 200f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.13f, 0.14f, 0.17f);
        camera.enabled = false;

        // BOUND TO THE PREVIEW SCENE. An ordinary camera renders whatever is in the scene it is enabled in, and a
        // preview scene is never the one the editor renders — without this the capture comes back empty, which is
        // exactly what the first attempt produced.
        camera.scene = scene;

        var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
        target.Create();
        camera.targetTexture = target;

        camera.Render();

        RenderTexture.active = target;
        var image = new Texture2D(width, height, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
        image.Apply();
        RenderTexture.active = null;

        File.WriteAllBytes(Path.Combine(outDir, fileName), image.EncodeToPNG());

        camera.targetTexture = null;
        target.Release();
        Object.DestroyImmediate(target);
        Object.DestroyImmediate(image);
        Object.DestroyImmediate(cameraObject);
    }
}
