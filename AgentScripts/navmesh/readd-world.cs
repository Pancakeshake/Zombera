// Restore the queue owner's baseline layout: World listed additively but NOT loaded (no load, no save).
if (UnityEditor.EditorApplication.isPlaying) return "refused: playing";
var s = UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/00_Scenes/00_Game/World.unity",
    UnityEditor.SceneManagement.OpenSceneMode.AdditiveWithoutLoading);
return "World added loaded=" + s.isLoaded + " dirty=" + s.isDirty + " sceneCount=" + UnityEngine.SceneManagement.SceneManager.sceneCount;
