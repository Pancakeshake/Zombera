var dirtyAssets = 0;
foreach (var obj in UnityEngine.Resources.FindObjectsOfTypeAll<UnityEngine.Object>())
{
    if (obj == null) continue;
    if (!UnityEditor.EditorUtility.IsDirty(obj)) continue;
    if (!UnityEditor.AssetDatabase.Contains(obj)) continue;
    if (!UnityEditor.AssetDatabase.IsNativeAsset(obj)) continue;
    var path = UnityEditor.AssetDatabase.GetAssetPath(obj);
    if (string.IsNullOrEmpty(path)) continue;
    if (!path.StartsWith("Assets/", System.StringComparison.Ordinal)) continue;
    dirtyAssets++;
}
var dirtyScenes = 0;
for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
{
    var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
    if (scene.isLoaded && scene.isDirty) dirtyScenes++;
}
return "dirtyAssets=" + dirtyAssets + " dirtyScenes=" + dirtyScenes;
