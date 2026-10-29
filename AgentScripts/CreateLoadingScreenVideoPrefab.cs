using System.Globalization;
using UnityEditor;
using UnityEngine;
using UnityEngine.Video;
using Zombera.UI.Menus;

public static class CreateLoadingScreenVideoPrefab
{
    private const string ClipPath = "Assets/Art/Loading_Screen.mp4";
    private const string PrefabPath = "Assets/01_Game/08_UI/Resources/UI/LoadingScreenVideo.prefab";
    private const string ResourcesFolder = "Assets/01_Game/08_UI/Resources";
    private const string ResourcesUiFolder = ResourcesFolder + "/UI";

    public static string Run()
    {
        var clip = AssetDatabase.LoadAssetAtPath<VideoClip>(ClipPath);
        if (clip == null) return "error: no VideoClip at " + ClipPath;

        EnsureFolders();

        if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) != null)
            SaveExistingPrefab(clip);
        else
            CreatePrefab(clip);

        return PrefabPath + " | clip=" + ClipPath + " | " + clip.width + "x" + clip.height + " | " +
               clip.length.ToString("0.###", CultureInfo.InvariantCulture) + "s | audioTracks=" +
               clip.audioTrackCount + " | set loop=False audio=False fade=1.5s endImage=none (holds a slide)" +
               " | duringLoad=False intro=True";
    }

    private static void EnsureFolders()
    {
        if (!AssetDatabase.IsValidFolder(ResourcesFolder))
            AssetDatabase.CreateFolder("Assets/01_Game/08_UI", "Resources");

        if (!AssetDatabase.IsValidFolder(ResourcesUiFolder))
            AssetDatabase.CreateFolder(ResourcesFolder, "UI");
    }

    private static void SaveExistingPrefab(VideoClip clip)
    {
        var contents = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            Apply(contents, clip);
            PrefabUtility.SaveAsPrefabAsset(contents, PrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static void CreatePrefab(VideoClip clip)
    {
        var root = new GameObject("LoadingScreenVideo");
        try
        {
            Apply(root, clip);
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static void Apply(GameObject root, VideoClip clip)
    {
        var videoPlayer = root.GetComponent<VideoPlayer>();
        if (videoPlayer == null) videoPlayer = root.AddComponent<VideoPlayer>();

        var loadingVideo = root.GetComponent<LoadingScreenVideo>();
        if (loadingVideo == null) loadingVideo = root.AddComponent<LoadingScreenVideo>();

        videoPlayer.playOnAwake = false;

        var serialized = new SerializedObject(loadingVideo);
        serialized.FindProperty("_videoPlayer").objectReferenceValue = videoPlayer;
        serialized.FindProperty("_clip").objectReferenceValue = clip;
        serialized.FindProperty("_loop").boolValue = false;
        serialized.FindProperty("_playAudio").boolValue = false;
        serialized.FindProperty("_endImage").objectReferenceValue = null;
        serialized.FindProperty("_endImageFadeSeconds").floatValue = 1.5f;
        serialized.FindProperty("_playDuringLoad").boolValue = false;
        serialized.FindProperty("_playAsNewGameIntro").boolValue = true;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }
}
