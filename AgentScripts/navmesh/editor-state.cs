// One-line EditorState report for the Unity queue owner's "done" message. Reads only.
var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
var world = UnityEngine.SceneManagement.SceneManager.GetSceneByName("World");
return "playing=" + UnityEditor.EditorApplication.isPlaying + " compiling=" + UnityEditor.EditorApplication.isCompiling +
       " sceneCount=" + UnityEngine.SceneManagement.SceneManager.sceneCount + " active=" + active.name + " activeDirty=" + active.isDirty +
       " worldListed=" + world.IsValid() + " worldLoaded=" + world.isLoaded +
       " navTris=" + (UnityEngine.AI.NavMesh.CalculateTriangulation().indices.Length / 3);
